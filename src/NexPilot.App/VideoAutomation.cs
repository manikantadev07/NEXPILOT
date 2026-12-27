using System.Diagnostics;
using System.IO;
using System.Text;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record VideoRunResult(bool Ok, string Message, string? InputPath = null, string? OutputPath = null);

/// <summary>
/// Fast local ffmpeg 9.1 video editor (V17.4).
/// Strictly non-destructive (outputs under Videos\NexPilotEdits\), ArgumentList-safe (zero shell injection).
/// </summary>
public static class VideoAutomation
{
    private static readonly string[] VideoExts = [".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v"];
    private static readonly string[] AudioExts = [".mp3", ".wav", ".m4a", ".aac", ".ogg", ".flac"];
    private static readonly string[] ImageExts = [".png", ".jpg", ".jpeg", ".webp"];

    public static string OutputRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        "NexPilotEdits");

    public static string? FindFfmpegExecutable() => FindMediaTool("ffmpeg.exe");
    public static string? FindFfprobeExecutable() => FindMediaTool("ffprobe.exe");

    private static string? FindMediaTool(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }

        // Check WinGet package directory (e.g. Gyan.FFmpeg)
        var wingetRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetRoot))
        {
            try
            {
                foreach (var pkg in Directory.GetDirectories(wingetRoot, "*FFmpeg*"))
                {
                    foreach (var match in Directory.EnumerateFiles(pkg, exeName, SearchOption.AllDirectories).Take(4))
                        return match;
                }
            }
            catch { }
        }

        var fallback = Path.Combine(@"C:\ffmpeg\bin", exeName);
        return File.Exists(fallback) ? fallback : null;
    }

    public static string? FindLatestLocalVideo(string? nameHint = null) =>
        FindLatestMedia(
            [
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            ],
            VideoExts,
            nameHint,
            excludeDirName: "NexPilotEdits");

    public static string? FindLatestLocalAudio(string? nameHint = null) =>
        FindLatestMedia(
            [
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
            ],
            AudioExts,
            nameHint,
            excludeDirName: null);

    public static string? FindLatestLocalImage(string? nameHint = null) =>
        FindLatestMedia(
            [
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            ],
            ImageExts,
            nameHint,
            excludeDirName: null);

    public static async Task<double?> ProbeDurationSecondsAsync(string inputPath, CancellationToken ct)
    {
        var ffprobe = FindFfprobeExecutable();
        if (ffprobe is null) return null;
        try
        {
            var psi = new ProcessStartInfo(ffprobe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-show_entries");
            psi.ArgumentList.Add("format=duration");
            psi.ArgumentList.Add("-of");
            psi.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
            psi.ArgumentList.Add(inputPath);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var txt = (await p.StandardOutput.ReadToEndAsync(ct)).Trim();
            await p.WaitForExitAsync(ct);
            return double.TryParse(txt, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec) && sec > 0
                ? sec
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? FindLatestMedia(string[] dirs, string[] exts, string? nameHint, string? excludeDirName)
    {
        var files = new List<FileInfo>();
        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var path in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly).Take(300))
                {
                    if (exts.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                        files.Add(new FileInfo(path));
                }
                foreach (var sub in Directory.GetDirectories(dir).Take(20))
                {
                    if (excludeDirName is not null && Path.GetFileName(sub).Equals(excludeDirName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    foreach (var path in Directory.EnumerateFiles(sub, "*.*", SearchOption.TopDirectoryOnly).Take(100))
                    {
                        if (exts.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                            files.Add(new FileInfo(path));
                    }
                }
            }
            catch { }
        }
        if (files.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(nameHint))
        {
            var needle = nameHint.Trim();
            var matched = files.Where(f => f.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            if (matched is not null) return matched.FullName;
        }
        return files.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    public static async Task<bool> HasAudioStreamAsync(string inputPath, CancellationToken ct)
    {
        var ffprobe = FindFfprobeExecutable();
        if (ffprobe is null) return true; // optimistic default
        try
        {
            var psi = new ProcessStartInfo(ffprobe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-select_streams");
            psi.ArgumentList.Add("a");
            psi.ArgumentList.Add("-show_entries");
            psi.ArgumentList.Add("stream=codec_type");
            psi.ArgumentList.Add("-of");
            psi.ArgumentList.Add("csv=p=0");
            psi.ArgumentList.Add(inputPath);
            using var p = Process.Start(psi);
            if (p is null) return true;
            var output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return output.Contains("audio", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    public static async Task<VideoRunResult> ExecuteAsync(string instruction, string? fileHint, CancellationToken ct)
    {
        var ffmpeg = FindFfmpegExecutable();
        if (ffmpeg is null)
            return new VideoRunResult(false, "FFmpeg is not installed on this PC. Install via: winget install --id Gyan.FFmpeg --exact");

        var inputPath = FindLatestLocalVideo(fileHint);
        if (inputPath is null)
            return new VideoRunResult(false, "No local video file (.mp4/.mov/.mkv/.webm) was found in Videos, Downloads, or Desktop.");

        var op = VideoEditPlanner.DetectOperation(instruction);
        string? audioPath = op == VideoEditOp.AddAudio ? FindLatestLocalAudio(null) : null;
        string? imagePath = op is VideoEditOp.LogoOverlay or VideoEditOp.ChromaKeyBg ? FindLatestLocalImage(op == VideoEditOp.LogoOverlay ? "logo" : null) : null;
        bool hasAudio = await HasAudioStreamAsync(inputPath, ct);
        double? durationSec = op == VideoEditOp.FadeTransition ? await ProbeDurationSecondsAsync(inputPath, ct) : null;

        Directory.CreateDirectory(OutputRoot);
        string? tempCaptionFile = null;
        if (op == VideoEditOp.TextOverlay)
        {
            tempCaptionFile = Path.Combine(Path.GetTempPath(), $"nexpilot-cap-{Guid.NewGuid():N}.txt");
            var preview = VideoEditPlanner.BuildPlan(instruction, inputPath, OutputRoot, audioPath, hasAudio, tempCaptionFile, imagePath, durationSec);
            await File.WriteAllTextAsync(tempCaptionFile, preview.CaptionText ?? "NexPilot", new UTF8Encoding(false), ct);
        }

        try
        {
            var plan = VideoEditPlanner.BuildPlan(instruction, inputPath, OutputRoot, audioPath, hasAudio, tempCaptionFile, imagePath, durationSec);
            if (!plan.Ok)
                return new VideoRunResult(false, plan.Error ?? "Could not plan video edit.", inputPath);

            var psi = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in plan.FfmpegArgs)
                psi.ArgumentList.Add(arg);

            var sw = Stopwatch.StartNew();
            using var proc = Process.Start(psi);
            if (proc is null)
                return new VideoRunResult(false, "Could not launch ffmpeg.", inputPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var err = await errTask;
            _ = await outTask;
            sw.Stop();

            AppLogger.Info("Video", $"op={plan.Op} exit={proc.ExitCode} ms={sw.ElapsedMilliseconds} out={Path.GetFileName(plan.OutputPath)}");

            if (proc.ExitCode != 0 || !File.Exists(plan.OutputPath) || new FileInfo(plan.OutputPath).Length == 0)
            {
                var tail = err.Length > 180 ? err[^180..].Trim() : err.Trim();
                AppLogger.Warn("Video", $"ffmpeg failed: {tail}");
                return new VideoRunResult(false, $"FFmpeg failed ({proc.ExitCode}). {tail}", inputPath);
            }

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{plan.OutputPath}\"") { UseShellExecute = true });
            }
            catch { }

            return new VideoRunResult(true, plan.Summary, inputPath, plan.OutputPath);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Video", $"Video edit exception: {ex.Message}");
            return new VideoRunResult(false, $"Video edit error: {ex.Message}", inputPath);
        }
        finally
        {
            if (tempCaptionFile is not null)
            {
                try { File.Delete(tempCaptionFile); } catch { }
            }
        }
    }
}
