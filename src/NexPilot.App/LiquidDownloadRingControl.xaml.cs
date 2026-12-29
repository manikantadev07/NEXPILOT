using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Animated 196×196 liquid-wave crystal glass sphere matching the user's NexPilot UI design:
/// 0%: crisp down arrow ↓ | 1–99%: dual rising cyan-azure waves, glowing meniscus crest, floating bubbles &amp; bold % | 100%: glowing ✓.
/// </summary>
public partial class LiquidDownloadRingControl : System.Windows.Controls.UserControl
{
    private const double InnerSize = 166.0;
    private const double OuterRadius = 86.0;
    private const double Center = 98.0;

    private readonly DispatcherTimer _waveTimer;
    private double _percent;
    private double _phase;

    public LiquidDownloadRingControl()
    {
        InitializeComponent();
        _waveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) }; // ~30fps smooth & light CPU
        _waveTimer.Tick += (_, _) =>
        {
            _phase += 0.14;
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
        _phase = 0.85;
        RenderVisuals();
    }

    private void RenderVisuals()
    {
        bool idle = _percent <= 0.05;
        bool done = _percent >= 99.95;

        DownloadArrow.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        DoneCheck.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        PercentLabel.Visibility = (!idle && !done) ? Visibility.Visible : Visibility.Collapsed;
        BubblesCanvas.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;

        if (!idle && !done)
            PercentLabel.Text = $"{(int)Math.Round(_percent)}%";

        double frac = _percent / 100.0;
        if (idle)
        {
            WaveFront.Data = Geometry.Empty;
            WaveBack.Data = Geometry.Empty;
            WaveCrest.Data = Geometry.Empty;
            ProgressArc.Data = Geometry.Empty;
            return;
        }

        if (done)
        {
            WaveFront.Data = new RectangleGeometry(new Rect(0, 0, InnerSize, InnerSize));
            WaveBack.Data = Geometry.Empty;
            WaveCrest.Data = Geometry.Empty;
            ProgressArc.Data = new EllipseGeometry(new System.Windows.Point(Center, Center), OuterRadius, OuterRadius);
            return;
        }

        // Liquid fill height rising smoothly from bottom (y=166) to top (y=0)
        double waterY = InnerSize * (1.0 - frac);
        WaveBack.Data = BuildWaveGeometry(waterY - 2.0, amplitude: 8.5, freq: 0.044, phase: _phase * 0.85 + 2.4, closed: true);
        WaveFront.Data = BuildWaveGeometry(waterY + 1.0, amplitude: 7.5, freq: 0.042, phase: _phase, closed: true);
        WaveCrest.Data = BuildWaveGeometry(waterY + 1.0, amplitude: 7.5, freq: 0.042, phase: _phase, closed: false);

        // Symmetric outer bright progress arc sweeping upward from bottom center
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

    private static PathGeometry BuildWaveGeometry(double baseY, double amplitude, double freq, double phase, bool closed)
    {
        var fig = new PathFigure { StartPoint = closed ? new System.Windows.Point(0, InnerSize) : new System.Windows.Point(0, baseY + Math.Sin(phase) * amplitude), IsClosed = closed };
        int startX = 0;
        if (closed)
            fig.Segments.Add(new LineSegment(new System.Windows.Point(0, baseY + Math.Sin(phase) * amplitude), true));
        else
            startX = 4;

        for (int x = startX; x <= (int)InnerSize; x += 4)
        {
            double y = baseY + Math.Sin(x * freq + phase) * amplitude;
            fig.Segments.Add(new LineSegment(new System.Windows.Point(x, y), true));
        }
        if (closed)
            fig.Segments.Add(new LineSegment(new System.Windows.Point(InnerSize, InnerSize), true));
        return new PathGeometry([fig]);
    }
}
