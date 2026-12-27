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

    private Rect ToDips(Rect physicalBounds)
    {
        try
        {
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget is not null)
            {
                var m = src.CompositionTarget.TransformFromDevice;
                var tl = m.Transform(new System.Windows.Point(physicalBounds.Left, physicalBounds.Top));
                var br = m.Transform(new System.Windows.Point(physicalBounds.Right, physicalBounds.Bottom));
                return new Rect(tl, br);
            }
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
                return new Rect(
                    physicalBounds.Left / dpi.DpiScaleX,
                    physicalBounds.Top / dpi.DpiScaleY,
                    physicalBounds.Width / dpi.DpiScaleX,
                    physicalBounds.Height / dpi.DpiScaleY);
        }
        catch { }
        return physicalBounds;
    }

    public void FollowCursorAt(int physicalX, int physicalY)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var r = ToDips(new Rect(physicalX, physicalY, 1, 1));
            Width = 64;
            Height = 64;
            Left = Math.Max(0, r.Left - 10);
            Top = Math.Max(0, r.Top - 10);
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            GuideBadge.Visibility = Visibility.Collapsed;
            PointerCue.Visibility = Visibility.Visible;
            if (!IsVisible) Show();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(850);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowPointerPreviewForTest()
    {
        Dispatcher.Invoke(() =>
        {
            Width = 156;
            Height = 98;
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            PointerCue.Margin = new Thickness(50, 14, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            GuideText.Text = "NexPilot Aurora Halo";
            GuideBadge.Visibility = Visibility.Visible;
            Show();
        });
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
            var r = ToDips(targetBounds.Value);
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

    public void ShowHighlightAndRipple(Rect targetBounds, string? calloutLabel = null)
    {
        Dispatcher.Invoke(() =>
        {
            var r = ToDips(targetBounds);
            double pad = 8;
            bool hasLabel = !string.IsNullOrWhiteSpace(calloutLabel);
            double extraBottom = hasLabel ? 30 : 0;
            Width = Math.Max(hasLabel ? 150 : 48, r.Width + pad * 2);
            Height = Math.Max(48, r.Height + pad * 2) + extraBottom;
            Left = Math.Max(0, r.Left - pad);
            Top = Math.Max(0, r.Top - pad);
            PointerCue.Visibility = Visibility.Collapsed;
            TargetOutline.Margin = new Thickness(pad - 2, pad - 2, pad - 2, pad - 2 + extraBottom);
            TargetOutline.Visibility = Visibility.Visible;
            Ripple.Margin = new Thickness(Width / 2 - 18, (Height - extraBottom) / 2 - 18, 0, 0);
            Ripple.Visibility = Visibility.Visible;
            Ripple.Opacity = 0.85;
            if (hasLabel)
            {
                GuideText.Text = calloutLabel!.Trim();
                GuideBadge.Visibility = Visibility.Visible;
            }
            else
            {
                GuideBadge.Visibility = Visibility.Collapsed;
            }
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
            GuideBadge.Visibility = Visibility.Collapsed;
            Hide();
        });
    }
}
