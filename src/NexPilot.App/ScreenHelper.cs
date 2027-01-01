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

    private static readonly object ShotCacheLock = new();
    private static ScreenCaptureResult? _cachedShot;
    private static DateTimeOffset _cachedShotUtc = DateTimeOffset.MinValue;
    private static int _cachedShotMaxW;

    /// <summary>
    /// Returns a recent downscaled screenshot (<= maxAgeMs) if still fresh, otherwise captures anew.
    /// Avoids duplicate screen captures during back-to-back OCR/vision/parallel intent steps.
    /// </summary>
    public static ScreenCaptureResult? CaptureCachedOrFresh(int maxWidth = 960, long jpegQuality = 72, int maxAgeMs = 1500)
    {
        lock (ShotCacheLock)
        {
            if (_cachedShot is not null &&
                _cachedShotMaxW >= maxWidth &&
                (DateTimeOffset.UtcNow - _cachedShotUtc).TotalMilliseconds <= maxAgeMs)
                return _cachedShot;
        }
        var fresh = CaptureActiveScreen(maxWidth, jpegQuality);
        if (fresh is not null)
        {
            lock (ShotCacheLock)
            {
                _cachedShot = fresh;
                _cachedShotUtc = DateTimeOffset.UtcNow;
                _cachedShotMaxW = maxWidth;
            }
        }
        return fresh;
    }

    public static void InvalidateScreenCache()
    {
        lock (ShotCacheLock)
        {
            _cachedShot = null;
            _cachedShotUtc = DateTimeOffset.MinValue;
        }
    }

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

    /// <summary>
    /// Fast offline OCR bounding-box lookup via Windows.Media.Ocr (zero API cost, zero 503/quota!).
    /// Used automatically whenever UI Automation misses AND cloud vision returns 503/timeout.
    /// </summary>
    private static readonly SemaphoreSlim OcrWorkerGate = new(1, 1);
    private static Process? _ocrWorker;

    private static Process? EnsureOcrWorkerLocked()
    {
        if (_ocrWorker is { HasExited: false }) return _ocrWorker;
        try { _ocrWorker?.Dispose(); } catch { }
        _ocrWorker = null;
        var script =
            "$ErrorActionPreference='SilentlyContinue'; " +
            "[Console]::InputEncoding = [System.Text.Encoding]::UTF8; " +
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "Add-Type -AssemblyName System.Runtime.WindowsRuntime; " +
            "$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]; " +
            "$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]; " +
            "$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType=WindowsRuntime]; " +
            "function Await($op,$t){$m=([System.WindowsRuntimeSystemExtensions].GetMethods()|?{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0].MakeGenericMethod($t); $tk=$m.Invoke($null,@($op)); $tk.Wait(); $tk.Result}; " +
            "$e = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages(); " +
            "while ($null -ne ($path = [Console]::In.ReadLine())) { " +
            "  try { " +
            "    if ($null -ne $e -and $path.Length -gt 0 -and (Test-Path $path)) { " +
            "      $f = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile]); " +
            "      $s = Await ($f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream]); " +
            "      $d = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($s)) ([Windows.Graphics.Imaging.BitmapDecoder]); " +
            "      $w = $d.PixelWidth; $h = $d.PixelHeight; " +
            "      $b = Await ($d.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap]); " +
            "      $r = Await ($e.RecognizeAsync($b)) ([Windows.Media.Ocr.OcrResult]); " +
            "      foreach ($line in $r.Lines) { " +
            "        $lt = $line.Text; $minX = 999999; $minY = 999999; $maxX = 0; $maxY = 0; " +
            "        foreach ($wd in $line.Words) { $rc = $wd.BoundingRect; if ($rc.X -lt $minX) { $minX = $rc.X }; if ($rc.Y -lt $minY) { $minY = $rc.Y }; if (($rc.X + $rc.Width) -gt $maxX) { $maxX = $rc.X + $rc.Width }; if (($rc.Y + $rc.Height) -gt $maxY) { $maxY = $rc.Y + $rc.Height } }; " +
            "        Write-Output (\"$w|$h|$minX|$minY|$maxX|$maxY|$lt\") " +
            "      } " +
            "      $s.Dispose(); " +
            "    } " +
            "  } catch {}; " +
            "  Write-Output '__END_OCR__'; [Console]::Out.Flush(); " +
            "}";
        var psi = new ProcessStartInfo("powershell", $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        _ocrWorker = Process.Start(psi);
        if (_ocrWorker is not null)
        {
            _ocrWorker.ErrorDataReceived += (_, _) => { };
            try { _ocrWorker.BeginErrorReadLine(); } catch { }
        }
        return _ocrWorker;
    }

    private static async Task<string> RunWarmOcrAsync(string imagePath, CancellationToken ct)
    {
        await OcrWorkerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var proc = EnsureOcrWorkerLocked();
            if (proc is null) return "";
            await proc.StandardInput.WriteLineAsync(imagePath).ConfigureAwait(false);
            await proc.StandardInput.FlushAsync().ConfigureAwait(false);

            var sb = new System.Text.StringBuilder();
            using var tCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tCts.CancelAfter(TimeSpan.FromSeconds(5));
            while (!tCts.IsCancellationRequested)
            {
                var line = await proc.StandardOutput.ReadLineAsync(tCts.Token).ConfigureAwait(false);
                if (line is null || line == "__END_OCR__") break;
                sb.AppendLine(line);
            }
            return sb.ToString();
        }
        catch
        {
            try { if (_ocrWorker is { HasExited: false }) _ocrWorker.Kill(true); } catch { }
            try { _ocrWorker?.Dispose(); } catch { }
            _ocrWorker = null;
            return "";
        }
        finally
        {
            OcrWorkerGate.Release();
        }
    }

    public static async Task<(bool Found, System.Windows.Rect? ScreenRect, string MatchedText)> FindTextBoundsWithWindowsOcrAsync(
        byte[] jpegBytes,
        string targetDescription,
        System.Windows.Rect captureBounds,
        CancellationToken ct)
    {
        if (jpegBytes.Length == 0 || string.IsNullOrWhiteSpace(targetDescription))
            return (false, null, "");

        // Strip common English, Telugu, and Romanized filler words ("button", "option", "click", "బటన్", "మీద", "క్లిక్")
        var cleaned = System.Text.RegularExpressions.Regex.Replace(
            targetDescription.Trim().ToLowerInvariant(),
            @"\b(the|a|an|button|btn|icon|link|tab|option|menu|item|tile|card|in|on|context|screen|field|box|please|click|tap|press|select|cheyi|chey|cheyandi)\b",
            " ").Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"(?:బటన్|ఆప్షన్|ఐకాన్|ట్యాబ్|మీద|పై|క్లిక్\s*చేయి|క్లిక్\s*చెయ్|క్లిక్|నొక్కు|చెయ్|చేయి|చేయండి|అనే)",
            " ").Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ");
        if (cleaned.Length < 2) return (false, null, "");

        var tmp = Path.Combine(Path.GetTempPath(), $"nexpilot-ocrbox-{Guid.NewGuid():N}.jpg");
        try
        {
            await File.WriteAllBytesAsync(tmp, jpegBytes, ct).ConfigureAwait(false);
            var outTxt = await RunWarmOcrAsync(tmp, ct).ConfigureAwait(false);

            var tokens = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            (int score, System.Windows.Rect rect, string text)? best = null;
            foreach (var rawLine in outTxt.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = rawLine.Trim().Split('|', 7);
                if (p.Length < 7) continue;
                if (!double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var imgW) || imgW <= 0) continue;
                if (!double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var imgH) || imgH <= 0) continue;
                if (!double.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x0)) continue;
                if (!double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y0)) continue;
                if (!double.TryParse(p[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x1)) continue;
                if (!double.TryParse(p[5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y1)) continue;
                var lineText = p[6].Trim();
                var low = lineText.ToLowerInvariant();
                int score = 0;
                if (low.Equals(cleaned, StringComparison.Ordinal)) score = 120;
                else if (System.Text.RegularExpressions.Regex.IsMatch(low, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(cleaned)}(?!\w)")) score = 95;
                else if (tokens.Length > 0)
                {
                    int hits = tokens.Count(t => t.Length >= 3 && System.Text.RegularExpressions.Regex.IsMatch(low, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(t)}(?!\w)"));
                    if (hits > 0 && hits >= Math.Ceiling(tokens.Length * 0.75)) score = 55 + hits * 10;
                }
                if (score < 60 || x1 <= x0 || y1 <= y0) continue;
                var sx = captureBounds.Left + (x0 / imgW) * captureBounds.Width;
                var sy = captureBounds.Top + (y0 / imgH) * captureBounds.Height;
                var sw = ((x1 - x0) / imgW) * captureBounds.Width;
                var sh = ((y1 - y0) / imgH) * captureBounds.Height;
                if (best is null || score > best.Value.score)
                    best = (score, new System.Windows.Rect(sx, sy, sw, sh), lineText);
            }
            return best is not null ? (true, best.Value.rect, best.Value.text) : (false, null, "");
        }
        catch
        {
            return (false, null, "");
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
