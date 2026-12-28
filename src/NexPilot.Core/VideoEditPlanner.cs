using System.Globalization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

public enum VideoEditOp
{
    Unknown,
    Trim,
    VerticalShort,
    Mute,
    ExtractAudio,
    ExtractThumbnail,
    Speed,
    Compress,
    AddAudio,
    TextOverlay,
    FadeTransition,
    LogoOverlay,
    ChromaKeyBg,
    AudioSync,
    AutoRoughCut
}

public sealed record VideoEditPlan(
    bool Ok,
    VideoEditOp Op,
    string InputPath,
    string OutputPath,
    IReadOnlyList<string> FfmpegArgs,
    string Summary,
    string? Error = null,
    string? CaptionText = null
);

/// <summary>
/// Pure, shell-free ffmpeg argument planner (V17.4).
/// Enforces non-destructive output paths (never overwrites source video) and ArgumentList-safe tokens.
/// </summary>
public static class VideoEditPlanner
{
    public static double? ParseTimestampSeconds(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var clean = token.Trim().ToLowerInvariant().TrimEnd('s', '.');
        if (clean.Contains(':'))
        {
            var parts = clean.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 2 or 3 && parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                if (parts.Length == 2)
                {
                    var m = double.Parse(parts[0], CultureInfo.InvariantCulture);
                    var s = double.Parse(parts[1], CultureInfo.InvariantCulture);
                    if (m >= 0 && s >= 0) return m * 60 + s;
                }
                else
                {
                    var h = double.Parse(parts[0], CultureInfo.InvariantCulture);
                    var m = double.Parse(parts[1], CultureInfo.InvariantCulture);
                    var s = double.Parse(parts[2], CultureInfo.InvariantCulture);
                    if (h >= 0 && m >= 0 && s >= 0) return h * 3600 + m * 60 + s;
                }
            }
            return null;
        }
        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && sec >= 0
            ? sec
            : null;
    }

    public static string FormatTimestamp(double seconds)
    {
        var clamped = Math.Max(0, seconds);
        var ts = TimeSpan.FromSeconds(clamped);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}.{(int)Math.Round(ts.Milliseconds / 100.0) % 10}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds:D3}";
    }

    public static string BuildSafeOutputPath(string inputPath, string outputDir, string suffix, string extension)
    {
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var cleanBase = Regex.Replace(baseName, @"[^a-zA-Z0-9_-]+", "-").Trim('-');
        if (string.IsNullOrEmpty(cleanBase)) cleanBase = "video";
        if (cleanBase.Length > 40) cleanBase = cleanBase[..40].Trim('-');

        var ext = extension.StartsWith('.') ? extension : "." + extension;
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var candidate = Path.Combine(outputDir, $"{cleanBase}-{suffix}-{stamp}{ext}");
        if (string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(inputPath), StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(outputDir, $"{cleanBase}-{suffix}-copy-{stamp}{ext}");
        }
        return candidate;
    }

    public static string BuildAtempoChain(double speed)
    {
        var clamped = Math.Clamp(speed, 0.5, 4.0);
        if (clamped > 2.0)
        {
            var half = Math.Sqrt(clamped);
            return string.Create(CultureInfo.InvariantCulture, $"atempo={half:0.##},atempo={half:0.##}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"atempo={clamped:0.##}");
    }

    public static VideoEditOp DetectOperation(string? instruction)
    {
        var p = (instruction ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(p)) return VideoEditOp.Unknown;

        if (Regex.IsMatch(p, @"\b(thumbnail|poster|cover\s+frame|screenshot|frame)\b") ||
            p.Contains("థంబ్ నెయిల్") || p.Contains("థంబ్‌నెయిల్") || p.Contains("థంబ్నెయిల్"))
            return VideoEditOp.ExtractThumbnail;

        if (Regex.IsMatch(p, @"\b(extract\s+audio|to\s+mp3|save\s+audio|rip\s+audio|mp3)\b") ||
            p.Contains("ఆడియో ఎక్స్‌ట్రాక్ట్") || p.Contains("ఆడియో ఎక్స్ట్రాక్ట్") || p.Contains("ఎంపీ3"))
            return VideoEditOp.ExtractAudio;

        if (Regex.IsMatch(p, @"\b(mute|remove\s+audio|strip\s+audio|no\s+audio|silent)\b") ||
            p.Contains("ఆడియో తీసే") || p.Contains("మ్యూట్"))
            return VideoEditOp.Mute;

        if (Regex.IsMatch(p, @"\b(vertical|9:16|short|reel|shorts|reels|portrait)\b") ||
            p.Contains("షార్ట్") || p.Contains("రీల్") || p.Contains("వర్టికల్"))
            return VideoEditOp.VerticalShort;

        if (Regex.IsMatch(p, @"\b(compress|shrink|reduce\s+size|smaller|optimize)\b") ||
            p.Contains("కంప్రెస్") || p.Contains("సైజ్ తగ్గించు"))
            return VideoEditOp.Compress;

        if (Regex.IsMatch(p, @"\b(speed|faster|slower|slow\s*mo|slow\s+motion|\d+(?:\.\d+)?x)\b") ||
            p.Contains("స్పీడ్") || p.Contains("స్లో మోషన్") || p.Contains("ఫాస్ట్"))
            return VideoEditOp.Speed;

        if (Regex.IsMatch(p, @"\b(green\s+screen|chroma\s*key|remove\s+background|replace\s+background)\b") ||
            p.Contains("బ్యాక్‌గ్రౌండ్") || p.Contains("బ్యాక్గ్రౌండ్"))
            return VideoEditOp.ChromaKeyBg;

        if (Regex.IsMatch(p, @"\b(add\s+(?:logo|watermark|image)|logo\s+overlay)\b") ||
            p.Contains("లోగో యాడ్") || p.Contains("లోగో పెట్టు") || p.Contains("లోగో"))
            return VideoEditOp.LogoOverlay;

        if (Regex.IsMatch(p, @"\b(transition|fade\s+in|fade\s+out|fade)\b") ||
            p.Contains("ట్రాన్సిషన్") || p.Contains("ఫేడ్"))
            return VideoEditOp.FadeTransition;

        if (Regex.IsMatch(p, @"\b(add\s+(?:music|audio|bgm|sound|sfx|voice\s*over|voiceover)|background\s+music)\b") ||
            p.Contains("మ్యూజిక్ యాడ్") || p.Contains("సౌండ్ ఎఫెక్ట్ యాడ్") || p.Contains("ఆడియో యాడ్") ||
            p.Contains("వాయిస్ ఓవర్"))
            return VideoEditOp.AddAudio;

        if (Regex.IsMatch(p, @"\b(add\s+(?:text|caption|title|watermark)|overlay\s+text|caption)\b") ||
            p.Contains("టెక్స్ట్ యాడ్") || p.Contains("క్యాప్షన్"))
            return VideoEditOp.TextOverlay;

        if (Regex.IsMatch(p, @"\b(remove\s+silence|cut\s+silence|jump\s*cut|rough\s*cut|auto\s+cut|trim\s+pauses?|remove\s+pauses?)\b") ||
            p.Contains("సైలెన్స్ తీసే") || p.Contains("రఫ్ కట్") || p.Contains("పాజ్‌లు తీసే"))
            return VideoEditOp.AutoRoughCut;

        if (Regex.IsMatch(p, @"\b(sync\s+audio|audio\s+sync|normalize\s+audio|fix\s+audio|level\s+audio|loudness|boost\s+voice)\b") ||
            p.Contains("ఆడియో సింక్") || p.Contains("వాయిస్ నార్మలైజ్"))
            return VideoEditOp.AudioSync;

        if (Regex.IsMatch(p, @"\b(trim|cut|clip|split|crop\s+time)\b") ||
            p.Contains("కట్") || p.Contains("ట్రిమ్") || p.Contains("క్లిప్"))
            return VideoEditOp.Trim;

        return VideoEditOp.Unknown;
    }

    public static VideoEditPlan BuildPlan(
        string instruction,
        string inputPath,
        string outputDir,
        string? audioPath = null,
        bool inputHasAudio = true,
        string? captionFilePath = null,
        string? overlayImagePath = null,
        double? durationSeconds = null)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
            return new VideoEditPlan(false, VideoEditOp.Unknown, "", "", [], "", "Input video path is required.");

        var op = DetectOperation(instruction);
        var raw = instruction.Trim();
        var lower = raw.ToLowerInvariant();

        switch (op)
        {
            case VideoEditOp.Mute:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "muted", ".mp4");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    ["-y", "-i", inputPath, "-c:v", "copy", "-an", outPath],
                    $"Muted video saved to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.ExtractAudio:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "audio", ".mp3");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    ["-y", "-i", inputPath, "-vn", "-c:a", "libmp3lame", "-q:a", "2", outPath],
                    $"Extracted MP3 audio to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.ExtractThumbnail:
            {
                var atMatch = Regex.Match(lower, @"(?:at|@|from)\s+(\d+:\d+(?::\d+)?|\d+(?:\.\d+)?s?)", RegexOptions.IgnoreCase);
                double sec = atMatch.Success ? (ParseTimestampSeconds(atMatch.Groups[1].Value) ?? 1.0) : 1.0;
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "thumb", ".png");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    ["-y", "-ss", FormatTimestamp(sec), "-i", inputPath, "-frames:v", "1", "-q:v", "2", outPath],
                    $"Saved thumbnail frame at {FormatTimestamp(sec)} to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.VerticalShort:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "short-9x16", ".mp4");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    [
                        "-y", "-i", inputPath,
                        "-vf", "scale=1080:1920:force_original_aspect_ratio=increase,crop=1080:1920,setsar=1",
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                        "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart",
                        outPath
                    ],
                    $"Converted to 9:16 vertical short (1080x1920): {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.Compress:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "compressed", ".mp4");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    [
                        "-y", "-i", inputPath,
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "28",
                        "-c:a", "aac", "-b:a", "112k", "-movflags", "+faststart",
                        outPath
                    ],
                    $"Compressed video saved to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.Speed:
            {
                double factor = 2.0;
                var m = Regex.Match(lower, @"(\d+(?:\.\d+)?)\s*x", RegexOptions.IgnoreCase);
                if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                    factor = Math.Clamp(parsed, 0.5, 4.0);
                else if (lower.Contains("slow") || lower.Contains("స్లో"))
                    factor = 0.5;
                else if (lower.Contains("1.5"))
                    factor = 1.5;

                var outPath = BuildSafeOutputPath(inputPath, outputDir, string.Create(CultureInfo.InvariantCulture, $"speed-{factor:0.#}x"), ".mp4");
                var pts = string.Create(CultureInfo.InvariantCulture, $"setpts=PTS/{factor:0.##}");
                var args = new List<string> { "-y", "-i", inputPath, "-vf", pts };
                if (inputHasAudio)
                {
                    args.Add("-af");
                    args.Add(BuildAtempoChain(factor));
                    args.Add("-c:a");
                    args.Add("aac");
                }
                else
                {
                    args.Add("-an");
                }
                args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-movflags", "+faststart", outPath]);
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    string.Create(CultureInfo.InvariantCulture, $"Changed video speed to {factor:0.##}x: {Path.GetFileName(outPath)}."));
            }

            case VideoEditOp.Trim:
            {
                double start = 0;
                double end = 0;
                bool hasEnd = false;

                var range = Regex.Match(lower, @"(?:from\s+)?(\d+:\d+(?::\d+)?|\d+(?:\.\d+)?s?)\s*(?:to|నుండి|నుంచి|-)\s*(\d+:\d+(?::\d+)?|\d+(?:\.\d+)?s?)", RegexOptions.IgnoreCase);
                var firstN = Regex.Match(lower, @"(?:first|మొదటి)\s+(\d+(?:\.\d+)?)\s*(?:sec|secs|seconds|సెకన్|సెకన్లు|s)?", RegexOptions.IgnoreCase);
                if (range.Success)
                {
                    start = ParseTimestampSeconds(range.Groups[1].Value) ?? 0;
                    var eVal = ParseTimestampSeconds(range.Groups[2].Value);
                    if (eVal.HasValue && eVal.Value > start)
                    {
                        end = eVal.Value;
                        hasEnd = true;
                    }
                }
                else if (firstN.Success && double.TryParse(firstN.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dur) && dur > 0)
                {
                    start = 0;
                    end = dur;
                    hasEnd = true;
                }
                else
                {
                    // Safe default clip: first 15 seconds if user just says "trim/cut video"
                    start = 0;
                    end = 15;
                    hasEnd = true;
                }

                if (!hasEnd || end <= start)
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "End time must be greater than start time.");

                var outPath = BuildSafeOutputPath(inputPath, outputDir, "trimmed", ".mp4");
                var args = new List<string> { "-y", "-ss", FormatTimestamp(start), "-to", FormatTimestamp(end), "-i", inputPath,
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-c:a", "aac", "-movflags", "+faststart", outPath };
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    $"Trimmed clip ({FormatTimestamp(start)} to {FormatTimestamp(end)}) saved to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.AddAudio:
            {
                if (string.IsNullOrWhiteSpace(audioPath))
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "No audio/music/voiceover file found in Music, Downloads, or Videos.");

                bool isVoiceover = lower.Contains("voiceover") || lower.Contains("voice over") || lower.Contains("వాయిస్ ఓవర్");
                var vol = isVoiceover ? "0.95" : "0.32";
                var tag = isVoiceover ? "with-voiceover" : "with-audio";
                var outPath = BuildSafeOutputPath(inputPath, outputDir, tag, ".mp4");
                var args = inputHasAudio
                    ? new[]
                    {
                        "-y", "-i", inputPath, "-stream_loop", isVoiceover ? "0" : "-1", "-i", audioPath,
                        "-filter_complex", $"[1:a]volume={vol}[bg];[0:a][bg]amix=inputs=2:duration=first:dropout_transition=2[aout]",
                        "-map", "0:v", "-map", "[aout]",
                        "-c:v", "copy", "-c:a", "aac", "-b:a", "160k", "-shortest", "-movflags", "+faststart", outPath
                    }
                    : new[]
                    {
                        "-y", "-i", inputPath, "-stream_loop", isVoiceover ? "0" : "-1", "-i", audioPath,
                        "-map", "0:v", "-map", "1:a",
                        "-c:v", "copy", "-c:a", "aac", "-b:a", "160k", "-shortest", "-movflags", "+faststart", outPath
                    };
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    $"Mixed {(isVoiceover ? "voiceover" : "audio")} '{Path.GetFileName(audioPath)}' into {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.FadeTransition:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "fade", ".mp4");
                double dur = durationSeconds.HasValue && durationSeconds.Value > 1.6 ? durationSeconds.Value : 0;
                double fadeOutStart = dur > 0 ? Math.Max(0.2, dur - 0.8) : 0;
                var vf = dur > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"fade=t=in:st=0:d=0.6,fade=t=out:st={fadeOutStart:0.##}:d=0.8")
                    : "fade=t=in:st=0:d=0.7";
                var args = new List<string> { "-y", "-i", inputPath, "-vf", vf };
                if (inputHasAudio)
                {
                    var af = dur > 0
                        ? string.Create(CultureInfo.InvariantCulture, $"afade=t=in:st=0:d=0.6,afade=t=out:st={fadeOutStart:0.##}:d=0.8")
                        : "afade=t=in:st=0:d=0.7";
                    args.Add("-af");
                    args.Add(af);
                    args.Add("-c:a");
                    args.Add("aac");
                }
                else
                {
                    args.Add("-an");
                }
                args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-movflags", "+faststart", outPath]);
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    $"Applied smooth fade transition to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.LogoOverlay:
            {
                if (string.IsNullOrWhiteSpace(overlayImagePath))
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "No PNG/JPG logo image found in Pictures, Downloads, or Documents.");

                var outPath = BuildSafeOutputPath(inputPath, outputDir, "logo", ".mp4");
                var args = new[]
                {
                    "-y", "-i", inputPath, "-i", overlayImagePath,
                    "-filter_complex", "[1:v]scale=140:-1[lg];[0:v][lg]overlay=W-w-28:28",
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                    "-c:a", "copy", "-movflags", "+faststart", outPath
                };
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    $"Added logo '{Path.GetFileName(overlayImagePath)}' to top-right corner: {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.ChromaKeyBg:
            {
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "chromakey", ".mp4");
                if (!string.IsNullOrWhiteSpace(overlayImagePath))
                {
                    var args = new[]
                    {
                        "-y", "-i", inputPath, "-loop", "1", "-i", overlayImagePath,
                        "-filter_complex", "[1:v][0:v]scale2ref[bg][fg];[fg]chromakey=0x00FF00:0.18:0.08[ck];[bg][ck]overlay=shortest=1",
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                        "-c:a", "copy", "-shortest", "-movflags", "+faststart", outPath
                    };
                    return new VideoEditPlan(true, op, inputPath, outPath, args,
                        $"Replaced green-screen background using '{Path.GetFileName(overlayImagePath)}': {Path.GetFileName(outPath)}.");
                }
                else
                {
                    var args = new[]
                    {
                        "-y", "-i", inputPath,
                        "-filter_complex", "[0:v]chromakey=0x00FF00:0.18:0.08[ck];color=c=#0F172A:s=1280x720[bg];[bg][ck]overlay=shortest=1:x=(W-w)/2:y=(H-h)/2",
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                        "-c:a", "copy", "-shortest", "-movflags", "+faststart", outPath
                    };
                    return new VideoEditPlan(true, op, inputPath, outPath, args,
                        $"Applied green-screen chroma key onto studio backdrop (#0F172A): {Path.GetFileName(outPath)}.");
                }
            }

            case VideoEditOp.AudioSync:
            {
                if (!inputHasAudio)
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "This video has no audio track to sync or normalize.");
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "audiosync", ".mp4");
                var args = new List<string> { "-y" };
                var offMatch = Regex.Match(lower, @"(-?\d+(?:\.\d+)?)\s*(ms|s|sec)?\s*(?:offset|delay|shift)?");
                if (lower.Contains("offset") || lower.Contains("delay") || lower.Contains("shift"))
                {
                    if (offMatch.Success && double.TryParse(offMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                    {
                        var sec = offMatch.Groups[2].Value == "ms" ? num / 1000.0 : num;
                        if (Math.Abs(sec) > 0.001 && Math.Abs(sec) <= 30.0)
                        {
                            args.Add("-itsoffset");
                            args.Add(string.Create(CultureInfo.InvariantCulture, $"{sec:0.###}"));
                        }
                    }
                }
                args.AddRange(["-i", inputPath, "-c:v", "copy", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outPath]);
                return new VideoEditPlan(true, op, inputPath, outPath, args,
                    $"Synced and broadcast-normalized audio (-16 LUFS) to {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.AutoRoughCut:
            {
                if (!inputHasAudio)
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "Auto rough-cut needs an audio track to detect pauses.");
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "roughcut", ".mp4");
                return new VideoEditPlan(true, op, inputPath, outPath,
                    ["-y", "-i", inputPath, "-af", "silenceremove=start_periods=1:start_silence=0.35:start_threshold=-38dB:stop_periods=-1:stop_duration=0.65:stop_threshold=-38dB", "-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-c:a", "aac", "-movflags", "+faststart", outPath],
                    $"Created auto rough-cut (dead pauses removed) at {Path.GetFileName(outPath)}.");
            }

            case VideoEditOp.TextOverlay:
            {
                var q = Regex.Match(raw, "[\"']([^\"']{1,100})[\"']");
                var caption = q.Success ? q.Groups[1].Value.Trim() : "NexPilot";
                if (string.IsNullOrWhiteSpace(captionFilePath))
                    return new VideoEditPlan(false, op, inputPath, "", [], "", "Caption temp file is required.", caption);

                var escapedPath = captionFilePath.Replace("\\", "/").Replace(":", "\\:");
                var outPath = BuildSafeOutputPath(inputPath, outputDir, "captioned", ".mp4");
                var vf = $"drawtext=textfile='{escapedPath}':fontcolor=white:fontsize=46:box=1:boxcolor=black@0.55:boxborderw=14:x=(w-text_w)/2:y=h-text_h-64";
                return new VideoEditPlan(true, op, inputPath, outPath,
                    [
                        "-y", "-i", inputPath, "-vf", vf,
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "21",
                        "-c:a", "copy", "-movflags", "+faststart", outPath
                    ],
                    $"Added caption '{caption}' to {Path.GetFileName(outPath)}.",
                    CaptionText: caption);
            }

            default:
                return new VideoEditPlan(false, VideoEditOp.Unknown, inputPath, "", [], "",
                    "Specify an edit: trim (0:05 to 0:20), vertical 9:16 short, mute, extract audio mp3, thumbnail, speed 2x, compress, add music, or add text \"...\".");
        }
    }
}
