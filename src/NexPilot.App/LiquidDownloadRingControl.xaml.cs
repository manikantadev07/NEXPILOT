using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Animated circular liquid-wave download indicator matching the user's reference video:
/// 0%: crisp down arrow ↓ | 1–99%: dual rising sine waves + symmetric white outer arc | 100%: filled circle + checkmark ✓.
/// </summary>
public partial class LiquidDownloadRingControl : System.Windows.Controls.UserControl
{
    private const double InnerSize = 36.0;
    private const double OuterRadius = 20.0;
    private const double Center = 21.0;

    private readonly DispatcherTimer _waveTimer;
    private double _percent;
    private double _phase;

    public LiquidDownloadRingControl()
    {
        InitializeComponent();
        _waveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) }; // ~30fps silky & tiny CPU
        _waveTimer.Tick += (_, _) =>
        {
            _phase += 0.22;
            RenderVisuals();
        };
        RenderVisuals();
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        if (_percent is > 0 and < 100) _waveTimer.Start();
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e) => _waveTimer.Stop();

    public void SetProgress(double percent)
    {
        _percent = Math.Clamp(percent, 0.0, 100.0);
        if (_percent is > 0 and < 100 && IsLoaded) _waveTimer.Start();
        else if (_percent <= 0 || _percent >= 100) _waveTimer.Stop();
        RenderVisuals();
    }

    public void PoseForPreview(double percent)
    {
        _waveTimer.Stop();
        _percent = Math.Clamp(percent, 0.0, 100.0);
        _phase = 1.15;
        RenderVisuals();
    }

    private void RenderVisuals()
    {
        bool idle = _percent <= 0.05;
        bool done = _percent >= 99.95;

        DownloadArrow.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        DoneCheck.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        PercentLabel.Visibility = (!idle && !done) ? Visibility.Visible : Visibility.Collapsed;
        if (!idle && !done)
        {
            PercentLabel.Text = $"{(int)Math.Round(_percent)}%";
            PercentLabel.Foreground = _percent >= 48
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 25, 51))
                : new SolidColorBrush(Colors.White);
        }

        double frac = _percent / 100.0;
        if (idle)
        {
            WaveFront.Data = Geometry.Empty;
            WaveBack.Data = Geometry.Empty;
            ProgressArc.Data = Geometry.Empty;
            return;
        }

        if (done)
        {
            WaveFront.Data = new RectangleGeometry(new Rect(0, 0, InnerSize, InnerSize));
            WaveBack.Data = Geometry.Empty;
            ProgressArc.Data = new EllipseGeometry(new System.Windows.Point(Center, Center), OuterRadius, OuterRadius);
            return;
        }

        // Liquid fill height rising smoothly from bottom (y=36) to top (y=0)
        double waterY = InnerSize * (1.0 - frac);
        WaveBack.Data = BuildWaveGeometry(waterY + 1.0, amplitude: 2.8, freq: 0.24, phase: _phase * 0.8 + 1.4);
        WaveFront.Data = BuildWaveGeometry(waterY, amplitude: 2.6, freq: 0.26, phase: _phase);

        // Symmetric outer white arc growing left & right upward from the bottom center (90° in WPF coords)
        double halfSweepDeg = Math.Clamp(frac * 180.0, 1.0, 179.9);
        double startRad = (90.0 + halfSweepDeg) * Math.PI / 180.0;
        double endRad = (90.0 - halfSweepDeg) * Math.PI / 180.0;
        var pStart = new System.Windows.Point(Center + OuterRadius * Math.Cos(startRad), Center + OuterRadius * Math.Sin(startRad));
        var pEnd = new System.Windows.Point(Center + OuterRadius * Math.Cos(endRad), Center + OuterRadius * Math.Sin(endRad));
        bool isLargeArc = halfSweepDeg * 2.0 > 180.0;

        var fig = new PathFigure { StartPoint = pStart, IsClosed = false };
        fig.Segments.Add(new ArcSegment(pEnd, new System.Windows.Size(OuterRadius, OuterRadius), 0, isLargeArc, SweepDirection.Counterclockwise, true));
        ProgressArc.Data = new PathGeometry([fig]);
    }

    private static PathGeometry BuildWaveGeometry(double baseY, double amplitude, double freq, double phase)
    {
        var fig = new PathFigure { StartPoint = new System.Windows.Point(0, InnerSize), IsClosed = true };
        fig.Segments.Add(new LineSegment(new System.Windows.Point(0, baseY), true));
        for (int x = 0; x <= (int)InnerSize; x += 2)
        {
            double y = baseY + Math.Sin(x * freq + phase) * amplitude;
            fig.Segments.Add(new LineSegment(new System.Windows.Point(x, y), true));
        }
        fig.Segments.Add(new LineSegment(new System.Windows.Point(InnerSize, InnerSize), true));
        return new PathGeometry([fig]);
    }
}
