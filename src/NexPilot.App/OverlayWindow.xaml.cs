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
    private float _micLevel;
    private double _wavePhase;
    private bool _reducedMotion;
    private bool _alwaysListening;
    private bool _keepTypingBarOpen;
    private IntPtr _previousForegroundWindow;
    private EmailReviewDraft? _currentDraft;
    private AssistantState _state = AssistantState.Ready;

    public event Action<string>? CommandSubmitted;
    public event Action? MicClicked;
    public event Action? StopClicked;
    public event Action? HideRequested;
    public event Action<string>? ConfirmSendClicked;
    public event Action? CancelDraftClicked;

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

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnCurrentMonitor);
    }

    public void SetReducedMotion(bool reduced) => _reducedMotion = reduced;

    public void SetAlwaysListening(bool active)
    {
        Dispatcher.Invoke(() =>
        {
            _alwaysListening = active;
            if (!active) _keepTypingBarOpen = false;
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

        double maxW = Math.Max(340, wa.Width - 24);
        Width = Math.Min(760, maxW);
        ReadyBar.Width = Math.Min(708, maxW - 32);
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

        PositionOnCurrentMonitor();
        Win32Interop.SetNonActivating(this, false);
        Show();
        Activate();
        _keepTypingBarOpen = true;
        SetState(AssistantState.Ready, _alwaysListening ? "Voice still listening — type here or Esc to hide" : "");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            CommandBox.Focus();
            Keyboard.Focus(CommandBox);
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

    public void SetState(AssistantState state, string message)
    {
        Dispatcher.Invoke(() =>
        {
            _state = state;
            _autoResetTimer.Stop();

            bool showReady = state == AssistantState.Ready || (_keepTypingBarOpen && state == AssistantState.Listening);
            bool showListening = state == AssistantState.Listening && !_keepTypingBarOpen;
            bool showPill = !showReady && !showListening;

            CrossFade(ReadyBar, showReady);
            CrossFade(ListeningPill, showListening);
            CrossFade(StatusPill, showPill);

            if (state == AssistantState.Listening || _alwaysListening && state is AssistantState.Done or AssistantState.Thinking or AssistantState.Opening or AssistantState.Typing or AssistantState.Scrolling)
            {
                _waveTimer.Start();
            }
            else
            {
                _waveTimer.Stop();
                OuterRing.Opacity = 0;
                InnerRing.Opacity = 0;
            }

            if (showPill)
            {
                StatusText.Text = state switch
                {
                    AssistantState.Opening => string.IsNullOrWhiteSpace(message) ? "Opening" : message,
                    AssistantState.Thinking => "Thinking",
                    AssistantState.Typing => "Typing",
                    AssistantState.Scrolling => "Scrolling",
                    AssistantState.WaitingConfirmation => "Waiting for confirmation",
                    AssistantState.Done => "Done",
                    AssistantState.Interrupted => "Interrupted",
                    AssistantState.Error => "Error",
                    _ => message
                };
            }

            if (state != AssistantState.WaitingConfirmation)
                ReviewCard.Visibility = Visibility.Collapsed;

            bool showNote = !string.IsNullOrWhiteSpace(message) && state is AssistantState.Ready or AssistantState.Done or AssistantState.Interrupted or AssistantState.Error or AssistantState.Thinking or AssistantState.Scrolling;
            if (showNote && !(state == AssistantState.Ready && message == ""))
            {
                NoteText.Text = message;
                NoteText.Foreground = state == AssistantState.Error
                    ? new SolidColorBrush(Color.FromRgb(185, 28, 28))
                    : state == AssistantState.Done
                        ? new SolidColorBrush(Color.FromRgb(21, 128, 61))
                        : new SolidColorBrush(Color.FromRgb(51, 65, 85));
                NotePill.Visibility = Visibility.Visible;
            }
            else
            {
                NotePill.Visibility = Visibility.Collapsed;
            }

            if (state is AssistantState.Done or AssistantState.Interrupted or AssistantState.Error)
            {
                _autoResetTimer.Interval = state == AssistantState.Error ? TimeSpan.FromSeconds(5.0) : TimeSpan.FromSeconds(2.2);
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
        _wavePhase += 0.25;
        float lv = _micLevel;

        // Concentric cyan rings driven by REAL mic level (02-Listening.png)
        InnerRing.Opacity = _reducedMotion ? 0.55 : 0.45 + lv * 0.45;
        OuterRing.Opacity = _reducedMotion ? 0.30 : 0.20 + lv * 0.40;
        double s1 = _reducedMotion ? 1.0 : 0.92 + lv * 0.24;
        double s2 = _reducedMotion ? 1.0 : 0.90 + lv * 0.38;
        InnerRingScale.ScaleX = InnerRingScale.ScaleY = s1;
        OuterRingScale.ScaleX = OuterRingScale.ScaleY = s2;

        // 5 blue waveform bars driven by measured mic level
        double baseAmp = 4 + lv * 14;
        Wave1.Height = Math.Clamp(baseAmp * (0.45 + 0.35 * Math.Abs(Math.Sin(_wavePhase))), 4, 18);
        Wave2.Height = Math.Clamp(baseAmp * (0.75 + 0.30 * Math.Abs(Math.Sin(_wavePhase + 0.9))), 5, 19);
        Wave3.Height = Math.Clamp(baseAmp * (0.95 + 0.25 * Math.Abs(Math.Sin(_wavePhase + 1.8))), 6, 20);
        Wave4.Height = Math.Clamp(baseAmp * (0.70 + 0.32 * Math.Abs(Math.Sin(_wavePhase + 2.6))), 5, 19);
        Wave5.Height = Math.Clamp(baseAmp * (0.40 + 0.36 * Math.Abs(Math.Sin(_wavePhase + 3.4))), 4, 18);
    }

    private void CommandBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        PlaceholderText.Visibility = string.IsNullOrEmpty(CommandBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CommandBox_GotFocus(object sender, RoutedEventArgs e)
    {
        Win32Interop.SetNonActivating(this, false);
    }

    private void CommandBox_LostFocus(object sender, RoutedEventArgs e) { }

    private void CommandBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var text = CommandBox.Text.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                CommandBox.Clear();
                _keepTypingBarOpen = false;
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
        _keepTypingBarOpen = false;
        MicClicked?.Invoke();
    }

    private void MicButton_Click(object sender, RoutedEventArgs e)
    {
        _keepTypingBarOpen = false;
        MicClicked?.Invoke();
    }

    // Clicking the Listening pill lets the user type anytime WITHOUT stopping Always Listening.
    private void ListeningPill_Click(object sender, MouseButtonEventArgs e)
    {
        ShowAndFocusInput();
    }
    private void StopButton_Click(object sender, RoutedEventArgs e) => StopClicked?.Invoke();

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        StopClicked?.Invoke();
        HideAndRestoreFocus();
        HideRequested?.Invoke();
    }

    private void SendDraft_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDraft is not null)
            ConfirmSendClicked?.Invoke(_currentDraft.Id);
    }

    private void CancelDraft_Click(object sender, RoutedEventArgs e) => CancelDraftClicked?.Invoke();
}
