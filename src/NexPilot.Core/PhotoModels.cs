using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhotoOperation
{
    Open,
    Place,
    Inspect,
    Select,
    Mask,
    Transform,
    Retouch,
    Adjust,
    SetEffect,
    EditText,
    LayerOrder,
    Preview,
    Compare,
    Save,
    Export,
    Cancel,
    Undo,
    Redo,
    UndoLayerOnly,
    ShowVersion,
    Batch,
    Verify
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhotoRole
{
    Subject,
    Background,
    Texture,
    Logo,
    StyleRef
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhotoEditorCapability
{
    DirectApiScript,
    UiAutomation,
    ManualOnly,
    Unavailable
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhotoChecklistStatus
{
    Planned,
    Completed,
    Unchanged,
    Uncertain,
    Blocked
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhotoJobState
{
    Planned,
    AwaitingInput,
    PreviewReady,
    Exported,
    Verified,
    Partial,
    Cancelled,
    Blocked,
    Failed
}

public sealed record PhotoRgba(byte R, byte G, byte B, byte A = 255)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public sealed record PhotoInputSpec(
    string InputId,
    string QueryOrPath,
    PhotoRole Role,
    string? ResolvedPath = null,
    string? PersonId = null,
    int? CandidateNumber = null,
    bool ExplicitlyNamed = false
);

public sealed record PhotoMaskRegion(
    string MaskId,
    string Label,
    string? PersonId = null,
    string? SubRegion = null, // shirt, face, hair, hands, object, background
    string? MaskPngPath = null,
    int X = 0,
    int Y = 0,
    int Width = 0,
    int Height = 0,
    bool Protected = false
);

public sealed record PhotoLayerSpec(
    string LayerId,
    string Name,
    string Kind, // source, background, subject_cutout, recolor_adjust, retouch_patch, light_adjust, effect, text, logo, composite_person
    bool Visible = true,
    double Opacity = 1.0,
    string BlendMode = "normal",
    bool Protected = false,
    string? MaskId = null,
    string? AssetPath = null,
    string? TextContent = null,
    Dictionary<string, string>? Parameters = null
);

public sealed record PhotoEditChecklistItem(
    string Id,
    string UserPhrase,
    string? SourceId,
    string Target,
    PhotoOperation Operation,
    double? Strength = null,
    bool IsRelative = false,
    List<string>? Restrictions = null,
    string? Reference = null,
    int Order = 0,
    string ExpectedResult = "",
    string VerificationMethod = "",
    PhotoChecklistStatus Status = PhotoChecklistStatus.Planned,
    string? Notes = null
);

public sealed record PhotoPlanStep(
    string StepId,
    PhotoOperation Operation,
    string Target,
    string? LayerId = null,
    string? SourceInputId = null,
    PhotoRgba? Color = null,
    string? ColorName = null,
    double Strength = 1.0,
    bool IsRelative = false,
    double? RelativeMultiplier = null,
    bool OnlyScope = false,
    string? TextContent = null,
    string? FontFamily = null,
    string? AspectRatio = null,
    Dictionary<string, string>? Parameters = null,
    string ExpectedResult = "",
    string ReadbackCheck = "",
    string RecoveryPath = "Restore previous checkpoint",
    bool Enabled = true
);

public sealed record PhotoSelfCorrection(
    string Discarded,
    string Chosen,
    string Phrase
);

public sealed record PhotoEditorInfo(
    string Id,
    string DisplayName,
    bool Installed,
    string? ExecutablePath,
    string? Version,
    bool SupportsLayers,
    bool SupportsMasks,
    bool SupportsScripting,
    PhotoEditorCapability IntegrationMode,
    string Notes
);

public sealed record PhotoEditPlan
{
    public string JobId { get; set; } = $"photo-{Guid.NewGuid().ToString("N")[..10]}";
    public string? BriefId { get; set; }
    public string ProjectId { get; set; } = $"p-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";
    public string BriefOriginal { get; set; } = "";
    public string Language { get; set; } = "auto"; // te, te-en, en, hi, mixed
    public string EditorPreference { get; set; } = "auto"; // auto, photoshop, gimp, affinity, paint.net, krita, mspaint, local
    public bool EditorExplicitlyRequested { get; set; }
    public bool ShowVisibleSteps { get; set; }
    public bool UseActiveProject { get; set; }
    public bool PreviewOnly { get; set; }
    public bool FinalExportRequested { get; set; }
    public bool TransparentOutput { get; set; }
    public string? AspectRatio { get; set; } // 4:5, 16:9, 9:16, 1:1
    public string? ExportFormat { get; set; } // png, jpg, jpeg, webp, tiff
    public string? ExportFolder { get; set; }
    public int? TargetWidth { get; set; }
    public int? TargetHeight { get; set; }
    public int? JpegQuality { get; set; } = 94;
    public int? RequestedVersion { get; set; }
    public string? UndoTargetLayer { get; set; }
    public int? SelectedCandidateNumber { get; set; }
    public bool IsBatchRequest { get; set; }
    public bool IsCancelRequest { get; set; }
    public string? DedupeKey { get; set; }
    public List<PhotoInputSpec> Inputs { get; set; } = [];
    public List<PhotoPlanStep> Steps { get; set; } = [];
    public List<PhotoEditChecklistItem> Checklist { get; set; } = [];
    public List<string> NegativeConstraints { get; set; } = [];
    public List<string> ProtectedRegions { get; set; } = [];
    public List<string> Exceptions { get; set; } = [];
    public List<PhotoSelfCorrection> SelfCorrections { get; set; } = [];
    public List<string> Conflicts { get; set; } = [];
    public List<string> Questions { get; set; } = [];
    public List<string> UnknownEffects { get; set; } = [];
    public List<string> MissingCapabilities { get; set; } = [];
}

public sealed record PhotoCandidateFile(
    int Number,
    string Path,
    string FileName,
    string DirectoryName,
    long SizeBytes,
    DateTimeOffset ModifiedUtc
);

public sealed record PhotoResolutionResult(
    bool Found,
    bool Ambiguous,
    bool MissingExplicitFile,
    List<PhotoCandidateFile> Candidates,
    string? Question = null,
    string? Error = null
);

public sealed record PhotoProjectVersion(
    int VersionNumber,
    string Label,
    string CompositePreviewPath,
    string RecipeSnapshotPath,
    DateTimeOffset CreatedAtUtc,
    bool Approved = false
);

public sealed record PhotoProjectState
{
    public string ProjectId { get; set; } = "";
    public string ProjectDir { get; set; } = "";
    public string ActiveDocumentPath { get; set; } = "";
    public string OriginalSourcePath { get; set; } = "";
    public string OriginalCopyPath { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Format { get; set; } = "";
    public bool HasAlpha { get; set; }
    public string Orientation { get; set; } = "normal";
    public string ColorProfile { get; set; } = "sRGB";
    public int BitDepth { get; set; } = 32;
    public string ActiveEditor { get; set; } = "NexPilot Local Layered Engine";
    public string? LastTargetLayerId { get; set; }
    public string? LastTargetPersonId { get; set; }
    public string? LastTargetRegion { get; set; }
    public string? PreviousBackgroundPath { get; set; }
    public string? CurrentBackgroundPath { get; set; }
    public string? LastExportPath { get; set; }
    public string? LastExportFormat { get; set; }
    public string? LastPreviewPath { get; set; }
    public string? LastComparePath { get; set; }
    public string? LastSpeechDedupeKey { get; set; }
    public DateTimeOffset? LastSpeechAtUtc { get; set; }
    public int CurrentVersion { get; set; }
    public List<PhotoInputSpec> Inputs { get; set; } = [];
    public List<PhotoMaskRegion> Regions { get; set; } = [];
    public List<PhotoLayerSpec> Layers { get; set; } = [];
    public List<PhotoPlanStep> RecipeSteps { get; set; } = [];
    public List<PhotoProjectVersion> Versions { get; set; } = [];
    public List<string> RecentInstructions { get; set; } = [];
    public List<PhotoCandidateFile> PendingCandidates { get; set; } = [];
    public string? PendingCandidateRole { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record PhotoValidationResult(
    bool Valid,
    List<string> Errors,
    List<string> Warnings
);

public static class PhotoPlanValidator
{
    public const int MaxBriefChars = 16000;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly HashSet<string> AllowedFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "webp", "tiff", "tif", "bmp"
    };

    public static PhotoValidationResult Validate(PhotoEditPlan plan)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (plan is null)
            return new PhotoValidationResult(false, ["Photo plan is null."], []);

        if ((plan.BriefOriginal?.Length ?? 0) > MaxBriefChars)
            errors.Add($"Photo brief exceeds {MaxBriefChars} characters; save it under a job brief file first.");

        // Block any attempt to inject executable code inside text/parameters/paths
        if (LooksLikeArbitraryScript(plan.BriefOriginal))
            errors.Add("Refused: arbitrary executable script content is not allowed inside a photo brief.");

        foreach (var step in plan.Steps)
        {
            if (step.Strength < -2.0 || step.Strength > 5.0 || double.IsNaN(step.Strength) || double.IsInfinity(step.Strength))
                errors.Add($"Step '{step.StepId}' strength {step.Strength} is outside allowed range [-2.0, 5.0].");

            if (step.RelativeMultiplier is { } mult && (mult <= 0.0 || mult > 4.0 || double.IsNaN(mult)))
                errors.Add($"Step '{step.StepId}' relative multiplier {mult} is outside allowed range (0, 4.0].");

            if (step.Parameters is not null)
            {
                foreach (var (k, v) in step.Parameters)
                {
                    if (LooksLikeArbitraryScript(k) || LooksLikeArbitraryScript(v))
                        errors.Add($"Step '{step.StepId}' parameter '{k}' contains unsafe script text.");
                }
            }

            if (step.Operation == PhotoOperation.EditText && string.IsNullOrWhiteSpace(step.TextContent))
                errors.Add($"Step '{step.StepId}' EditText requires non-empty text.");
        }

        // Transparent JPEG honesty check
        var fmt = (plan.ExportFormat ?? "").Trim().TrimStart('.').ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(fmt) && !AllowedFormats.Contains(fmt))
            errors.Add($"Unsupported export format '{fmt}'. Supported: png, jpg, webp, tiff, bmp.");

        if (plan.TransparentOutput && fmt is "jpg" or "jpeg")
        {
            errors.Add("JPEG transparency is not supported by the JPEG format. Use PNG for a transparent background, or choose a solid background color for JPEG. (JPEG లో ట్రాన్స్పరెన్సీ పనిచేయదు; PNG వాడండి లేదా బ్యాక్‌గ్రౌండ్ కలర్ ఎంచుకోండి.)");
        }

        // Preview-only must never silently trigger final export
        if (plan.PreviewOnly && plan.FinalExportRequested)
        {
            warnings.Add("Preview-only was requested alongside export; stopping at preview until user confirms export.");
            plan.FinalExportRequested = false;
        }

        // Auto-resolve "warm whole image" vs "leave faces unchanged"
        if (plan.ProtectedRegions.Any(p => p.Contains("face", StringComparison.OrdinalIgnoreCase)) &&
            plan.Steps.Any(s => s.Operation == PhotoOperation.Adjust && s.Target.Equals("whole_image", StringComparison.OrdinalIgnoreCase)))
        {
            warnings.Add("Whole-image tone adjustment will automatically mask out protected faces.");
        }

        if (plan.UnknownEffects.Count > 0)
        {
            warnings.Add($"Unfamiliar effect(s) mapped to approximate editable adjustments: {string.Join(", ", plan.UnknownEffects)}.");
        }

        return new PhotoValidationResult(errors.Count == 0, errors, warnings);
    }

    public static bool LooksLikeArbitraryScript(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.ToLowerInvariant();
        return s.Contains("<script") ||
               s.Contains("dojavascript(") ||
               s.Contains("eval(") ||
               s.Contains("new activexobject") ||
               s.Contains("powershell -") ||
               s.Contains("cmd /c ") ||
               s.Contains("subprocess.popen") ||
               s.Contains("os.system(");
    }
}
