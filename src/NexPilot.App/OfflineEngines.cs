using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record OfflineVoiceInfo(
    string Name,
    string Culture,
    string Gender,
    string Engine, // "SAPI" | "espeak-ng"
    bool Enabled
);

public sealed record OfflineSpeechResult(
    bool Ok,
    string Transcript,
    string DetectedLanguage,
    long ElapsedMs,
    string? Error = null,
    string? EngineUsed = null
);

public sealed record OfflinePlannerResult(
    bool Ok,
    string RawJson,
    OfflineActionPlan? Plan,
    List<string> ValidationErrors,
    long ElapsedMs,
    string? Error = null
);

public sealed record FastSaveImageResult(
    bool Ok,
    string Message,
    string? SavedPath = null,
    string? Format = null,
    long ElapsedMs = 0
);

/// <summary>
/// Private local speech-to-text runner using whisper.cpp CLI (`whisper-cli.exe`)
/// over redirected stdio / transient temp PCM buffer (auto-wiped immediately in finally).
/// Zero HTTP, zero localhost ports, zero cloud calls. Strictly blocks English-only *.en models!
/// </summary>
public sealed class OfflineSpeechEngine : IDisposable
{
    private readonly object _procGate = new();
    private Process? _activeProc;
    private bool _disposed;

