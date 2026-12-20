using System.Diagnostics;
using System.Windows;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Orchestrates real NexPilot actions, voice capture (Gemini Live 1), text drafting (gemini-helium),
/// UI Automation, Unicode Telugu/English SendInput, Visible Gmail & optional Gmail API (gmail.send).
/// </summary>
public sealed class AssistantController : IActionExecutor, IDisposable
{
    private readonly NexPilotSettings _settings;
    private readonly ICredentialStore _creds;
    private readonly AppDiscovery _apps = new();
    private readonly AudioService _audio;
    private readonly OverlayWindow _overlay;
    private readonly CueWindow _cue;
    private readonly GeminiClient _gemini = new();
    private readonly GmailApiClient _gmailApi;
    private readonly GeminiLiveSession _live = new();
    private volatile bool _alwaysListening;
    private volatile bool _userStopped;
    private int _reconnectAttempts;
    private readonly object _reconnectGate = new();
    private bool _reconnecting;

    public ActionDispatcher Dispatcher { get; }

    public AssistantController(
        NexPilotSettings settings,
        ICredentialStore creds,
        AudioService audio,
        OverlayWindow overlay,
        CueWindow cue)
    {
        _settings = settings;
        _creds = creds;
        _audio = audio;
        _overlay = overlay;
        _cue = cue;
        _gmailApi = new GmailApiClient(creds);
        Dispatcher = new ActionDispatcher(this, settings.ConfirmationTimeoutSeconds);

        Dispatcher.StateChanged += (st, msg) => _overlay.SetState(st, msg);
        Dispatcher.PendingDraftChanged += draft => _overlay.ShowDraftReview(draft);

        _audio.MicLevelChanged += lv => _overlay.SetMicLevel(lv);
        _audio.AudioChunkCaptured += OnAudioChunkCaptured;
        _audio.DeviceError += err =>
        {
            _alwaysListening = false;
            _overlay.SetAlwaysListening(false);
            StopAll(err);
            _overlay.SetState(AssistantState.Error, err);
        };

        _live.InputTranscriptReceived += OnLiveInputTranscript;
        _live.AudioOutputReceived += pcm => _audio.EnqueuePlaybackPcm24k(pcm);
        _live.ToolCallReceived += async prop =>
        {
            var res = await Dispatcher.DispatchAsync(prop);
            var toolName = ActionDispatcher.ActionTypeToToolName(prop.Type);
            await _live.SendToolResponseAsync(prop.CallId, toolName, res.Ok, res.Message);
        };
        _live.ConnectionClosed += OnLiveConnectionClosed;
        _live.ErrorOccurred += err =>
        {
            if (!_alwaysListening || _userStopped)
                _overlay.SetState(AssistantState.Error, err);
        };
    }

    public void StopAll(string reason = "Stopped")
    {
        _userStopped = true;
        _alwaysListening = false;
        _reconnectAttempts = 0;
        _overlay.SetAlwaysListening(false);
        _audio.StopCapture();
        _audio.StopPlayback();
        _cue.HideAll();
        _ = _live.DisposeAsync();
        Dispatcher.StopAll(reason);
    }

    public async Task ToggleVoiceAsync()
    {
        if (_audio.IsCapturing && _alwaysListening)
        {
            StopAll("Voice stopped");
            return;
        }

        var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _overlay.SetAlwaysListening(false);
            _overlay.SetState(AssistantState.Error, "Add your Gemini API key in Settings for real-time voice.");
            return;
        }

        var (micOk, micErr) = _audio.StartCapture(_settings.SelectedMicDevice);
        if (!micOk)
        {
            _overlay.SetAlwaysListening(false);
            _overlay.SetState(AssistantState.Error, micErr ?? "Microphone unavailable.");
            return;
        }

        _userStopped = false;
        _reconnectAttempts = 0;
        _alwaysListening = _settings.AlwaysListening;
        _overlay.SetAlwaysListening(_alwaysListening);

        Dispatcher.BeginNewRequest();
        _overlay.SetState(AssistantState.Thinking, "Connecting voice...");
        var (liveOk, liveErr) = await _live.ConnectAsync(apiKey, _settings.LiveModel, () => Dispatcher.CurrentGeneration);
        if (!liveOk)
        {
            _alwaysListening = false;
            _overlay.SetAlwaysListening(false);
            _audio.StopCapture();
            _overlay.SetState(AssistantState.Error, liveErr ?? "Gemini Live unavailable.");
            return;
        }

