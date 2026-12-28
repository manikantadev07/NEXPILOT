using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OfflineReadinessStatus
{
    Supported,
    Missing,
    Failed,
    Untested
}

public sealed record OfflineModelSpec(
    string Id,
    string Role, // stt, planner, stt_optional
    string FileName,
    string SourceUrl,
    string ExpectedSha256,
    long ApproximateBytes,
    string RuntimeSubDir,
    bool Required,
    string Notes
);

public sealed record OfflineModelCheckResult(
    OfflineModelSpec Spec,
    string ExpectedPath,
    OfflineReadinessStatus Status,
    long ActualBytes,
    string? ActualSha256,
    string Message
);

public sealed record OfflineSubsystemProbe(
    string Subsystem, // Text, Speech, VoiceReply, Image, Video, Blender
    OfflineReadinessStatus Status,
    string Version,
    string? Path,
    string ProbeDetail,
    long ElapsedMs
);

/// <summary>
/// Pinned offline starter model manifest & SHA-256 verifier.
/// Never auto-downloads at runtime and never commits model weights to Git!
/// </summary>
public static class OfflineManifest
{
    public const string WhisperSmallFileName = "ggml-small.bin";
    public const string WhisperSmallSha256 = "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b";

    public const string Qwen3PlannerFileName = "Qwen3-4B-Q4_K_M.gguf";
    public const string Qwen3PlannerSha256 = "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5";

    public static string DefaultModelsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NexPilot", "OfflineModels");

    public static IReadOnlyList<OfflineModelSpec> StarterModels { get; } =
    [
        new(
            Id: "whisper-small-multilingual",
            Role: "stt",
            FileName: WhisperSmallFileName,
            SourceUrl: "https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-small.bin",
            ExpectedSha256: WhisperSmallSha256,
            ApproximateBytes: 488_000_000L,
            RuntimeSubDir: "runtime_whisper",
            Required: true,
            Notes: "Multilingual ggml-small.bin (supports Telugu, Hindi, English). Never substitute small.en."
        ),
        new(
            Id: "qwen3-4b-q4km-planner",
            Role: "planner",
            FileName: Qwen3PlannerFileName,
            SourceUrl: "https://huggingface.co/Qwen/Qwen3-4B-GGUF/blob/main/Qwen3-4B-Q4_K_M.gguf",
            ExpectedSha256: Qwen3PlannerSha256,
            ApproximateBytes: 2_500_000_000L,
            RuntimeSubDir: "runtime_llama",
            Required: true,
            Notes: "Local llama.cpp GGUF text planner via redirected stdin/stdout (no server, no port, no Ollama daemon)."
        ),
        new(
            Id: "vosk-small-te-optional",
            Role: "stt_optional",
            FileName: "vosk-model-small-te-0.42",
            SourceUrl: "https://alphacephei.com/vosk/models",
            ExpectedSha256: "",
            ApproximateBytes: 60_000_000L,
            RuntimeSubDir: "runtime_vosk",
            Required: false,
            Notes: "Optional non-OpenAI-origin Telugu speech pack folder (verify archive hash in local manifest)."
        )
    ];

    public static string ResolveModelsRoot(string? customFolder) =>
        !string.IsNullOrWhiteSpace(customFolder) && Directory.Exists(customFolder)
            ? customFolder.Trim()
            : DefaultModelsRoot;

    public static string ComputeFileSha256(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static OfflineModelCheckResult VerifyModel(OfflineModelSpec spec, string modelsRoot, bool computeFullHash = true)
    {
        var path = Path.Combine(modelsRoot, spec.FileName);
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Missing, 0, null,
                $"Missing '{spec.FileName}' in {modelsRoot}. Stage offline bundle or choose a replacement folder.");
        }

        if (Directory.Exists(path))
        {
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Supported, 0, null,
                $"Directory pack '{spec.FileName}' found locally.");
        }

        var fi = new FileInfo(path);
        if (fi.Length == 0)
        {
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Failed, 0, null,
                $"Corrupt empty file '{spec.FileName}'.");
        }

        if (!computeFullHash || string.IsNullOrWhiteSpace(spec.ExpectedSha256))
        {
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Untested, fi.Length, null,
                $"Found ({fi.Length / (1024.0 * 1024.0):0.#} MB); full SHA-256 verification not yet run.");
        }

        try
        {
            var actual = ComputeFileSha256(path);
            if (!actual.Equals(spec.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Failed, fi.Length, actual,
                    $"SHA-256 mismatch for '{spec.FileName}'! Expected {spec.ExpectedSha256[..12]}..., got {actual[..12]}... Choose a valid replacement folder.");
            }
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Supported, fi.Length, actual,
                $"Verified SHA-256 ({fi.Length / (1024.0 * 1024.0):0.#} MB).");
        }
        catch (Exception ex)
        {
            return new OfflineModelCheckResult(spec, path, OfflineReadinessStatus.Failed, fi.Length, null,
                $"Could not hash '{spec.FileName}': {ex.Message}");
        }
    }

    public static bool IsForbiddenEnglishOnlyWhisper(string? fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath)) return false;
        var fn = Path.GetFileName(fileNameOrPath).ToLowerInvariant();
        return fn.Contains("small.en") || fn.Contains("base.en") || fn.Contains("tiny.en") || fn.Contains("medium.en");
    }
}
