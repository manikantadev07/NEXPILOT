using System.Text.Json.Serialization;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceTierId
{
    UltraLight,
    Balanced,
    Performance,
    StudioPro
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalEngineChoice
{
    PrivateGgufStdio,
    OllamaLocal
}

public sealed record HardwareProfile(
    double TotalRamGb,
    double FreeDiskGb,
    int CpuCores,
    string? GpuName = null,
    double? GpuVramGb = null
);

public sealed record ResourceDownloadItem(
    string Id,
    string DisplayName,
    string Role, // stt_model, llm_model, ollama_installer, ollama_model
    string FileName,
    string DownloadUrl,
    string ExpectedSha256, // empty when unpinned optional tier (never fabricate hashes!)
    long ApproximateBytes,
    string TargetSubDir,
    bool IsOptional,
    string Notes
);

public sealed record ResourceTierPlan(
    ResourceTierId TierId,
    string TierLabel,
    string TierSummaryTe,
    long TotalBytes,
    int RecommendedThreads,
    string OllamaModelTag,
    string WhisperModelFile,
    string LlmModelFile,
    List<ResourceDownloadItem> Items,
    string? Warning
);

/// <summary>
/// Pure hardware-adaptive offline resource tier planner.
/// Inspects RAM, free disk space, CPU cores, and optional GPU VRAM to pick the fastest,
/// safest model size (MB/GB) for low-end through high-end Windows PCs.
/// Zero API keys required. Pinned SHA-256 hashes are included ONLY for verified starter files.
/// </summary>
public static class ResourceTierPlanner
{
    public const string OllamaOfficialInstallerUrl = "https://ollama.com/download/OllamaSetup.exe";
    public const string WhisperBaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin";
    public const string WhisperSmallUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin";
    public const string Qwen3_1_7bUrl = "https://huggingface.co/Qwen/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf";
    public const string Qwen3_4bUrl = "https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf";
    public const string Qwen3_8bUrl = "https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/main/Qwen3-8B-Q4_K_M.gguf";
    public const string Qwen3_14bUrl = "https://huggingface.co/Qwen/Qwen3-14B-GGUF/resolve/main/Qwen3-14B-Q4_K_M.gguf";

    public static ResourceTierPlan SelectBestTier(HardwareProfile hw, LocalEngineChoice engine = LocalEngineChoice.PrivateGgufStdio)
    {
        var ram = Math.Max(1.0, hw.TotalRamGb);
        var disk = Math.Max(0.0, hw.FreeDiskGb);
        var vram = hw.GpuVramGb ?? 0.0;

        ResourceTierId tier;
        if (ram < 6.0 || disk < 4.5)
            tier = ResourceTierId.UltraLight;
        else if ((ram >= 24.0 || vram >= 10.0) && disk >= 18.0)
            tier = ResourceTierId.StudioPro;
        else if (vram > 0.0 && vram <= 6.5 && ram < 24.0)
            // Keep 100% of weights + KV cache inside 4-6 GB VRAM (e.g. RTX 3050 6GB)
            // instead of spilling an 8B model into CPU RAM, unlocking fast ~1-2s replies!
            tier = ResourceTierId.Balanced;
        else if ((ram >= 12.0 || vram >= 6.0) && disk >= 10.0)
            tier = ResourceTierId.Performance;
        else
            tier = ResourceTierId.Balanced;

        return BuildPlanForTier(tier, hw, engine);
    }

    public static ResourceTierPlan BuildPlanForTier(ResourceTierId tier, HardwareProfile hw, LocalEngineChoice engine = LocalEngineChoice.PrivateGgufStdio)
    {
        int threads = Math.Clamp(hw.CpuCores / 2, 2, 8);
        var items = new List<ResourceDownloadItem>();
        string label;
        string summaryTe;
        string ollamaTag;
        string whisperFile;
        string whisperUrl;
        string whisperSha;
        long whisperBytes;
        string llmFile;
        string llmUrl;
        string llmSha;
        long llmBytes;

        switch (tier)
        {
            case ResourceTierId.UltraLight:
                label = "Ultra-Light (Low RAM / Fast)";
                summaryTe = "తక్కువ RAM ఉన్న పీసీల కోసం వేగవంతమైన ~1.25 GB ప్యాక్ (తెలుగు + ఇంగ్లీష్ + హిందీ).";
                ollamaTag = "qwen3:1.7b";
                whisperFile = "ggml-base.bin";
                whisperUrl = WhisperBaseUrl;
                whisperSha = "";
                whisperBytes = 148_000_000L;
                llmFile = "Qwen3-1.7B-Q4_K_M.gguf";
                llmUrl = Qwen3_1_7bUrl;
                llmSha = "";
                llmBytes = 1_100_000_000L;
                break;

            case ResourceTierId.Performance:
                label = "Performance (12–23 GB RAM)";
                summaryTe = "మధ్యస్థ-వేగవంతమైన పీసీల కోసం హై-క్వాలిటీ ~5.5 GB ప్యాక్.";
                ollamaTag = "qwen3:8b";
                whisperFile = OfflineManifest.WhisperSmallFileName;
                whisperUrl = WhisperSmallUrl;
                whisperSha = OfflineManifest.WhisperSmallSha256;
                whisperBytes = 488_000_000L;
                llmFile = "Qwen3-8B-Q4_K_M.gguf";
                llmUrl = Qwen3_8bUrl;
                llmSha = "";
                llmBytes = 5_000_000_000L;
                break;

            case ResourceTierId.StudioPro:
                label = "Studio Pro (24+ GB RAM / GPU)";
                summaryTe = "హై-ఎండ్ పీసీ / GPU కోసం గరిష్ట నాణ్యత ~9.5 GB ప్యాక్.";
                ollamaTag = "qwen3:14b";
                whisperFile = OfflineManifest.WhisperSmallFileName;
                whisperUrl = WhisperSmallUrl;
                whisperSha = OfflineManifest.WhisperSmallSha256;
                whisperBytes = 488_000_000L;
                llmFile = "Qwen3-14B-Q4_K_M.gguf";
                llmUrl = Qwen3_14bUrl;
                llmSha = "";
                llmBytes = 9_000_000_000L;
                break;

            default:
                label = "Balanced (Recommended · 8 GB+ RAM)";
                summaryTe = "అన్ని పనులకు బెస్ట్ బ్యాలెన్స్ ~3.0 GB ప్యాక్ (Pinned SHA-256 వెరిఫైడ్!).";
                ollamaTag = "qwen3:4b";
                whisperFile = OfflineManifest.WhisperSmallFileName;
                whisperUrl = WhisperSmallUrl;
                whisperSha = OfflineManifest.WhisperSmallSha256;
                whisperBytes = 488_000_000L;
                llmFile = OfflineManifest.Qwen3PlannerFileName;
                llmUrl = Qwen3_4bUrl;
                llmSha = OfflineManifest.Qwen3PlannerSha256;
                llmBytes = 2_500_000_000L;
                break;
        }

        if (engine == LocalEngineChoice.OllamaLocal)
        {
            items.Add(new ResourceDownloadItem(
                Id: "ollama-setup",
                DisplayName: "Ollama Local Engine (Silent In-App Install)",
                Role: "ollama_installer",
                FileName: "OllamaSetup.exe",
                DownloadUrl: OllamaOfficialInstallerUrl,
                ExpectedSha256: "",
                ApproximateBytes: 750_000_000L,
                TargetSubDir: "installers",
                IsOptional: false,
                Notes: "Official Ollama Windows installer (downloaded & installed directly inside NexPilot — no Chrome needed)."));
            items.Add(new ResourceDownloadItem(
                Id: $"ollama-{ollamaTag}",
                DisplayName: $"Local Model: {ollamaTag}",
                Role: "ollama_model",
                FileName: ollamaTag,
                DownloadUrl: "",
                ExpectedSha256: "",
                ApproximateBytes: llmBytes,
                TargetSubDir: "ollama",
                IsOptional: false,
                Notes: $"Pulled locally via 'ollama pull {ollamaTag}' (zero API keys, zero proxy)."));
        }
        else
        {
            items.Add(new ResourceDownloadItem(
                Id: $"whisper-{whisperFile}",
                DisplayName: $"Multilingual Speech ({whisperFile})",
                Role: "stt_model",
                FileName: whisperFile,
                DownloadUrl: whisperUrl,
                ExpectedSha256: whisperSha,
                ApproximateBytes: whisperBytes,
                TargetSubDir: "",
                IsOptional: false,
                Notes: "Supports Telugu, Hindi, and English offline."));
            items.Add(new ResourceDownloadItem(
                Id: $"llm-{llmFile}",
                DisplayName: $"Local AI Planner ({llmFile})",
                Role: "llm_model",
                FileName: llmFile,
                DownloadUrl: llmUrl,
                ExpectedSha256: llmSha,
                ApproximateBytes: llmBytes,
                TargetSubDir: "",
                IsOptional: false,
                Notes: "Runs privately via llama-cli.exe stdio (zero server, zero port)."));
        }

        long totalBytes = items.Sum(i => i.ApproximateBytes);
        double totalGb = totalBytes / (1024.0 * 1024.0 * 1024.0);
        string? warning = hw.FreeDiskGb < totalGb + 1.0
            ? $"Low disk space: {hw.FreeDiskGb:0.0} GB free, recommended ~{totalGb + 1.0:0.0} GB for safe staging."
            : null;

        return new ResourceTierPlan(tier, label, summaryTe, totalBytes, threads, ollamaTag, whisperFile, llmFile, items, warning);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
        if (bytes >= 1024L * 1024)
            return $"{bytes / (1024.0 * 1024):0.0} MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
