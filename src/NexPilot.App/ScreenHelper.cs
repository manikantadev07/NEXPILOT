using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record ScreenCaptureResult(byte[] JpegBytes, Rectangle ScreenBounds, byte[] LumaHash, long CaptureMs);

/// <summary>
/// Captures the active monitor for vision-assisted element lookup, frame-change hashing,
/// and built-in Windows OCR. NexPilot's overlay & cue windows use WDA_EXCLUDEFROMCAPTURE.
/// </summary>
public static class ScreenHelper
{
    /// <summary>
    /// Captures a compact 640px JPEG frame (~18-35 KB) for continuous 1 FPS live screen streaming into Gemini Live 1.
    /// </summary>
    public static ScreenCaptureResult? CaptureLiveStreamFrame() => CaptureActiveScreen(maxWidth: 640, jpegQuality: 52);

    public static ScreenCaptureResult? CaptureActiveScreen(int maxWidth = 1280, long jpegQuality = 82)
    {
        var sw = Stopwatch.StartNew();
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

            // Compute fast 16x16 grayscale luminance signature to detect meaningful screen changes
            var luma = ComputeLumaHash(raw);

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
                sw.Stop();
                return new ScreenCaptureResult(ms.ToArray(), bounds, luma, sw.ElapsedMilliseconds);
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

    public static byte[] ComputeLumaHash(Bitmap src)
    {
        using var thumb = new Bitmap(16, 16, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(src, 0, 0, 16, 16);
        }
        var hash = new byte[256];
        int idx = 0;
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                var c = thumb.GetPixel(x, y);
                hash[idx++] = (byte)Math.Clamp((int)Math.Round(0.299 * c.R + 0.587 * c.G + 0.114 * c.B), 0, 255);
            }
        }
        return hash;
    }

    /// <summary>
    /// Extracts visible text from the screenshot using built-in Windows.Media.Ocr (zero API cost, zero extra NuGet).
    /// Runs safely with a bounded timeout and cleans up its temp file immediately.
    /// </summary>
    public static async Task<(string Text, long ElapsedMs)> ReadTextWithWindowsOcrAsync(byte[] jpegBytes, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (jpegBytes.Length == 0) return ("", 0);
        var tmp = Path.Combine(Path.GetTempPath(), $"nexpilot-ocr-{Guid.NewGuid():N}.jpg");
        try
        {
            await File.WriteAllBytesAsync(tmp, jpegBytes, ct).ConfigureAwait(false);
            var script =
                "$ErrorActionPreference='Stop'; " +
                "Add-Type -AssemblyName System.Runtime.WindowsRuntime; " +
                "$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]; " +
                "$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]; " +
                "$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType=WindowsRuntime]; " +
                "function Await($op,$t){$m=([System.WindowsRuntimeSystemExtensions].GetMethods()|?{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0].MakeGenericMethod($t); $tk=$m.Invoke($null,@($op)); $tk.Wait(); $tk.Result}; " +
                "$f = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:NP_OCR_FILE)) ([Windows.Storage.StorageFile]); " +
                "$s = Await ($f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream]); " +
                "$d = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($s)) ([Windows.Graphics.Imaging.BitmapDecoder]); " +
                "$b = Await ($d.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap]); " +
                "$e = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages(); " +
                "if ($null -eq $e) { exit 0 }; " +
                "$r = Await ($e.RecognizeAsync($b)) ([Windows.Media.Ocr.OcrResult]); " +
                "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                "Write-Output $r.Text";

            var psi = new ProcessStartInfo("powershell", $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            psi.Environment["NP_OCR_FILE"] = tmp;
            using var proc = Process.Start(psi);
            if (proc is null) return ("", sw.ElapsedMilliseconds);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            var txt = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();
            return (txt.Trim(), sw.ElapsedMilliseconds);
        }
        catch
        {
            sw.Stop();
            return ("", sw.ElapsedMilliseconds);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