        // Never show Listening before capture AND Live session both succeed!
        _overlay.SetState(AssistantState.Listening, "Listening");
    }

    private void OnLiveConnectionClosed(bool unexpected, string reason)
    {
        if (_userStopped || !_alwaysListening || !_settings.AlwaysListening || !_audio.IsCapturing)
            return;

        lock (_reconnectGate)
        {
            if (_reconnecting) return;
            _reconnecting = true;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                int[] delaysMs = [500, 1000, 2000, 4000, 5000];
                while (_alwaysListening && !_userStopped && _audio.IsCapturing && _reconnectAttempts < delaysMs.Length)
                {
                    int wait = delaysMs[_reconnectAttempts++];
                    await Task.Delay(wait);
                    if (_userStopped || !_alwaysListening || !_audio.IsCapturing) return;

                    var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
                    if (string.IsNullOrWhiteSpace(apiKey))
                    {
                        _alwaysListening = false;
                        _overlay.SetAlwaysListening(false);
                        _audio.StopCapture();
                        _overlay.SetState(AssistantState.Error, "Gemini API key missing.");
                        return;
                    }

                    // Keep mic open and stay visibly in Listening while refreshing the session silently
                    var (ok, _) = await _live.ConnectAsync(apiKey, _settings.LiveModel, () => Dispatcher.CurrentGeneration);
                    if (ok)
                    {
                        _reconnectAttempts = 0;
                        _overlay.SetState(AssistantState.Listening, "Listening");
                        return;
                    }
                }

                if (_alwaysListening && !_userStopped)
                {
                    _alwaysListening = false;
                    _overlay.SetAlwaysListening(false);
                    _audio.StopCapture();
                    _overlay.SetState(AssistantState.Error, $"Voice disconnected: {reason}");
                }
            }
            finally
            {
                lock (_reconnectGate) _reconnecting = false;
            }
        });
    }

    public async Task HandleTextCommandAsync(string input)
    {
        var text = input.Trim();
        if (string.IsNullOrEmpty(text)) return;

        // Fresh send confirmation ONLY while an email draft is awaiting review
        var pending = Dispatcher.PendingDraft;
        if (pending is not null && CommandParser.IsSendConfirmation(text))
        {
            await Dispatcher.ConfirmSendAsync(pending.Id, isFreshUserConsent: true);
            return;
        }

        if (CommandParser.IsStopCommand(text))
        {
            StopAll("Stopped");
            return;
        }

        var gen = Dispatcher.BeginNewRequest();

        // 1. Direct local deterministic routing (works offline with ZERO API key!)
        var local = CommandParser.TryParseLocal(text, gen);
        if (local is not null)
        {
            await Dispatcher.DispatchAsync(local);
            return;
        }

        // 2. Complex command / email drafting via Gemini Helium (requires user key)
        var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _overlay.SetState(AssistantState.Error, "Add a Gemini API key in Settings for complex commands & email drafting.");
            return;
        }

        _overlay.SetState(AssistantState.Thinking, "Thinking");
        if (text.Contains("mail", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("మెయిల్", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("ఈమెయిల్", StringComparison.OrdinalIgnoreCase))
        {
            var draft = await _gemini.DraftEmailAsync(apiKey, _settings.TextModel, text, _settings.AddressBook);
            if (!draft.Ok)
            {
                _overlay.SetState(AssistantState.Error, draft.Error ?? "Failed to draft email.");
                return;
            }
            await Dispatcher.DispatchAsync(new ActionProposal(
                $"gem-draft-{Guid.NewGuid():N}",
                ActionType.DraftEmail,
                gen,
                To: draft.To,
                Subject: draft.Subject,
                Body: draft.Body
            ));
            return;
        }

        var reply = await _gemini.GenerateTextAsync(apiKey, _settings.TextModel, text, "Be brief and helpful. Respond in the user's language (Telugu or English).");
        if (reply.Ok)
            _overlay.SetState(AssistantState.Done, reply.Text.Trim());
        else
            _overlay.SetState(AssistantState.Error, reply.Error ?? "Gemini request failed.");
    }

    private void OnAudioChunkCaptured(byte[] pcm)
    {
        if (_live.IsConnected)
            _ = _live.SendPcm16AudioAsync(pcm);
    }

    private void OnLiveInputTranscript(string transcript)
    {
        if (CommandParser.IsStopCommand(transcript))
        {
            StopAll("Spoken stop");
            return;
        }
        var pending = Dispatcher.PendingDraft;
        if (pending is not null && CommandParser.IsSendConfirmation(transcript))
        {
            _ = Dispatcher.ConfirmSendAsync(pending.Id, isFreshUserConsent: true);
        }
    }

    // ── IActionExecutor (Real Windows actions) ────────────────────────────
    public ExecutionContextSnapshot GetContextSnapshot(long generation)
    {
        var hwnd = Win32Interop.GetForegroundWindow();
        var proc = Win32Interop.GetWindowProcessName(hwnd);
        var title = Win32Interop.GetWindowTitle(hwnd);
        bool isPwd = UiAutomationHelper.IsPasswordElementFocused();
        return new ExecutionContextSnapshot
        {
            Generation = generation,
            ActiveWindowHandle = hwnd,
            ActiveProcessName = proc,
            ActiveWindowTitle = title,
            IsPasswordFieldFocused = isPwd,
            IsSecureOrBlockedApp = false
        };
    }

    public Task<ActionResult> ExecuteOpenAppAsync(string appName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var entry = _apps.Resolve(appName);
        if (entry is null)
            return Task.FromResult(new ActionResult(false, AssistantState.Error, $"App '{appName}' was not found on this PC.", "not_found"));

        if (_apps.TryFocusExistingWindow(entry.Name))
            return Task.FromResult(new ActionResult(true, AssistantState.Done, $"Focused {entry.Name}."));

        if (_apps.TryLaunch(entry, out var err))
            return Task.FromResult(new ActionResult(true, AssistantState.Done, $"Opened {entry.Name}."));

        return Task.FromResult(new ActionResult(false, AssistantState.Error, $"Could not open {entry.Name}: {err}", "launch_failed"));
    }

    public Task<ActionResult> ExecuteFocusWindowAsync(string titleOrProcess, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ok = _apps.TryFocusExistingWindow(titleOrProcess);
        return Task.FromResult(new ActionResult(ok, ok ? AssistantState.Done : AssistantState.Error,
            ok ? $"Focused {titleOrProcess}." : $"Window '{titleOrProcess}' not found."));
    }

    public Task<ActionResult> ExecuteOpenSiteAsync(string url, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var browserApp = _settings.PreferredBrowser == "edge" ? _apps.Resolve("Microsoft Edge") : _apps.Resolve("Google Chrome");
        try
        {
            if (browserApp is not null && browserApp.LaunchTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo(browserApp.LaunchTarget, url) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return Task.FromResult(new ActionResult(true, AssistantState.Done, $"Opened {new Uri(url).Host}."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ActionResult(false, AssistantState.Error, $"Failed to open site: {ex.Message}"));
        }
    }

    public async Task<ActionResult> ExecuteScrollAsync(string direction, int amount, bool continuous, CancellationToken ct)
    {
        if (continuous)
        {
            while (!ct.IsCancellationRequested)
            {
                Win32Interop.SendScroll(direction, 2);
                await Task.Delay(260, ct);
            }
            return new ActionResult(true, AssistantState.Interrupted, "Scrolling stopped.");
        }
        Win32Interop.SendScroll(direction, amount);
        return new ActionResult(true, AssistantState.Done, $"Scrolled {direction}.");
    }

    public Task<ActionResult> ExecuteClickNamedControlAsync(string controlName, ExecutionContextSnapshot ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var res = UiAutomationHelper.ClickNamedControl(ctx.ActiveWindowHandle, controlName);
        if (res.Bounds is not null) _cue.ShowHighlightAndRipple(res.Bounds.Value);
        return Task.FromResult(new ActionResult(res.Ok, res.Ok ? AssistantState.Done : AssistantState.Error, res.Message));
    }

    public async Task<ActionResult> ExecuteClickScreenTargetAsync(string targetDescription, ExecutionContextSnapshot ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uia = UiAutomationHelper.ClickNamedControl(ctx.ActiveWindowHandle, targetDescription);
        if (uia.Ok)
        {
            if (uia.Bounds is not null) _cue.ShowHighlightAndRipple(uia.Bounds.Value);
            return new ActionResult(true, AssistantState.Done, uia.Message);
        }

        var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
        if (string.IsNullOrWhiteSpace(apiKey))
            return new ActionResult(false, AssistantState.Error, $"Control '{targetDescription}' not found via UI Automation. Add Gemini API key for screen vision.");

        var shot = ScreenHelper.CaptureActiveScreen();
        if (shot is null)
            return new ActionResult(false, AssistantState.Error, "Could not capture the screen.");

        var vision = await _gemini.FindScreenTargetAsync(apiKey, _settings.TextModel, shot.JpegBytes, targetDescription, ct);
        if (!vision.Ok)
            return new ActionResult(false, AssistantState.Error, vision.Error ?? "Screen vision lookup failed.");
        if (!vision.Found)
            return new ActionResult(false, AssistantState.Error, $"Could not find '{targetDescription}' on screen.");
        if (vision.IsHighRisk)
            return new ActionResult(false, AssistantState.Error, $"Refused: '{vision.Label}' requires explicit user confirmation.");

        int px = shot.ScreenBounds.Left + (int)Math.Round(vision.XNorm * shot.ScreenBounds.Width);
        int py = shot.ScreenBounds.Top + (int)Math.Round(vision.YNorm * shot.ScreenBounds.Height);
        var cueRect = new Rect(px - 28, py - 22, 56, 44);
        _cue.ShowHighlightAndRipple(cueRect);
        await Task.Delay(120, ct);
        Win32Interop.ClickAtScreenPoint(px, py);
        return new ActionResult(true, AssistantState.Done, $"Clicked '{(string.IsNullOrWhiteSpace(vision.Label) ? targetDescription : vision.Label)}'.");
    }

    public async Task<ActionResult> ExecuteTypeTextAsync(string text, ExecutionContextSnapshot ctx, CancellationToken ct, bool clearExisting = false, bool pressEnter = false)
    {
        var caretBounds = UiAutomationHelper.GetFocusedCaretOrElementBounds();
        if (caretBounds is not null) _cue.ShowPointerAt(caretBounds);
        try
        {
            await Win32Interop.TypeUnicodeByGraphemeAsync(text, _ => { }, ct, clearExisting, pressEnter);
            return new ActionResult(true, AssistantState.Done, pressEnter ? "Typed and submitted." : "Typed text.");
        }
        finally
        {
            _cue.HideAll();
        }
    }

    public Task<ActionResult> ExecutePressKeyAsync(string keyName, ExecutionContextSnapshot ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool ok = Win32Interop.SendKeyName(keyName);
        return Task.FromResult(new ActionResult(ok, ok ? AssistantState.Done : AssistantState.Error, ok ? $"Pressed {keyName}." : $"Unsupported key '{keyName}'."));
    }

    public async Task<ActionResult> ExecuteSearchYouTubeAsync(string query, ExecutionContextSnapshot ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IntPtr hwnd = ctx.ActiveWindowHandle;
        string title = Win32Interop.GetWindowTitle(hwnd);

        // Make sure YouTube is in front first
        if (!title.Contains("YouTube", StringComparison.OrdinalIgnoreCase))
        {
            if (_apps.TryFocusExistingWindow("YouTube"))
            {
                await Task.Delay(350, ct);
                hwnd = Win32Interop.GetForegroundWindow();
                title = Win32Interop.GetWindowTitle(hwnd);
            }
            else
            {
                await ExecuteOpenSiteAsync("https://www.youtube.com", ct);
                hwnd = await WaitForWindowTitleAsync("YouTube", 4500, ct);
                title = Win32Interop.GetWindowTitle(hwnd);
                if (!title.Contains("YouTube", StringComparison.OrdinalIgnoreCase))
                {
                    // Guaranteed fallback: open search results directly if YouTube hasn't finished loading yet
                    await ExecuteOpenSiteAsync($"https://www.youtube.com/results?search_query={Uri.EscapeDataString(query)}", ct);
                    return new ActionResult(true, AssistantState.Done, $"Searched YouTube for '{query}'.");
                }
                await Task.Delay(700, ct);
            }
        }

        // 1. Focus YouTube's search bar via UIA (skips Chrome address bar!)
        var focused = UiAutomationHelper.FindAndFocusEditByName(hwnd, "Search");
        if (focused.Ok && focused.Bounds is not null)
        {
            _cue.ShowHighlightAndRipple(focused.Bounds.Value);
        }
        else
        {
            // 2. Fallback: Gemini Vision locates YouTube search bar on the real screen
            bool visionFocused = false;
            var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                var shot = ScreenHelper.CaptureActiveScreen();
                if (shot is not null)
                {
                    var v = await _gemini.FindScreenTargetAsync(apiKey, _settings.TextModel, shot.JpegBytes, "the YouTube search box input field at the top of the page", ct);
                    if (v.Ok && v.Found)
                    {
                        int px = shot.ScreenBounds.Left + (int)Math.Round(v.XNorm * shot.ScreenBounds.Width);
                        int py = shot.ScreenBounds.Top + (int)Math.Round(v.YNorm * shot.ScreenBounds.Height);
                        _cue.ShowHighlightAndRipple(new Rect(px - 60, py - 18, 120, 36));
                        Win32Interop.ClickAtScreenPoint(px, py);
                        visionFocused = true;
                    }
                }
            }
            // 3. Offline instant shortcut: YouTube's built-in '/' focuses the search bar
            if (!visionFocused)
            {
                Win32Interop.SendKeyName("slash");
            }
        }

        await Task.Delay(200, ct);
        if (UiAutomationHelper.IsPasswordElementFocused())
            return new ActionResult(false, AssistantState.Error, "Refused: password field is focused.");

        var caret = UiAutomationHelper.GetFocusedCaretOrElementBounds();
        if (caret is not null) _cue.ShowPointerAt(caret);
        try
        {
            await Win32Interop.TypeUnicodeByGraphemeAsync(query, _ => { }, ct, clearExisting: true, pressEnter: true);
            return new ActionResult(true, AssistantState.Done, $"Searched YouTube for '{query}'.");
        }
        finally
        {
            _cue.HideAll();
        }
    }

    public async Task<ActionResult> ExecutePlayYouTubeVideoAsync(string targetDescription, ExecutionContextSnapshot ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var title = Win32Interop.GetWindowTitle(ctx.ActiveWindowHandle);
        if (!title.Contains("YouTube", StringComparison.OrdinalIgnoreCase) && _apps.TryFocusExistingWindow("YouTube"))
            await Task.Delay(350, ct);

        var apiKey = _creds.Read(WindowsCredentialStore.GeminiTarget);
        if (string.IsNullOrWhiteSpace(apiKey))
            return new ActionResult(false, AssistantState.Error, "Add your Gemini API key in Settings so NexPilot can see the YouTube screen.");

        var shot = ScreenHelper.CaptureActiveScreen();
        if (shot is null)
            return new ActionResult(false, AssistantState.Error, "Could not capture the YouTube screen.");

        var vision = await _gemini.FindScreenTargetAsync(
            apiKey,
            _settings.TextModel,
            shot.JpegBytes,
            $"YouTube video thumbnail or title to play matching: {targetDescription}. Skip advertisements, Shorts shelf headers, and sidebar icons.",
            ct);
        if (!vision.Ok)
            return new ActionResult(false, AssistantState.Error, vision.Error ?? "Could not inspect YouTube screen.");
        if (!vision.Found)
            return new ActionResult(false, AssistantState.Error, $"Could not see a video matching '{targetDescription}' on screen.");
        if (vision.IsHighRisk)
            return new ActionResult(false, AssistantState.Error, "Refused: target looks high-risk.");

        int px = shot.ScreenBounds.Left + (int)Math.Round(vision.XNorm * shot.ScreenBounds.Width);
        int py = shot.ScreenBounds.Top + (int)Math.Round(vision.YNorm * shot.ScreenBounds.Height);
        _cue.ShowHighlightAndRipple(new Rect(px - 80, py - 45, 160, 90));
        await Task.Delay(140, ct);
        Win32Interop.ClickAtScreenPoint(px, py);
        return new ActionResult(true, AssistantState.Done, $"Playing '{(string.IsNullOrWhiteSpace(vision.Label) ? targetDescription : vision.Label)}'.");
    }

    private async Task<IntPtr> WaitForWindowTitleAsync(string containsText, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            ct.ThrowIfCancellationRequested();
            var fg = Win32Interop.GetForegroundWindow();
            if (Win32Interop.GetWindowTitle(fg).Contains(containsText, StringComparison.OrdinalIgnoreCase))
                return fg;
            await Task.Delay(250, ct);
        }
        return Win32Interop.GetForegroundWindow();
    }

    public async Task<ActionResult> ExecuteDraftEmailAsync(string to, string subject, string body, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Resolve contact alias from Address Book or normalize spoken email address ("v krishna 9299 at gmail dot com")
        var resolvedTo = to.Trim();
        if (!string.IsNullOrEmpty(resolvedTo) && _settings.AddressBook.TryGetValue(resolvedTo, out var contactEmail))
            resolvedTo = contactEmail;
        else if (!string.IsNullOrEmpty(resolvedTo))
            resolvedTo = CommandParser.NormalizeSpokenEmail(resolvedTo);

        var now = DateTimeOffset.UtcNow;
        bool hasValidEmail = !string.IsNullOrWhiteSpace(resolvedTo) && resolvedTo.Contains('@');

        if (_settings.GmailMode == "visible")
        {
            var url = "https://mail.google.com/mail/?view=cm&fs=1"
                      + (hasValidEmail ? $"&to={Uri.EscapeDataString(resolvedTo)}" : "")
                      + (!string.IsNullOrWhiteSpace(subject) ? $"&su={Uri.EscapeDataString(subject)}" : "");
            await ExecuteOpenSiteAsync(url, ct);

            var gmailHwnd = await WaitForWindowTitleAsync("Gmail", 5000, ct);
            await Task.Delay(1200, ct);

            // Visibly type Subject / Body on screen so the user sees the draft being typed!
            if (gmailHwnd != IntPtr.Zero && !UiAutomationHelper.IsPasswordElementFocused())
            {
                if (!hasValidEmail && !string.IsNullOrWhiteSpace(resolvedTo))
                {
                    var toField = UiAutomationHelper.FindAndFocusEditByName(gmailHwnd, "To recipients", "To");
                    if (toField.Ok)
                    {
                        await Task.Delay(120, ct);
                        await Win32Interop.TypeUnicodeByGraphemeAsync(resolvedTo, _ => { }, ct);
                    }
                }
                if (!string.IsNullOrWhiteSpace(subject))
                {
                    var subField = UiAutomationHelper.FindAndFocusEditByName(gmailHwnd, "Subject");
                    if (subField.Ok)
                    {
                        await Task.Delay(120, ct);
                        await Win32Interop.TypeUnicodeByGraphemeAsync(subject, _ => { }, ct, clearExisting: true);
                    }
                }
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var bodyField = UiAutomationHelper.FindAndFocusEditByName(gmailHwnd, "Message Body", "Body");
                    if (bodyField.Ok)
                    {
                        if (bodyField.Bounds is not null) _cue.ShowPointerAt(bodyField.Bounds);
                        await Task.Delay(120, ct);
                        await Win32Interop.TypeUnicodeByGraphemeAsync(body, _ => { }, ct);
                        _cue.HideAll();
                    }
                }
            }
        }

        var cur = GetContextSnapshot(Dispatcher.CurrentGeneration);
        var draft = new EmailReviewDraft(
            Id: $"draft-{Guid.NewGuid():N}",
            Channel: _settings.GmailMode == "api" ? "gmail_api" : "visible",
            Account: _settings.GmailMode == "api" ? "Gmail API (gmail.send)" : "Active Gmail browser tab",
            To: resolvedTo,
            Subject: subject,
            Body: body,
            CreatedAt: now,
            ExpiresAt: now.AddSeconds(_settings.ConfirmationTimeoutSeconds),
            TargetWindowSignature: $"{cur.ActiveProcessName}|{cur.ActiveWindowTitle}",
            Attachments: Array.Empty<string>()
        );
        var promptMsg = hasValidEmail
            ? "Review draft. Say 'Send now' / 'ఇప్పుడు పంపు' or click Send now."
            : "Verify recipient email in Gmail before sending (add contact in Settings > Address book).";
        return new ActionResult(true, AssistantState.WaitingConfirmation, promptMsg, NeedsConfirmation: true, PendingDraft: draft);
    }

    public async Task<ActionResult> ExecuteSendApprovedEmailAsync(EmailReviewDraft draft, CancellationToken ct)
    {
        if (draft.Channel == "gmail_api")
        {
            var (ok, msg) = await _gmailApi.SendAsync(draft, ct);
            return new ActionResult(ok, ok ? AssistantState.Done : AssistantState.Error, msg);
        }

        // Visible Gmail mode: verify active window and click Gmail Send button via UI Automation
        var ctx = GetContextSnapshot(Dispatcher.CurrentGeneration);
        var click = UiAutomationHelper.ClickNamedControl(ctx.ActiveWindowHandle, "Send");
        if (click.Bounds is not null) _cue.ShowHighlightAndRipple(click.Bounds.Value);
        return new ActionResult(click.Ok, click.Ok ? AssistantState.Done : AssistantState.Error,
            click.Ok ? "Clicked Send in Gmail." : $"Could not click Send automatically: {click.Message}. Review the Gmail tab before sending.");
    }

    public void ReleaseSyntheticInputs() => Win32Interop.ReleaseAllModifiers();

    public void Dispose()
    {
        _ = _live.DisposeAsync();
        _audio.Dispose();
        _gemini.Dispose();
        _gmailApi.Dispose();
    }
}