    public static string? FindWhisperExecutable(string? modelsRoot = null)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(modelsRoot))
        {
            roots.Add(Path.Combine(modelsRoot, "runtime_whisper"));
            roots.Add(modelsRoot);
        }
        var def = OfflineManifest.DefaultModelsRoot;
        roots.Add(Path.Combine(def, "runtime_whisper"));
        roots.Add(Path.Combine(AppContext.BaseDirectory, "runtime_whisper"));
        roots.Add(AppContext.BaseDirectory);

        foreach (var r in roots.Where(Directory.Exists))
        {
            foreach (var exeName in new[] { "whisper-cli.exe", "main.exe" })
            {
                var p = Path.Combine(r, exeName);
                if (File.Exists(p)) return p;
            }
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "whisper-cli.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    public static string? FindMultilingualModelPath(string? modelsRoot = null)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var candidate = Path.Combine(root, OfflineManifest.WhisperSmallFileName);
        if (File.Exists(candidate) && !OfflineManifest.IsForbiddenEnglishOnlyWhisper(candidate))
            return candidate;
        return null;
    }

    public static bool IsVoskTeluguPackPresent(string? modelsRoot = null)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        return Directory.Exists(Path.Combine(root, "vosk-model-small-te-0.42"));
    }

    public OfflineModelCheckResult CheckModel(string? modelsRoot = null, bool computeFullHash = false)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var spec = OfflineManifest.StarterModels.First(m => m.Id == "whisper-small-multilingual");
        return OfflineManifest.VerifyModel(spec, root, computeFullHash);
    }

    public async Task<OfflineSpeechResult> TranscribePcm16Async(
        byte[] pcm16Mono16k,
        string? language = "auto",
        string? modelsRoot = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (pcm16Mono16k is null || pcm16Mono16k.Length < 3200)
            return new OfflineSpeechResult(false, "", "", 0, "Audio utterance too short.");

        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var exe = FindWhisperExecutable(root);
        if (exe is null)
            return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds,
                "Offline speech runtime (whisper-cli.exe) is missing. Stage runtime_whisper in OfflineModels.");

        var model = FindMultilingualModelPath(root);
        if (model is null)
            return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds,
                $"Multilingual model '{OfflineManifest.WhisperSmallFileName}' is missing in {root}.");

        if (OfflineManifest.IsForbiddenEnglishOnlyWhisper(model))
            return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds,
                "Refused English-only Whisper model; use multilingual ggml-small.bin for Telugu/Hindi/English.");

        // In-memory WAV header prepended into a short-lived private process stdin?
        // whisper-cli requires a WAV input path on Windows; keep it in an isolated random temp file
        // and ALWAYS delete it immediately in `finally` (never saved as a recording library!).
        var tmpWav = Path.Combine(Path.GetTempPath(), $"np-stt-{Guid.NewGuid():N}.wav");
        try
        {
            await File.WriteAllBytesAsync(tmpWav, BuildWav16kMono(pcm16Mono16k), ct);

            var lang = NormalizeWhisperLang(language);
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(model);
            psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(tmpWav);
            psi.ArgumentList.Add("-nt");
            psi.ArgumentList.Add("-np");
            psi.ArgumentList.Add("-l"); psi.ArgumentList.Add(lang);
            psi.ArgumentList.Add("-t"); psi.ArgumentList.Add(Math.Clamp(Environment.ProcessorCount / 2, 2, 8).ToString());

            Process? proc;
            lock (_procGate)
            {
                if (_disposed) return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds, "Speech engine disposed.");
                proc = Process.Start(psi);
                _activeProc = proc;
            }
            if (proc is null)
                return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds, "Failed to start whisper-cli.exe.");

            using var reg = ct.Register(() => TryKill(proc));
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            var transcript = CleanWhisperTranscript(await outTask);
            var stderr = await errTask;
            sw.Stop();

            if (proc.ExitCode != 0 && string.IsNullOrWhiteSpace(transcript))
                return new OfflineSpeechResult(false, "", lang, sw.ElapsedMilliseconds,
                    $"whisper-cli exited {proc.ExitCode}: {TrimErr(stderr)}", "whisper.cpp");

            var detected = DetectScriptLanguage(transcript, lang);
            return new OfflineSpeechResult(true, transcript, detected, sw.ElapsedMilliseconds, null, "whisper.cpp");
        }
        catch (OperationCanceledException)
        {
            return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds, "Speech recognition cancelled.");
        }
        catch (Exception ex)
        {
            return new OfflineSpeechResult(false, "", "", sw.ElapsedMilliseconds, ex.Message);
        }
        finally
        {
            lock (_procGate) { _activeProc = null; }
            try { if (File.Exists(tmpWav)) File.Delete(tmpWav); } catch { }
        }
    }

    public void StopActive()
    {
        lock (_procGate) { TryKill(_activeProc); _activeProc = null; }
    }

    public void Dispose()
    {
        _disposed = true;
        StopActive();
    }

    private static string NormalizeWhisperLang(string? lang)
    {
        var l = (lang ?? "auto").Trim().ToLowerInvariant();
        if (l.StartsWith("te")) return "te";
        if (l.StartsWith("hi")) return "hi";
        if (l.StartsWith("en")) return "en";
        return "auto";
    }

    private static string CleanWhisperTranscript(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Regex.Replace(s, @"^\[[^\]]+\]\s*", "").Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s));
        return string.Join(" ", lines).Trim();
    }

    private static string DetectScriptLanguage(string text, string hint)
    {
        if (text.Any(c => c is >= '\u0C00' and <= '\u0C7F')) return "te";
        if (text.Any(c => c is >= '\u0900' and <= '\u097F')) return "hi";
        if (text.Any(c => (c is >= 'a' and <= 'z') || (c is >= 'A' and <= 'Z'))) return "en";
        return hint;
    }

    public static byte[] BuildWav16kMono(byte[] pcm16)
    {
        using var ms = new MemoryStream(44 + pcm16.Length);
        using var bw = new BinaryWriter(ms);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + pcm16.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // mono
        bw.Write(16000);
        bw.Write(32000);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(pcm16.Length);
        bw.Write(pcm16);
        return ms.ToArray();
    }

    private static string TrimErr(string s) =>
        string.IsNullOrWhiteSpace(s) ? "" : (s.Length > 260 ? s[..260] : s.Trim());

    private static void TryKill(Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch { }
    }
}

