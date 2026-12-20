using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace NexPilot.App;

public sealed record ScreenCaptureResult(byte[] JpegBytes, Rectangle ScreenBounds);

/// <summary>
/// Captures the active monitor for vision-assisted element lookup (e.g. YouTube video results).
/// NexPilot's own overlay & cue windows use WDA_EXCLUDEFROMCAPTURE so they never block the shot.
/// </summary>
public static class ScreenHelper
{
    public static ScreenCaptureResult? CaptureActiveScreen(int maxWidth = 1280, long jpegQuality = 78)
    {
        try
        {
            Screen screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
            if (Win32Interop.GetCursorPos(out var pt))
                screen = Screen.FromPoint(new Point(pt.X, pt.Y));

            var bounds = screen.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;

            using var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(raw))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }

            Bitmap toEncode = raw;
            Bitmap? resized = null;
            if (bounds.Width > maxWidth)
            {
                double scale = (double)maxWidth / bounds.Width;
                int w = Math.Max(1, (int)Math.Round(bounds.Width * scale));
                int h = Math.Max(1, (int)Math.Round(bounds.Height * scale));
                resized = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(raw, 0, 0, w, h);
                }
                toEncode = resized;
            }

            try
            {
                var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var ms = new MemoryStream();
                if (codec is not null)
                {
                    using var ep = new EncoderParameters(1);
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, jpegQuality);
                    toEncode.Save(ms, codec, ep);
                }
                else
                {
                    toEncode.Save(ms, ImageFormat.Jpeg);
                }
                return new ScreenCaptureResult(ms.ToArray(), bounds);
            }
            finally
            {
                resized?.Dispose();
            }
        }
        catch
        {
            return null;
        }
    }
}
