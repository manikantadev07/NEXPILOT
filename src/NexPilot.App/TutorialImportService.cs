using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record TutorialImportResult(
    bool Ok,
    string Message,
    BlenderTutorialSource? Source = null
);

/// <summary>
/// API-key-free importer for long Blender tutorials into NexPilot's local RAG knowledge base.
/// - Local mode: imports .srt, .vtt, .txt, .md, and transcribes local .mp4/.wav/.mp3 via FFmpeg + offline whisper-cli.exe.
/// - Standard mode: ALSO imports public captions/transcripts from a user-supplied YouTube URL
///   (uses installed yt-dlp --skip-download for subtitles OR public caption XML; never rips video streams or bypasses blocks!).
/// </summary>
public static class TutorialImportService
{
    public static async Task<TutorialImportResult> ImportLocalFileAsync(
        string filePath,
        BlenderKnowledgeStore store,
        string? modelsRoot = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new TutorialImportResult(false, $"Tutorial file not found: {filePath}");

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var title = Path.GetFileNameWithoutExtension(filePath);

        if (ext is ".srt" or ".vtt" or ".txt" or ".md")
        {
            var raw = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct);
            bool isSubs = ext is ".srt" or ".vtt";
            var src = store.ImportTranscript(title, isSubs ? "local_srt" : "local_text", Path.GetFullPath(filePath), raw, isSubs);
            return new TutorialImportResult(true, $"Imported '{src.Title}' ({src.ChunkCount} searchable steps) locally — zero API key!", src);
        }

        if (ext is ".mp4" or ".mkv" or ".mov" or ".webm" or ".wav" or ".mp3" or ".m4a")
        {
            var ffmpeg = VideoAutomation.FindFfmpegExecutable();
            if (ffmpeg is null)
                return new TutorialImportResult(false, "FFmpeg is required to extract audio from tutorial video. Or import its .srt/.txt transcript directly.");

            var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
            if (OfflineSpeechEngine.FindWhisperExecutable(root) is null || OfflineSpeechEngine.FindMultilingualModelPath(root) is null)
                return new TutorialImportResult(false, "To transcribe local video audio offline, install whisper-cli.exe + ggml-small.bin (or drop its .srt / .txt captions file instead).");

            var tmpWav = Path.Combine(Path.GetTempPath(), $"np-tut-{Guid.NewGuid():N}.wav");
            try
            {
                var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                foreach (var a in new[] { "-y", "-i", filePath, "-vn", "-ac", "1", "-ar", "16000", "-f", "wav", tmpWav })
                    psi.ArgumentList.Add(a);
                using var p = Process.Start(psi);
                if (p is null) return new TutorialImportResult(false, "Could not start FFmpeg audio extraction.");
                _ = await p.StandardError.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
                if (!File.Exists(tmpWav)) return new TutorialImportResult(false, "Could not extract audio track from tutorial video.");

                var wavBytes = await File.ReadAllBytesAsync(tmpWav, ct);
                var pcm = wavBytes.Length > 44 ? wavBytes[44..] : wavBytes;
                using var stt = new OfflineSpeechEngine();
                var res = await stt.TranscribePcm16Async(pcm, "auto", root, ct);
                if (!res.Ok || string.IsNullOrWhiteSpace(res.Transcript))
                    return new TutorialImportResult(false, res.Error ?? "Offline transcription produced no text.");

                var src = store.ImportTranscript(title, "local_media_whisper", Path.GetFullPath(filePath), res.Transcript, isSrtOrVtt: false, res.DetectedLanguage);
                return new TutorialImportResult(true, $"Transcribed & saved '{src.Title}' ({src.ChunkCount} steps) offline!", src);
            }
            finally
            {
                try { if (File.Exists(tmpWav)) File.Delete(tmpWav); } catch { }
            }
        }

        return new TutorialImportResult(false, $"Unsupported format '{ext}'. Use .srt, .vtt, .txt, .md, or local .mp4/.wav/.mp3.");
    }

