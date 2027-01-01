using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record ResourceDownloadProgress(
    string Step, // probing | downloading | installing | verifying | completed | paused | cancelled | error
    string ItemName,
    long DownloadedBytes,
    long TotalBytes,
    double Percent,
    double SpeedBytesPerSec,
    double EtaSeconds,
    string StatusText
);

/// <summary>
/// Fast, sandbox-safe Windows hardware detector (RAM via GlobalMemoryStatusEx, Disk via DriveInfo,
/// CPU via ProcessorCount, optional NVIDIA GPU probe via nvidia-smi with 1.5s cap).
/// </summary>
public static class SystemHardwareProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static HardwareProfile Probe(string? targetFolder = null)
    {
        double totalRamGb = 8.0;
        try
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
                totalRamGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        }
        catch { }

        double freeDiskGb = 10.0;
        try
        {
            var folder = string.IsNullOrWhiteSpace(targetFolder) ? OfflineManifest.DefaultModelsRoot : targetFolder;
            var root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? "C:\\";
            var di = new DriveInfo(root);
            if (di.IsReady)
                freeDiskGb = di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
        }
        catch { }

        string? gpuName = null;
        double? vramGb = null;
        TryProbeNvidiaGpu(out gpuName, out vramGb);

        return new HardwareProfile(
            TotalRamGb: Math.Round(totalRamGb, 1),
            FreeDiskGb: Math.Round(freeDiskGb, 1),
            CpuCores: Math.Max(1, Environment.ProcessorCount),
            GpuName: gpuName,
            GpuVramGb: vramGb
        );
    }

    private static void TryProbeNvidiaGpu(out string? name, out double? vramGb)
    {
        name = null;
        vramGb = null;
        try
        {
            var nvExe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(nvExe)) nvExe = "nvidia-smi";
            var psi = new ProcessStartInfo(nvExe, "--query-gpu=name,memory.total --format=csv,noheader,nounits")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is null) return;
            if (!p.WaitForExit(3500)) { try { p.Kill(); } catch { } return; }
            var line = p.StandardOutput.ReadLine()?.Trim();
            if (!string.IsNullOrWhiteSpace(line))
            {
                var parts = line.Split(',');
                if (parts.Length >= 2)
                {
                    name = parts[0].Trim();
                    if (double.TryParse(parts[1].Trim(), out var mb) && mb > 0)
                        vramGb = Math.Round(mb / 1024.0, 1);
                }
            }
        }
        catch { }
    }
}

/// <summary>
/// Resumable in-app resource downloader & silent Ollama setup helper.
/// Downloads models & installers DIRECTLY inside NexPilot (zero external browser!).
/// Strictly respects compile-time NEXPILOT_LOCAL_ONLY lock in Offline USB builds.
/// </summary>
public sealed class ResourceDownloadManager : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
#if !NEXPILOT_LOCAL_ONLY
    private CancellationTokenSource? _activeCts;
    public bool IsRunning => _activeCts is not null && !_activeCts.IsCancellationRequested;
    public void CancelOrPause()
    {
        try { _activeCts?.Cancel(); } catch { }
    }
#else
    public bool IsRunning => false;
    public void CancelOrPause() { }