/// <summary>
/// Private local LLM planner runner using llama.cpp CLI (`llama-cli.exe`) via redirected stdio.
/// Strictly NO Ollama daemon, NO localhost HTTP port, NO WebSocket server!
/// Enforces constrained GBNF JSON grammar and host-side `OfflineActionPlanValidator`.
/// </summary>
public sealed class OfflinePlannerEngine : IDisposable
{
    private readonly object _procGate = new();
    private Process? _activeProc;
    private bool _disposed;

    public static string? FindLlamaExecutable(string? modelsRoot = null)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(modelsRoot))
        {
            roots.Add(Path.Combine(modelsRoot, "runtime_llama"));
            roots.Add(modelsRoot);
        }
        var def = OfflineManifest.DefaultModelsRoot;
        roots.Add(Path.Combine(def, "runtime_llama"));
        roots.Add(Path.Combine(AppContext.BaseDirectory, "runtime_llama"));
        roots.Add(AppContext.BaseDirectory);

        foreach (var r in roots.Where(Directory.Exists))
        {
            foreach (var exeName in new[] { "llama-cli.exe", "llama-completion.exe" })
            {
                var p = Path.Combine(r, exeName);
                if (File.Exists(p)) return p;
            }
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "llama-cli.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    public static string? FindModelPath(string? modelsRoot = null)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var p = Path.Combine(root, OfflineManifest.Qwen3PlannerFileName);
        return File.Exists(p) ? p : null;
    }

    public OfflineModelCheckResult CheckModel(string? modelsRoot = null, bool computeFullHash = false)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var spec = OfflineManifest.StarterModels.First(m => m.Id == "qwen3-4b-q4km-planner");
        return OfflineManifest.VerifyModel(spec, root, computeFullHash);
    }

    public async Task<OfflinePlannerResult> PlanAsync(
        string userRequest,
        IReadOnlyCollection<string> knownSourceIds,
        string? modelsRoot = null,
        long? maxKnownFrames = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        var exe = FindLlamaExecutable(root);
        if (exe is null)
            return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds,
                "Offline planner runtime (llama-cli.exe) is missing. Stage runtime_llama in OfflineModels.");

        var model = FindModelPath(root);
        if (model is null)
            return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds,
                $"Offline planner model '{OfflineManifest.Qwen3PlannerFileName}' is missing in {root}.");

        var grammarPath = Path.Combine(Path.GetTempPath(), $"np-grammar-{Guid.NewGuid():N}.gbnf");
        try
        {
            await File.WriteAllTextAsync(grammarPath, OfflineActionPlanValidator.PlannerJsonGrammar, new UTF8Encoding(false), ct);
            var sourceCsv = knownSourceIds.Count == 0 ? "[]" : "[" + string.Join(", ", knownSourceIds.Select(s => $"\"{s}\"")) + "]";
            var prompt =
                $"<|im_start|>system\n{OfflineActionPlanValidator.SystemInstruction}\nKnown sourceIds: {sourceCsv}\n/no_think<|im_end|>\n" +
                $"<|im_start|>user\n{userRequest}<|im_end|>\n<|im_start|>assistant\n";

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(model);
            psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(prompt);
            psi.ArgumentList.Add("--grammar-file"); psi.ArgumentList.Add(grammarPath);
            psi.ArgumentList.Add("-n"); psi.ArgumentList.Add("512");
            psi.ArgumentList.Add("-c"); psi.ArgumentList.Add("4096");
            psi.ArgumentList.Add("--temp"); psi.ArgumentList.Add("0.1");
            psi.ArgumentList.Add("--no-display-prompt");
            psi.ArgumentList.Add("-t"); psi.ArgumentList.Add(Math.Clamp(Environment.ProcessorCount / 2, 2, 8).ToString());

            Process? proc;
            lock (_procGate)
            {
                if (_disposed) return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds, "Planner disposed.");
                proc = Process.Start(psi);
                _activeProc = proc;
            }
            if (proc is null)
                return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds, "Failed to start llama-cli.exe.");

            using var reg = ct.Register(() => TryKill(proc));
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            var rawOut = (await outTask).Trim();
            _ = await errTask;
            sw.Stop();

            int start = rawOut.IndexOf('{');
            int end = rawOut.LastIndexOf('}');
            var json = start >= 0 && end > start ? rawOut[start..(end + 1)] : rawOut;

            var validation = OfflineActionPlanValidator.ValidateJson(json, knownSourceIds, maxKnownFrames);
            if (!validation.Valid)
                return new OfflinePlannerResult(false, json, null, validation.Errors, sw.ElapsedMilliseconds,
                    "Planner output rejected by host validator: " + string.Join("; ", validation.Errors));

            var plan = System.Text.Json.JsonSerializer.Deserialize<OfflineActionPlan>(json);
            return new OfflinePlannerResult(true, json, plan, [], sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds, "Local planning cancelled.");
        }
        catch (Exception ex)
        {
            return new OfflinePlannerResult(false, "", null, [], sw.ElapsedMilliseconds, ex.Message);
        }
        finally
        {
            lock (_procGate) { _activeProc = null; }
            try { if (File.Exists(grammarPath)) File.Delete(grammarPath); } catch { }
        }
    }

    public void StopActive()
    {
        lock (_procGate) { TryKill(_activeProc); _activeProc = null; }
    }

    public void Dispose()
    {
        _disposed = true;
        StopActive();
    }

    private static void TryKill(Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch { }
    }
}

