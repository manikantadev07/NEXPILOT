using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace NexPilot.App;

public sealed record ShapedSvgResult(
    bool Ok,
    string? SvgPath,
    string FontFamily,
    string SourceText,
    double Width,
    double Height,
    string? Error = null
);

/// <summary>
/// Shapes complete Indic (Telugu, Devanagari/Hindi) and Latin text runs using Windows DirectWrite
/// (WPF FormattedText.BuildGeometry) so conjuncts and vowel marks (e.g. "దృష్టి", "ఆరా", "दृष्टि")
/// render with 100% accurate typographic shaping inside Blender via io_curve_svg.
/// Zero external HarfBuzz/fontTools installation required on Windows.
/// </summary>
public static class IndicTextShaper
{
    public static ShapedSvgResult ShapeTextToSvg(string text, string outSvgPath, string fontFamily = "Nirmala UI", double emSize = 180.0)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ShapedSvgResult(false, null, fontFamily, "", 0, 0, "Text is empty.");

        ShapedSvgResult? result = null;
        Exception? caught = null;

        void Run()
        {
            try
            {
                var dir = Path.GetDirectoryName(outSvgPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

                var tf = new Typeface(new System.Windows.Media.FontFamily(fontFamily), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                var ft = new FormattedText(
                    text,
                    CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    tf,
                    emSize,
                    System.Windows.Media.Brushes.White,
                    pixelsPerDip: 1.0);

                var geo = ft.BuildGeometry(new System.Windows.Point(0, 0));
                if (geo is null || geo.Bounds.IsEmpty || geo.Bounds.Width <= 0)
                {
                    result = new ShapedSvgResult(false, null, fontFamily, text, 0, 0, $"Font '{fontFamily}' produced empty glyph geometry for '{text}'.");
                    return;
                }

                var b = geo.Bounds;
                // Center the shaped geometry neatly at origin with generous padding
                var pad = 16.0;
                var vbW = b.Width + pad * 2;
                var vbH = b.Height + pad * 2;
                var shifted = geo.Clone();
                shifted.Transform = new TranslateTransform(-b.Left + pad, -b.Top + pad);
                var flattened = shifted.GetFlattenedPathGeometry(tolerance: 0.35, ToleranceType.Absolute);

                var pathData = new StringBuilder();
                foreach (var fig in flattened.Figures)
                {
                    pathData.AppendFormat(CultureInfo.InvariantCulture, "M {0:0.##} {1:0.##} ", fig.StartPoint.X, fig.StartPoint.Y);
                    foreach (var seg in fig.Segments)
                    {
                        switch (seg)
                        {
                            case LineSegment ls:
                                pathData.AppendFormat(CultureInfo.InvariantCulture, "L {0:0.##} {1:0.##} ", ls.Point.X, ls.Point.Y);
                                break;
                            case PolyLineSegment pls:
                                foreach (var pt in pls.Points)
                                    pathData.AppendFormat(CultureInfo.InvariantCulture, "L {0:0.##} {1:0.##} ", pt.X, pt.Y);
                                break;
                            case BezierSegment bs:
                                pathData.AppendFormat(CultureInfo.InvariantCulture, "C {0:0.##} {1:0.##} {2:0.##} {3:0.##} {4:0.##} {5:0.##} ",
                                    bs.Point1.X, bs.Point1.Y, bs.Point2.X, bs.Point2.Y, bs.Point3.X, bs.Point3.Y);
                                break;
                            case PolyBezierSegment pbs:
                                for (int i = 0; i + 2 < pbs.Points.Count; i += 3)
                                    pathData.AppendFormat(CultureInfo.InvariantCulture, "C {0:0.##} {1:0.##} {2:0.##} {3:0.##} {4:0.##} {5:0.##} ",
                                        pbs.Points[i].X, pbs.Points[i].Y, pbs.Points[i + 1].X, pbs.Points[i + 1].Y, pbs.Points[i + 2].X, pbs.Points[i + 2].Y);
                                break;
                        }
                    }
                    if (fig.IsClosed) pathData.Append("Z ");
                }

                var svg = string.Create(CultureInfo.InvariantCulture,
                    $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                    $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{vbW:0.##}\" height=\"{vbH:0.##}\" viewBox=\"0 0 {vbW:0.##} {vbH:0.##}\">\n" +
                    $"  <title>{System.Security.SecurityElement.Escape(text)}</title>\n" +
                    $"  <path d=\"{pathData.ToString().Trim()}\" fill=\"#FFFFFF\" fill-rule=\"evenodd\" />\n" +
                    $"</svg>\n");

                File.WriteAllText(outSvgPath, svg, new UTF8Encoding(false));
                result = new ShapedSvgResult(true, outSvgPath, fontFamily, text, vbW, vbH);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            Run();
        }
        else
        {
            var t = new Thread(Run);
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(5000);
        }

        if (caught is not null)
            return new ShapedSvgResult(false, null, fontFamily, text, 0, 0, caught.Message);
        return result ?? new ShapedSvgResult(false, null, fontFamily, text, 0, 0, "Text shaping timed out.");
    }
}
