using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Click-through, non-activating, Alt+Tab-hidden, capture-excluded cue window.
/// Shows the blue angled pointer + glow, click ripple, and target outline ONLY when
/// the actual caret/control location is known — never fakes a caret or doubles the user's cursor.
/// </summary>
public partial class CueWindow : Window
{
    private readonly DispatcherTimer _hideTimer;

    public CueWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            HideAll();
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Win32Interop.ApplyOverlayWindowStyles(this, clickThrough: true, nonActivating: true);
    }

    public void ShowPointerAt(Rect? targetBounds)
    {
        Dispatcher.Invoke(() =>
        {
            if (targetBounds is null)
            {
                HideAll();
                return;
            }
            var r = targetBounds.Value;
            // Position near the target/caret bottom-right without covering text
            Width = 54;
            Height = 54;
            Left = Math.Max(0, r.Right + 2);
            Top = Math.Max(0, r.Bottom - 20);
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            PointerCue.Visibility = Visibility.Visible;
            Show();
            _hideTimer.Interval = TimeSpan.FromSeconds(1.8);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowHighlightAndRipple(Rect targetBounds)
    {
        Dispatcher.Invoke(() =>
        {
            double pad = 8;
            Width = Math.Max(48, targetBounds.Width + pad * 2);
            Height = Math.Max(48, targetBounds.Height + pad * 2);
            Left = Math.Max(0, targetBounds.Left - pad);
            Top = Math.Max(0, targetBounds.Top - pad);
            PointerCue.Visibility = Visibility.Collapsed;
            TargetOutline.Margin = new Thickness(pad - 2);
            TargetOutline.Visibility = Visibility.Visible;
            Ripple.Margin = new Thickness(Width / 2 - 18, Height / 2 - 18, 0, 0);
            Ripple.Visibility = Visibility.Visible;
            Ripple.Opacity = 0.85;
            Show();

            var dur = TimeSpan.FromMilliseconds(520);
            RippleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.8, dur));
            RippleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.8, dur));
            Ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, dur));

            _hideTimer.Interval = TimeSpan.FromMilliseconds(950);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void HideAll()
    {
        Dispatcher.Invoke(() =>
        {
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            PointerCue.Visibility = Visibility.Collapsed;
            Hide();
        });
    }
}
