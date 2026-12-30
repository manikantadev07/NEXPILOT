namespace NexPilot.Core;

public interface IActionExecutor
{
    Task<ActionResult> ExecuteOpenAppAsync(string appName, CancellationToken ct);
    Task<ActionResult> ExecuteFocusWindowAsync(string titleOrProcess, CancellationToken ct);
    Task<ActionResult> ExecuteWindowActionAsync(string action, string? targetWindow, CancellationToken ct);
    Task<ActionResult> ExecuteOpenSiteAsync(string url, CancellationToken ct);
    Task<ActionResult> ExecuteScrollAsync(string direction, int amount, bool continuous, CancellationToken ct);
    Task<ActionResult> ExecuteSwitchTabAsync(string direction, string? tabName, int index, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteClickNamedControlAsync(string controlName, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteClickScreenTargetAsync(string targetDescription, ExecutionContextSnapshot ctx, CancellationToken ct, string button = "left");
    Task<ActionResult> ExecuteClickScreenTargetInAppAsync(string targetDescription, string? appHint, ExecutionContextSnapshot ctx, CancellationToken ct, string button = "left") =>
        ExecuteClickScreenTargetAsync(targetDescription, ctx, ct, button);
    Task<ActionResult> ExecuteMoveMouseToTargetAsync(string targetDescription, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteHighlightTargetAsync(string targetDescription, string? appHint, ExecutionContextSnapshot ctx, CancellationToken ct) =>
        ExecuteMoveMouseToTargetAsync(targetDescription, ctx, ct);
    Task<ActionResult> ExecuteDragMouseBetweenTargetsAsync(string fromDescription, string toDescription, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteSystemVolumeAsync(string action, int amount, CancellationToken ct);
    Task<ActionResult> ExecuteSystemBrightnessAsync(string action, int amount, CancellationToken ct);
    Task<ActionResult> ExecuteBatteryStatusAsync(CancellationToken ct);
    Task<ActionResult> ExecuteReadScreenTextAsync(ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteRunAgentGoalAsync(string goal, CancellationToken ct);
    Task<ActionResult> ExecuteCreateBlenderSceneAsync(string prompt, bool backgroundRender, CancellationToken ct);
    Task<ActionResult> ExecuteCreateUnityProjectAsync(string prompt, CancellationToken ct);
    Task<ActionResult> ExecuteSearch3DAssetsAsync(string query, CancellationToken ct);
    Task<ActionResult> ExecuteImport3DAssetAsync(string targetApp, string? query, CancellationToken ct);
    Task<ActionResult> ExecuteSearchInstallAppAsync(string appQuery, CancellationToken ct);
    Task<ActionResult> ExecuteLinuxLessonAsync(string input, CancellationToken ct);
    Task<ActionResult> ExecuteEditVideoAsync(string instruction, string? fileHint, CancellationToken ct);
    Task<ActionResult> ExecuteGenerateWebsiteAsync(string profilePrompt, CancellationToken ct);
    Task<ActionResult> ExecuteChangeWallpaperAsync(string? themeOrPath, CancellationToken ct);
    Task<ActionResult> ExecuteEditPhotoAsync(string mode, string instruction, string? nameHint, CancellationToken ct);
    Task<ActionResult> ExecuteResearchNotesAsync(string topic, CancellationToken ct);
    Task<ActionResult> ExecuteTranslateTextAsync(string text, string targetLanguage, CancellationToken ct);
    Task<ActionResult> ExecuteJobAssistAsync(string query, CancellationToken ct);
    Task<ActionResult> ExecuteTypeTextAsync(string text, ExecutionContextSnapshot ctx, CancellationToken ct, bool clearExisting = false, bool pressEnter = false);
    Task<ActionResult> ExecutePressKeyAsync(string keyName, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteSearchYouTubeAsync(string query, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecutePlayYouTubeVideoAsync(string targetDescription, ExecutionContextSnapshot ctx, CancellationToken ct);
    Task<ActionResult> ExecuteDraftEmailAsync(string to, string subject, string body, CancellationToken ct);
    Task<ActionResult> ExecuteSendApprovedEmailAsync(EmailReviewDraft draft, CancellationToken ct);
    void ReleaseSyntheticInputs();
    ExecutionContextSnapshot GetContextSnapshot(long generation);
}

/// <summary>
/// Single typed dispatcher shared by typed input and Gemini Live tool calls.
/// Enforces:
///  - validated bounded schema (NO shell commands, arbitrary code, or unsafe URL protocols)
///  - duplicate tool-call suppression (callId deduplication)
///  - stale-generation rejection (late callbacks discarded after Stop/new command)
///  - password/secure desktop protection
///  - explicit fresh send-confirmation gate with expiry & context invalidation
/// </summary>
public sealed class ActionDispatcher
{
    private static readonly HashSet<string> BlockedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "keepass", "1password", "bitwarden", "logonui", "consent", "credentialuibroker"
    };

    private static readonly HashSet<string> AllowedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        // Basic & navigation
        "enter", "escape", "tab", "shift+tab", "backspace", "delete", "insert", "space",
        "up", "down", "left", "right", "home", "end", "pageup", "pagedown",
        "slash", "plus", "minus", "bracketleft", "bracketright", "comma", "period",
        // Function keys (Alt+F4 explicitly blocked)
        "f1", "f2", "f3", "f5", "f6", "f7", "f8", "f9", "f10", "f11", "f12",
        // Safe editing / browser / 3D app chords (Chrome, Edge, VN, Premiere Pro, CapCut, DaVinci, Blender, Unity, Unreal Engine, Office)
        "ctrl+a", "ctrl+b", "ctrl+c", "ctrl+d", "ctrl+e", "ctrl+f", "ctrl+g", "ctrl+i", "ctrl+k", "ctrl+l",
        "ctrl+n", "ctrl+o", "ctrl+p", "ctrl+r", "ctrl+s", "ctrl+t", "ctrl+u", "ctrl+v", "ctrl+w", "ctrl+x", "ctrl+y", "ctrl+z",
        "ctrl+shift+z", "ctrl+shift+s", "ctrl+shift+t", "ctrl+shift+w", "ctrl+tab", "ctrl+shift+tab", "ctrl+space",
        "ctrl+plus", "ctrl+minus", "ctrl+0", "ctrl+1", "ctrl+2", "ctrl+3", "ctrl+4", "ctrl+5", "ctrl+6", "ctrl+7", "ctrl+8", "ctrl+9",
        "shift+a", "shift+d", "alt+a", "alt+enter", "alt+tab", "alt+left", "alt+right"
    };

    public static bool IsAllowedKey(string? keyName)
    {
        if (string.IsNullOrWhiteSpace(keyName)) return false;
        var k = keyName.Trim();
        if (AllowedKeys.Contains(k)) return true;
        // Allow single ASCII letter or digit for editor shortcuts (e.g. j/k/l, i/o, c, v, m)
        return k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]);
    }

    public static string ActionTypeToToolName(ActionType type) => type switch
    {
        ActionType.OpenApp => "open_app",
        ActionType.FocusWindow => "focus_window",
        ActionType.WindowAction => "window_action",
        ActionType.OpenSite => "open_site",
        ActionType.Scroll => "scroll",
        ActionType.SwitchTab => "switch_tab",
        ActionType.ClickNamedControl => "click_named_control",
        ActionType.ClickScreenTarget => "click_screen_target",
        ActionType.DoubleClickScreenTarget => "double_click_target",
        ActionType.RightClickScreenTarget => "right_click_target",
        ActionType.MoveMouseToTarget => "move_mouse",
        ActionType.HighlightTarget => "highlight_target",
        ActionType.DragMouseBetweenTargets => "drag_mouse",
        ActionType.SystemVolume => "system_volume",
        ActionType.SystemBrightness => "system_brightness",
        ActionType.BatteryStatus => "battery_status",
        ActionType.ReadScreenText => "read_screen_text",
        ActionType.RunAgentGoal => "run_goal",
        ActionType.CreateBlenderScene => "create_blender_scene",
        ActionType.CreateUnityProject => "create_unity_project",
        ActionType.Search3DAssets => "search_3d_assets",
        ActionType.Import3DAsset => "import_3d_asset",
        ActionType.SearchInstallApp => "search_install_app",
        ActionType.LinuxLesson => "linux_lesson",
        ActionType.EditVideo => "edit_video",
        ActionType.GenerateWebsite => "generate_website",
        ActionType.ChangeWallpaper => "change_wallpaper",
        ActionType.EditPhoto => "edit_photo",
        ActionType.ResearchNotes => "research_notes",
        ActionType.TranslateText => "translate_text",
        ActionType.JobAssist => "job_assist",
        ActionType.TypeText => "type_text",
        ActionType.PressKey => "press_key",
        ActionType.SearchYouTube => "search_youtube",
        ActionType.PlayYouTubeVideo => "play_youtube_video",
        ActionType.DraftEmail => "draft_email",
        ActionType.RequestSendReview => "request_send_review",
        ActionType.Cancel => "cancel",
        ActionType.Clarify => "clarify",
        _ => "unknown"
    };

    private readonly IActionExecutor _executor;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly HashSet<string> _seenCallIds = new(StringComparer.Ordinal);
    private CancellationTokenSource _activeCts = new();
    private long _generation;
    private EmailReviewDraft? _pendingDraft;
    private int _confirmationTimeoutSeconds;

    public event Action<AssistantState, string>? StateChanged;
    public event Action<EmailReviewDraft?>? PendingDraftChanged;

    public long CurrentGeneration
    {
        get { lock (_gate) return _generation; }
    }

    public EmailReviewDraft? PendingDraft
    {
        get { lock (_gate) return _pendingDraft; }
    }

    public ActionDispatcher(IActionExecutor executor, int confirmationTimeoutSeconds = 60, Func<DateTimeOffset>? clock = null)
    {
        _executor = executor;
        _confirmationTimeoutSeconds = Math.Clamp(confirmationTimeoutSeconds, 15, 180);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public long BeginNewRequest()
    {
        lock (_gate)
        {
            _generation++;
            var old = _activeCts;
            _activeCts = new CancellationTokenSource();
            try { old.Cancel(); } catch { }
            old.Dispose();
            return _generation;
        }
    }

    public void StopAll(string reason = "Stopped by user")
    {
        CancellationTokenSource old;
        bool hadDraft;
        lock (_gate)
        {
            _generation++;
            old = _activeCts;
            _activeCts = new CancellationTokenSource();
            hadDraft = _pendingDraft is not null;
            _pendingDraft = null;
        }
        try { old.Cancel(); } catch { }
        old.Dispose();
        _executor.ReleaseSyntheticInputs();
        if (hadDraft) PendingDraftChanged?.Invoke(null);
        StateChanged?.Invoke(AssistantState.Interrupted, reason);
    }

    public void InvalidatePendingDraft(string reason = "Draft review invalidated")
    {
        bool changed;
        lock (_gate)
        {
            changed = _pendingDraft is not null;
            _pendingDraft = null;
        }
        if (changed)
        {
            PendingDraftChanged?.Invoke(null);
            StateChanged?.Invoke(AssistantState.Interrupted, reason);
        }
    }

    public static string? ValidateProposal(ActionProposal p)
    {
        if (string.IsNullOrWhiteSpace(p.CallId))
            return "Missing call ID.";

        switch (p.Type)
        {
            case ActionType.OpenApp:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 100)
                    return "Invalid app name.";
                if (ContainsShellMetachars(p.Target))
                    return "Refused: unsafe characters in app name.";
                return null;

            case ActionType.FocusWindow:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 120)
                    return "Invalid window target.";
                return null;

            case ActionType.WindowAction:
                if (p.Direction is not ("minimize" or "maximize" or "restore" or "close" or "list" or "snap_left" or "snap_right" or "split_screen"))
                    return "Window action must be minimize, maximize, restore, close, list, snap_left, snap_right, or split_screen.";
                if (p.Target is { Length: > 120 })
                    return "Invalid window target.";
                return null;

            case ActionType.OpenSite:
                if (string.IsNullOrWhiteSpace(p.Url) || !Uri.TryCreate(p.Url, UriKind.Absolute, out var uri))
                    return "Invalid URL.";
                if (uri.Scheme != Uri.UriSchemeHttps)
                    return "Refused: only https:// URLs are allowed.";
                if (!string.IsNullOrEmpty(uri.UserInfo))
                    return "Refused: URLs must not contain embedded credentials.";
                return null;

            case ActionType.Scroll:
                if (p.Direction is not ("up" or "down" or "left" or "right"))
                    return "Scroll direction must be up, down, left, or right.";
                if (p.Amount < 1 || p.Amount > CommandParser.MaxScrollNotches)
                    return $"Scroll amount must be between 1 and {CommandParser.MaxScrollNotches}.";
                return null;

            case ActionType.SwitchTab:
                if (p.Direction is not ("next" or "prev" or "index" or "name"))
                    return "Tab switch action must be next, prev, index, or name.";
                if (p.Direction == "index" && (p.Amount < 1 || p.Amount > 9))
                    return "Tab index must be between 1 and 9.";
                if (p.Direction == "name" && (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 100))
                    return "Tab name is required.";
                return null;

            case ActionType.ClickNamedControl:
            case ActionType.ClickScreenTarget:
            case ActionType.DoubleClickScreenTarget:
            case ActionType.RightClickScreenTarget:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 160)
                    return "Invalid control name.";
                // Never allow generic clicks to silently press Send / Delete / Pay buttons
                if (IsHighRiskControl(p.Target))
                    return $"Refused: '{p.Target}' requires explicit confirmation.";
                return null;

            case ActionType.MoveMouseToTarget:
            case ActionType.HighlightTarget:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 160)
                    return "Invalid mouse target.";
                return null;

            case ActionType.DragMouseBetweenTargets:
                if (string.IsNullOrWhiteSpace(p.Target) || string.IsNullOrWhiteSpace(p.TargetTo))
                    return "Both drag start and end targets are required.";
                return null;

            case ActionType.SystemVolume:
                if (p.Direction is not ("up" or "down" or "mute" or "unmute" or "set"))
                    return "Volume action must be up, down, mute, unmute, or set.";
                if (p.Amount < 0 || p.Amount > 100)
                    return "Volume level must be between 0 and 100.";
                return null;

            case ActionType.SystemBrightness:
                if (p.Direction is not ("up" or "down" or "set"))
                    return "Brightness action must be up, down, or set.";
                if (p.Amount < 0 || p.Amount > 100)
                    return "Brightness level must be between 0 and 100.";
                return null;

            case ActionType.BatteryStatus:
            case ActionType.ReadScreenText:
                return null;

            case ActionType.RunAgentGoal:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 600)
                    return "Goal description must be between 1 and 600 characters.";
                return null;

            case ActionType.CreateBlenderScene:
                if (string.IsNullOrWhiteSpace(p.Text) && string.IsNullOrWhiteSpace(p.Reason))
                    return "Blender request requires a brief or saved briefId.";
                if (p.Text is { Length: > 16000 })
                    return "Blender brief exceeds maximum inline size; pass a saved briefId.";
                return null;

            case ActionType.CreateUnityProject:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 500)
                    return "Scene or project description must be between 1 and 500 characters.";
                return null;

