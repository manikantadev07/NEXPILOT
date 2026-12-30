using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record SkydiveTaskResult(bool Ok, string Message, string? OutputPath = null);

/// <summary>
/// NexPilot V18.0 local productivity suite inspired by Tech With Yesh's Skydive real-world test:
/// - Desktop wallpaper setter + procedural 1920x1080 abstract gradient generator
/// - Local photo enhance (exposure/contrast/saturation/sharpen/2x Lanczos upscale via ffmpeg)
/// - Background removal (Python rembg when available, else zero-install ffmpeg colorkey/chromakey)
/// - 1280x720 YouTube Thumbnail generator (bold title, scrim, accent frame via ffmpeg drawtext)
/// - Research comparison table exporter (.md in Notepad + styled .html in browser)
/// - Safe Job Apply assistant (local CareerProfile.json + job search + clipboard summary; stops before Submit)
/// </summary>
public static class SkydiveSuite
{
    public static string WallpapersRoot => SafeFilePreservation.ResolveWritableOutputDir(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "Wallpapers"),
        "Wallpapers");

    public static string PhotosRoot => SafeFilePreservation.ResolveWritableOutputDir(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "NexPilotPhotos"),
        "Photos");

    public static string NotesRoot => SafeFilePreservation.ResolveWritableOutputDir(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "Notes"),
        "Notes");

    public static string CareerProfilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "CareerProfile.json");

    public static SkydiveTaskResult ChangeWallpaper(string? themeOrPath)
    {
        var raw = (themeOrPath ?? "").Trim().Trim('"', '\'');
        string? targetImage = null;

        if (!string.IsNullOrWhiteSpace(raw) && File.Exists(raw))
        {
            targetImage = Path.GetFullPath(raw);
        }
        else if (string.IsNullOrWhiteSpace(raw) || raw.Equals("latest", StringComparison.OrdinalIgnoreCase))
        {
            targetImage = VideoAutomation.FindLatestLocalImage(null);
        }

        if (targetImage is null)
        {
            // Generate a sleek 1920x1080 studio gradient wallpaper locally (zero internet needed!)
            Directory.CreateDirectory(WallpapersRoot);
            var slug = BlenderAutomation.Slugify(string.IsNullOrWhiteSpace(raw) ? "aurora-dark" : raw, "wallpaper");
            targetImage = Path.Combine(WallpapersRoot, $"{slug}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.png");
            var (c1, c2, accent) = PickWallpaperPalette(raw);
            GenerateGradientWallpaper(targetImage, 1920, 1080, c1, c2, accent);
        }

        var ok = Win32Interop.SetDesktopWallpaper(targetImage);
        return ok
            ? new SkydiveTaskResult(true, $"Updated desktop wallpaper to {Path.GetFileName(targetImage)}.", targetImage)
            : new SkydiveTaskResult(false, $"Could not apply wallpaper from {Path.GetFileName(targetImage)}.", targetImage);
    }

    private static (Color C1, Color C2, Color Accent) PickWallpaperPalette(string? hint)
    {
        var p = (hint ?? "").ToLowerInvariant();
        if (p.Contains("emerald") || p.Contains("green") || p.Contains("పచ్చ"))
            return (Color.FromArgb(6, 28, 22), Color.FromArgb(10, 74, 54), Color.FromArgb(52, 211, 153));
        if (p.Contains("gold") || p.Contains("ramayan") || p.Contains("బంగారు"))
            return (Color.FromArgb(16, 12, 8), Color.FromArgb(62, 38, 12), Color.FromArgb(245, 196, 86));
        if (p.Contains("sunset") || p.Contains("orange") || p.Contains("red"))
            return (Color.FromArgb(28, 10, 26), Color.FromArgb(132, 38, 42), Color.FromArgb(251, 146, 60));
        if (p.Contains("purple") || p.Contains("violet"))
            return (Color.FromArgb(15, 10, 38), Color.FromArgb(64, 24, 112), Color.FromArgb(192, 132, 252));
        return (Color.FromArgb(6, 12, 28), Color.FromArgb(18, 46, 92), Color.FromArgb(56, 189, 248));
    }

    public static void GenerateGradientWallpaper(string outPath, int width, int height, Color c1, Color c2, Color accent)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, width, height), c1, c2, 135f))
            g.FillRectangle(bg, 0, 0, width, height);

        // Soft glowing aurora orbs for premium desktop depth
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse((int)(width * 0.55), (int)(height * -0.18), (int)(width * 0.65), (int)(width * 0.65));
            using var pgb = new PathGradientBrush(gp)
            {
                CenterColor = Color.FromArgb(72, accent.R, accent.G, accent.B),
                SurroundColors = [Color.FromArgb(0, accent.R, accent.G, accent.B)]
            };
            g.FillPath(pgb, gp);
        }
        using (var gp2 = new GraphicsPath())
        {
            gp2.AddEllipse((int)(width * -0.18), (int)(height * 0.48), (int)(width * 0.58), (int)(width * 0.58));
            using var pgb2 = new PathGradientBrush(gp2)
            {
                CenterColor = Color.FromArgb(56, accent.R, accent.G, accent.B),
                SurroundColors = [Color.FromArgb(0, accent.R, accent.G, accent.B)]
            };
            g.FillPath(pgb2, gp2);
        }

        // Subtle thin studio grid lines
        using var pen = new Pen(Color.FromArgb(16, 255, 255, 255), 1f);
        for (int x = 0; x < width; x += 120) g.DrawLine(pen, x, 0, x, height);
        for (int y = 0; y < height; y += 120) g.DrawLine(pen, 0, y, width, y);

        bmp.Save(outPath, ImageFormat.Png);
    }

    public static async Task<SkydiveTaskResult> EditPhotoAsync(string mode, string instruction, string? nameHint, CancellationToken ct)
    {
        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        if (ffmpeg is null)
            return new SkydiveTaskResult(false, "FFmpeg is required for local photo editing. Install via: winget install --id Gyan.FFmpeg --exact");

        Directory.CreateDirectory(PhotosRoot);
        var normMode = (mode ?? "enhance").Trim().ToLowerInvariant();
        var lower = (instruction ?? "").ToLowerInvariant();

        if (normMode == "thumbnail")
            return await CreateThumbnailAsync(ffmpeg, instruction ?? "", nameHint, ct);

        var inputPath = VideoAutomation.FindLatestLocalImage(nameHint);
        if (inputPath is null)
            return new SkydiveTaskResult(false, "No local image (.png/.jpg/.jpeg/.webp) was found in Pictures, Downloads, or Documents.");

        var slug = BlenderAutomation.Slugify(Path.GetFileNameWithoutExtension(inputPath), "photo");
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");

        if (normMode == "remove_bg")
        {
            var outPng = Path.Combine(PhotosRoot, $"{slug}-nobg-{stamp}.png");
            // Prefer neural Python rembg automatically when available on the user's PC!
            var rembgRes = await TryRunRembgAsync(inputPath, outPng, ct);
            if (rembgRes.Ok)
            {
                RevealFile(outPng);
                return rembgRes;
            }

            // Zero-install local studio backdrop removal via ffmpeg colorkey
            string keyHex = lower.Contains("white") || lower.Contains("తెలుపు") ? "0xFFFFFF"
                : lower.Contains("black") || lower.Contains("నలుపు") ? "0x000000"
                : lower.Contains("blue") || lower.Contains("నీలం") ? "0x0000FF"
                : "0x00FF00";
            string sim = keyHex == "0xFFFFFF" ? "0.14" : "0.20";
            var args = new[] { "-y", "-i", inputPath, "-vf", $"format=rgba,colorkey={keyHex}:{sim}:0.08", outPng };
            var (ok, err) = await RunFfmpegArgsAsync(ffmpeg, args, ct);
            if (!ok)
                return new SkydiveTaskResult(false, $"Background removal failed: {err}");
            RevealFile(outPng);
            return new SkydiveTaskResult(true,
                $"Removed {keyHex} backdrop locally and saved transparent PNG: {Path.GetFileName(outPng)}. (Install `pip install rembg` for neural portrait cutouts.)",
                outPng);
        }

        // Default: enhance (auto exposure/contrast/vibrance + sharpen + optional 2x Lanczos upscale)
        bool upscale = lower.Contains("upscale") || lower.Contains("2x") || lower.Contains("4k") || lower.Contains("hd") || lower.Contains("sharp");
        var enhancedOut = Path.Combine(PhotosRoot, $"{slug}-enhanced-{stamp}.png");
        var vf = upscale
            ? "scale=iw*2:ih*2:flags=lanczos,eq=contrast=1.10:brightness=0.025:saturation=1.18,unsharp=5:5:0.95:3:3:0.35"
            : "eq=contrast=1.10:brightness=0.025:saturation=1.16,unsharp=5:5:0.85:3:3:0.25";
        var (eOk, eErr) = await RunFfmpegArgsAsync(ffmpeg, ["-y", "-i", inputPath, "-vf", vf, enhancedOut], ct);
        if (!eOk)
            return new SkydiveTaskResult(false, $"Photo enhance failed: {eErr}");
        RevealFile(enhancedOut);
        return new SkydiveTaskResult(true,
            $"Enhanced photo{(upscale ? " (2x Lanczos upscale)" : "")} and saved to {Path.GetFileName(enhancedOut)}.",
            enhancedOut);
    }

    private static async Task<SkydiveTaskResult> CreateThumbnailAsync(string ffmpeg, string instruction, string? nameHint, CancellationToken ct)
    {
        var q = Regex.Match(instruction ?? "", "[\"“”']([^\"“”']{2,48})[\"“”']");
        var title = q.Success
            ? q.Groups[1].Value.Trim().ToUpperInvariant()
            : Regex.Replace((instruction ?? "").Trim(), @"(?i)\b(create|make|build|generate|design|a|an|the|youtube|thumbnail|poster|cover|for|with|text|title|and|in|on)\b", " ").Trim();
        title = Regex.Replace(title, @"\s+", " ").Trim();
        if (string.IsNullOrWhiteSpace(title)) title = "NEXPILOT PRO";
        if (title.Length > 34) title = title[..34].Trim();

        var slug = BlenderAutomation.Slugify(title, "thumbnail");
        var outPath = Path.Combine(PhotosRoot, $"{slug}-thumb-{DateTime.UtcNow:yyyyMMdd-HHmmss}.png");
        var srcImg = VideoAutomation.FindLatestLocalImage(nameHint);

        // Render high-impact 1280x720 thumbnail cleanly via System.Drawing (crisp font rendering + gradient scrim + badge + zero ffmpeg fontpath errors!)
        using var bmp = new Bitmap(1280, 720, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        if (srcImg is not null && File.Exists(srcImg))
        {
            try
            {
                using var loaded = Image.FromFile(srcImg);
                double scale = Math.Max(1280.0 / loaded.Width, 720.0 / loaded.Height);
                int dw = (int)Math.Ceiling(loaded.Width * scale);
                int dh = (int)Math.Ceiling(loaded.Height * scale);
                g.DrawImage(loaded, (1280 - dw) / 2, (720 - dh) / 2, dw, dh);
            }
            catch
            {
                DrawThumbBackdrop(g);
            }
        }
        else
        {
            DrawThumbBackdrop(g);
        }

        // Cinematic dark gradient scrim + glowing accent frame
        using (var scrim = new LinearGradientBrush(new Rectangle(0, 260, 1280, 460), Color.FromArgb(0, 5, 10, 20), Color.FromArgb(228, 4, 8, 18), 90f))
            g.FillRectangle(scrim, 0, 260, 1280, 460);
        using (var border = new Pen(Color.FromArgb(240, 56, 189, 248), 10f))
            g.DrawRectangle(border, 5, 5, 1270, 710);

        // Badge pill
        using (var badgeBrush = new SolidBrush(Color.FromArgb(245, 245, 158, 11)))
            g.FillRectangle(badgeBrush, 72, 438, 196, 46);
        using (var badgeFont = new Font("Segoe UI", 18, FontStyle.Bold))
        using (var darkText = new SolidBrush(Color.FromArgb(15, 23, 42)))
            g.DrawString("HD STUDIO", badgeFont, darkText, 92, 446);

        // Bold title with crisp drop shadow
        using var titleFont = new Font("Segoe UI", title.Length > 20 ? 54 : 70, FontStyle.Bold);
        using var shadowBrush = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
        using var whiteBrush = new SolidBrush(Color.White);
        var rect = new RectangleF(72, 502, 1136, 176);
        g.DrawString(title, titleFont, shadowBrush, new RectangleF(rect.X + 4, rect.Y + 4, rect.Width, rect.Height));
        g.DrawString(title, titleFont, whiteBrush, rect);

        bmp.Save(outPath, ImageFormat.Png);
        RevealFile(outPath);
        await Task.CompletedTask;
        return new SkydiveTaskResult(true, $"Created 1280x720 thumbnail '{title}' at {Path.GetFileName(outPath)}.", outPath);
    }

    private static void DrawThumbBackdrop(Graphics g)
    {
        using var bg = new LinearGradientBrush(new Rectangle(0, 0, 1280, 720), Color.FromArgb(8, 18, 42), Color.FromArgb(20, 62, 112), 130f);
        g.FillRectangle(bg, 0, 0, 1280, 720);
        using var gp = new GraphicsPath();
        gp.AddEllipse(680, -140, 720, 720);
        using var pgb = new PathGradientBrush(gp)
        {
            CenterColor = Color.FromArgb(95, 56, 189, 248),
            SurroundColors = [Color.FromArgb(0, 56, 189, 248)]
        };
        g.FillPath(pgb, gp);
    }

    private static async Task<SkydiveTaskResult> TryRunRembgAsync(string inputPath, string outPath, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("python")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("import sys; from rembg import remove; open(sys.argv[2],'wb').write(remove(open(sys.argv[1],'rb').read()))");
            psi.ArgumentList.Add(inputPath);
            psi.ArgumentList.Add(outPath);
            using var p = Process.Start(psi);
            if (p is null) return new SkydiveTaskResult(false, "no_python");
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
            t.CancelAfter(TimeSpan.FromSeconds(45));
            await p.WaitForExitAsync(t.Token);
            if (p.ExitCode == 0 && File.Exists(outPath) && new FileInfo(outPath).Length > 0)
                return new SkydiveTaskResult(true, $"Removed background with neural AI (rembg): {Path.GetFileName(outPath)}.", outPath);
        }
        catch { }
        return new SkydiveTaskResult(false, "rembg_unavailable");
    }

    public static async Task<(bool Ok, string Err)> RunFfmpegArgsAsync(string ffmpeg, IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        if (proc is null) return (false, "Could not launch ffmpeg.");
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromMinutes(2));
        var errTask = proc.StandardError.ReadToEndAsync(t.Token);
        var outTask = proc.StandardOutput.ReadToEndAsync(t.Token);
        await proc.WaitForExitAsync(t.Token);
        var err = await errTask;
        _ = await outTask;
        return proc.ExitCode == 0
            ? (true, "")
            : (false, err.Length > 200 ? err[^200..].Trim() : err.Trim());
    }

    public static async Task<SkydiveTaskResult> SaveAndOpenResearchNotesAsync(string topic, string markdownTable, CancellationToken ct)
    {
        Directory.CreateDirectory(NotesRoot);
        var slug = BlenderAutomation.Slugify(topic, "comparison");
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var mdPath = Path.Combine(NotesRoot, $"{slug}-{stamp}.md");
        var htmlPath = Path.Combine(NotesRoot, $"{slug}-{stamp}.html");

        var mdBody = $"# Research Comparison: {topic.Trim()}\n_Generated by NexPilot on {DateTime.Now:yyyy-MM-dd HH:mm}_\n\n{markdownTable.Trim()}\n";
        await File.WriteAllTextAsync(mdPath, mdBody, new UTF8Encoding(false), ct);

        var html = BuildStyledNotesHtml(topic.Trim(), markdownTable.Trim());
        await File.WriteAllTextAsync(htmlPath, html, new UTF8Encoding(false), ct);

        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{mdPath}\"") { UseShellExecute = true }); } catch { }
        try { Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true }); } catch { }

        return new SkydiveTaskResult(true, $"Saved comparison table for '{topic.Trim()}' in Notepad ({Path.GetFileName(mdPath)}) and opened styled table view.", htmlPath);
    }

    private static string BuildStyledNotesHtml(string title, string markdown)
    {
        var sb = new StringBuilder();
        var lines = markdown.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        bool inTable = false;
        bool wroteHeader = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('|') && line.EndsWith('|'))
            {
                if (Regex.IsMatch(line, @"^\|[\s:\-|]+\|$")) continue;
                var cells = line.Trim('|').Split('|').Select(c => System.Net.WebUtility.HtmlEncode(c.Trim())).ToList();
                if (!inTable)
                {
                    sb.AppendLine("<table>");
                    inTable = true;
                    wroteHeader = false;
                }
                if (!wroteHeader)
                {
                    sb.AppendLine("<thead><tr>" + string.Join("", cells.Select(c => $"<th>{c}</th>")) + "</tr></thead><tbody>");
                    wroteHeader = true;
                }
                else
                {
                    sb.AppendLine("<tr>" + string.Join("", cells.Select(c => $"<td>{c}</td>")) + "</tr>");
                }
            }
            else
            {
                if (inTable) { sb.AppendLine("</tbody></table>"); inTable = false; }
                if (!string.IsNullOrWhiteSpace(line))
                    sb.AppendLine($"<p>{System.Net.WebUtility.HtmlEncode(line)}</p>");
            }
        }
        if (inTable) sb.AppendLine("</tbody></table>");

        var encTitle = System.Net.WebUtility.HtmlEncode(title);
        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <title>{{encTitle}} — NexPilot Research</title>
            <style>
              body { font-family: "Segoe UI", system-ui, sans-serif; background: #0b1120; color: #e2e8f0; padding: 36px; max-width: 980px; margin: auto; }
              h1 { color: #38bdf8; margin-bottom: 6px; }
              .meta { color: #94a3b8; font-size: 13px; margin-bottom: 24px; }
              table { width: 100%; border-collapse: collapse; background: #111827; border-radius: 10px; overflow: hidden; margin: 18px 0; }
              th, td { padding: 12px 14px; border-bottom: 1px solid #1e293b; text-align: left; }
              th { background: #1e293b; color: #7dd3fc; font-weight: 600; }
              tr:hover td { background: #172033; }
              p { line-height: 1.55; color: #cbd5e1; }
            </style>
            </head>
            <body>
            <h1>{{encTitle}}</h1>
            <div class="meta">NexPilot Research Comparison &bull; {{DateTime.Now:yyyy-MM-dd HH:mm}}</div>
            {{sb}}
            </body>
            </html>
            """;
    }

    public static SkydiveTaskResult PrepareJobApply(string query)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CareerProfilePath)!);
        if (!File.Exists(CareerProfilePath))
        {
            var stub = JsonSerializer.Serialize(new
            {
                fullName = "",
                email = "",
                phone = "",
                preferredRole = query.Trim(),
                location = "Hyderabad / Remote",
                skills = "Add your skills here",
                resumePath = @"C:\Path\To\Your\Resume.pdf"
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(CareerProfilePath, stub, new UTF8Encoding(false));
        }

        var lower = (query ?? "").ToLowerInvariant();
        var cleanRole = Regex.Replace(query ?? "", @"(?i)\b(apply|jobs?|for|on|in|linkedin|naukri|indeed|find|search|please|auto)\b", " ").Trim();
        cleanRole = Regex.Replace(cleanRole, @"\s+", " ").Trim();
        if (string.IsNullOrWhiteSpace(cleanRole)) cleanRole = "software developer";

        var enc = Uri.EscapeDataString(cleanRole);
        string url = lower.Contains("naukri")
            ? $"https://www.naukri.com/{Uri.EscapeDataString(cleanRole.Replace(' ', '-').ToLowerInvariant())}-jobs"
            : lower.Contains("indeed")
                ? $"https://in.indeed.com/jobs?q={enc}"
                : $"https://www.linkedin.com/jobs/search/?keywords={enc}";

        var intro = $"Hi Hiring Team, I am applying for the {cleanRole} role. Please find my resume attached and let me know a convenient time to connect. Thank you!";
        TrySetClipboard(intro);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }

        return new SkydiveTaskResult(true,
            $"Opened job search for '{cleanRole}' and copied a ready application note to clipboard. Fill details from {Path.GetFileName(CareerProfilePath)} — NexPilot always stops before final Submit so you can review safely.",
            CareerProfilePath);
    }

    public static void TrySetClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var th = new Thread(() =>
            {
                try { System.Windows.Clipboard.SetText(text); } catch { }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            th.Join(500);
        }
        catch { }
    }

    private static void RevealFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }
}