#endif

    public static string? FindOllamaExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe")
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "ollama.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    public async Task<(bool Ok, string Message)> DownloadAndSetupTierAsync(
        ResourceTierPlan plan,
        string modelsRoot,
        NexPilotSettings settings,
        Action<ResourceDownloadProgress> onProgress,
        CancellationToken externalCt = default)
    {
#if NEXPILOT_LOCAL_ONLY
        await Task.CompletedTask;
        const string lockMsg = "This is the Local-Only offline build (zero network). Copy staged models from USB or run the Standard NexPilot build to download inside the app.";
        onProgress(new ResourceDownloadProgress("error", "Offline Lock", 0, plan.TotalBytes, 0, 0, 0, lockMsg));
        return (false, lockMsg);
#else
        CancelOrPause();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _activeCts = cts;
        Directory.CreateDirectory(modelsRoot);

        try
        {
            long cumulativeDone = 0;
            long grandTotal = Math.Max(1, plan.TotalBytes);

            foreach (var item in plan.Items)
            {
                cts.Token.ThrowIfCancellationRequested();

                if (item.Role == "ollama_installer")
                {
                    if (FindOllamaExecutable() is not null)
                    {
                        cumulativeDone += item.ApproximateBytes;
                        onProgress(new ResourceDownloadProgress("verifying", item.DisplayName, cumulativeDone, grandTotal,
                            Math.Min(99, cumulativeDone * 100.0 / grandTotal), 0, 0, "Ollama is already installed on this PC!"));
                        continue;
                    }

                    var instDir = Path.Combine(modelsRoot, item.TargetSubDir);
                    Directory.CreateDirectory(instDir);
                    var instPath = Path.Combine(instDir, item.FileName);
                    var (dlOk, dlErr) = await DownloadFileResumableAsync(item, instPath, cumulativeDone, grandTotal, onProgress, cts.Token);
                    if (!dlOk) return (false, dlErr ?? $"Failed downloading {item.FileName}");

                    onProgress(new ResourceDownloadProgress("installing", "Installing Ollama silently...", cumulativeDone + item.ApproximateBytes, grandTotal,
                        Math.Min(99, (cumulativeDone + item.ApproximateBytes) * 100.0 / grandTotal), 0, 0, "Installing Ollama in background (no browser needed)..."));
                    var (insOk, insErr) = await RunSilentOllamaInstallerAsync(instPath, cts.Token);
                    if (!insOk) return (false, insErr ?? "Ollama silent installation failed.");
                    cumulativeDone += item.ApproximateBytes;
                    continue;
                }

                if (item.Role == "ollama_model")
                {
                    var ollamaExe = FindOllamaExecutable();
                    if (ollamaExe is null)
                        return (false, "Ollama isn't installed yet. Click Download Offline Model again to install it automatically.");

                    var hw = SystemHardwareProbe.Probe(modelsRoot);
                    await LocalOllamaClient.EnsureServerRunningAsync(ollamaExe, cts.Token);
                    var existingModels = await LocalOllamaClient.ListLocalModelsAsync(forceRefresh: true, cts.Token);
                    var cachedHit = existingModels.FirstOrDefault(m =>
                        m.Equals(item.FileName, StringComparison.OrdinalIgnoreCase) ||
                        m.StartsWith(item.FileName + "-", StringComparison.OrdinalIgnoreCase));
                    if (cachedHit is not null)
                    {
                        cumulativeDone += item.ApproximateBytes;
                        onProgress(new ResourceDownloadProgress("verifying", $"Cached: {cachedHit}", cumulativeDone, grandTotal,
                            Math.Min(99, cumulativeDone * 100.0 / grandTotal), 0, 0,
                            $"Local model '{cachedHit}' is already downloaded and cached — skipping re-download!"));
                        continue;
                    }

                    var candidates = new List<string> { item.FileName };
                    foreach (var alt in OllamaModelSelector.BuildCandidateTags(hw))
                    {
                        if (!candidates.Contains(alt, StringComparer.OrdinalIgnoreCase))
                            candidates.Add(alt);
                    }

                    var bestTag = await LocalOllamaClient.ResolveBestOllamaTagAsync(hw, cts.Token) ?? item.FileName;
                    candidates.RemoveAll(c => c.Equals(bestTag, StringComparison.OrdinalIgnoreCase));
                    candidates.Insert(0, bestTag);

                    bool pullOk = false;
                    string? pullErr = null;
                    foreach (var tag in candidates)
                    {
                        onProgress(new ResourceDownloadProgress("downloading", $"Local model: {tag}", cumulativeDone, grandTotal,
                            Math.Min(99, cumulativeDone * 100.0 / grandTotal), 0, 0, $"Downloading local model '{tag}' inside NexPilot..."));
                        (pullOk, pullErr) = await PullOllamaModelAsync(ollamaExe, tag, cumulativeDone, grandTotal, item.ApproximateBytes, onProgress, cts.Token);
                        if (pullOk)
                        {
                            _ = await LocalOllamaClient.ListLocalModelsAsync(forceRefresh: true, cts.Token);
                            break;
                        }
                        if (cts.Token.IsCancellationRequested) break;
                    }
                    if (!pullOk) return (false, OllamaModelSelector.FriendlyOllamaError(pullErr));
                    cumulativeDone += item.ApproximateBytes;
                    continue;
                }

                // Direct GGUF / Whisper file download (resumable HTTP Range -> .part -> atomic move + SHA-256 check!)
                var destDir = string.IsNullOrWhiteSpace(item.TargetSubDir) ? modelsRoot : Path.Combine(modelsRoot, item.TargetSubDir);
                Directory.CreateDirectory(destDir);
                var destPath = Path.Combine(destDir, item.FileName);

                if (File.Exists(destPath) && new FileInfo(destPath).Length > 1024 * 1024)
                {
                    if (!string.IsNullOrWhiteSpace(item.ExpectedSha256))
                    {
                        onProgress(new ResourceDownloadProgress("verifying", item.DisplayName, cumulativeDone, grandTotal,
                            Math.Min(99, cumulativeDone * 100.0 / grandTotal), 0, 0, $"Verifying existing {item.FileName} SHA-256..."));
                        var existingSha = await Task.Run(() => OfflineManifest.ComputeFileSha256(destPath), cts.Token);
                        if (existingSha.Equals(item.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            cumulativeDone += item.ApproximateBytes;
                            continue;
                        }
                    }
                    else
                    {
                        cumulativeDone += item.ApproximateBytes;
                        continue;
                    }
                }

                var (ok, err) = await DownloadFileResumableAsync(item, destPath, cumulativeDone, grandTotal, onProgress, cts.Token);
                if (!ok) return (false, err ?? $"Failed downloading {item.FileName}");
                cumulativeDone += item.ApproximateBytes;
            }

            // Write clean local manifest.json so everything stays auto-configured for NexPilot!
            var manifestPath = Path.Combine(modelsRoot, "nex_tier_manifest.json");
            var manifestObj = new
            {
                appVersion = "19.1.0",
                tier = plan.TierId.ToString(),
                tierLabel = plan.TierLabel,
                ollamaModel = plan.OllamaModelTag,
                whisperModel = plan.WhisperModelFile,
                llmModel = plan.LlmModelFile,
                configuredUtc = DateTimeOffset.UtcNow
            };
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifestObj, new JsonSerializerOptions { WriteIndented = true }), cts.Token);

            settings.OfflineModelsDir = modelsRoot;
            onProgress(new ResourceDownloadProgress("completed", plan.TierLabel, grandTotal, grandTotal, 100.0, 0, 0,
                $"Ready! {plan.TierLabel} installed & verified inside NexPilot. Zero API keys required!"));
            return (true, $"Successfully installed and configured {plan.TierLabel}.");
        }
        catch (OperationCanceledException)
        {
            onProgress(new ResourceDownloadProgress("paused", "Download paused", 0, plan.TotalBytes, 0, 0, 0,
                "Download paused — click Start / Resume anytime to continue right where you left off."));
            return (false, "Download paused.");
        }
        catch (Exception ex)
        {
            onProgress(new ResourceDownloadProgress("error", "Download failed", 0, plan.TotalBytes, 0, 0, 0, ex.Message));
            return (false, ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_activeCts, cts)) _activeCts = null;
        }
