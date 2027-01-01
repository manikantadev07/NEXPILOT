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
            ollamaTag = OllamaModelSelector.GetPreferredTag(hw);
            llmBytes = OllamaModelSelector.EstimateBytes(ollamaTag);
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

/// <summary>
/// Hardware-aware Ollama library tag selector (verified tags from ollama.com/library).
/// Prefers Gemma 4 first when NVIDIA GPU VRAM >= 6 GB (quantized ~7B-8B class),
/// and compact 1B-3B CPU-friendly Gemma 3 / Qwen 3 / Llama 3.2 models when no GPU is present.
/// Also provides fast JSON action-line parsing and student-friendly error phrasing.
/// </summary>
public static class OllamaModelSelector
{
    public static IReadOnlyList<string> BuildCandidateTags(HardwareProfile hw)
    {
        double vram = hw.GpuVramGb ?? 0.0;
        if (vram >= 6.0)
        {
            // GPU with >= 6 GB VRAM: try Gemma 4 first (e4b = ~8B total / ~4B effective), then compact 7B-8B fallbacks.
            return ["gemma4:e4b", "gemma4:e2b", "qwen3:8b", "gemma3:4b", "llama3.1:8b"];
        }
        // CPU-only or < 6 GB VRAM: stay fast with ~1B-3B models (0.8-2.0 GB downloads).
        return ["gemma3:1b", "qwen3:1.7b", "llama3.2:3b", "llama3.2:1b", "gemma4:e2b"];
    }

    public static string GetPreferredTag(HardwareProfile hw) => BuildCandidateTags(hw)[0];

    public static long EstimateBytes(string tag) => tag.ToLowerInvariant() switch
    {
        "gemma4:e4b" => 9_600_000_000L,
        "gemma4:e2b" => 7_200_000_000L,
        "gemma4:12b" => 7_600_000_000L,
        "qwen3:8b" => 5_200_000_000L,
        "llama3.1:8b" => 4_900_000_000L,
        "gemma3:4b" => 3_400_000_000L,
        "llama3.2:3b" => 2_000_000_000L,
        "qwen3:1.7b" => 1_400_000_000L,
        "llama3.2:1b" => 1_300_000_000L,
        "gemma3:1b" => 815_000_000L,
        _ => 2_500_000_000L
    };

