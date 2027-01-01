using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Click-through, non-activating, Alt+Tab-hidden, capture-excluded cue window.
/// Shows the Skydive-style bold rounded black-with-white-border cursor + subtle click ripples on actions,
/// AND a click-through spotlight ring + pointer + label badge for visual teaching annotations (zero click!).
/// </summary>
public partial class CueWindow : Window
{
    private readonly DispatcherTimer _hideTimer;
    private bool _persistentMode;
    private int _lastTipPhysicalX = -1;
    private int _lastTipPhysicalY = -1;

    public (int X, int Y)? GetLastTipPhysicalPoint()
        => _lastTipPhysicalX >= 0 && _lastTipPhysicalY >= 0 ? (_lastTipPhysicalX, _lastTipPhysicalY) : null;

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
                Width = 64;
                Height = 64;
                if (parkPhysicalX is not null && parkPhysicalY is not null)
                {
                    _lastTipPhysicalX = parkPhysicalX.Value;
                    _lastTipPhysicalY = parkPhysicalY.Value;
                    var pr = ToDips(new Rect(parkPhysicalX.Value, parkPhysicalY.Value, 1, 1));
                    Left = Math.Max(0, pr.Left - 10);
                    Top = Math.Max(0, pr.Top - 10);
                }
                else
                {
                    double dipX = Math.Max(120, SystemParameters.WorkArea.Right - 140);
                    double dipY = Math.Max(120, SystemParameters.WorkArea.Bottom - 160);
                    Left = Math.Max(0, dipX - 10);
                    Top = Math.Max(0, dipY - 10);
                }
                HideFeedbackElements();
                PointerCue.Margin = new Thickness(0, 0, 0, 0);
                PointerCue.Visibility = Visibility.Visible;
                Show();
            }
        });
    }

    public void ClearAnnotations()
    {
        Dispatcher.Invoke(() =>
        {
            _hideTimer.Stop();
            HideActionFeedbackKeepCursor();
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
            HideFeedbackElements();
            PointerCue.Visibility = Visibility.Visible;
            if (!IsVisible) Show();
        });
    }

    private void HideFeedbackElements()
    {
        TargetOutline.Visibility = Visibility.Collapsed;
        AnnotationRingHalo.Visibility = Visibility.Collapsed;
        AnnotationRing.Visibility = Visibility.Collapsed;
        AnnotationArrowHalo.Visibility = Visibility.Collapsed;
        AnnotationArrow.Visibility = Visibility.Collapsed;
        Ripple.Visibility = Visibility.Collapsed;
        RippleOuter.Visibility = Visibility.Collapsed;
        GuideBadge.Visibility = Visibility.Collapsed;
        GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Top;
        GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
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

    /// <summary>
    /// Keeps the Skydive-style cursor overlay + concise live status label visible while the
    /// observe -> decide -> act loop is running (does not prematurely hide between steps).
    /// </summary>
    public void ShowLiveAgentStatus(int physicalX, int physicalY, string label)
    {
        _lastTipPhysicalX = physicalX;
        _lastTipPhysicalY = physicalY;
        Dispatcher.BeginInvoke(() =>
        {
            var r = ToDips(new Rect(physicalX, physicalY, 1, 1));
            var clean = string.IsNullOrWhiteSpace(label) ? "Working..." : label.Trim();
            if (clean.Length > 34) clean = clean[..34] + "...";
            Width = 220;
            Height = 76;
            Left = Math.Max(0, r.Left - 6);
            Top = Math.Max(0, r.Top - 6);
            HideFeedbackElements();
            PointerCue.Margin = new Thickness(0, 0, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            GuideText.Text = clean;
            GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            GuideBadge.Margin = new Thickness(24, 18, 0, 0);
            GuideBadge.Visibility = Visibility.Visible;
            _hideTimer.Stop();
            if (!IsVisible) Show();
        });
    }

    public void FollowCursorAt(int physicalX, int physicalY)
    {
        _lastTipPhysicalX = physicalX;
        _lastTipPhysicalY = physicalY;
        Dispatcher.BeginInvoke(() =>
        {
            var r = ToDips(new Rect(physicalX, physicalY, 1, 1));
            Width = 44;
            Height = 44;
            Left = Math.Max(0, r.Left - 6);
            Top = Math.Max(0, r.Top - 6);
            HideFeedbackElements();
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
        _lastTipPhysicalX = physicalX;
        _lastTipPhysicalY = physicalY;
        Dispatcher.Invoke(() =>
        {
            var r = ToDips(new Rect(physicalX, physicalY, 1, 1));
            bool hasLabel = !string.IsNullOrWhiteSpace(calloutLabel);
            const double tipOffsetX = 24.0;
            const double tipOffsetY = 24.0;

            Width = hasLabel ? 210 : 68;
            Height = hasLabel ? 92 : 68;
            Left = Math.Max(0, r.Left - tipOffsetX);
            Top = Math.Max(0, r.Top - tipOffsetY);

            HideFeedbackElements();
            PointerCue.Margin = new Thickness(tipOffsetX - 6, tipOffsetY - 6, 0, 0);
            PointerCue.Visibility = Visibility.Visible;

            // Tactile Skydive click ripples centered strictly on exact cursor tip hotspot (6,6)
            Ripple.Margin = new Thickness(tipOffsetX - 11, tipOffsetY - 11, 0, 0);
            Ripple.Visibility = Visibility.Visible;
            Ripple.Opacity = 0.96;
            RippleOuter.Margin = new Thickness(tipOffsetX - 16, tipOffsetY - 16, 0, 0);
            RippleOuter.Visibility = Visibility.Visible;
            RippleOuter.Opacity = 0.80;

            if (hasLabel)
            {
                GuideText.Text = calloutLabel!.Trim();
                GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Bottom;
                GuideBadge.Margin = new Thickness(8, 0, 0, 4);
                GuideBadge.Visibility = Visibility.Visible;
            }

            if (!IsVisible) Show();

            // Crisp Skydive-style spring press + slight rebound bounce!
            double pressedScale = button == "double" ? 0.72 : 0.76;
            var pressAnim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(190) };
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromPercent(0)));
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(pressedScale, KeyTime.FromPercent(0.32)));
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.05, KeyTime.FromPercent(0.72)));
            pressAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0)));
            PointerScale.BeginAnimation(ScaleTransform.ScaleXProperty, pressAnim);
            PointerScale.BeginAnimation(ScaleTransform.ScaleYProperty, pressAnim);

            var ripDur = TimeSpan.FromMilliseconds(340);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.28, 1.38, ripDur) { EasingFunction = ease });
            RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.28, 1.38, ripDur) { EasingFunction = ease });
            Ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.96, 0, ripDur));
            RippleOuterScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.22, 1.52, TimeSpan.FromMilliseconds(430)) { EasingFunction = ease });
            RippleOuterScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.22, 1.52, TimeSpan.FromMilliseconds(430)) { EasingFunction = ease });
            RippleOuter.BeginAnimation(OpacityProperty, new DoubleAnimation(0.80, 0, TimeSpan.FromMilliseconds(430)));

            _hideTimer.Interval = TimeSpan.FromMilliseconds(720);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    /// <summary>
    /// On-screen visual teaching / annotation overlay: draws a calm click-through spotlight ring,
    /// slender pointer arrow, and short frosted label next to a control WITHOUT clicking it.
    /// Automatically fades after autoHideMs and clears immediately on Stop / Escape.
    /// </summary>
    public void ShowTeachingAnnotation(Rect targetPhysicalBounds, string label, int autoHideMs = 4200)
    {
        Dispatcher.Invoke(() =>
        {
            var r = ToDips(targetPhysicalBounds);
            double ringSize = Math.Clamp(Math.Max(r.Width, r.Height) + 18, 48, 96);
            double cx = r.Left + r.Width / 2.0;
            double cy = r.Top + r.Height / 2.0;

            const double winW = 280;
            const double winH = 148;
            var wa = SystemParameters.WorkArea;
            double winLeft = Math.Clamp(cx - 56, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - winW - 4));
            double winTop = Math.Clamp(cy - 54, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - winH - 4));

            Width = winW;
            Height = winH;
            Left = winLeft;
            Top = winTop;

            double localCx = Math.Clamp(cx - winLeft, ringSize / 2.0 + 4, winW - ringSize / 2.0 - 4);
            double localCy = Math.Clamp(cy - winTop, ringSize / 2.0 + 4, winH - ringSize / 2.0 - 4);

            HideFeedbackElements();

            // Soft spotlight ring centered on target (dual contrast halo visible on dark & light windows)
            AnnotationRingHalo.Width = ringSize + 2;
            AnnotationRingHalo.Height = ringSize + 2;
            AnnotationRingHalo.Margin = new Thickness(localCx - (ringSize + 2) / 2.0, localCy - (ringSize + 2) / 2.0, 0, 0);
            AnnotationRingHalo.Opacity = 0.85;
            AnnotationRingHalo.Visibility = Visibility.Visible;
            AnnotationRing.Width = ringSize;
            AnnotationRing.Height = ringSize;
            AnnotationRing.Margin = new Thickness(localCx - ringSize / 2.0, localCy - ringSize / 2.0, 0, 0);
            AnnotationRing.Opacity = 0.96;
            AnnotationRing.Visibility = Visibility.Visible;

            // Calm cursor pointing directly at target edge
            PointerCue.Margin = new Thickness(localCx - 10, localCy - 10, 0, 0);
            PointerCue.Visibility = Visibility.Visible;

            // Position badge beside ring (right if space permits, else left)
            bool badgeOnRight = localCx + ringSize / 2.0 + 135 <= winW;
            double badgeLeft = badgeOnRight ? localCx + ringSize / 2.0 + 18 : Math.Max(6, localCx - ringSize / 2.0 - 150);
            double badgeTop = Math.Clamp(localCy - 14, 8, winH - 36);

            GuideText.Text = string.IsNullOrWhiteSpace(label) ? "Here" : label.Trim();
            GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            GuideBadge.Margin = new Thickness(badgeLeft, badgeTop, 0, 0);
            GuideBadge.Visibility = Visibility.Visible;

            // Slender connecting pointer line between badge edge and spotlight ring
            double ax1 = badgeOnRight ? badgeLeft - 2 : badgeLeft + 110;
            double ay1 = badgeTop + 12;
            double ax2 = badgeOnRight ? localCx + ringSize / 2.0 + 2 : localCx - ringSize / 2.0 - 2;
            double ay2 = localCy;
            var arrowGeo = Geometry.Parse($"M {ax1:F1},{ay1:F1} L {ax2:F1},{ay2:F1}");
            AnnotationArrowHalo.Data = arrowGeo;
            AnnotationArrowHalo.Visibility = Visibility.Visible;
            AnnotationArrow.Data = arrowGeo;
            AnnotationArrow.Visibility = Visibility.Visible;

            if (!IsVisible) Show();

            var pulse = new DoubleAnimation(0.92, 1.08, TimeSpan.FromMilliseconds(720))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(2)
            };
            AnnotationRingHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            AnnotationRingHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
            AnnotationRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            AnnotationRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(autoHideMs, 1000, 10000));
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowPointerPreviewForTest()
    {
        Dispatcher.Invoke(() =>
        {
            Width = 176;
            Height = 104;
            HideFeedbackElements();
            PointerCue.Margin = new Thickness(58, 16, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            Ripple.Margin = new Thickness(52, 10, 0, 0);
            Ripple.Opacity = 0.78;
            RippleScale.ScaleX = 1.05;
            RippleScale.ScaleY = 1.05;
            Ripple.Visibility = Visibility.Visible;
            RippleOuter.Margin = new Thickness(46, 4, 0, 0);
            RippleOuter.Opacity = 0.5;
            RippleOuterScale.ScaleX = 1.15;
            RippleOuterScale.ScaleY = 1.15;
            RippleOuter.Visibility = Visibility.Visible;
            GuideText.Text = "Assistant Click";
            GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Bottom;
            GuideBadge.Margin = new Thickness(0, 0, 0, 4);
            GuideBadge.Visibility = Visibility.Visible;
            Show();
        });
    }

    public void ShowTeachingPreviewForTest(string label = "Export — click here")
    {
        Dispatcher.Invoke(() =>
        {
            Width = 280;
            Height = 148;
            HideFeedbackElements();

            const double localCx = 56;
            const double localCy = 64;
            const double ringSize = 62;

            AnnotationRingHalo.Width = ringSize + 2;
            AnnotationRingHalo.Height = ringSize + 2;
            AnnotationRingHalo.Margin = new Thickness(localCx - (ringSize + 2) / 2.0, localCy - (ringSize + 2) / 2.0, 0, 0);
            AnnotationRingHalo.Opacity = 0.85;
            AnnotationRingHalo.Visibility = Visibility.Visible;
            AnnotationRing.Width = ringSize;
            AnnotationRing.Height = ringSize;
            AnnotationRing.Margin = new Thickness(localCx - ringSize / 2.0, localCy - ringSize / 2.0, 0, 0);
            AnnotationRing.Opacity = 0.96;
            AnnotationRing.Visibility = Visibility.Visible;

            PointerCue.Margin = new Thickness(localCx - 10, localCy - 10, 0, 0);
            PointerCue.Visibility = Visibility.Visible;

            double badgeLeft = localCx + ringSize / 2.0 + 20;
            double badgeTop = localCy - 13;
            GuideText.Text = label;
            GuideBadge.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            GuideBadge.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            GuideBadge.Margin = new Thickness(badgeLeft, badgeTop, 0, 0);
            GuideBadge.Visibility = Visibility.Visible;

            var arrowGeo = Geometry.Parse($"M {badgeLeft - 2:F1},{badgeTop + 12:F1} L {localCx + ringSize / 2.0 + 2:F1},{localCy:F1}");
            AnnotationArrowHalo.Data = arrowGeo;
            AnnotationArrowHalo.Visibility = Visibility.Visible;
            AnnotationArrow.Data = arrowGeo;
            AnnotationArrow.Visibility = Visibility.Visible;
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
            Width = 54;
            Height = 54;
            Left = Math.Max(0, r.Right + 2);
            Top = Math.Max(0, r.Bottom - 20);
            HideFeedbackElements();
            PointerCue.Margin = new Thickness(0, 0, 0, 0);
            PointerCue.Visibility = Visibility.Visible;
            Show();
            _hideTimer.Interval = TimeSpan.FromSeconds(1.8);
            _hideTimer.Stop();
            _hideTimer.Start();
        });
    }

    public void ShowHighlightAndRipple(Rect targetBounds, string? calloutLabel = null, bool showBox = false)
    {
        int cx = (int)Math.Round(targetBounds.Left + targetBounds.Width / 2.0);
        int cy = (int)Math.Round(targetBounds.Top + targetBounds.Height / 2.0);
        ShowCursorClickAt(cx, cy, calloutLabel);
    }

    public void HideAll()
    {
        Dispatcher.Invoke(() =>
        {
            HideFeedbackElements();
            PointerCue.Visibility = Visibility.Collapsed;
            Hide();
        });
    }

    public void HideAndDisablePersistent()
    {
        _persistentMode = false;
        HideAll();
    }
}