#if !NEXPILOT_LOCAL_ONLY
    public static async Task<TutorialImportResult> ImportYouTubeCaptionsAsync(
        string youtubeUrl,
        BlenderKnowledgeStore store,
        CancellationToken ct = default)
    {
        var videoId = BlenderKnowledgeStore.ExtractYouTubeVideoId(youtubeUrl);
        if (videoId is null)
            return new TutorialImportResult(false, "Please paste a valid YouTube video URL (e.g. https://youtu.be/... or youtube.com/watch?v=...).");

        // 1. Prefer user's installed yt-dlp (subtitle-only: --skip-download!)
        var ytdlp = FindYtDlpExecutable();
        if (ytdlp is not null)
        {
            var tmpDir = Path.Combine(Path.GetTempPath(), $"np-yt-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var psi = new ProcessStartInfo(ytdlp)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                foreach (var a in new[]
                         {
                             "--skip-download", "--write-subs", "--write-auto-subs",
                             "--sub-langs", "te,en,hi,en-orig", "--sub-format", "vtt/srt",
                             "--print", "after_move:%(title)s",
                             "-o", Path.Combine(tmpDir, "tut.%(ext)s"),
                             $"https://www.youtube.com/watch?v={videoId}"
                         })
                    psi.ArgumentList.Add(a);

                using var p = Process.Start(psi);
                if (p is not null)
                {
                    var stdout = (await p.StandardOutput.ReadToEndAsync(ct)).Trim();
                    _ = await p.StandardError.ReadToEndAsync(ct);
                    await p.WaitForExitAsync(ct);
                    var vtt = Directory.GetFiles(tmpDir, "*.vtt").Concat(Directory.GetFiles(tmpDir, "*.srt")).FirstOrDefault();
                    if (vtt is not null)
                    {
                        var titleLine = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"YouTube {videoId}";
                        var raw = await File.ReadAllTextAsync(vtt, Encoding.UTF8, ct);
                        var src = store.ImportTranscript(titleLine, "youtube_captions", $"https://www.youtube.com/watch?v={videoId}", raw, isSrtOrVtt: true);
                        return new TutorialImportResult(true, $"Imported YouTube captions '{src.Title}' ({src.ChunkCount} steps) locally — zero API key!", src);
                    }
                }
            }
            catch { }
            finally
            {
                try { Directory.Delete(tmpDir, recursive: true); } catch { }
            }
        }

        // 2. Fallback: fetch publicly advertised caption track XML from watch page (zero API key, zero video ripping)
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(14) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NexPilot/18.4");
            var html = await http.GetStringAsync($"https://www.youtube.com/watch?v={videoId}", ct);

            var titleMatch = Regex.Match(html, @"<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            var title = titleMatch.Success
                ? System.Net.WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Replace(" - YouTube", "")).Trim()
                : $"YouTube {videoId}";

            var trackMatch = Regex.Match(html, "\"baseUrl\":\"(https://www\\.youtube\\.com/api/timedtext[^\"]+)\"");
            if (!trackMatch.Success)
                return new TutorialImportResult(false, "No public captions found on that YouTube link (or blocked). Download the .srt/.vtt transcript and use 'Import File' instead.");

            var captionUrl = Regex.Unescape(trackMatch.Groups[1].Value).Replace(@"\u0026", "&");
            var xmlRaw = await http.GetStringAsync(captionUrl, ct);
            var doc = XDocument.Parse(xmlRaw);
            var sb = new StringBuilder();
            foreach (var el in doc.Descendants("text"))
            {
                var startAttr = el.Attribute("start")?.Value ?? "0";
                double.TryParse(startAttr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec);
                var ts = TimeSpan.FromSeconds(sec);
                var line = System.Net.WebUtility.HtmlDecode(el.Value).Replace("\n", " ").Trim();
                if (string.IsNullOrWhiteSpace(line)) continue;
                sb.AppendLine($"{ts:hh\\:mm\\:ss}.000 --> {ts.Add(TimeSpan.FromSeconds(3)):hh\\:mm\\:ss}.000");
                sb.AppendLine(line);
                sb.AppendLine();
            }

            if (sb.Length == 0)
                return new TutorialImportResult(false, "YouTube caption track was empty. Try importing a local .srt/.vtt/.txt transcript.");

            var src = store.ImportTranscript(title, "youtube_captions", $"https://www.youtube.com/watch?v={videoId}", sb.ToString(), isSrtOrVtt: true);
            return new TutorialImportResult(true, $"Imported YouTube captions '{src.Title}' ({src.ChunkCount} steps) locally — zero API key!", src);
        }
        catch (Exception ex)
        {
            return new TutorialImportResult(false, $"Could not fetch YouTube captions ({ex.Message}). Import a local .srt/.vtt/.txt file instead.");
        }
    }

    private static string? FindYtDlpExecutable()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "yt-dlp.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }
#endif
}
