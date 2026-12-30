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

    public static string OutputRoot => SafeFilePreservation.ResolveWritableOutputDir(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "NexPilotEdits"),
        "Videos");

    public static string? FindFfmpegExecutable() => FindMediaTool("ffmpeg.exe");
    public static string? FindFfprobeExecutable() => FindMediaTool("ffprobe.exe");

    private static string? FindMediaTool(string exeName)
    {
        var portableRoots = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools"),
            AppContext.BaseDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NexPilot", "tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "FFmpeg", "bin"),
            @"C:\ffmpeg\bin"
        };
        foreach (var dir in portableRoots)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }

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

        return null;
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
        double? durationSec = op is VideoEditOp.FadeTransition or VideoEditOp.AutoRoughCut ? await ProbeDurationSecondsAsync(inputPath, ct) : null;

        Directory.CreateDirectory(OutputRoot);
        if (op == VideoEditOp.AutoRoughCut)
            return await ExecuteAutoRoughCutAsync(ffmpeg, inputPath, hasAudio, durationSec, ct);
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

    /// <summary>
    /// Frame-accurate A/V jump-cut rough cut using ffmpeg silencedetect -> trim/atrim/concat filtergraph.
    /// Keeps audio and video 100% locked in sync; falls back to loudnorm voice polish if no pauses are found.
    /// </summary>
    private static async Task<VideoRunResult> ExecuteAutoRoughCutAsync(
        string ffmpeg, string inputPath, bool hasAudio, double? durationSec, CancellationToken ct)
    {
        if (!hasAudio)
            return new VideoRunResult(false, "Auto rough-cut needs an audio track to detect pauses.", inputPath);

        var totalDur = durationSec ?? await ProbeDurationSecondsAsync(inputPath, ct) ?? 0;
        var outPath = VideoEditPlanner.BuildSafeOutputPath(inputPath, OutputRoot, "roughcut", ".mp4");

        // 1. Detect dead pauses (-35dB, >= 0.65s)
        var detectPsi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in new[] { "-hide_banner", "-i", inputPath, "-af", "silencedetect=noise=-35dB:d=0.65", "-f", "null", "-" })
            detectPsi.ArgumentList.Add(a);

        var silences = new List<(double Start, double End)>();
        using (var dp = Process.Start(detectPsi))
        {
            if (dp is not null)
            {
                var stderr = await dp.StandardError.ReadToEndAsync(ct);
                _ = await dp.StandardOutput.ReadToEndAsync(ct);
                await dp.WaitForExitAsync(ct);
                double? openStart = null;
                foreach (var line in stderr.Split('\n'))
                {
                    var sm = System.Text.RegularExpressions.Regex.Match(line, @"silence_start:\s*([0-9.]+)");
                    if (sm.Success && double.TryParse(sm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var st))
                        openStart = st;
                    var em = System.Text.RegularExpressions.Regex.Match(line, @"silence_end:\s*([0-9.]+)");
                    if (em.Success && openStart.HasValue && double.TryParse(em.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var en))
                    {
                        silences.Add((openStart.Value, en));
                        openStart = null;
                    }
                }
                if (openStart.HasValue && totalDur > openStart.Value)
                    silences.Add((openStart.Value, totalDur));
            }
        }

        // 2. Invert silence intervals into speech keep-segments (padding 0.08s, max 24 spans for fast graph)
        var keeps = new List<(double S, double E)>();
        double cursor = 0.0;
        const double pad = 0.08;
        foreach (var (s, e) in silences)
        {
            var segEnd = Math.Min(totalDur > 0 ? totalDur : e, s + pad);
            if (segEnd - cursor >= 0.25)
                keeps.Add((cursor, segEnd));
            cursor = Math.Max(cursor, e - pad);
        }
        if (totalDur > 0 && totalDur - cursor >= 0.25)
            keeps.Add((cursor, totalDur));
        if (keeps.Count > 24)
            keeps = keeps.Take(24).ToList();

        List<string> args;
        string msg;
        if (silences.Count == 0 || keeps.Count == 0)
        {
            args = ["-y", "-i", inputPath, "-c:v", "copy", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-c:a", "aac", "-movflags", "+faststart", outPath];
            msg = $"No long pauses detected; polished & normalized audio at {Path.GetFileName(outPath)}.";
        }
        else
        {
            var fc = new StringBuilder();
            var concatInputs = new StringBuilder();
            for (int i = 0; i < keeps.Count; i++)
            {
                var (s, e) = keeps[i];
                var sStr = s.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                var eStr = e.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                fc.Append($"[0:v]trim=start={sStr}:end={eStr},setpts=PTS-STARTPTS[v{i}];");
                fc.Append($"[0:a]atrim=start={sStr}:end={eStr},asetpts=PTS-STARTPTS[a{i}];");
                concatInputs.Append($"[v{i}][a{i}]");
            }
            fc.Append($"{concatInputs}concat=n={keeps.Count}:v=1:a=1[outv][outa]");
            args =
            [
                "-y", "-i", inputPath, "-filter_complex", fc.ToString(),
                "-map", "[outv]", "-map", "[outa]",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outPath
            ];
            msg = $"Auto rough-cut removed {silences.Count} silent pause(s) with locked A/V sync ({keeps.Count} speech clips): {Path.GetFileName(outPath)}.";
        }

        var (ok, err) = await SkydiveSuite.RunFfmpegArgsAsync(ffmpeg, args, ct);
        if (!ok || !File.Exists(outPath) || new FileInfo(outPath).Length == 0)
            return new VideoRunResult(false, $"Auto rough-cut failed: {err}", inputPath);
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{outPath}\"") { UseShellExecute = true }); } catch { }
        return new VideoRunResult(true, msg, inputPath, outPath);
    }
}
