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
    private bool _persistentMode;

    public CueWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_persistentMode)
                HideActionFeedbackKeepCursor();
            else
                HideAll();
        };
    }

    public void SetPersistentMode(bool enabled, int? parkPhysicalX = null, int? parkPhysicalY = null)
    {
        _persistentMode = enabled;
        Dispatcher.BeginInvoke(() =>
        {
            if (!enabled)
            {
                HideAll();
                return;
            }
            if (!IsVisible)
            {
                int px = parkPhysicalX ?? (int)Math.Max(120, SystemParameters.WorkArea.Right - 140);
                int py = parkPhysicalY ?? (int)Math.Max(120, SystemParameters.WorkArea.Bottom - 160);
                Width = 64;
                Height = 64;
                Left = Math.Max(0, px - 10);
                Top = Math.Max(0, py - 10);
                TargetOutline.Visibility = Visibility.Collapsed;
                Ripple.Visibility = Visibility.Collapsed;
                RippleOuter.Visibility = Visibility.Collapsed;
                GuideBadge.Visibility = Visibility.Collapsed;
                PointerCue.Margin = new Thickness(0, 0, 0, 0);
                PointerCue.Visibility = Visibility.Visible;
                Show();
            }
        });
    }

    public void HideActionFeedbackKeepCursor()
    {
        Dispatcher.Invoke(() =>
        {
            if (!_persistentMode)
            {
                HideAll();
                return;
            }
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            RippleOuter.Visibility = Visibility.Collapsed;
            GuideBadge.Visibility = Visibility.Collapsed;
            PointerCue.Visibility = Visibility.Visible;
            if (!IsVisible) Show();
        });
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
            RippleOuter.Visibility = Visibility.Collapsed;
            GuideBadge.Visibility = Visibility.Collapsed;
            PointerCue.Margin = new Thickness(0, 0, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            if (!IsVisible) Show();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(850);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowCursorClickAt(int physicalX, int physicalY, string? calloutLabel = null, string button = "left")
    {
        Dispatcher.Invoke(() =>
        {
            var r = ToDips(new Rect(physicalX, physicalY, 1, 1));
            bool hasLabel = !string.IsNullOrWhiteSpace(calloutLabel);
            const double tipOffsetX = 30.0;
            const double tipOffsetY = 30.0;

            Width = hasLabel ? 210 : 88;
            Height = hasLabel ? 112 : 88;
            Left = Math.Max(0, r.Left - tipOffsetX);
            Top = Math.Max(0, r.Top - tipOffsetY);

            // NEVER draw a rectangle box on clicks — keep Aurora Halo cursor visible right on the target!
            TargetOutline.Visibility = Visibility.Collapsed;
            PointerCue.Margin = new Thickness(tipOffsetX - 10, tipOffsetY - 10, 0, 0);
            PointerCue.Visibility = Visibility.Visible;

            // Concentric emerald-cyan dual ripples expand outward directly from the exact cursor tip hotspot (10,10)
            Ripple.Margin = new Thickness(tipOffsetX - 17, tipOffsetY - 17, 0, 0);
            Ripple.Visibility = Visibility.Visible;
            Ripple.Opacity = 0.95;
            RippleOuter.Margin = new Thickness(tipOffsetX - 23, tipOffsetY - 23, 0, 0);
            RippleOuter.Visibility = Visibility.Visible;
            RippleOuter.Opacity = 0.75;

            if (hasLabel)
            {
                GuideText.Text = calloutLabel!.Trim();
                GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                GuideBadge.Margin = new Thickness(12, 0, 0, 4);
                GuideBadge.Visibility = Visibility.Visible;
            }
            else
            {
                GuideBadge.Visibility = Visibility.Collapsed;
            }

            if (!IsVisible) Show();

            // Subtle tactile press animation on the Neural Feather Cursor itself
            double pressedScale = button == "double" ? 0.80 : 0.86;
            var pressAnim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(220) };
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromPercent(0)));
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(pressedScale, KeyTime.FromPercent(0.45)));
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0)));
            PointerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, pressAnim);
            PointerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, pressAnim);

            var ripDur = TimeSpan.FromMilliseconds(540);
            RippleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.25, 1.50, ripDur));
            RippleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1.50, ripDur));
            Ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, 0, ripDur));
            RippleOuterScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.22, 1.65, TimeSpan.FromMilliseconds(660)));
            RippleOuterScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.22, 1.65, TimeSpan.FromMilliseconds(660)));
            RippleOuter.BeginAnimation(OpacityProperty, new DoubleAnimation(0.75, 0, TimeSpan.FromMilliseconds(660)));

            _hideTimer.Interval = TimeSpan.FromMilliseconds(850);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowPointerPreviewForTest()
    {
        Dispatcher.Invoke(() =>
        {
            Width = 170;
            Height = 104;
            TargetOutline.Visibility = Visibility.Collapsed;
            PointerCue.Margin = new Thickness(56, 16, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            Ripple.Margin = new Thickness(49, 9, 0, 0);
            Ripple.Opacity = 0.85;
            RippleScale.ScaleX = 1.05;
            RippleScale.ScaleY = 1.05;
            Ripple.Visibility = Visibility.Visible;
            RippleOuter.Margin = new Thickness(43, 3, 0, 0);
            RippleOuter.Opacity = 0.65;
            RippleOuterScale.ScaleX = 1.15;
            RippleOuterScale.ScaleY = 1.15;
            RippleOuter.Visibility = Visibility.Visible;
            GuideText.Text = "Neural Feather Click";
            GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            GuideBadge.Margin = new Thickness(0, 0, 0, 4);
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

    public void ShowHighlightAndRipple(Rect targetBounds, string? calloutLabel = null, bool showBox = false)
    {
        // Always glide and click with our #18 Neural Feather Cursor directly at the target center (NEVER draw a rectangle box!)
        int cx = (int)Math.Round(targetBounds.Left + targetBounds.Width / 2.0);
        int cy = (int)Math.Round(targetBounds.Top + targetBounds.Height / 2.0);
        ShowCursorClickAt(cx, cy, calloutLabel);
    }

    public void HideAll()
    {
        Dispatcher.Invoke(() =>
        {
            TargetOutline.Visibility = Visibility.Collapsed;
            Ripple.Visibility = Visibility.Collapsed;
            RippleOuter.Visibility = Visibility.Collapsed;
            PointerCue.Visibility = Visibility.Collapsed;
            GuideBadge.Visibility = Visibility.Collapsed;
            Hide();
        });
    }

    public void HideAndDisablePersistent()
    {
        _persistentMode = false;
        HideAll();
    }
}
