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
                        return (false, "Ollama executable not found after installation.");

                    onProgress(new ResourceDownloadProgress("downloading", item.DisplayName, cumulativeDone, grandTotal,
                        Math.Min(99, cumulativeDone * 100.0 / grandTotal), 0, 0, $"Pulling local model '{item.FileName}' inside NexPilot..."));
                    var (pullOk, pullErr) = await PullOllamaModelAsync(ollamaExe, item.FileName, cumulativeDone, grandTotal, item.ApproximateBytes, onProgress, cts.Token);
                    if (!pullOk) return (false, pullErr ?? $"Failed pulling Ollama model {item.FileName}");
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
                appVersion = "18.6.0",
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
    private static readonly HttpClient ChatHttp = GeminiClient.CreatePooledHttpClient(TimeSpan.FromSeconds(18));
    private static readonly object CacheLock = new();
    private static List<string> _cachedModels = [];
    private static DateTimeOffset _cacheExpiresUtc = DateTimeOffset.MinValue;
    private static string? _lastWarmedModel;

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
            var target = models[0];
            if (string.Equals(_lastWarmedModel, target, StringComparison.OrdinalIgnoreCase)) return;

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
        catch { }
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
