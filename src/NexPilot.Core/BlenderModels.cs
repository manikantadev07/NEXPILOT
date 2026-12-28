using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlenderOperation
{
    InspectScene,
    PlanModel,
    BuildModel,
    EditPart,
    ResolveAsset,
    ImportAsset,
    OpenBlend,
    AppendBlend,
    LinkBlend,
    RigObject,
    AnimateObject,
    CreateTitle,
    CreateFilm,
    EditVse,
    Composite,
    RenderPreview,
    RenderFinal,
    ExportAsset,
    JobStatus,
    CancelJob,
    Undo,
    ResumeJob
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlenderExecutionMode
{
    Auto,
    Background,
    LiveAddon
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlenderOutputType
{
    ModelBlend,
    ExportFiles,
    StillPreview,
    ImageSequence,
    MovieMp4,
    TitleVideo,
    VseEdit,
    SceneReport
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlenderJobState
{
    Planned,
    Building,
    AwaitingInput,
    PreviewReady,
    Rendering,
    Exporting,
    Verified,
    Partial,
    Cancelled,
    Failed
}

public sealed record Vec3(double X, double Y, double Z);

public sealed record RgbaColor(double R, double G, double B, double A = 1.0);

public sealed record BlenderMaterialSpec(
    string Name,
    RgbaColor BaseColor,
    double Metallic = 0.0,
    double Roughness = 0.4,
    RgbaColor? Emission = null,
    double EmissionStrength = 0.0,
    double Transmission = 0.0,
    double Ior = 1.45,
    double CoatWeight = 0.0,
    string? TextureStyle = null // wood, metal, stone, glass, water, fabric, painted, voronoi_scales
);

public sealed record BlenderPartSpec(
    string Id,
    string Name,
    string Shape, // box, cylinder, cone, sphere, torus, loft, lathe, curve_tube, arc, plane, bookshelf, string, fret, peg, wheel, wing_panel
    Vec3 Position,
    Vec3 Dimensions,
    Vec3? RotationDeg = null,
    Vec3? Pivot = null,
    string? ParentId = null,
    BlenderMaterialSpec? Material = null,
    string? MaterialName = null,
    double Bevel = 0.0,
    int Subsurf = 0,
    int Segments = 24,
    bool TransparentCutaway = false,
    List<Vec3>? CurvePoints = null,
    List<double>? CurveRadii = null,
    List<string>? Aliases = null,
    Dictionary<string, string>? Meta = null
);

public sealed record BlenderKeyframeSpec(
    int Frame,
    Vec3? Location = null,
    Vec3? RotationDeg = null,
    Vec3? Scale = null
);

public sealed record BlenderAnimationSpec(
    string TargetId,
    string Property, // rotation_euler, location, scale, hinge_open
    List<BlenderKeyframeSpec> Keyframes,
    bool Cyclic = false
);

public sealed record BlenderObjectSpec(
    string Id,
    string Name,
    string Kind, // generic_assembly, veena, flying_library, boat, house, bridge, bow_and_arrow, arrow, wheel_vehicle, imported_asset, text_title
    int Count = 1,
    Vec3? Position = null,
    Vec3? RotationDeg = null,
    Vec3? Scale = null,
    string? ParentId = null,
    List<string>? Aliases = null,
    List<BlenderPartSpec>? Parts = null,
    BlenderMaterialSpec? PrimaryMaterial = null,
    Dictionary<string, string>? InferredDefaults = null
);

public sealed record BlenderTitleSpec(
    string ScreenText,
    string? Subtitle = null,
    string? Credits = null,
    string ScriptLanguage = "auto", // te, hi, en, mixed
    string FontFamily = "Nirmala UI",
    string? FontPath = null,
    string? ShapedSvgPath = null,
    string Motif = "story_driven", // rain_glass_mirror, refraction_glass, ink_paper, water_reflection, cinematic_3d, minimal_2d
    string Mood = "mystery",
    string? Palette = null,
    string RevealStyle = "reflection",
    double DurationSec = 12.0,
    int Fps = 24,
    string AspectRatio = "16:9",
    bool AllowGold = true,
    bool AllowArrow = true,
    double SafeMarginRatio = 0.08
);

public sealed record BlenderAssetRequest(
    string Action, // resolve, import, open, append, link, export
    string? ExplicitPath = null,
    string? FileName = null,
    string? SearchFolder = null,
    string? SourcePreference = null,
    bool NoSubstitute = true,
    bool SelectedOnly = false,
    List<string>? ExportFormats = null,
    string? IsolatePartKeyword = null
);

public sealed record BlenderVseClipSpec(
    string Path,
    double TrimStartSec = 0.0,
    double? TrimEndSec = null,
    double Speed = 1.0,
    double Volume = 1.0,
    string TrackType = "video", // video, audio_dialogue, audio_ambience, audio_sfx, audio_music, image, title
    int Channel = 1
);

public sealed record BlenderVseEditSpec(
    List<BlenderVseClipSpec> Clips,
    double FadeInSec = 0.0,
    double FadeOutSec = 0.0,
    bool PreserveSource = true,
    string? SubtitleText = null,
    bool RespectSilence = false
);

public sealed record BlenderShotSpec(
    string ShotId,
    string Title,
    double DurationSec,
    int FrameStart,
    int FrameEnd,
    string Action,
    string? CameraMove = null,
    string? LightingMood = null,
    string? Dialogue = null,
    string? TransitionOut = null,
    List<string>? ObjectIds = null
);

public sealed record BlenderFilmSpec(
    string Title,
    string Language,
    double TotalDurationSec,
    string? NarrationPath = null,
    string? BriefFilePath = null,
    List<BlenderShotSpec>? Shots = null
);

public sealed record BlenderEditTargetSpec(
    string? ObjectRef = null, // "boat_2", "రెండో పడవ", "front wheel", "that one"
    List<string>? ResolvedObjectIds = null,
    bool OnlyScope = false,
    string? ColorHex = null,
    RgbaColor? ColorRgba = null,
    double? Metallic = null,
    double? Roughness = null,
    Vec3? RotationDeltaDeg = null,
    Vec3? ScaleFactor = null,
    string? EditInstruction = null
);

public sealed record BlenderRenderSettings(
    int Width = 1280,
    int Height = 720,
    int Fps = 24,
    int FrameStart = 1,
    int FrameEnd = 1,
    string Engine = "BLENDER_EEVEE",
    int Samples = 16,
    bool Denoise = false,
    int StallTimeoutSec = 180,
    bool ResumeFrames = true,
    string ImageFormat = "PNG",
    bool ExportMp4 = false,
    bool IncludeAudio = false,
    bool PreviewOnly = false
);

public sealed record BlenderScenePlan
{
    public string SchemaVersion { get; init; } = "1.0";
    public string JobId { get; init; } = "";
    public string ProjectId { get; init; } = "";
    public string ProjectName { get; init; } = "blender-project";
    public string? BriefId { get; init; }
    public string BriefOriginal { get; init; } = "";
    public string Language { get; init; } = "en";
    public BlenderOperation Operation { get; init; } = BlenderOperation.BuildModel;
    public BlenderExecutionMode ExecutionMode { get; init; } = BlenderExecutionMode.Background;
    public BlenderOutputType OutputType { get; init; } = BlenderOutputType.ModelBlend;
    public bool NoDownload { get; init; }
    public bool AllowLetters { get; init; } = true;
    public bool UseSameScene { get; init; }
    public string? SourceBlendPath { get; init; }
    public string? OutputDir { get; init; }
    public string Units { get; init; } = "METERS";
    public List<string> NegativeConstraints { get; init; } = [];
    public List<string> InferredNotes { get; init; } = [];
    public List<string> ExportFormats { get; init; } = ["GLB"];
    public bool SelectedOnlyExport { get; init; }
    public BlenderRenderSettings Render { get; init; } = new();
    public List<BlenderObjectSpec> Objects { get; init; } = [];
    public List<BlenderAnimationSpec> Animations { get; init; } = [];
    public BlenderEditTargetSpec? Edit { get; init; }
    public BlenderTitleSpec? Title { get; init; }
    public BlenderAssetRequest? Asset { get; init; }
    public BlenderVseEditSpec? Vse { get; init; }
    public BlenderFilmSpec? Film { get; init; }
    public bool RenderOrthoPreviews { get; init; } = true;
}

public sealed record BlenderProgressEvent(
    string JobId,
    BlenderJobState State,
    string Step,
    string? ShotId,
    int Frame,
    int TotalFrames,
    double Percent,
    string? Message = null
);

public sealed record BlenderSceneObjectRecord(
    string ObjectId,
    string BlenderName,
    string Kind,
    List<string> Aliases,
    int CreationOrder,
    string? ParentId = null,
    string? ColorLabel = null,
    string? MaterialName = null
);

public sealed record BlenderProjectState
{
    public string ProjectId { get; set; } = "";
    public string ProjectDir { get; set; } = "";
    public string ActiveBlendPath { get; set; } = "";
    public int Version { get; set; } = 1;
    public List<string> Checkpoints { get; set; } = [];
    public List<BlenderSceneObjectRecord> Objects { get; set; } = [];
    public List<string> SelectedObjectIds { get; set; } = [];
    public string? LastTargetId { get; set; }
    public string? LastShotId { get; set; }
    public string? LastTitleText { get; set; }
    public int FrameStart { get; set; } = 1;
    public int FrameEnd { get; set; } = 1;
    public string AspectRatio { get; set; } = "16:9";
    public List<string> ApprovedVersions { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record BlenderValidationResult(bool Valid, List<string> Errors);

public static class BlenderPlanValidator
{
    private static readonly HashSet<string> AllowedShapes = new(StringComparer.OrdinalIgnoreCase)
    {
        "box", "cylinder", "cone", "sphere", "torus", "loft", "lathe",
        "curve_tube", "arc", "plane", "bookshelf", "string", "fret", "peg",
        "wheel", "wing_panel", "boat_hull", "gable_roof", "bridge_arch", "arrow_assembly", "bow_assembly"
    };

    private static readonly HashSet<string> AllowedFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "GLB", "GLTF", "FBX", "OBJ", "STL", "USD", "ALEMBIC", "ABC", "BLEND"
    };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static BlenderValidationResult Validate(BlenderScenePlan plan)
    {
        var errors = new List<string>();
        if (plan is null)
            return new BlenderValidationResult(false, ["Plan is null."]);

        if (string.IsNullOrWhiteSpace(plan.ProjectName))
            errors.Add("ProjectName is required.");

        if (plan.Render.Width is < 64 or > 7680 || plan.Render.Height is < 64 or > 4320)
            errors.Add("Render dimensions must be between 64x64 and 7680x4320.");

        if (plan.Render.Fps is < 1 or > 120)
            errors.Add("Render FPS must be between 1 and 120.");

        if (plan.Render.FrameEnd < plan.Render.FrameStart)
            errors.Add("FrameEnd must be >= FrameStart.");

        if (plan.Render.StallTimeoutSec is < 15 or > 3600)
            errors.Add("StallTimeoutSec must be between 15 and 3600.");

        foreach (var fmt in plan.ExportFormats)
        {
            if (!AllowedFormats.Contains(fmt))
                errors.Add($"Unsupported export format '{fmt}'.");
        }

        if (plan.Objects.Count > 120)
            errors.Add("Plan exceeds maximum of 120 root objects.");

        foreach (var obj in plan.Objects)
        {
            if (string.IsNullOrWhiteSpace(obj.Id) || obj.Id.Length > 64)
                errors.Add("Every object requires a stable Id (1..64 chars).");
            if (obj.Count is < 1 or > 64)
                errors.Add($"Object '{obj.Id}' count must be 1..64.");
            if (obj.Parts is not null)
            {
                if (obj.Parts.Count > 160)
                    errors.Add($"Object '{obj.Id}' exceeds max 160 parts.");
                foreach (var part in obj.Parts)
                {
                    if (!AllowedShapes.Contains(part.Shape))
                        errors.Add($"Unknown shape op '{part.Shape}' on part '{part.Id}'.");
                }
            }
        }

        if (plan.Operation == BlenderOperation.CreateTitle)
        {
            if (plan.Title is null || string.IsNullOrWhiteSpace(plan.Title.ScreenText))
                errors.Add("Title operation requires exact non-empty ScreenText.");
            else if (plan.Title.ScreenText.Length > 120)
                errors.Add("Title ScreenText exceeds 120 chars.");
            if (!plan.AllowLetters)
                errors.Add("Plan conflicts with negative constraint prohibiting letters/text.");
        }

        if (plan.Operation == BlenderOperation.ImportAsset && plan.Asset is not null)
        {
            if (!string.IsNullOrWhiteSpace(plan.Asset.ExplicitPath) && HasUnsafePathChars(plan.Asset.ExplicitPath))
                errors.Add("Asset ExplicitPath contains disallowed control characters.");
            if (plan.NoDownload && !string.IsNullOrWhiteSpace(plan.Asset.SourcePreference) &&
                plan.Asset.SourcePreference.Contains("http", StringComparison.OrdinalIgnoreCase))
                errors.Add("Remote download violates NoDownload constraint.");
        }

        if (plan.Operation == BlenderOperation.EditVse)
        {
            if (plan.Vse is null || plan.Vse.Clips.Count == 0)
                errors.Add("EditVse requires at least one explicit project clip.");
            else
            {
                foreach (var c in plan.Vse.Clips)
                {
                    if (string.IsNullOrWhiteSpace(c.Path) || HasUnsafePathChars(c.Path))
                        errors.Add("VSE clip path is invalid.");
                    if (c.TrimStartSec < 0 || c.Speed is < 0.25 or > 8.0)
                        errors.Add($"VSE clip '{c.Path}' has out-of-range trim or speed.");
                }
            }
        }

        return new BlenderValidationResult(errors.Count == 0, errors);
    }

    private static bool HasUnsafePathChars(string path) =>
        path.Any(ch => ch == '\0' || ch == '\r' || ch == '\n');
}