/// <summary>
/// Discovers actually installed offline TTS voices (Windows System.Speech SAPI + optional espeak-ng).
/// Gracefully handles restricted sandbox environments without crashing.
/// </summary>
public static class OfflineVoiceInventory
{
    public static List<OfflineVoiceInfo> EnumerateInstalledVoices()
    {
        var list = new List<OfflineVoiceInfo>();
        try
        {
            var psi = new ProcessStartInfo("powershell",
                "-NoProfile -NonInteractive -Command \"try { Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.GetInstalledVoices() | ForEach-Object { $v=$_.VoiceInfo; Write-Output ($v.Name + '|' + $v.Culture.Name + '|' + $v.Gender + '|' + $_.Enabled) } } catch { Write-Output ('ERR|' + $_.Exception.Message) }\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p is not null)
            {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(4500);
                foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("ERR|", StringComparison.Ordinal)) continue;
                    var parts = line.Split('|');
                    if (parts.Length >= 4)
                    {
                        bool enabled = bool.TryParse(parts[3], out var en) && en;
                        list.Add(new OfflineVoiceInfo(parts[0].Trim(), parts[1].Trim(), parts[2].Trim(), "SAPI", enabled));
                    }
                }
            }
        }
        catch { }

        var espeak = FindEspeakNg();
        if (espeak is not null)
        {
            list.Add(new OfflineVoiceInfo("espeak-ng te", "te-IN", "Neutral", "espeak-ng", true));
            list.Add(new OfflineVoiceInfo("espeak-ng hi", "hi-IN", "Neutral", "espeak-ng", true));
            list.Add(new OfflineVoiceInfo("espeak-ng en", "en-US", "Neutral", "espeak-ng", true));
        }