            case ActionType.Search3DAssets:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 160)
                    return "Asset search query must be between 1 and 160 characters.";
                return null;

            case ActionType.Import3DAsset:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 60)
                    return "Target 3D application is required (blender or unity).";
                return null;

            case ActionType.SearchInstallApp:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 100 || ContainsShellMetachars(p.Target))
                    return "Invalid app name to search or install.";
                return null;

            case ActionType.LinuxLesson:
                if ((p.Text?.Length ?? 0) > 200)
                    return "Linux practice input is too long.";
                return null;

            case ActionType.EditVideo:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > VideoPlanValidator.MaxBriefChars)
                    return $"Video edit instruction must be between 1 and {VideoPlanValidator.MaxBriefChars} characters.";
                if (PhotoPlanValidator.LooksLikeArbitraryScript(p.Text))
                    return "Refused: arbitrary executable script content is not allowed inside a video edit request.";
                if (p.Target is { Length: > 260 })
                    return "Video filename hint is too long.";
                return null;

            case ActionType.GenerateWebsite:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 1000)
                    return "Business profile description must be between 1 and 1000 characters.";
                return null;

            case ActionType.ChangeWallpaper:
                if (p.Text is { Length: > 260 })
                    return "Wallpaper path or theme is too long.";
                return null;

            case ActionType.EditPhoto:
                if (p.Direction is not ("enhance" or "remove_bg" or "thumbnail" or "studio"))
                    return "Photo edit mode must be enhance, remove_bg, thumbnail, or studio.";
                if (p.Text is { Length: > PhotoPlanValidator.MaxBriefChars })
                    return $"Photo instruction exceeds {PhotoPlanValidator.MaxBriefChars} characters; store long briefs under a jobId first.";
                if (PhotoPlanValidator.LooksLikeArbitraryScript(p.Text))
                    return "Refused: arbitrary executable script content is not allowed in a photo edit request.";
                return null;

            case ActionType.ResearchNotes:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 300)
                    return "Research topic must be between 1 and 300 characters.";
                return null;

            case ActionType.TranslateText:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 1500)
                    return "Translation text must be between 1 and 1500 characters.";
                return null;

            case ActionType.JobAssist:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 200)
                    return "Job search query must be between 1 and 200 characters.";
                return null;

            case ActionType.TypeText:
                if (p.Text is null || p.Text.Length == 0 || p.Text.Length > CommandParser.MaxTypeChars)
                    return $"Text length must be between 1 and {CommandParser.MaxTypeChars} characters.";
                return null;

            case ActionType.PressKey:
                if (!IsAllowedKey(p.Target))
                    return $"Refused: key '{p.Target}' is not in the safe allowlist.";
                return null;

            case ActionType.SearchYouTube:
                if (string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 200)
                    return "YouTube search query must be between 1 and 200 characters.";
                return null;

            case ActionType.PlayYouTubeVideo:
                if (string.IsNullOrWhiteSpace(p.Target) || p.Target.Length > 200)
                    return "Video description is required.";
                return null;

            case ActionType.DraftEmail:
                if ((p.To?.Length ?? 0) > 256 || (p.Subject?.Length ?? 0) > 240 || (p.Body?.Length ?? 0) > 4000)
                    return "Email field exceeds allowed length.";
                return null;

            case ActionType.RequestSendReview:
                return null;

            case ActionType.Cancel:
            case ActionType.Clarify:
                return null;

            default:
                return "Unsupported action type.";
        }
    }

    public async Task<ActionResult> DispatchAsync(ActionProposal proposal)
    {
        if (proposal.Type == ActionType.Cancel)
        {
            StopAll(proposal.Reason ?? "Stopped");
            return new ActionResult(true, AssistantState.Interrupted, "Stopped all actions.");
        }

        CancellationToken ct;
        lock (_gate)
        {
            // Discard late callbacks from previous generations
            if (proposal.Generation != _generation)
                return new ActionResult(false, AssistantState.Interrupted, "Ignored stale action callback.", "stale_generation");

            // Duplicate tool-call suppression
            if (!_seenCallIds.Add(proposal.CallId))
                return new ActionResult(false, AssistantState.Ready, "Ignored duplicate tool call.", "duplicate_call");

            ct = _activeCts.Token;
        }

        var validationError = ValidateProposal(proposal);
        if (validationError is not null)
        {
            StateChanged?.Invoke(AssistantState.Error, validationError);
            return new ActionResult(false, AssistantState.Error, validationError, "validation_failed");
        }

        if (proposal.Type == ActionType.Clarify)
        {
            var msg = string.IsNullOrWhiteSpace(proposal.Text) ? "Please clarify what you want me to do." : proposal.Text;
            StateChanged?.Invoke(AssistantState.Ready, msg);
            return new ActionResult(true, AssistantState.Ready, msg);
        }

        bool needsContext = proposal.Type is ActionType.TypeText or ActionType.SwitchTab or ActionType.ClickNamedControl or ActionType.ClickScreenTarget or ActionType.DoubleClickScreenTarget or ActionType.RightClickScreenTarget or ActionType.MoveMouseToTarget or ActionType.HighlightTarget or ActionType.DragMouseBetweenTargets or ActionType.Scroll or ActionType.PressKey or ActionType.SearchYouTube or ActionType.PlayYouTubeVideo or ActionType.ReadScreenText or ActionType.RequestSendReview;
        var ctx = needsContext
            ? _executor.GetContextSnapshot(proposal.Generation)
            : new ExecutionContextSnapshot { Generation = proposal.Generation };
        if (needsContext && proposal.Type != ActionType.RequestSendReview)
        {
            if (ctx.IsSecureOrBlockedApp || SafetyGuard.IsBlockedProcess(ctx.ActiveProcessName) || BlockedProcesses.Contains(ctx.ActiveProcessName ?? "") || SafetyGuard.IsSensitiveWindowTitle(ctx.ActiveWindowTitle))
            {
                const string err = "Refused: cannot interact with secure, banking, payment, CAPTCHA, or credential windows.";
                StateChanged?.Invoke(AssistantState.Error, err);
                return new ActionResult(false, AssistantState.Error, err, "blocked_window");
            }
            if (proposal.Type is ActionType.TypeText or ActionType.PressKey && ctx.IsPasswordFieldFocused)
            {
                const string err = "Refused: NexPilot never types into password fields.";
                StateChanged?.Invoke(AssistantState.Error, err);
                return new ActionResult(false, AssistantState.Error, err, "password_field");
            }
        }

        try
        {
            switch (proposal.Type)
            {
                case ActionType.OpenApp:
                    StateChanged?.Invoke(AssistantState.Opening, $"Opening {proposal.Target}");
                    var appRes = await _executor.ExecuteOpenAppAsync(proposal.Target!, ct);
                    StateChanged?.Invoke(appRes.State, appRes.Message);
                    return appRes;

                case ActionType.FocusWindow:
                    StateChanged?.Invoke(AssistantState.Opening, $"Focusing {proposal.Target}");
                    var focRes = await _executor.ExecuteFocusWindowAsync(proposal.Target!, ct);
                    StateChanged?.Invoke(focRes.State, focRes.Message);
                    return focRes;

                case ActionType.WindowAction:
                    StateChanged?.Invoke(AssistantState.Opening, $"{proposal.Direction} window");
                    var winRes = await _executor.ExecuteWindowActionAsync(proposal.Direction!, proposal.Target, ct);
                    StateChanged?.Invoke(winRes.State, winRes.Message);
                    return winRes;

                case ActionType.OpenSite:
                    StateChanged?.Invoke(AssistantState.Opening, $"Opening {proposal.Target ?? proposal.Url}");
                    var siteRes = await _executor.ExecuteOpenSiteAsync(proposal.Url!, ct);
                    StateChanged?.Invoke(siteRes.State, siteRes.Message);
                    return siteRes;

                case ActionType.Scroll:
                    StateChanged?.Invoke(AssistantState.Scrolling, "Scrolling");
                    var scrRes = await _executor.ExecuteScrollAsync(proposal.Direction!, proposal.Amount, proposal.Continuous, ct);
                    StateChanged?.Invoke(scrRes.State, scrRes.Message);
                    return scrRes;

                case ActionType.SwitchTab:
                    StateChanged?.Invoke(AssistantState.Opening, "Switching tab");
                    var tabRes = await _executor.ExecuteSwitchTabAsync(proposal.Direction!, proposal.Target, proposal.Amount, ctx, ct);
                    StateChanged?.Invoke(tabRes.State, tabRes.Message);
                    return tabRes;

                case ActionType.ClickNamedControl:
                    StateChanged?.Invoke(AssistantState.Opening, $"Clicking {proposal.Target}");
                    var clkRes = await _executor.ExecuteClickNamedControlAsync(proposal.Target!, ctx, ct);
                    StateChanged?.Invoke(clkRes.State, clkRes.Message);
                    return clkRes;

                case ActionType.ClickScreenTarget:
                    StateChanged?.Invoke(AssistantState.Opening, $"Finding {proposal.Target}");
                    var scRes = await _executor.ExecuteClickScreenTargetInAppAsync(proposal.Target!, proposal.Reason, ctx, ct, "left");
                    StateChanged?.Invoke(scRes.State, scRes.Message);
                    return scRes;

                case ActionType.DoubleClickScreenTarget:
                    StateChanged?.Invoke(AssistantState.Opening, $"Double-clicking {proposal.Target}");
                    var dcRes = await _executor.ExecuteClickScreenTargetInAppAsync(proposal.Target!, proposal.Reason, ctx, ct, "double");
                    StateChanged?.Invoke(dcRes.State, dcRes.Message);
                    return dcRes;

                case ActionType.RightClickScreenTarget:
                    StateChanged?.Invoke(AssistantState.Opening, $"Right-clicking {proposal.Target}");
                    var rcRes = await _executor.ExecuteClickScreenTargetInAppAsync(proposal.Target!, proposal.Reason, ctx, ct, "right");
                    StateChanged?.Invoke(rcRes.State, rcRes.Message);
                    return rcRes;

                case ActionType.MoveMouseToTarget:
                    StateChanged?.Invoke(AssistantState.Opening, $"Moving mouse to {proposal.Target}");
                    var mvRes = await _executor.ExecuteMoveMouseToTargetAsync(proposal.Target!, ctx, ct);
                    StateChanged?.Invoke(mvRes.State, mvRes.Message);
                    return mvRes;

                case ActionType.HighlightTarget:
                    StateChanged?.Invoke(AssistantState.Opening, $"Showing {proposal.Target}");
                    var hlRes = await _executor.ExecuteHighlightTargetAsync(proposal.Target!, proposal.Reason, ctx, ct);
                    StateChanged?.Invoke(hlRes.State, hlRes.Message);
                    return hlRes;

                case ActionType.DragMouseBetweenTargets:
                    StateChanged?.Invoke(AssistantState.Opening, $"Dragging {proposal.Target} to {proposal.TargetTo}");
                    var drgRes = await _executor.ExecuteDragMouseBetweenTargetsAsync(proposal.Target!, proposal.TargetTo!, ctx, ct);
                    StateChanged?.Invoke(drgRes.State, drgRes.Message);
                    return drgRes;

                case ActionType.SystemVolume:
                    var volRes = await _executor.ExecuteSystemVolumeAsync(proposal.Direction!, proposal.Amount, ct);
                    StateChanged?.Invoke(volRes.State, volRes.Message);
                    return volRes;

                case ActionType.SystemBrightness:
                    var brRes = await _executor.ExecuteSystemBrightnessAsync(proposal.Direction!, proposal.Amount, ct);
                    StateChanged?.Invoke(brRes.State, brRes.Message);
                    return brRes;

                case ActionType.BatteryStatus:
                    var batRes = await _executor.ExecuteBatteryStatusAsync(ct);
                    StateChanged?.Invoke(batRes.State, batRes.Message);
                    return batRes;

                case ActionType.ReadScreenText:
                    StateChanged?.Invoke(AssistantState.Thinking, "Reading screen");
                    var rdRes = await _executor.ExecuteReadScreenTextAsync(ctx, ct);
                    StateChanged?.Invoke(rdRes.State, rdRes.Message);
                    return rdRes;

                case ActionType.RunAgentGoal:
                    StateChanged?.Invoke(AssistantState.Thinking, "Planning task");
                    var goalRes = await _executor.ExecuteRunAgentGoalAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(goalRes.State, goalRes.Message);
                    return goalRes;

                case ActionType.CreateBlenderScene:
                    StateChanged?.Invoke(AssistantState.Opening, "Creating Blender 3D scene");
                    var bRes = await _executor.ExecuteCreateBlenderSceneAsync(proposal.Text!, backgroundRender: proposal.ClearExisting, ct);
                    StateChanged?.Invoke(bRes.State, bRes.Message);
                    return bRes;

                case ActionType.CreateUnityProject:
                    StateChanged?.Invoke(AssistantState.Opening, "Creating Unity project");
                    var uRes = await _executor.ExecuteCreateUnityProjectAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(uRes.State, uRes.Message);
                    return uRes;

                case ActionType.Search3DAssets:
                    StateChanged?.Invoke(AssistantState.Opening, "Searching free 3D assets");
                    var s3Res = await _executor.ExecuteSearch3DAssetsAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(s3Res.State, s3Res.Message);
                    return s3Res;

                case ActionType.Import3DAsset:
                    StateChanged?.Invoke(AssistantState.Opening, "Importing 3D asset");
                    var i3Res = await _executor.ExecuteImport3DAssetAsync(proposal.Target!, proposal.Text, ct);
                    StateChanged?.Invoke(i3Res.State, i3Res.Message);
                    return i3Res;

                case ActionType.SearchInstallApp:
                    StateChanged?.Invoke(AssistantState.Opening, $"Finding {proposal.Target}");
                    var instRes = await _executor.ExecuteSearchInstallAppAsync(proposal.Target!, ct);
                    StateChanged?.Invoke(instRes.State, instRes.Message);
                    return instRes;

                case ActionType.LinuxLesson:
                    StateChanged?.Invoke(AssistantState.Thinking, "Linux tutor");
                    var lRes = await _executor.ExecuteLinuxLessonAsync(proposal.Text ?? "", ct);
                    StateChanged?.Invoke(lRes.State, lRes.Message);
                    return lRes;

                case ActionType.EditVideo:
                    StateChanged?.Invoke(AssistantState.Opening, "Editing video with FFmpeg");
                    var vidRes = await _executor.ExecuteEditVideoAsync(proposal.Text!, proposal.Target, ct);
                    StateChanged?.Invoke(vidRes.State, vidRes.Message);
                    return vidRes;

                case ActionType.GenerateWebsite:
                    StateChanged?.Invoke(AssistantState.Opening, "Building responsive website");
                    var webRes = await _executor.ExecuteGenerateWebsiteAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(webRes.State, webRes.Message);
                    return webRes;

                case ActionType.ChangeWallpaper:
                    StateChanged?.Invoke(AssistantState.Opening, "Updating desktop wallpaper");
                    var wpRes = await _executor.ExecuteChangeWallpaperAsync(proposal.Text, ct);
                    StateChanged?.Invoke(wpRes.State, wpRes.Message);
                    return wpRes;

                case ActionType.EditPhoto:
                    StateChanged?.Invoke(AssistantState.Opening, $"Editing photo ({proposal.Direction})");
                    var phRes = await _executor.ExecuteEditPhotoAsync(proposal.Direction!, proposal.Text ?? "", proposal.Target, ct);
                    StateChanged?.Invoke(phRes.State, phRes.Message);
                    return phRes;

                case ActionType.ResearchNotes:
                    StateChanged?.Invoke(AssistantState.Opening, "Researching comparison table");
                    var rnRes = await _executor.ExecuteResearchNotesAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(rnRes.State, rnRes.Message);
                    return rnRes;

                case ActionType.TranslateText:
                    StateChanged?.Invoke(AssistantState.Opening, "Translating");
                    var trRes = await _executor.ExecuteTranslateTextAsync(proposal.Text!, proposal.Direction ?? "auto", ct);
                    StateChanged?.Invoke(trRes.State, trRes.Message);
                    return trRes;

                case ActionType.JobAssist:
                    StateChanged?.Invoke(AssistantState.Opening, "Preparing job search & draft");
                    var jbRes = await _executor.ExecuteJobAssistAsync(proposal.Text!, ct);
                    StateChanged?.Invoke(jbRes.State, jbRes.Message);
                    return jbRes;

                case ActionType.TypeText:
                    StateChanged?.Invoke(AssistantState.Typing, "Typing");
                    var typRes = await _executor.ExecuteTypeTextAsync(proposal.Text!, ctx, ct, proposal.ClearExisting, proposal.PressEnter);
                    StateChanged?.Invoke(typRes.State, typRes.Message);
                    return typRes;

                case ActionType.PressKey:
                    StateChanged?.Invoke(AssistantState.Typing, $"Pressing {proposal.Target}");
                    var keyRes = await _executor.ExecutePressKeyAsync(proposal.Target!, ctx, ct);
                    StateChanged?.Invoke(keyRes.State, keyRes.Message);
                    return keyRes;

                case ActionType.SearchYouTube:
                    StateChanged?.Invoke(AssistantState.Typing, $"Searching YouTube: {proposal.Text}");
                    var ytRes = await _executor.ExecuteSearchYouTubeAsync(proposal.Text!, ctx, ct);
                    StateChanged?.Invoke(ytRes.State, ytRes.Message);
                    return ytRes;

                case ActionType.PlayYouTubeVideo:
                    StateChanged?.Invoke(AssistantState.Opening, $"Finding video: {proposal.Target}");
                    var playRes = await _executor.ExecutePlayYouTubeVideoAsync(proposal.Target!, ctx, ct);
                    StateChanged?.Invoke(playRes.State, playRes.Message);
                    return playRes;

                case ActionType.DraftEmail:
                    StateChanged?.Invoke(AssistantState.Typing, "Drafting email");
                    var drRes = await _executor.ExecuteDraftEmailAsync(proposal.To ?? "", proposal.Subject ?? "", proposal.Body ?? "", ct);
                    if (drRes.Ok && drRes.PendingDraft is not null)
                    {
                        lock (_gate) _pendingDraft = drRes.PendingDraft;
                        PendingDraftChanged?.Invoke(drRes.PendingDraft);
                        StateChanged?.Invoke(AssistantState.WaitingConfirmation, "Waiting for confirmation");
                    }
                    else
                    {
                        StateChanged?.Invoke(drRes.State, drRes.Message);
                    }
                    return drRes;

                case ActionType.RequestSendReview:
                    var now = _clock();
                    var draft = new EmailReviewDraft(
                        Id: $"draft-{Guid.NewGuid():N}",
                        Channel: "visible",
                        Account: "",
                        To: proposal.To ?? "",
                        Subject: proposal.Subject ?? "",
                        Body: proposal.Body ?? "",
                        CreatedAt: now,
                        ExpiresAt: now.AddSeconds(_confirmationTimeoutSeconds),
                        TargetWindowSignature: $"{ctx.ActiveProcessName}|{ctx.ActiveWindowTitle}",
                        Attachments: Array.Empty<string>()
                    );
                    if (string.IsNullOrWhiteSpace(draft.To) || !draft.To.Contains('@'))
                    {
                        const string err = "Recipient address is missing. Specify an exact email or add it to your address book.";
                        StateChanged?.Invoke(AssistantState.Ready, err);
                        return new ActionResult(false, AssistantState.Ready, err, "missing_recipient");
                    }
                    lock (_gate) _pendingDraft = draft;
                    PendingDraftChanged?.Invoke(draft);
                    StateChanged?.Invoke(AssistantState.WaitingConfirmation, "Waiting for confirmation");
                    return new ActionResult(true, AssistantState.WaitingConfirmation, "Review draft before sending.", NeedsConfirmation: true, PendingDraft: draft);

                default:
                    return new ActionResult(false, AssistantState.Error, "Unsupported action.");
            }
        }
        catch (OperationCanceledException)
        {
            _executor.ReleaseSyntheticInputs();
            StateChanged?.Invoke(AssistantState.Interrupted, "Stopped");
            return new ActionResult(false, AssistantState.Interrupted, "Action cancelled.", "cancelled");
        }
        catch (Exception ex)
        {
            _executor.ReleaseSyntheticInputs();
            StateChanged?.Invoke(AssistantState.Error, ex.Message);
            return new ActionResult(false, AssistantState.Error, ex.Message, "exception");
        }
    }

    /// <summary>
    /// Approves and sends the currently reviewed draft ONLY if:
    ///  - a fresh user confirmation arrived (never generated speech or tool call)
    ///  - the draft has not expired
    ///  - the active window context has not unexpectedly changed (visible mode)
    /// </summary>
    public async Task<ActionResult> ConfirmSendAsync(string draftId, bool isFreshUserConsent)
    {
        if (!isFreshUserConsent)
            return new ActionResult(false, AssistantState.WaitingConfirmation, "Send requires fresh explicit user confirmation.", "consent_required");

        EmailReviewDraft? draft;
        CancellationToken ct;
        lock (_gate)
        {
            draft = _pendingDraft;
            if (draft is null || draft.Id != draftId)
                return new ActionResult(false, AssistantState.Ready, "No matching email draft is pending.", "no_draft");
            if (draft.IsExpired(_clock()))
            {
                _pendingDraft = null;
                PendingDraftChanged?.Invoke(null);
                return new ActionResult(false, AssistantState.Interrupted, "Send confirmation expired. Please review again.", "expired");
            }
            _pendingDraft = null;
            ct = _activeCts.Token;
        }
        PendingDraftChanged?.Invoke(null);

        if (draft.Channel == "visible" && !string.IsNullOrEmpty(draft.TargetWindowSignature))
        {
            var cur = _executor.GetContextSnapshot(CurrentGeneration);
            var sig = $"{cur.ActiveProcessName}|{cur.ActiveWindowTitle}";
            if (!string.Equals(sig, draft.TargetWindowSignature, StringComparison.OrdinalIgnoreCase))
            {
                const string err = "Target window changed before sending. Approval cancelled for safety.";
                StateChanged?.Invoke(AssistantState.Interrupted, err);
                return new ActionResult(false, AssistantState.Interrupted, err, "context_changed");
            }
        }

        StateChanged?.Invoke(AssistantState.Typing, "Sending email");
        var res = await _executor.ExecuteSendApprovedEmailAsync(draft, ct);
        StateChanged?.Invoke(res.State, res.Message);
        return res;
    }

    public static bool ContainsShellMetachars(string value)
    {
        return value.IndexOfAny([';', '&', '|', '`', '$', '>', '<', '\r', '\n']) >= 0;
    }

    private static bool IsHighRiskControl(string name) => SafetyGuard.IsIrreversibleControl(name);
}
