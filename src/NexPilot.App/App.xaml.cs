using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using NexPilot.Core;

namespace NexPilot.App;

public partial class App : System.Windows.Application
{
    static App()
    {
        Win32Interop.TryEnablePerMonitorV2Dpi();
    }

    private const int HotkeyVoiceId = 1001;
    private const int HotkeyStopId = 1002;
    private const string MutexName = @"Local\NexPilot.SingleInstance";
    private const string ShowEventName = @"Local\NexPilot.ShowExisting";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private SettingsStore _settingsStore = null!;
    private NexPilotSettings _settings = null!;
    private WindowsCredentialStore _creds = null!;
    private AudioService _audio = null!;
    private OfflineSpeechService _speech = null!;
    private OverlayWindow _overlay = null!;
    private LaunchWindow? _launchWindow;
    private CueWindow _cue = null!;
    private AssistantController _controller = null!;
    private SettingsWindow? _settingsWindow;
    private System.Windows.Forms.NotifyIcon? _tray;
    private HwndSource? _hotkeySource;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length == 2 && e.Args[0] == "--verify-render")
        {
            VerifyRenderStates(e.Args[1]);
            Shutdown(0);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--verify-launch-ui")
        {
            VerifyLaunchUi(e.Args[1]);
            Shutdown(0);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--verify-download-ui")
        {
            VerifyDownloadUi(e.Args[1]);
            Shutdown(0);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--verify-cursor")
        {
            VerifyCursorRenders(e.Args[1]);
            Shutdown(0);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--test-desktop")
        {
            DesktopIntegrationTests.RunAll(e.Args[1]);
            Shutdown(0);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--bench-local")
        {
            RunLocalBenchmark(e.Args[1]);
            Shutdown(0);
            return;
        }

        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Restore the existing instance instead of launching a duplicate.
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ShowEventName);
                evt.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) =>
        {
            Dispatcher.BeginInvoke(() => _overlay?.ShowAndFocusInput());
        }, null, -1, false);

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        // Auto-activate default desktop capabilities in background without requiring manual toggles.
        _settings.ShowOnDesktop = true;
        _settings.ListenOnLaunch = true;
        _settings.AlwaysShowVirtualCursor = true;
        _settings.VisualSharingEnabled = true;
        _settings.ScreenControlPermissionGranted = true;
        _creds = new WindowsCredentialStore();
        _audio = new AudioService();
        _speech = new OfflineSpeechService();
        _overlay = new OverlayWindow();
        _overlay.SetReducedMotion(_settings.ReducedMotion);
        _overlay.SetSpeedMode(_settings.SpeedMode);
        _cue = new CueWindow();
        _controller = new AssistantController(_settings, _creds, _audio, _speech, _overlay, _cue);
        _controller.SettingsChanged += updated =>
        {
            _settings = updated;
            _settingsStore.Save(_settings);
        };

        _overlay.CommandSubmitted += async cmd => await _controller.HandleTextCommandAsync(cmd);
        _overlay.MicClicked += async () => await _controller.ToggleVoiceAsync();
        _overlay.PauseResumeClicked += () => _controller.TogglePauseResume();
        _overlay.StopClicked += () => _controller.StopAll("Stopped");
        _overlay.SettingsRequested += () => OpenSettings(false);
        _overlay.QuitRequested += Shutdown;
        _overlay.ConfirmSendClicked += async id => await _controller.Dispatcher.ConfirmSendAsync(id, isFreshUserConsent: true);
        _overlay.CancelDraftClicked += () => _controller.Dispatcher.InvalidatePendingDraft("Email draft cancelled");
        _overlay.SpeedModeChanged += mode =>
        {
            _settings.SpeedMode = string.Equals(mode, "fastest", StringComparison.OrdinalIgnoreCase) ? "fastest" : "default";
            _settingsStore.Save(_settings);
        };
        _overlay.ClearAnnotationsRequested += () => _cue.ClearAnnotations();

        SetupTrayIcon();
        RegisterHotkeys();
        _speech.WarmUpAsync();
        if (OfflinePolicy.AllowsNetwork(_settings))
            _ = _controller.WarmUpProxyAsync();

        // New V15 flow: Splash -> Sign In -> glowing Start ring -> click Start launches floating Orb + mini input/mic!
        _launchWindow = new LaunchWindow(_settings, _creds, autoAdvanceSplash: true);
        _speech.AllowOnlineTtsFallback = !OfflinePolicy.IsLocalOnly(_settings);
        _launchWindow.StartRequested += () =>
        {
            _overlay.Show();
            _cue.SetPersistentMode(_settings.AlwaysShowVirtualCursor);
            _speech.Speak(_settings.DefaultLanguage.StartsWith("te", StringComparison.OrdinalIgnoreCase)
                ? "నమస్కారం! నేను మీకు ఏ విధంగా సహాయపడగలను?"
                : "Hello! How can I help you?");
            if (_settings.ListenOnLaunch)
                _ = _controller.ToggleVoiceAsync();
        };
        _launchWindow.ClearAnnotationsRequested += () => _cue.ClearAnnotations();
        _launchWindow.SettingsUpdated += updated =>
        {
            _settings = updated;
            _speech.AllowOnlineTtsFallback = !OfflinePolicy.IsLocalOnly(_settings);
            _settingsStore.Save(_settings);
            _overlay.SetReducedMotion(_settings.ReducedMotion);
            _overlay.SetSpeedMode(_settings.SpeedMode);
            if (_overlay.IsVisible)
                _cue.SetPersistentMode(_settings.AlwaysShowVirtualCursor);
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NexPilot.exe");
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "nexpilot.ico");
            try { Win32Interop.SetStartWithWindows(_settings.StartWithWindows, exe); } catch { }
            try { Win32Interop.SetDesktopShortcut(_settings.ShowOnDesktop, exe, ico); } catch { }
            UnregisterHotkeys();
            RegisterHotkeys();
        };
        _launchWindow.Show();
    }

    private static void SpeakGreetingOffline(string text)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("powershell",
                "-NoProfile -WindowStyle Hidden -Command \"Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.Speak($env:NEXPILOT_GREET)\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            psi.Environment["NEXPILOT_GREET"] = text;
            System.Diagnostics.Process.Start(psi);
        }
        catch { }
    }

    private static void RunLocalBenchmark(string outPath)
    {
        var dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string[] commands =
        [
            "open chrome", "open notepad", "open calculator", "next tab", "previous tab",
            "scroll down", "scroll up", "volume up", "volume down", "mute",
            "unmute", "battery percentage", "minimize window", "maximize window", "close tab",
            "క్రోమ్ ఓపెన్ చేయి", "నోట్పాడ్ ఓపెన్ చేయి", "పక్క ట్యాబ్", "కిందకి స్క్రోల్ చేయి", "వాల్యూమ్ పెంచు"
        ];
        var hw = SystemHardwareProbe.Probe();
        var timer = new StageTimer();
        var rows = new List<object>();
        foreach (var cmd in commands)
        {
            var trace = timer.StartTrace(cmd);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var parsed = CommandParser.TryParseLocal(cmd, 1);
            sw.Stop();
            trace.MarkIntentMs(sw.ElapsedMilliseconds);
            trace.SetRoute(parsed is not null ? "local_rule" : "model_required");
            var rec = trace.Complete();
            rows.Add(new { command = cmd, parsedLocal = parsed is not null, actionType = parsed?.Type.ToString() ?? "none", elapsedMs = rec.TotalMs });
        }

        var report = new
        {
            timestampUtc = DateTimeOffset.UtcNow,
            hardware = new { hw.TotalRamGb, hw.FreeDiskGb, hw.CpuCores, hw.GpuName, hw.GpuVramGb },
            preferredOllamaModel = OllamaModelSelector.GetPreferredTag(hw),
            preferredVisionModel = OllamaModelSelector.BuildVisionCandidateTags(hw)[0],
            ollamaInstalled = ResourceDownloadManager.FindOllamaExecutable() is not null,
            fastRuleHits = rows.Count(r => (bool)r.GetType().GetProperty("parsedLocal")!.GetValue(r)!),
            totalCommands = commands.Length,
            summary = timer.BuildSummaryReport(),
            results = rows
        };
        File.WriteAllText(outPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private void SetupTrayIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "nexpilot.ico");
        System.Drawing.Icon trayIcon = File.Exists(iconPath)
            ? new System.Drawing.Icon(iconPath)
            : System.Drawing.SystemIcons.Application;

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Show Start Screen", null, (_, _) => Dispatcher.Invoke(() => { _launchWindow?.ShowScreen("start"); _launchWindow?.Show(); _launchWindow?.Activate(); }));
        menu.Items.Add("Show NexPilot", null, (_, _) => Dispatcher.Invoke(() => _overlay.ShowAndFocusInput()));
        menu.Items.Add("Settings", null, (_, _) => Dispatcher.Invoke(() => OpenSettings(false)));
        menu.Items.Add("Setup & Diagnostics", null, (_, _) => Dispatcher.Invoke(() => OpenSettings(true)));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Dispatcher.Invoke(Shutdown));

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = trayIcon,
            Text = "NexPilot",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(() => _overlay.ShowAndFocusInput());
    }

    private void OpenSettings(bool openSetup)
    {
        if (_launchWindow is not null)
        {
            _launchWindow.OpenInternalSettings();
            _launchWindow.Show();
            _launchWindow.Activate();
            return;
        }
        if (_settingsWindow is not null && _settingsWindow.IsVisible)
        {
            if (openSetup) _settingsWindow.OpenSetupSection();
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, _creds, _audio);
        if (openSetup) _settingsWindow.OpenSetupSection();
        _settingsWindow.SettingsSaved += updated =>
        {
            _settings = updated;
            _settingsStore.Save(_settings);
            _overlay.SetReducedMotion(_settings.ReducedMotion);
            _overlay.SetSpeedMode(_settings.SpeedMode);
            if (_overlay.IsVisible)
                _cue.SetPersistentMode(_settings.AlwaysShowVirtualCursor);
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NexPilot.exe");
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "nexpilot.ico");
            try { Win32Interop.SetStartWithWindows(_settings.StartWithWindows, exe); } catch { }
            try { Win32Interop.SetDesktopShortcut(_settings.ShowOnDesktop, exe, ico); } catch { }
            UnregisterHotkeys();
            RegisterHotkeys();
            if (OfflinePolicy.AllowsNetwork(_settings))
                _ = _controller.RefreshSupabaseWorkflowsAsync();
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void RegisterHotkeys()
    {
        var hwnd = new WindowInteropHelper(_overlay).EnsureHandle();
        if (_hotkeySource is null)
        {
            _hotkeySource = HwndSource.FromHwnd(hwnd);
            _hotkeySource?.AddHook(WndProc);
        }
        if (Win32Interop.TryParseHotkey(_settings.VoiceShortcut, out var vMod, out var vVk))
            Win32Interop.RegisterHotKey(hwnd, HotkeyVoiceId, vMod, vVk);
        if (Win32Interop.TryParseHotkey(_settings.StopShortcut, out var sMod, out var sVk))
            Win32Interop.RegisterHotKey(hwnd, HotkeyStopId, sMod, sVk);
    }

    private void UnregisterHotkeys()
    {
        if (_overlay is null) return;
        var hwnd = new WindowInteropHelper(_overlay).Handle;
        if (hwnd == IntPtr.Zero) return;
        Win32Interop.UnregisterHotKey(hwnd, HotkeyVoiceId);
        Win32Interop.UnregisterHotKey(hwnd, HotkeyStopId);
    }

    private static void VerifyRenderStates(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var ov = new OverlayWindow();
        ov.Show();
        ov.UpdateLayout();

        void SaveWindowPng(Window w, string file)
        {
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            int width = Math.Max(1, (int)Math.Ceiling(w.ActualWidth));
            int height = Math.Max(1, (int)Math.Ceiling(w.ActualHeight));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(
                    new System.Windows.Media.LinearGradientBrush(
                        System.Windows.Media.Color.FromRgb(142, 198, 250),
                        System.Windows.Media.Color.FromRgb(234, 244, 255),
                        90),
                    null,
                    new Rect(0, 0, width, height));
                var vb = new System.Windows.Media.VisualBrush(w)
                {
                    Stretch = System.Windows.Media.Stretch.None,
                    AlignmentX = System.Windows.Media.AlignmentX.Left,
                    AlignmentY = System.Windows.Media.AlignmentY.Top
                };
                dc.DrawRectangle(vb, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(outDir, file));
            enc.Save(fs);
        }

        ov.SetReducedMotion(true);
        ov.SetState(AssistantState.Ready, "");
        ov.UpdateLayout();
        SaveWindowPng(ov, "01-Ready-rendered.png");

        ov.SetState(AssistantState.Listening, "Listening");
        ov.SetMicLevel(0.55f);
        ov.UpdateLayout();
        // Force one wave tick
        var tickMethod = typeof(OverlayWindow).GetMethod("WaveTimer_Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        tickMethod?.Invoke(ov, [null, EventArgs.Empty]);
        ov.UpdateLayout();
        SaveWindowPng(ov, "02-Listening-rendered.png");

        ov.SetState(AssistantState.Typing, "Typing");
        ov.UpdateLayout();
        SaveWindowPng(ov, "03-Typing-rendered.png");
        ov.Close();

        var sw = new SettingsWindow(new NexPilotSettings(), new WindowsCredentialStore(), new AudioService());
        sw.Show();
        sw.UpdateLayout();
        SaveWindowPng(sw, "04-Settings-rendered.png");
        sw.Close();
    }

    private static void VerifyLaunchUi(string outDir)
    {
        Directory.CreateDirectory(outDir);
        void SaveWin(Window w, string file, bool darkBg)
        {
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            int width = Math.Max(1, (int)Math.Ceiling(w.ActualWidth));
            int height = Math.Max(1, (int)Math.Ceiling(w.ActualHeight));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(
                    new System.Windows.Media.SolidColorBrush(darkBg
                        ? System.Windows.Media.Color.FromRgb(7, 10, 16)
                        : System.Windows.Media.Color.FromRgb(18, 28, 42)),
                    null,
                    new Rect(0, 0, width, height));
                dc.DrawRectangle(
                    new System.Windows.Media.VisualBrush(w)
                    {
                        Stretch = System.Windows.Media.Stretch.None,
                        AlignmentX = System.Windows.Media.AlignmentX.Left,
                        AlignmentY = System.Windows.Media.AlignmentY.Top
                    },
                    null,
                    new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(outDir, file));
            enc.Save(fs);
        }

        var lw = new LaunchWindow(new NexPilotSettings(), new WindowsCredentialStore(), autoAdvanceSplash: false);
        lw.Show();
        lw.ShowScreen("splash");
        lw.UpdateLayout();
        SaveWin(lw, "01-Splash.png", true);

        lw.ShowScreen("login");
        lw.UpdateLayout();
        SaveWin(lw, "02-Login.png", true);

        lw.ShowScreen("start");
        lw.UpdateLayout();
        SaveWin(lw, "03-Start.png", true);

        lw.OpenTutorialsForPreview();
        lw.UpdateLayout();
        SaveWin(lw, "05-Start-Tutorials.png", true);

        lw.OpenOnboardingForPreview();
        lw.UpdateLayout();
        SaveWin(lw, "06-Onboarding-Video.png", true);
        lw.Close();

        var ov = new OverlayWindow();
        ov.Show();
        ov.SetState(AssistantState.Ready, "");
        ov.UpdateLayout();
        SaveWin(ov, "04-Overlay-Compact.png", false);
        ov.Close();

        var cue = new CueWindow();
        cue.ShowPointerPreviewForTest();
        cue.UpdateLayout();
        SaveWin(cue, "07-Virtual-Cursor.png", false);
        cue.Close();
    }

    private static void VerifyDownloadUi(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var lw = new LaunchWindow(new NexPilotSettings(), new WindowsCredentialStore(), autoAdvanceSplash: false);
        lw.Show();
        lw.OpenDownloadResourcesForPreview();
        lw.UpdateLayout();
        lw.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        int width = Math.Max(1, (int)Math.Ceiling(lw.ActualWidth));
        int height = Math.Max(1, (int)Math.Ceiling(lw.ActualHeight));
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(7, 10, 16)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(lw) { Stretch = System.Windows.Media.Stretch.None, AlignmentX = System.Windows.Media.AlignmentX.Left, AlignmentY = System.Windows.Media.AlignmentY.Top }, null, new Rect(0, 0, width, height));
        }
        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(Path.Combine(outDir, "downloading_resources_pong.png"));
        enc.Save(fs);
        lw.Close();
    }

    private static void VerifyCursorRenders(string outDir)
    {
        Directory.CreateDirectory(outDir);
        void SaveCue(CueWindow w, string file, System.Windows.Media.Color bg)
        {
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            int width = Math.Max(1, (int)Math.Ceiling(w.ActualWidth));
            int height = Math.Max(1, (int)Math.Ceiling(w.ActualHeight));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(bg), null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(w)
                {
                    Stretch = System.Windows.Media.Stretch.None,
                    AlignmentX = System.Windows.Media.AlignmentX.Left,
                    AlignmentY = System.Windows.Media.AlignmentY.Top
                }, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(outDir, file));
            enc.Save(fs);
        }

        var cueDark = new CueWindow();
        cueDark.ShowPointerPreviewForTest();
        cueDark.UpdateLayout();
        SaveCue(cueDark, "audit_cursor_dark.png", System.Windows.Media.Color.FromRgb(22, 26, 33));
        cueDark.ShowTeachingPreviewForTest("Export — click here");
        cueDark.UpdateLayout();
        SaveCue(cueDark, "audit_annotation_dark.png", System.Windows.Media.Color.FromRgb(22, 26, 33));
        cueDark.Close();

        var cueLight = new CueWindow();
        cueLight.ShowPointerPreviewForTest();
        cueLight.UpdateLayout();
        SaveCue(cueLight, "audit_cursor_light.png", System.Windows.Media.Color.FromRgb(245, 247, 250));
        cueLight.ShowTeachingPreviewForTest("Export — click here");
        cueLight.UpdateLayout();
        SaveCue(cueLight, "audit_annotation_light.png", System.Windows.Media.Color.FromRgb(245, 247, 250));
        cueLight.Close();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyVoiceId)
            {
                handled = true;
                _overlay.Show();
                _ = _controller.ToggleVoiceAsync();
            }
            else if (id == HotkeyStopId)
            {
                handled = true;
                _controller.StopAll("Global stop hotkey");
            }
        }
        return IntPtr.Zero;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        UnregisterHotkeys();
        _hotkeySource?.RemoveHook(WndProc);
        _controller?.Dispose();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