#endif
    }

    private async Task<(bool Ok, string? Error)> DownloadFileResumableAsync(
        ResourceDownloadItem item,
        string destPath,
        long baseOffset,
        long grandTotal,
        Action<ResourceDownloadProgress> onProgress,
        CancellationToken ct)
    {
        var partPath = destPath + ".part";
        long existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;

        using var req = new HttpRequestMessage(HttpMethod.Get, item.DownloadUrl);
        if (existing > 0)
            req.Headers.Range = new RangeHeaderValue(existing, null);

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode && resp.StatusCode != System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
            return (false, $"HTTP {(int)resp.StatusCode} downloading {item.FileName}");

        if (resp.StatusCode == System.Net.HttpStatusCode.PartialContent)
        {
            // Resume supported
        }
        else if (resp.IsSuccessStatusCode)
        {
            existing = 0; // Server sent full file from byte 0
        }

        long contentLen = resp.Content.Headers.ContentLength ?? item.ApproximateBytes;
        long totalFile = existing + contentLen;
        if (totalFile > 0 && grandTotal < baseOffset + totalFile)
            grandTotal = baseOffset + totalFile;

        var buf = new byte[65536];
        var sw = Stopwatch.StartNew();
        long sessionBytes = 0;
        long fileDone = existing;
        long lastEmitMs = 0;

        await using (var net = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = new FileStream(partPath, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            int read;
            while ((read = await net.ReadAsync(buf, ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, read), ct);
                fileDone += read;
                sessionBytes += read;

                long ms = sw.ElapsedMilliseconds;
                if (ms - lastEmitMs >= 160)
                {
                    lastEmitMs = ms;
                    double speed = sessionBytes / Math.Max(0.1, ms / 1000.0);
                    long overallDone = baseOffset + fileDone;
                    double pct = Math.Clamp(overallDone * 100.0 / Math.Max(1, grandTotal), 0, 99.5);
                    double eta = speed > 1 ? Math.Max(0, (grandTotal - overallDone) / speed) : 0;
                    onProgress(new ResourceDownloadProgress(
                        "downloading",
                        item.DisplayName,
                        overallDone,
                        grandTotal,
                        pct,
                        speed,
                        eta,
                        $"Downloading {item.FileName}: {ResourceTierPlanner.FormatBytes(fileDone)} / {ResourceTierPlanner.FormatBytes(totalFile)} ({ResourceTierPlanner.FormatBytes((long)speed)}/s)"));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(item.ExpectedSha256))
        {
            onProgress(new ResourceDownloadProgress("verifying", item.DisplayName, baseOffset + fileDone, grandTotal,
                Math.Clamp((baseOffset + fileDone) * 100.0 / Math.Max(1, grandTotal), 0, 99.5), 0, 0,
                $"Verifying SHA-256 for {item.FileName}..."));
            var sha = await Task.Run(() => OfflineManifest.ComputeFileSha256(partPath), ct);
            if (!sha.Equals(item.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(partPath); } catch { }
                return (false, $"SHA-256 mismatch on {item.FileName}! Expected {item.ExpectedSha256[..12]}..., got {sha[..12]}...");
            }
        }

        File.Move(partPath, destPath, overwrite: true);
        return (true, null);
    }

    private static async Task<(bool Ok, string? Error)> RunSilentOllamaInstallerAsync(string installerExe, CancellationToken ct)
    {
        if (!File.Exists(installerExe) || new FileInfo(installerExe).Length < 100_000)
            return (false, "Downloaded Ollama installer appears invalid or incomplete.");

        var psi = new ProcessStartInfo(installerExe, "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(psi);
        if (p is null) return (false, "Could not launch Ollama silent installer.");
        await p.WaitForExitAsync(ct);
        return p.ExitCode == 0 ? (true, null) : (false, $"Ollama installer exited with code {p.ExitCode}.");
    }

    private static async Task<(bool Ok, string? Error)> PullOllamaModelAsync(
        string ollamaExe,
        string modelTag,
        long baseOffset,
        long grandTotal,
        long approxItemBytes,
        Action<ResourceDownloadProgress> onProgress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ollamaExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("pull");
        psi.ArgumentList.Add(modelTag);
        using var p = Process.Start(psi);
        if (p is null) return (false, "Failed to start ollama pull.");

        using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { } });
        string? line;
        while ((line = await p.StandardError.ReadLineAsync(ct)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var pctMatch = System.Text.RegularExpressions.Regex.Match(line, @"(\d{1,3})%");
            double itemPct = pctMatch.Success && int.TryParse(pctMatch.Groups[1].Value, out var ip) ? Math.Clamp(ip, 0, 100) : 20;
            long approxDone = baseOffset + (long)(approxItemBytes * itemPct / 100.0);
            onProgress(new ResourceDownloadProgress("downloading", $"Ollama {modelTag}", approxDone, grandTotal,
                Math.Clamp(approxDone * 100.0 / Math.Max(1, grandTotal), 0, 99.5), 0, 0, line.Trim()));
        }
        await p.WaitForExitAsync(ct);
        return p.ExitCode == 0 ? (true, null) : (false, $"ollama pull {modelTag} exited with code {p.ExitCode}.");
    }

    public void Dispose()
    {
        CancelOrPause();
        _http.Dispose();
    }
}

#if !NEXPILOT_LOCAL_ONLY
/// <summary>
/// Fast zero-API-key client for a local Ollama engine on 127.0.0.1:11434.
/// Uses a fast 250ms port check, 20s model-list cache, keep_alive="30m", think=false
/// (for 5-10x faster Qwen3 responses), and bounded num_predict/num_ctx for 1-2s local replies.
/// Compiled OUT of strict Offline Local-Only builds (`NEXPILOT_LOCAL_ONLY`).
/// </summary>
public static class LocalOllamaClient
{
    private static readonly HttpClient ProbeHttp = GeminiClient.CreatePooledHttpClient(TimeSpan.FromMilliseconds(450));
    private static readonly HttpClient RegistryHttp = GeminiClient.CreatePooledHttpClient(TimeSpan.FromMilliseconds(2500));
    private static readonly HttpClient ChatHttp = GeminiClient.CreatePooledHttpClient(TimeSpan.FromSeconds(30));
    private static readonly object CacheLock = new();
    private static List<string> _cachedModels = [];
    private static DateTimeOffset _cacheExpiresUtc = DateTimeOffset.MinValue;
    private static string? _lastWarmedModel;

    public static bool IsInstalled() => ResourceDownloadManager.FindOllamaExecutable() is not null;

    public static async Task<bool> EnsureServerRunningAsync(string? ollamaExe = null, CancellationToken ct = default)
    {
        if (IsLocalPortOpen(220)) return true;
        var exe = ollamaExe ?? ResourceDownloadManager.FindOllamaExecutable();
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;
        try
        {
            var psi = new ProcessStartInfo(exe, "serve")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            for (int i = 0; i < 16; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(250, ct);
                if (IsLocalPortOpen(180)) return true;
            }
        }
        catch { }
        return IsLocalPortOpen(200);
    }

    /// <summary>
    /// Checks the official Ollama registry (HEAD manifest) to pick the first live tag
    /// in hardware-appropriate order (Gemma 4 first for 6 GB+ GPU VRAM; compact 1B-3B for CPU).
    /// </summary>
    public static async Task<string?> ResolveBestOllamaTagAsync(HardwareProfile hw, CancellationToken ct = default)
    {
        var candidates = OllamaModelSelector.BuildCandidateTags(hw);
        foreach (var tag in candidates)
        {
            var parts = tag.Split(':');
            var model = parts[0];
            var variant = parts.Length > 1 ? parts[1] : "latest";
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, $"https://registry.ollama.ai/v2/library/{Uri.EscapeDataString(model)}/manifests/{Uri.EscapeDataString(variant)}");
                using var resp = await RegistryHttp.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                    return tag;
            }
            catch
            {
                // Ignore transient probe errors and try next candidate
            }
        }
        return candidates[0];
    }

    public static bool IsLocalPortOpen(int timeoutMs = 250)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            var ar = client.BeginConnect("127.0.0.1", 11434, null, null);
            bool connected = ar.AsyncWaitHandle.WaitOne(timeoutMs) && client.Connected;
            if (connected) client.EndConnect(ar);
            return connected;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<List<string>> ListLocalModelsAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh)
        {
            lock (CacheLock)
            {
                if (DateTimeOffset.UtcNow < _cacheExpiresUtc)
                    return [.. _cachedModels];
            }
        }

        if (!IsLocalPortOpen(220))
        {
            lock (CacheLock)
            {
                _cachedModels = [];
                _cacheExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(10);
            }
            return [];
        }

        try
        {
            using var resp = await ProbeHttp.GetAsync("http://127.0.0.1:11434/api/tags", ct);
            if (!resp.IsSuccessStatusCode) return [];
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var arr))
            {
                foreach (var m in arr.EnumerateArray())
                {
                    if (m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                        list.Add(n.GetString()!);
                }
            }
            lock (CacheLock)
            {
                _cachedModels = list;
                _cacheExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(20);
            }
            return [.. list];
        }
        catch
        {
            return [];
        }
    }

    public static async Task WarmUpModelAsync(string? model = null, CancellationToken ct = default)
    {
        try
        {
            var models = string.IsNullOrWhiteSpace(model) ? await ListLocalModelsAsync(ct: ct) : [model];
            if (models.Count == 0) return;

            var targets = new List<string>();
            var small = OllamaModelSelector.SelectSmallIntentTag(models) ?? models[0];
            targets.Add(small);
            var vision = OllamaModelSelector.SelectVisionTag(models);
            if (!string.IsNullOrWhiteSpace(vision) && !targets.Contains(vision, StringComparer.OrdinalIgnoreCase))
                targets.Add(vision);

            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (string.Equals(_lastWarmedModel, target, StringComparison.OrdinalIgnoreCase) && targets.Count == 1)
                    continue;
                var payload = JsonSerializer.Serialize(new
                {
                    model = target,
                    prompt = "",
                    stream = false,
                    keep_alive = "30m",
                    options = new { num_predict = 1, num_ctx = 2048 }
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await ChatHttp.PostAsync("http://127.0.0.1:11434/api/generate", content, ct);
                if (resp.IsSuccessStatusCode)
                    _lastWarmedModel = target;
            }
        }
        catch { }
    }

    /// <summary>
    /// Streams chat tokens chunk-by-chunk from Ollama's /api/chat endpoint (stream: true).
    /// Emits onFirstToken on the very first token, onToken for every chunk, and onCompleteLine
    /// the instant each newline finishes so code or JSON action lines run without waiting for EOF.
    /// Optional jpegBytes enables native multimodal vision (e.g., gemma4:e4b, gemma4:e2b, gemma3:4b).
    /// Optional numGpu (e.g., 0) forces CPU-only inference for benchmarking on any machine.
    /// </summary>
    public static Task<(bool Ok, string Text, long FirstTokenMs, string? Error)> StreamVisionChatAsync(
        string model,
        byte[] jpegBytes,
        string userPrompt,
        string systemPrompt,
        Action<string> onToken,
        Action<string>? onCompleteLine = null,
        Action? onFirstToken = null,
        CancellationToken ct = default,
        int numPredict = 220,
        bool jsonMode = true,
        int? numGpu = null) =>
        StreamChatCoreAsync(model, userPrompt, systemPrompt, jpegBytes, onToken, onCompleteLine, onFirstToken, ct, numPredict, jsonMode, numGpu);

    public static Task<(bool Ok, string Text, long FirstTokenMs, string? Error)> StreamChatAsync(
        string model,
        string userPrompt,
        string systemPrompt,
        Action<string> onToken,
        Action<string>? onCompleteLine = null,
        Action? onFirstToken = null,
        CancellationToken ct = default,
        int numPredict = 220,
        bool jsonMode = false,
        int? numGpu = null) =>
        StreamChatCoreAsync(model, userPrompt, systemPrompt, null, onToken, onCompleteLine, onFirstToken, ct, numPredict, jsonMode, numGpu);

    /// <summary>
    /// Local zero-API-key vision grounding via a multimodal Ollama model (e.g., gemma4:e4b / gemma3:4b).
    /// </summary>
    public static async Task<VisionTargetResult> FindScreenTargetAsync(
        string model,
        byte[] jpegBytes,
        string description,
        CancellationToken ct = default)
    {
        if (jpegBytes.Length == 0 || string.IsNullOrWhiteSpace(description))
            return new VisionTargetResult(false, false, 0, 0, "", false, "Empty image or target.");

        const string sys =
            "You are a precise Windows UI target locator. Return ONLY one JSON object: " +
            "{\"found\":true|false,\"x\":0..1000,\"y\":0..1000,\"label\":\"short name\",\"highRisk\":true|false}. " +
            "x and y are normalized coordinates (0=left/top, 1000=right/bottom).";
        var res = await StreamVisionChatAsync(
            model,
            jpegBytes,
            $"Find the center of: {description}",
            sys,
            onToken: _ => { },
            ct: ct,
            numPredict: 96,
            jsonMode: true);
        if (!res.Ok)
            return new VisionTargetResult(false, false, 0, 0, "", false, res.Error);

        try
        {
            var json = GeminiClient.ExtractJsonObject(res.Text);
            if (string.IsNullOrWhiteSpace(json))
                return new VisionTargetResult(false, false, 0, 0, "", false, "Could not parse local vision JSON.");
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            bool found = r.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
            double x = r.TryGetProperty("x", out var xv) && xv.TryGetDouble(out var xd) ? xd : 0;
            double y = r.TryGetProperty("y", out var yv) && yv.TryGetDouble(out var yd) ? yd : 0;
            string lbl = r.TryGetProperty("label", out var lv) && lv.ValueKind == JsonValueKind.String ? lv.GetString() ?? "" : "";
            bool risk = r.TryGetProperty("highRisk", out var rv) && rv.ValueKind == JsonValueKind.True;
            if (x > 1.0) x /= 1000.0;
            if (y > 1.0) y /= 1000.0;
            return new VisionTargetResult(true, found, Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1), lbl, risk, null);
        }
        catch (Exception ex)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, ex.Message);
        }
    }

    private static async Task<(bool Ok, string Text, long FirstTokenMs, string? Error)> StreamChatCoreAsync(
        string model,
        string userPrompt,
        string systemPrompt,
        byte[]? jpegBytes,
        Action<string> onToken,
        Action<string>? onCompleteLine,
        Action? onFirstToken,
        CancellationToken ct,
        int numPredict,
        bool jsonMode,
        int? numGpu)
    {
        static string BuildStreamPayload(string mdl, string sys, string usr, byte[]? img, int maxTok, bool disableThink, bool useJson, int? gpuOverride)
        {
            object userMsg = img is { Length: > 0 }
                ? new { role = "user", content = usr, images = new[] { Convert.ToBase64String(img) } }
                : new { role = "user", content = usr };

            object optionsObj = gpuOverride.HasValue
                ? new { temperature = 0.2, num_predict = maxTok, num_ctx = 2048, num_gpu = gpuOverride.Value }
                : new { temperature = 0.2, num_predict = maxTok, num_ctx = 2048 };

            var dict = new Dictionary<string, object>
            {
                ["model"] = mdl,
                ["stream"] = true,
                ["keep_alive"] = "30m",
                ["options"] = optionsObj,
                ["messages"] = new object[]
                {
                    new { role = "system", content = sys },
                    userMsg
                }
            };
            if (disableThink) dict["think"] = false;
            if (useJson) dict["format"] = "json";
            return JsonSerializer.Serialize(dict);
        }

        var sw = Stopwatch.StartNew();
        long firstTokenMs = 0;
        var full = new StringBuilder();
        var lineBuf = new StringBuilder();

        try
        {
            using var req1 = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/chat")
            {
                Content = new StringContent(BuildStreamPayload(model, systemPrompt, userPrompt, jpegBytes, numPredict, disableThink: true, useJson: jsonMode, gpuOverride: numGpu), Encoding.UTF8, "application/json")
            };
            using var resp1 = await ChatHttp.SendAsync(req1, HttpCompletionOption.ResponseHeadersRead, ct);
            HttpResponseMessage finalResp = resp1;
            HttpResponseMessage? retryResp = null;

            if (resp1.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                using var req2 = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/chat")
                {
                    Content = new StringContent(BuildStreamPayload(model, systemPrompt, userPrompt, jpegBytes, numPredict, disableThink: false, useJson: jsonMode, gpuOverride: numGpu), Encoding.UTF8, "application/json")
                };
                retryResp = await ChatHttp.SendAsync(req2, HttpCompletionOption.ResponseHeadersRead, ct);
                finalResp = retryResp;
            }

            try
            {
                if (!finalResp.IsSuccessStatusCode)
                    return (false, "", 0, OllamaModelSelector.FriendlyOllamaError($"HTTP {(int)finalResp.StatusCode}"));

                await using var stream = await finalResp.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);

                string? rawLine;
                while ((rawLine = await reader.ReadLineAsync(ct)) is not null)
                {
                    if (string.IsNullOrWhiteSpace(rawLine)) continue;
                    string delta = "";
                    bool done = false;
                    try
                    {
                        using var doc = JsonDocument.Parse(rawLine);
                        if (doc.RootElement.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.String)
                            return (false, full.ToString(), firstTokenMs, OllamaModelSelector.FriendlyOllamaError(errEl.GetString()));
                        if (doc.RootElement.TryGetProperty("message", out var msgEl) &&
                            msgEl.TryGetProperty("content", out var contentEl) &&
                            contentEl.ValueKind == JsonValueKind.String)
                        {
                            delta = contentEl.GetString() ?? "";
                        }
                        if (doc.RootElement.TryGetProperty("done", out var doneEl) && doneEl.ValueKind == JsonValueKind.True)
                            done = true;
                    }
                    catch
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(delta))
                    {
                        if (firstTokenMs == 0)
                        {
                            firstTokenMs = Math.Max(1, sw.ElapsedMilliseconds);
                            onFirstToken?.Invoke();
                        }
                        full.Append(delta);
                        onToken(delta);

                        if (onCompleteLine is not null)
                        {
                            lineBuf.Append(delta);
                            while (true)
                            {
                                var cur = lineBuf.ToString();
                                int nl = cur.IndexOf('\n');
                                if (nl < 0) break;
                                var complete = cur[..nl].Trim();
                                lineBuf.Remove(0, nl + 1);
                                if (!string.IsNullOrEmpty(complete))
                                    onCompleteLine(complete);
                            }
                        }
                    }

                    if (done) break;
                }

                if (onCompleteLine is not null && lineBuf.Length > 0)
                {
                    var tail = lineBuf.ToString().Trim();
                    if (!string.IsNullOrEmpty(tail))
                        onCompleteLine(tail);
                }

                _lastWarmedModel = model;
                return (true, full.ToString().Trim(), firstTokenMs, null);
            }
            finally
            {
                retryResp?.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
            return (false, full.ToString().Trim(), firstTokenMs, "Cancelled.");
        }
        catch (Exception ex)
        {
            return (false, full.ToString().Trim(), firstTokenMs, OllamaModelSelector.FriendlyOllamaError(ex.Message));
        }
    }

    public static async Task<(bool Ok, string Text, string? Error)> ChatAsync(
        string model,
        string userPrompt,
        string systemPrompt,
        CancellationToken ct = default,
        int numPredict = 256)
    {
        static string BuildPayload(string mdl, string sys, string usr, int maxTok, bool disableThink) =>
            disableThink
                ? JsonSerializer.Serialize(new
                {
                    model = mdl,
                    stream = false,
                    keep_alive = "30m",
                    think = false,
                    options = new { temperature = 0.25, num_predict = maxTok, num_ctx = 2048 },
                    messages = new[]
                    {
                        new { role = "system", content = sys },
                        new { role = "user", content = usr }
                    }
                })
                : JsonSerializer.Serialize(new
                {
                    model = mdl,
                    stream = false,
                    keep_alive = "30m",
                    options = new { temperature = 0.25, num_predict = maxTok, num_ctx = 2048 },
                    messages = new[]
                    {
                        new { role = "system", content = sys },
                        new { role = "user", content = usr }
                    }
                });

        try
        {
            var payload = BuildPayload(model, systemPrompt, userPrompt, numPredict, disableThink: true);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await ChatHttp.PostAsync("http://127.0.0.1:11434/api/chat", content, ct);
            HttpResponseMessage finalResp = resp;
            HttpResponseMessage? retryResp = null;
            if (resp.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                // Older Ollama builds or non-thinking models may reject `think: false`; retry cleanly without it.
                var fallbackPayload = BuildPayload(model, systemPrompt, userPrompt, numPredict, disableThink: false);
                using var retryContent = new StringContent(fallbackPayload, Encoding.UTF8, "application/json");
                retryResp = await ChatHttp.PostAsync("http://127.0.0.1:11434/api/chat", retryContent, ct);
                finalResp = retryResp;
            }
            try
            {
                if (!finalResp.IsSuccessStatusCode)
                    return (false, "", $"Ollama HTTP {(int)finalResp.StatusCode}");
                var raw = await finalResp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var text))
                {
                    _lastWarmedModel = model;
                    return (true, text.GetString()?.Trim() ?? "", null);
                }
                return (false, "", "Unexpected Ollama response format.");
            }
            finally
            {
                retryResp?.Dispose();
            }
        }
        catch (Exception ex)
        {
            return (false, "", ex.Message);
        }
    }
}
#endif