    /// <summary>
    /// Picks the smallest fast installed model for quick intent detection and short commands.
    /// </summary>
    public static string? SelectSmallIntentTag(IReadOnlyList<string> installed)
    {
        if (installed.Count == 0) return null;
        string[] preferredSmallOrder = ["gemma3:1b", "llama3.2:1b", "qwen3:1.7b", "llama3.2:3b", "gemma3:4b", "gemma4:e2b", "gemma4:e4b"];
        foreach (var p in preferredSmallOrder)
        {
            var hit = installed.FirstOrDefault(m => m.Equals(p, StringComparison.OrdinalIgnoreCase) || m.StartsWith(p + "-", StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return installed[0];
    }

    public static IReadOnlyList<string> BuildVisionCandidateTags(HardwareProfile hw)
    {
        double vram = hw.GpuVramGb ?? 0.0;
        if (vram >= 6.0)
            return ["gemma4:e4b", "gemma4:e2b", "gemma3:4b", "qwen2.5vl:7b", "llava:7b"];
        return ["gemma3:4b", "gemma4:e2b", "moondream", "llava:7b"];
    }

    public static bool IsVisionCapable(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var t = tag.Trim().ToLowerInvariant();
        if (t.StartsWith("gemma4", StringComparison.Ordinal)) return true;
        if (t.StartsWith("gemma3:4b", StringComparison.Ordinal) ||
            t.StartsWith("gemma3:12b", StringComparison.Ordinal) ||
            t.StartsWith("gemma3:27b", StringComparison.Ordinal)) return true;
        return t.Contains("vl", StringComparison.Ordinal) ||
               t.Contains("vision", StringComparison.Ordinal) ||
               t.StartsWith("llava", StringComparison.Ordinal) ||
               t.StartsWith("moondream", StringComparison.Ordinal) ||
               t.StartsWith("minicpm-v", StringComparison.Ordinal) ||
               t.StartsWith("pixtral", StringComparison.Ordinal);
    }

    /// <summary>
    /// Selects the best installed multimodal (vision-capable) Ollama tag for live screen understanding.
    /// Returns null if only text-only models are installed so callers can fall back cleanly to UIA + OCR.
    /// </summary>
    public static string? SelectVisionTag(IReadOnlyList<string> installed)
    {
        if (installed.Count == 0) return null;
        string[] preferredVisionOrder =
        [
            "gemma4:e4b", "gemma4:e2b", "gemma4:12b",
            "gemma3:4b", "gemma3:12b",
            "qwen2.5vl:7b", "qwen3-vl", "llama3.2-vision", "llava:7b", "moondream"
        ];
        foreach (var p in preferredVisionOrder)
        {
            var hit = installed.FirstOrDefault(m =>
                m.Equals(p, StringComparison.OrdinalIgnoreCase) ||
                m.StartsWith(p + "-", StringComparison.OrdinalIgnoreCase) ||
                m.StartsWith(p + ":", StringComparison.OrdinalIgnoreCase));
            if (hit is not null && IsVisionCapable(hit)) return hit;
        }
        return installed.FirstOrDefault(IsVisionCapable);
    }

    public static bool IsHeavyTask(string? userInput)
    {
        var s = (userInput ?? "").Trim();
        if (s.Length > 140) return true;
        var low = s.ToLowerInvariant();
        return low.Contains("blender") || low.Contains("unity") || low.Contains("code") ||
               low.Contains("website") || low.Contains("script") || low.Contains("research") ||
               low.Contains("summarize") || low.Contains("explain in detail") || low.Contains("essay") ||
               low.Contains("email") || low.Contains("మెయిల్") || low.Contains("కోడ్");
    }

    public static bool NeedsScreenCapture(string? userInput)
    {
        var low = (userInput ?? "").ToLowerInvariant();
        return low.Contains("click") || low.Contains("screen") || low.Contains("button") ||
               low.Contains("where is") || low.Contains("read ") || low.Contains("play ") ||
               low.Contains("క్లిక్") || low.Contains("స్క్రీన్") || low.Contains("బటన్") ||
               low.Contains("ఎక్కడ") || low.Contains("చదువు");
    }

    /// <summary>
    /// Parses one complete line of structured NDJSON action output (e.g. {"action":"open_app","target":"Chrome"}).
    /// Returns null for plain text replies or invalid/unsafe commands.
    /// </summary>
    public static ActionProposal? ParseActionLine(string? line, long generation)
    {
        var raw = (line ?? "").Trim();
        if (!raw.StartsWith('{') || !raw.EndsWith('}')) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            string? GetStr(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            int GetInt(string k, int fb) => root.TryGetProperty(k, out var v) && v.TryGetInt32(out var i) ? i : fb;

            var action = (GetStr("action") ?? GetStr("type") ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(action)) return null;
            var target = GetStr("target") ?? GetStr("name");
            var url = GetStr("url");
            var text = GetStr("text");
            var dir = GetStr("direction");
            int amount = GetInt("amount", 3);
            var id = $"ol-{Guid.NewGuid():N}";

            var prop = action switch
            {
                "open_app" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.OpenApp, generation, Target: target),
                "open_site" when !string.IsNullOrWhiteSpace(url) => new ActionProposal(id, ActionType.OpenSite, generation, Url: url),
                "switch_tab" => new ActionProposal(id, ActionType.SwitchTab, generation, Direction: (dir ?? "next").ToLowerInvariant(), Target: target, Amount: Math.Clamp(amount, 1, 9)),
                "scroll" => new ActionProposal(id, ActionType.Scroll, generation, Direction: (dir ?? "down").ToLowerInvariant(), Amount: Math.Clamp(amount, 1, CommandParser.MaxScrollNotches)),
                "click" or "click_named_control" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.ClickNamedControl, generation, Target: target),
                "double_click" or "double_click_target" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.DoubleClickScreenTarget, generation, Target: target),
                "right_click" or "right_click_target" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.RightClickScreenTarget, generation, Target: target),
                "move_mouse" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.MoveMouseToTarget, generation, Target: target),
                "drag_mouse" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.DragMouseBetweenTargets, generation, Target: target, TargetTo: GetStr("targetTo") ?? GetStr("to")),
                "type" or "type_text" when !string.IsNullOrWhiteSpace(text) => new ActionProposal(id, ActionType.TypeText, generation, Text: text),
                "press_key" when !string.IsNullOrWhiteSpace(target) => new ActionProposal(id, ActionType.PressKey, generation, Target: target),
                "system_volume" => new ActionProposal(id, ActionType.SystemVolume, generation, Direction: (dir ?? "up").ToLowerInvariant(), Amount: Math.Clamp(amount, 0, 100)),
                "system_brightness" => new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: (dir ?? "up").ToLowerInvariant(), Amount: Math.Clamp(amount, 0, 100)),
                "window_action" when !string.IsNullOrWhiteSpace(dir) => new ActionProposal(id, ActionType.WindowAction, generation, Direction: dir.ToLowerInvariant(), Target: target),
                _ => null
            };
            return prop is not null && ActionDispatcher.ValidateProposal(prop) is null ? prop : null;
        }
        catch
        {
            return null;
        }
    }

    public static string FriendlyOllamaError(string? rawError)
    {
        var low = (rawError ?? "").ToLowerInvariant();
        if (low.Contains("connection refused") || low.Contains("actively refused") || low.Contains("unreachable"))
            return "Local AI isn't running yet. Open the Setup screen to start Ollama with one click, or keep using quick commands.";
        if (low.Contains("timed out") || low.Contains("timeout") || low.Contains("canceled"))
            return "That took a bit too long on this PC. Try a shorter command or a smaller local model.";
        if (low.Contains("out of memory") || low.Contains("cuda") || low.Contains("memory"))
            return "Your PC ran low on memory for this model. Switch to a smaller 1B-3B model in Setup.";
        if (low.Contains("404") || low.Contains("not found"))
            return "Your offline AI model isn't downloaded yet. Click Download Offline Model once to save it on this PC.";
        return "Local AI hit a temporary snag. Quick app, tab, and typing commands still work right away.";
    }
}