        return list;
    }

    public static string? FindEspeakNg()
    {
        foreach (var p in new[]
        {
            @"C:\Program Files\eSpeak NG\espeak-ng.exe",
            Path.Combine(OfflineManifest.DefaultModelsRoot, "runtime_tts", "espeak-ng.exe"),
            Path.Combine(AppContext.BaseDirectory, "runtime_tts", "espeak-ng.exe")
        })
        {
            if (File.Exists(p)) return p;
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var exe = Path.Combine(dir.Trim(), "espeak-ng.exe");
                if (File.Exists(exe)) return exe;
            }
            catch { }
        }
        return null;
    }

    public static bool HasTeluguVoice(IEnumerable<OfflineVoiceInfo> voices) =>
        voices.Any(v => v.Enabled && v.Culture.StartsWith("te", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Functional 6-subsystem offline readiness checker: Text, Speech, VoiceReply, Image, Video, Blender.
/// Reports honest Installed/Missing/Failed/Untested status, version, path, and timing.
/// </summary>
public static class OfflineReadinessChecker
{
    public static List<OfflineSubsystemProbe> RunAllProbes(string? modelsRoot = null, bool verifyFullSha256 = false)
    {
        var root = OfflineManifest.ResolveModelsRoot(modelsRoot);
        return
        [
            ProbeTextPlanner(root, verifyFullSha256),
            ProbeSpeech(root, verifyFullSha256),
            ProbeVoiceReply(),
            ProbeImage(),
            ProbeVideo(),
            ProbeBlender()
        ];
    }

    public static OfflineSubsystemProbe ProbeTextPlanner(string root, bool verifyHash)
    {
        var sw = Stopwatch.StartNew();
        var exe = OfflinePlannerEngine.FindLlamaExecutable(root);
        var spec = OfflineManifest.StarterModels.First(m => m.Id == "qwen3-4b-q4km-planner");
        var check = OfflineManifest.VerifyModel(spec, root, verifyHash);
        sw.Stop();
        if (exe is not null && check.Status == OfflineReadinessStatus.Supported)
            return new("Text", OfflineReadinessStatus.Supported, "llama.cpp + Qwen3-4B-Q4_K_M", exe, check.Message, sw.ElapsedMilliseconds);
        if (exe is not null && check.Status == OfflineReadinessStatus.Untested)
            return new("Text", OfflineReadinessStatus.Untested, "llama.cpp + Qwen3-4B-Q4_K_M", exe, check.Message, sw.ElapsedMilliseconds);
        var detail = exe is null ? $"llama-cli.exe missing; {check.Message}" : check.Message;
        var st = check.Status == OfflineReadinessStatus.Failed ? OfflineReadinessStatus.Failed : OfflineReadinessStatus.Missing;
        return new("Text", st, "Local planner not staged", exe ?? check.ExpectedPath, detail, sw.ElapsedMilliseconds);
    }

    public static OfflineSubsystemProbe ProbeSpeech(string root, bool verifyHash)
    {
        var sw = Stopwatch.StartNew();
        var exe = OfflineSpeechEngine.FindWhisperExecutable(root);
        var spec = OfflineManifest.StarterModels.First(m => m.Id == "whisper-small-multilingual");
        var check = OfflineManifest.VerifyModel(spec, root, verifyHash);
        bool hasVosk = OfflineSpeechEngine.IsVoskTeluguPackPresent(root);
        sw.Stop();
        if (exe is not null && check.Status == OfflineReadinessStatus.Supported)
            return new("Speech", OfflineReadinessStatus.Supported, "whisper.cpp + ggml-small", exe, check.Message, sw.ElapsedMilliseconds);
        if (exe is not null && check.Status == OfflineReadinessStatus.Untested)
            return new("Speech", OfflineReadinessStatus.Untested, "whisper.cpp + ggml-small", exe, check.Message, sw.ElapsedMilliseconds);
        var detail = exe is null ? $"whisper-cli.exe missing; {check.Message}" : check.Message;
        if (hasVosk) detail += " (Optional Vosk te pack folder found.)";
        var st = check.Status == OfflineReadinessStatus.Failed ? OfflineReadinessStatus.Failed : OfflineReadinessStatus.Missing;
        return new("Speech", st, "Local STT not staged", exe ?? check.ExpectedPath, detail, sw.ElapsedMilliseconds);
    }

    public static OfflineSubsystemProbe ProbeVoiceReply()
    {
        var sw = Stopwatch.StartNew();
        var voices = OfflineVoiceInventory.EnumerateInstalledVoices();
        var espeak = OfflineVoiceInventory.FindEspeakNg();
        sw.Stop();
        bool hasTe = OfflineVoiceInventory.HasTeluguVoice(voices);
        if (voices.Count > 0)
        {
            var names = string.Join(", ", voices.Take(4).Select(v => $"{v.Name} ({v.Culture})"));
            var ver = hasTe ? "SAPI/espeak (Telugu OK)" : "SAPI/espeak (no Telugu voice)";
            var detail = hasTe ? $"Installed: {names}" : $"Installed: {names}. No Telugu voice installed (on-screen Telugu reply always shown).";
            return new("VoiceReply", OfflineReadinessStatus.Supported, ver, espeak ?? "System.Speech", detail, sw.ElapsedMilliseconds);
        }
        return new("VoiceReply", OfflineReadinessStatus.Untested, "Windows System.Speech", null,
            "Voice enumeration unavailable in current sandbox/session (espeak-ng not installed). On-screen text replies remain active.", sw.ElapsedMilliseconds);
    }

    public static OfflineSubsystemProbe ProbeImage()
    {
        var sw = Stopwatch.StartNew();
        var editors = PhotoEditorDiscovery.DiscoverAll();
        var ps = editors.FirstOrDefault(e => e.Id == "photoshop");
        var local = editors.FirstOrDefault(e => e.Id == "local");
        sw.Stop();
        if (local is { Installed: true })
        {
            var psNote = ps is { Installed: true }
                ? $"Photoshop {ps.Version} also installed."
                : "Photoshop not installed (JSX adapter ready when installed).";
            return new("Image", OfflineReadinessStatus.Supported, "NexPilot Local Layered Engine", "in-process WIC/GDI+",
                $"Non-destructive layers, masks, Telugu DirectWrite text & DSLR bokeh ready. {psNote}", sw.ElapsedMilliseconds);
        }
        return new("Image", OfflineReadinessStatus.Failed, "-", null, "Local image engine probe failed.", sw.ElapsedMilliseconds);
    }

    public static OfflineSubsystemProbe ProbeVideo()
    {
        var sw = Stopwatch.StartNew();
        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        var ffprobe = VideoAutomation.FindFfprobeExecutable();
        var editors = VideoEditorDiscovery.DiscoverAll();
        var installedNames = editors.Where(e => e.Installed).Select(e => e.DisplayName).ToList();
        sw.Stop();
        if (ffmpeg is not null && ffprobe is not null)
        {
            var ver = ReadFirstVersionLine(ffmpeg, "-version");
            return new("Video", OfflineReadinessStatus.Supported, ver, ffmpeg,
                $"FFmpeg + FFprobe verified. Installed editors: {string.Join(", ", installedNames)}", sw.ElapsedMilliseconds);
        }
        return new("Video", OfflineReadinessStatus.Missing, "FFmpeg missing", ffmpeg ?? ffprobe,
            "FFmpeg and/or FFprobe not found on this machine.", sw.ElapsedMilliseconds);
    }

    public static OfflineSubsystemProbe ProbeBlender()
    {
        var sw = Stopwatch.StartNew();
        var blender = BlenderAutomation.FindBlenderExecutable();
        var exec = BlenderStudioEngine.FindExecutorScriptPath();
        sw.Stop();
        if (blender is not null && exec is not null)
        {
            var ver = ReadFirstVersionLine(blender, "--version");
            return new("Blender", OfflineReadinessStatus.Supported, ver, blender,
                $"Trusted executor ready ({Path.GetFileName(exec)}).", sw.ElapsedMilliseconds);
        }
        if (blender is not null)
            return new("Blender", OfflineReadinessStatus.Failed, ReadFirstVersionLine(blender, "--version"), blender,
                "Blender found, but tools/blender_executor/executor.py is missing.", sw.ElapsedMilliseconds);
        return new("Blender", OfflineReadinessStatus.Missing, "Blender missing", null,
            "Blender executable not found on this machine.", sw.ElapsedMilliseconds);
    }

    public static string BuildMarkdownTable(IReadOnlyList<OfflineSubsystemProbe> probes)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| Subsystem | Status | Version | Path | Detail | Time |");
        sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
        foreach (var p in probes)
        {
            sb.AppendLine($"| {p.Subsystem} | **{p.Status}** | {p.Version} | {p.Path ?? "-"} | {p.ProbeDetail} | {p.ElapsedMs} ms |");
        }
        return sb.ToString();
    }

    private static string ReadFirstVersionLine(string exe, string arg)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is null) return "installed";
            var line = p.StandardOutput.ReadLine()?.Trim() ?? "installed";
            p.WaitForExit(3000);
            return line.Length > 48 ? line[..48] : line;
        }
        catch
        {
            return "installed";
        }
    }
}

