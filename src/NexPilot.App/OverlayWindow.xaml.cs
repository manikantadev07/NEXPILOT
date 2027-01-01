using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NexPilot.Core;

namespace NexPilot.App;

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _waveTimer;
    private readonly DispatcherTimer _autoResetTimer;
    private readonly DispatcherTimer _noteHideTimer;
    private float _micLevel;
    private double _wavePhase;
    private bool _reducedMotion;
    private bool _alwaysListening;
    private bool _voiceFailed;
    private bool _manualTypingOpen;
    private IntPtr _previousForegroundWindow;
    private EmailReviewDraft? _currentDraft;
    private AssistantState _state = AssistantState.Ready;
    private ComputerUsePhase _controlPhase = ComputerUsePhase.Idle;
    private string _lastStatusDetail = "Ready — type or speak a command.";

    public event Action<string>? CommandSubmitted;
    public event Action? MicClicked;
    public event Action? PauseResumeClicked;
    public event Action? StopClicked;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;
    public event Action<string>? ConfirmSendClicked;
    public event Action? CancelDraftClicked;
    public event Action<string>? SpeedModeChanged;
    public event Action? ClearAnnotationsRequested;

    public OverlayWindow()
    {
        InitializeComponent();

        _waveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _waveTimer.Tick += WaveTimer_Tick;

        _autoResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _autoResetTimer.Tick += (_, _) =>
        {
            _autoResetTimer.Stop();
            if (_state is AssistantState.Done or AssistantState.Interrupted or AssistantState.Error)
            {
                if (_alwaysListening && _state != AssistantState.Error)
                    SetState(AssistantState.Listening, "Listening");
                else
                    SetState(AssistantState.Ready, "");
            }
        };

        _noteHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _noteHideTimer.Tick += (_, _) =>
        {
            _noteHideTimer.Stop();
            NotePill.Visibility = Visibility.Collapsed;
        };

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnCurrentMonitor);
    }

    public void SetReducedMotion(bool reduced) => _reducedMotion = reduced;

    private bool _fastestMode;

    public void SetSpeedMode(string? mode)
    {
        _fastestMode = string.Equals(mode, "fastest", StringComparison.OrdinalIgnoreCase);
    }

    public void SetAlwaysListening(bool active)
    {
        Dispatcher.Invoke(() =>
        {
            _alwaysListening = active;
        });
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // Keep overlay out of Alt+Tab and excluded from screen capture.
        Win32Interop.ApplyOverlayWindowStyles(this, clickThrough: false, nonActivating: true);
        PositionOnCurrentMonitor();
        SetState(AssistantState.Ready, "");
    }

    /// <summary>
    /// Centers horizontally at x=836 in 1672×941 reference coordinates (exact monitor work-area center),
    /// scales for per-monitor DPI via WPF logical units, and clamps to current work area.
    /// </summary>
    public void PositionOnCurrentMonitor()
    {
        var wa = SystemParameters.WorkArea;
        if (Win32Interop.GetCursorPos(out var pt))
        {
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double sy = src?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;
            wa = new Rect(screen.WorkingArea.Left * sx, screen.WorkingArea.Top * sy, screen.WorkingArea.Width * sx, screen.WorkingArea.Height * sy);
        }

        double maxW = Math.Max(240, wa.Width - 24);
        Width = Math.Min(520, maxW);
        ReadyBar.Width = Math.Min(236, maxW - 32);
        StatusPill.Width = Math.Min(448, maxW - 32);
        ReviewCard.Width = Math.Min(480, maxW - 32);

        Left = Math.Clamp(wa.Left + (wa.Width - Width) / 2.0, wa.Left, wa.Right - Width);
        Top = Math.Clamp(wa.Top, wa.Top, Math.Max(wa.Top, wa.Bottom - 220));
    }

    public void ShowAndFocusInput()
    {
        var fg = Win32Interop.GetForegroundWindow();
        var myHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (fg != IntPtr.Zero && fg != myHwnd)
            _previousForegroundWindow = fg;

        _manualTypingOpen = true;
        PositionOnCurrentMonitor();
        Win32Interop.SetNonActivating(this, false);
        Show();
        Activate();
        ReadyBar.BeginAnimation(OpacityProperty, null);
        ReadyBar.Opacity = 1;
        ReadyBar.Visibility = Visibility.Visible;
        ListeningPill.Visibility = Visibility.Collapsed;
        StatusPill.Visibility = Visibility.Collapsed;
        NotePill.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            CommandBox.Focus();
            Keyboard.Focus(CommandBox);
        });
    }

    /// <summary>
    /// Shows the compact typing bar automatically ONLY when voice control fails so the user can type instead.
    /// Clicking voice (MicButton or OrbButton) hides the bar and restores the animated Orb.
    /// </summary>
    public void ShowVoiceFallbackBar(string errorDetail)
    {
        Dispatcher.Invoke(() =>
        {
            _voiceFailed = true;
            _manualTypingOpen = false;
            _lastStatusDetail = string.IsNullOrWhiteSpace(errorDetail)
                ? "Voice control unavailable — type below or click mic to retry."
                : errorDetail;
            StatusDotBtn.Foreground = new SolidColorBrush(Color.FromRgb(217, 112, 112));
            StatusDotBtn.ToolTip = _lastStatusDetail;
            ReadyBar.BeginAnimation(OpacityProperty, null);
            ReadyBar.Opacity = 1;
            ReadyBar.Visibility = Visibility.Visible;
            ListeningPill.Visibility = Visibility.Collapsed;
        });
    }

    /// <summary>
    /// Hides the fallback typing bar and restores the compact voice-first animated Orb.
    /// </summary>
    public void RestoreOrbOnlyMode()
    {
        Dispatcher.Invoke(() =>
        {
            _voiceFailed = false;
            _manualTypingOpen = false;
            ReadyBar.BeginAnimation(OpacityProperty, null);
            ReadyBar.Visibility = Visibility.Collapsed;
            ListeningPill.Visibility = Visibility.Collapsed;
            Win32Interop.SetNonActivating(this, true);
        });
    }

    public void HideAndRestoreFocus()
    {
        _waveTimer.Stop();
        Hide();
        Win32Interop.SetNonActivating(this, true);
        if (_previousForegroundWindow != IntPtr.Zero)
        {
            Win32Interop.SetForegroundWindow(_previousForegroundWindow);
            _previousForegroundWindow = IntPtr.Zero;
        }
    }

    public IntPtr PreviousForegroundWindow => _previousForegroundWindow;

    public void SetMicLevel(float level)
    {
        _micLevel = Math.Clamp(level, 0f, 1f);
    }

    public void ShowTransientNote(string message, int autoHideMs = 1500)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                _noteHideTimer.Stop();
                NotePill.Visibility = Visibility.Collapsed;
                return;
            }
            NoteText.Text = message.Length > 260 ? message[..260] + "..." : message;
            NotePill.Opacity = 1;
            NotePill.Visibility = Visibility.Visible;
            _noteHideTimer.Stop();
            _noteHideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(autoHideMs, 400, 12000));
            _noteHideTimer.Start();
        });
    }

    public void ShowStreamingReply(string partialText, bool isFinal)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (string.IsNullOrWhiteSpace(partialText)) return;
            NoteText.Text = partialText.Length > 420 ? partialText[..420] + "..." : partialText;
            NotePill.Opacity = 1;
            NotePill.Visibility = Visibility.Visible;
            _noteHideTimer.Stop();
            if (isFinal)
            {
                _noteHideTimer.Interval = TimeSpan.FromSeconds(4.5);
                _noteHideTimer.Start();
            }
        });
    }

    public void ShowDraftReview(EmailReviewDraft? draft)
    {
        Dispatcher.Invoke(() =>
        {
            _currentDraft = draft;
            if (draft is null)
            {
                ReviewCard.Visibility = Visibility.Collapsed;
                return;
            }
            ReviewTo.Text = $"To: {draft.To}" + (string.IsNullOrEmpty(draft.Account) ? "" : $"   ({draft.Account})");
            ReviewSubject.Text = $"Subject: {draft.Subject}";
            ReviewBody.Text = draft.Body;
            ReviewCard.Visibility = Visibility.Visible;
        });
    }

    public void SetControlPhase(ComputerUsePhase phase, string detail)
    {
        Dispatcher.Invoke(() =>
        {
            _controlPhase = phase;
            if (phase is ComputerUsePhase.Running or ComputerUsePhase.Paused)
            {
                StatusText.Text = string.IsNullOrWhiteSpace(detail)
                    ? (phase == ComputerUsePhase.Paused ? "Paused" : "Controlling desktop")
                    : detail;
                PauseResumeButton.Content = phase == ComputerUsePhase.Paused ? "Resume" : "Pause";
                ActiveControlDot.Fill = new SolidColorBrush(phase == ComputerUsePhase.Paused
                    ? Color.FromRgb(148, 163, 184)
                    : Color.FromRgb(212, 165, 90));
                StatusPill.Visibility = Visibility.Visible;
            }
            else
            {
                StatusPill.Visibility = Visibility.Collapsed;
            }
        });
    }

    public void SetState(AssistantState state, string message)
    {
        Dispatcher.Invoke(() =>
        {
            _state = state;
            _autoResetTimer.Stop();

            // Voice-first Orb behavior: chat bar stays HIDDEN during voice interactions & normal Orb mode,
            // and appears ONLY when voice control fails (ShowVoiceFallbackBar) or user explicitly opens typing!
            if (state is AssistantState.Listening or AssistantState.Speaking)
            {
                _voiceFailed = false;
                _manualTypingOpen = false;
            }
            bool showChatBar = (_voiceFailed || _manualTypingOpen) &&
                               state is not (AssistantState.Listening or AssistantState.Speaking);
            ReadyBar.BeginAnimation(OpacityProperty, null);
            ReadyBar.Opacity = 1;
            ReadyBar.Visibility = showChatBar ? Visibility.Visible : Visibility.Collapsed;
            ListeningPill.Visibility = Visibility.Collapsed;
            if (_controlPhase is not (ComputerUsePhase.Running or ComputerUsePhase.Paused))
                StatusPill.Visibility = Visibility.Collapsed;
            else if (!string.IsNullOrWhiteSpace(message))
                StatusText.Text = message;
            if (state is AssistantState.Ready or AssistantState.Listening or AssistantState.Interrupted)
            {
                _noteHideTimer.Stop();
                NotePill.Visibility = Visibility.Collapsed;
            }

            // Update calm Live Status Dot so user always sees Ready / Listening / Working / Error cause!
            var dotColor = state switch
            {
                AssistantState.Listening or AssistantState.Speaking => Color.FromRgb(147, 197, 253), // Soft sky-slate: active voice
                AssistantState.Thinking or AssistantState.Opening or AssistantState.Typing or AssistantState.Scrolling or AssistantState.WaitingConfirmation => Color.FromRgb(212, 165, 90), // Soft warm amber: working/waiting
                AssistantState.Error => Color.FromRgb(217, 112, 112), // Muted coral: error (click dot for cause!)
                AssistantState.Interrupted => Color.FromRgb(148, 163, 184), // Muted slate: stopped/paused
                _ => Color.FromRgb(109, 187, 139) // Calm sage green: ready/done
            };
            StatusDotBtn.Foreground = new SolidColorBrush(dotColor);
            _lastStatusDetail = !string.IsNullOrWhiteSpace(message)
                ? message
                : state switch
                {
                    AssistantState.Listening => "Listening — speak now (Ctrl+Alt+F12 to stop).",
                    AssistantState.Speaking => "Speaking reply...",
                    AssistantState.Error => "Something failed — open Settings > Open Log for details.",
                    _ => "Ready — type or speak a command."
                };
            StatusDotBtn.ToolTip = _lastStatusDetail;

            OuterRing.Visibility = Visibility.Collapsed;
            InnerRing.Visibility = Visibility.Collapsed;
            OuterRing.Opacity = 0;
            InnerRing.Opacity = 0;

            bool animateOrb = state is AssistantState.Listening or AssistantState.Opening or AssistantState.Thinking or AssistantState.Typing or AssistantState.Scrolling or AssistantState.Speaking or AssistantState.Error
                              || (_alwaysListening && state == AssistantState.Done);
            if (animateOrb)
            {
                _waveTimer.Start();
            }
            else
            {
                _waveTimer.Stop();
                OrbScale.ScaleX = OrbScale.ScaleY = 1.0;
            }

            if (state != AssistantState.WaitingConfirmation)
                ReviewCard.Visibility = Visibility.Collapsed;

            if (state is AssistantState.Done or AssistantState.Interrupted or AssistantState.Error)
            {
                _autoResetTimer.Interval = state == AssistantState.Error ? TimeSpan.FromSeconds(2.6) : TimeSpan.FromSeconds(1.8);
                _autoResetTimer.Start();
            }
        });
    }

    private void CrossFade(UIElement el, bool visible)
    {
        if (visible)
        {
            if (el.Visibility != Visibility.Visible)
            {
                el.BeginAnimation(OpacityProperty, null);
                el.Visibility = Visibility.Visible;
                if (_reducedMotion)
                {
                    el.Opacity = 1;
                }
                else
                {
                    el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                }
            }
        }
        else if (el.Visibility == Visibility.Visible)
        {
            el.BeginAnimation(OpacityProperty, null);
            if (_reducedMotion)
            {
                el.Visibility = Visibility.Collapsed;
                el.Opacity = 0;
            }
            else
            {
                var anim = new DoubleAnimation(el.Opacity, 0, TimeSpan.FromMilliseconds(150));
                anim.Completed += (_, _) =>
                {
                    if (el.Opacity < 0.05) el.Visibility = Visibility.Collapsed;
                };
                el.BeginAnimation(OpacityProperty, anim);
            }
        }
    }

    private void WaveTimer_Tick(object? sender, EventArgs e)
    {
        _wavePhase += 0.16;
        float lv = _micLevel;
        double breathe = Math.Sin(_wavePhase) * 0.5 + 0.5; // 0..1 smooth wave

        if (_reducedMotion)
        {
            OrbScale.ScaleX = OrbScale.ScaleY = 1.0;
            return;
        }

        // Clean Orb breathing pulse synced distinctly with Listening / Thinking / Speaking states (zero outer side arcs!)
        double orbTargetScale = _state switch
        {
            AssistantState.Listening => 0.92 + breathe * 0.10 + lv * 0.14,
            AssistantState.Thinking => 0.93 + (Math.Sin(_wavePhase * 1.45) * 0.5 + 0.5) * 0.09,
            AssistantState.Speaking => 0.93 + (Math.Abs(Math.Sin(_wavePhase * 1.85)) * 0.14 + Math.Sin(_wavePhase * 0.7) * 0.03),
            AssistantState.Error => 0.94 + breathe * 0.07,
            _ => 0.94 + breathe * 0.08
        };
        OrbScale.ScaleX = OrbScale.ScaleY = Math.Clamp(orbTargetScale, 0.88, 1.18);
    }

    private void CommandBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        PlaceholderText.Visibility = string.IsNullOrEmpty(CommandBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CommandBox_GotFocus(object sender, RoutedEventArgs e)
    {
        Win32Interop.SetNonActivating(this, false);
    }

    private void CommandBox_LostFocus(object sender, RoutedEventArgs e)
    {
        // Restore non-activating mode once user finishes typing so clicking other apps never steals focus back.
        Win32Interop.SetNonActivating(this, true);
    }

    private void ReadyBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks on status dot or mic button so their own handlers fire cleanly.
        var src = e.OriginalSource as DependencyObject;
        if (IsDescendantOf(src, StatusDotBtn) || IsDescendantOf(src, MicButton)) return;
        ActivateForTyping();
    }

    private void CommandBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ActivateForTyping();
    }

    private void ActivateForTyping()
    {
        var fg = Win32Interop.GetForegroundWindow();
        var myHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (fg != IntPtr.Zero && fg != myHwnd)
            _previousForegroundWindow = fg;
        Win32Interop.SetNonActivating(this, false);
        Activate();
        Win32Interop.ForceForegroundWindow(myHwnd);
        CommandBox.Focus();
        Keyboard.Focus(CommandBox);
    }

    private static bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void CommandBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var text = CommandBox.Text.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                CommandBox.Clear();
                Win32Interop.SetNonActivating(this, true);
                // Restore focus to previous window before executing typed actions
                if (_previousForegroundWindow != IntPtr.Zero)
                    Win32Interop.SetForegroundWindow(_previousForegroundWindow);
                CommandSubmitted?.Invoke(text);
            }
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            StopClicked?.Invoke();
            HideAndRestoreFocus();
        }
    }

    private void OrbButton_Click(object sender, RoutedEventArgs e)
    {
        RestoreOrbOnlyMode();
        MicClicked?.Invoke();
    }

    private void MicButton_Click(object sender, RoutedEventArgs e)
    {
        // Clicking voice on the fallback bar hides the chat bar and restores the animated Orb!
        RestoreOrbOnlyMode();
        MicClicked?.Invoke();
    }

    private void StatusDotBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowTransientNote(_lastStatusDetail, 4500);
    }

    // Clicking the Listening pill lets the user type anytime WITHOUT stopping Always Listening.
    private void ListeningPill_Click(object sender, MouseButtonEventArgs e)
    {
        ShowAndFocusInput();
    }
    private void PauseResumeButton_Click(object sender, RoutedEventArgs e) => PauseResumeClicked?.Invoke();
    private void StopButton_Click(object sender, RoutedEventArgs e) => StopClicked?.Invoke();

    private void CtxToggleVoice_Click(object sender, RoutedEventArgs e)
    {
        RestoreOrbOnlyMode();
        MicClicked?.Invoke();
    }

    private void CtxShowTyping_Click(object sender, RoutedEventArgs e) => ShowAndFocusInput();
    private void CtxToggleSpeedMode_Click(object sender, RoutedEventArgs e)
    {
        _fastestMode = !_fastestMode;
        var next = _fastestMode ? "fastest" : "default";
        SpeedModeChanged?.Invoke(next);
        ShowTransientNote(next == "fastest" ? "Speed: Fastest" : "Speed: Default", 1800);
    }
    private void CtxClearAnnotations_Click(object sender, RoutedEventArgs e) => ClearAnnotationsRequested?.Invoke();
    private void CtxSettings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void CtxQuit_Click(object sender, RoutedEventArgs e) => QuitRequested?.Invoke();

    private void OrbCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        StopClicked?.Invoke();
        QuitRequested?.Invoke();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        CrossFade(ReadyBar, false);
        Win32Interop.SetNonActivating(this, true);
        if (_previousForegroundWindow != IntPtr.Zero)
        {
            Win32Interop.SetForegroundWindow(_previousForegroundWindow);
            _previousForegroundWindow = IntPtr.Zero;
        }
    }

    private void SendDraft_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDraft is not null)
            ConfirmSendClicked?.Invoke(_currentDraft.Id);
    }

    private void CancelDraft_Click(object sender, RoutedEventArgs e) => CancelDraftClicked?.Invoke();
}