/// <summary>
/// Instant zero-cloud local image saver (<1s): saves a clipboard image or copies a local image file
/// straight into Pictures\NexPilotPhotos\ and verifies its real magic header via PhotoStudioEngine.
/// </summary>
public static class FastLocalImageSaver
{
    public static string DefaultPhotosFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "NexPilotPhotos");

    public static FastSaveImageResult SaveLocalFile(string sourcePath, string? targetFolder = null)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return new FastSaveImageResult(false, $"Image file not found: {sourcePath}", ElapsedMs: sw.ElapsedMilliseconds);

        var fmt = PhotoStudioEngine.DetectMagicFormat(sourcePath);
        if (fmt is not ("png" or "jpeg" or "webp" or "bmp" or "tiff" or "heic"))
            return new FastSaveImageResult(false, $"Unsupported or invalid image format ({fmt}).", Format: fmt, ElapsedMs: sw.ElapsedMilliseconds);

        var destDir = string.IsNullOrWhiteSpace(targetFolder) ? DefaultPhotosFolder : targetFolder;
        Directory.CreateDirectory(destDir);
        var ext = fmt == "jpeg" ? ".jpg" : $".{fmt}";
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var destPath = Path.Combine(destDir, $"{baseName}_{DateTime.UtcNow:yyyyMMdd_HHmmss}{ext}");
        File.Copy(sourcePath, destPath, overwrite: false);
        sw.Stop();
        return new FastSaveImageResult(true, $"Saved locally to {destPath} ({sw.ElapsedMilliseconds} ms).", destPath, fmt, sw.ElapsedMilliseconds);
    }

    public static FastSaveImageResult SaveClipboardImage(string? targetFolder = null, string baseName = "clipboard")
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var destDir = string.IsNullOrWhiteSpace(targetFolder) ? DefaultPhotosFolder : targetFolder;
            Directory.CreateDirectory(destDir);
            string? saved = null;
            string? error = null;

            void Capture()
            {
                try
                {
                    if (!System.Windows.Clipboard.ContainsImage())
                    {
                        error = "No image currently on the clipboard. Copy an image first (Ctrl+C or Win+Shift+S).";
                        return;
                    }
                    var img = System.Windows.Clipboard.GetImage();
                    if (img is null) { error = "Clipboard image could not be decoded."; return; }
                    var path = Path.Combine(destDir, $"{baseName}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.png");
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                    using var fs = File.Create(path);
                    enc.Save(fs);
                    saved = path;
                }
                catch (Exception ex) { error = ex.Message; }
            }

            if (System.Windows.Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
                disp.Invoke(Capture);
            else
                Capture();

            sw.Stop();
            if (saved is null)
                return new FastSaveImageResult(false, error ?? "Clipboard image unavailable.", ElapsedMs: sw.ElapsedMilliseconds);

            var fmt = PhotoStudioEngine.DetectMagicFormat(saved);
            return new FastSaveImageResult(true, $"Saved clipboard image locally to {saved} ({sw.ElapsedMilliseconds} ms).", saved, fmt, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new FastSaveImageResult(false, $"Clipboard save failed: {ex.Message}", ElapsedMs: sw.ElapsedMilliseconds);
        }
    }
}
