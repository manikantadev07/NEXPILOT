using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoEditorId
{
    Auto,
    PremierePro,
    AfterEffects,
    DaVinciResolve,
    Vn,
    CapCut,
    Filmora,
    VegasPro,
    BlenderVse,
    Kdenlive,
    Shotcut,
    Clipchamp,
    FfmpegLocal
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoEditorCapability
{
    IntegrationApi,
    VerifiedUi,
    RequiresUser,
    Unavailable,
    Untested
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoClauseMode
{
    Required,
    Forbidden,
    Optional
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoAssetRole
{
    VideoClip,
    Photo,
    Soundtrack,
    VoiceOver,
    Sfx,
    Logo,
    SubtitleFile,
    ReferenceLook,
    DeliveryFolder
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoClipKind
{
    Video,
    Photo,
    TitleOverlay,
    Adjustment,
    AudioOnly
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoAudioState
{
    KnownPresent,
    KnownAbsent,
    Unknown
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoTrimMode
{
    None,
    CutAt,
    CutOut,
    KeepRange,
    RemoveRange,
    MuteRange,
    MuteClip,
    RemoveMusic,
    RemoveAllAudio,
    ClipSpecificRemoveStart
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoJobOperation
{
    OpenProject,
    ImportMedia,
    InspectMedia,
    BuildSequence,
    Trim,
    Split,
    Lift,
    Extract,
    Insert,
    Overwrite,
    RippleTrim,
    RollEdit,
    SlipEdit,
    SlideEdit,
    SetMarker,
    AdjustLocalGainDb,
    ChangeTitleColor,
    ExplainTool,
    Pause,
    Resume,
    DeriveAspectRatio,
    RippleDelete,
    MuteRange,
    MuteClip,
    RemoveMusic,
    RemoveAllAudio,
    DuckMusic,
    MixAudio,
    Reframe,
    ColorMatch,
    PrivacyBlur,
    AddTitle,
    AddCaptions,
    ExportSrt,
    ResyncCaptions,
    SetMotion,
    RemoveMotion,
    ExtendOverlay,
    ReorderClips,
    SpeedChange,
    Transition,
    Undo,
    Redo,
    UndoLayerOnly,
    PlayClip,
    Preview,
    Export,
    Cancel,
    Verify
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoJobState
{
    Planned,
    Importing,
    RoughCutReady,
    AwaitingInput,
    Rendering,
    Verifying,
    PreviewReady,
    Completed,
    Partial,
    Cancelled,
    Blocked,
    Failed
}

public sealed record RationalFps(int Num, int Den = 1)
{
    public double Value => Den == 0 ? 30.0 : (double)Num / Den;
    public long SecondsToFrames(double sec) => (long)Math.Round(sec * Value, MidpointRounding.AwayFromZero);
    public double FramesToSeconds(long frames) => frames / Value;
    public override string ToString() => Den == 1 ? $"{Num}" : $"{Num}/{Den}";
}

/// <summary>
/// Explicit half-open [StartInclusive, EndExclusive) integer frame range.
/// At 30fps, [150, 360) = 210 frames (00:05 up to instant before 00:12).
/// </summary>
public sealed record FrameRange(long StartInclusive, long EndExclusive)
{
    public long FrameCount => Math.Max(0, EndExclusive - StartInclusive);
}

public sealed record VideoEditorInfo(
    VideoEditorId Id,
    string DisplayName,
    bool Installed,
    string? ExecutablePath,
    string? Version,
    VideoEditorCapability Capability,
    bool SupportsTimelineApi,
    bool SupportsNativeProject,
    bool SupportsKeyframes,
    bool SupportsBlurMask,
    string Notes
);

public sealed record VideoAssetSpec(
    string AssetId,
    string Path,
    VideoAssetRole Role,
    int OrderIndex = 0,
    bool ExplicitlyNamed = false,
    double DurationSec = 0,
    int Width = 0,
    int Height = 0,
    int FpsNum = 30,
    int FpsDen = 1,
    VideoAudioState AudioState = VideoAudioState.Unknown,
    bool IsVfr = false,
    string Orientation = "normal",
    bool HasAlpha = false,
    string ColorInfo = "sdr",
    bool IsOffline = false
);

public sealed record VideoTimelineClip(
    string InstanceId,
    string AssetId,
    string AssetPath,
    VideoClipKind Kind,
    int TrackIndex,
    long SourceInFrame,
    long SourceOutFrame,
    long TimelineInFrame,
    long TimelineOutFrame,
    string? LinkedAudioId = null,
    bool Muted = false,
    bool EnableZoom = false,
    double ZoomFactor = 1.0,
    string? TransitionIn = null,
    string? Label = null,
    bool Protected = false,
    bool IsRequired = true,
    bool FaceSafe = true,
    string TrackId = "V1",
    double Speed = 1.0,
    bool Locked = false,
    string? ColorLabel = null
)
{
    public long DurationFrames => Math.Max(0, TimelineOutFrame - TimelineInFrame);
    public long SourceFrames => Math.Max(0, SourceOutFrame - SourceInFrame);
}

public sealed record VideoAudioTrack(
    string TrackId,
    string AssetId,
    string AssetPath,
    VideoAssetRole Role,
    long TimelineInFrame,
    long TimelineOutFrame,
    double Volume = 1.0,
    bool DuckUnderDialogue = false,
    double DuckVolume = 0.22,
    bool Muted = false
);

public sealed record VideoTitleSpec(
    string OverlayId,
    string Text,
    string FontFamily,
    long TimelineInFrame,
    long TimelineOutFrame,
    string ScriptLanguage = "auto",
    bool Animate = true,
    string Position = "lower_center",
    double MarginPercent = 8.0,
    bool Enabled = true,
    string ColorHex = "#FFFFFF"
);

public sealed record VideoCaptionSpec(
    string CueId,
    long StartFrame,
    long EndFrame,
    string Text,
    string Language = "te"
);

public sealed record VideoPrivacyBlurSpec(
    string BlurId,
    long StartFrame,
    long EndFrame,
    string TargetSide, // left, right, center
    string TargetRegion, // face
    bool TrackingComplete = false,
    bool PreviewOnly = true
);

public sealed record VideoTimeline
{
    public string SequenceId { get; set; } = $"seq-{Guid.NewGuid().ToString("N")[..8]}";
    public RationalFps Fps { get; set; } = new(30, 1);
    public bool DropFrame { get; set; }
    public long StartTimecodeFrame { get; set; }
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public string AspectRatio { get; set; } = "16:9";
    public long TotalFrames { get; set; }
    public int Revision { get; set; } = 1;
    public List<VideoTimelineClip> Clips { get; set; } = [];
    public List<VideoAudioTrack> AudioTracks { get; set; } = [];
    public List<VideoTitleSpec> Titles { get; set; } = [];
    public List<VideoCaptionSpec> Captions { get; set; } = [];
    public List<VideoPrivacyBlurSpec> Blurs { get; set; } = [];
    public List<VideoMarker> Markers { get; set; } = [];
    public List<string> LockedTracks { get; set; } = [];
    public List<string> AppliedOperationIds { get; set; } = [];
    public List<VideoRevisionEntry> RevisionHistory { get; set; } = [];
    public List<VideoLocalGainPoint> LocalGainEnvelopes { get; set; } = [];
    public double BackgroundMusicGain { get; set; } = 1.0;
    public bool KeepDialogueIntact { get; set; } = true;
    public List<FrameRange> ProtectedRanges { get; set; } = [];

    public void RecomputeTotalFrames()
    {
        long maxClip = Clips.Count > 0 ? Clips.Max(c => c.TimelineOutFrame) : 0;
        long maxTitle = Titles.Where(t => t.Enabled).Select(t => t.TimelineOutFrame).DefaultIfEmpty(0).Max();
        TotalFrames = Math.Max(maxClip, maxTitle);
    }
}

public sealed record VideoChecklistClause(
    string ClauseId,
    string UserPhrase,
    VideoClauseMode Mode,
    VideoJobOperation Operation,
    string Target,
    string? Details = null,
    string Status = "planned"
);

public sealed record VideoSelfCorrection(string Discarded, string Chosen, string Phrase);

public sealed record VideoPlanStep(
    string StepId,
    VideoJobOperation Operation,
    string Target,
    int? ClipIndex = null,
    double? StartSec = null,
    double? EndSec = null,
    double? DurationSec = null,
    string? TextContent = null,
    string? AspectRatio = null,
    Dictionary<string, string>? Parameters = null,
    bool Enabled = true
);

public sealed record VideoJobPlan
{
    public string JobId { get; set; } = $"vid-{Guid.NewGuid().ToString("N")[..10]}";
    public string? BriefId { get; set; }
    public string ProjectId { get; set; } = $"vp-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";
    public string VerbatimRequest { get; set; } = "";
    public string Language { get; set; } = "auto";
    public VideoEditorId EditorPreference { get; set; } = VideoEditorId.Auto;
    public bool EditorExplicitlyRequested { get; set; }
    public bool UseActiveProject { get; set; }
    public bool IsCancelRequest { get; set; }
    public bool PreviewOnly { get; set; }
    public bool ExportRequested { get; set; }
    public bool IsQuestionOnly { get; set; }
    public bool NeedsDisambiguation { get; set; }
    public string? DisambiguationQuestion { get; set; }
    public string? EditorialStyle { get; set; } // cinematic, fast, emotional, professional, simple
    public string? TitleColorHex { get; set; }
    public string? UndoScope { get; set; } // gold, color, cut, music, last
    public double? LocalMusicGainDeltaDb { get; set; }
    public long? PendingMarkerInFrame { get; set; }
    public long? PendingMarkerOutFrame { get; set; }
    public double? SfxShiftMs { get; set; }
    public double? BridgeExtendSec { get; set; }
    public bool ProtectTitleTiming { get; set; }
    public bool ProtectMusicTiming { get; set; }
    public bool IsPauseRequest { get; set; }
    public bool IsResumeRequest { get; set; }
    public bool IsDeriveVertical { get; set; }
    public string? ExecutionMode { get; set; } = "cursor"; // cursor | assisted
    public VideoColorGradePreset ColorGradePreset { get; set; } = VideoColorGradePreset.None;
    public bool BeautySmooth { get; set; }
    public VideoSpeedRampMode SpeedRampMode { get; set; } = VideoSpeedRampMode.Normal;
    public string? TransitionType { get; set; } = "none"; // none | fade | dissolve | wipeleft | wiperight
    public double TransitionDurationSec { get; set; } = 0.5;
    public string? ChromaKeyHex { get; set; }
    public string? TitlePresetId { get; set; }
    public double? LoudnessTargetLufs { get; set; }
    public bool UseMobileSafeZone { get; set; } = true;
    public string? ExportFolder { get; set; }
    public string ExportFormat { get; set; } = "mp4";
    public string? AspectRatio { get; set; }
    public int? TargetWidth { get; set; }
    public int? TargetHeight { get; set; }
    public double? TargetDurationSec { get; set; }
    public bool ExactDurationRequested { get; set; }
    public int? ExpectedVideoCount { get; set; }
    public int? ExpectedPhotoCount { get; set; }
    public double? PhotoHoldSeconds { get; set; }
    public bool UseAllPhotos { get; set; }
    public bool PhotosOnly { get; set; }
    public bool SuppliedMusicOnly { get; set; }
    public bool AllowZoom { get; set; } = true;
    public bool AllowTransitions { get; set; } = true;
    public bool AllowMusic { get; set; } = true;
    public bool DuckMusicUnderSpeech { get; set; }
    public bool KeepVoiceIntact { get; set; } = true;
    public bool RemoveAllAudio { get; set; }
    public bool RemoveBackgroundMusicOnly { get; set; }
    public bool LowerBackgroundMusicOnly { get; set; }
    public bool FaceSafeCrop { get; set; } = true;
    public bool ExportSrtOnly { get; set; }
    public bool ResyncTeluguCaptions { get; set; }
    public string? OpeningShotHint { get; set; }
    public string? TitleText { get; set; }
    public string? TitlePosition { get; set; }
    public double? ExtendTitleSeconds { get; set; }
    public int? RemoveZoomPhotoIndex { get; set; }
    public int? PlayClipIndex { get; set; }
    public VideoTrimMode TrimMode { get; set; } = VideoTrimMode.None;
    public int? TrimClipIndex { get; set; }
    public double? TrimStartSec { get; set; }
    public double? TrimEndSec { get; set; }
    public double? TrimDurationSec { get; set; }
    public string? DedupeKey { get; set; }
    public List<string> ExplicitFilePaths { get; set; } = [];
    public List<string> RequiredItems { get; set; } = [];
    public List<string> ForbiddenItems { get; set; } = [];
    public List<VideoSelfCorrection> SelfCorrections { get; set; } = [];
    public List<VideoChecklistClause> Clauses { get; set; } = [];
    public List<VideoPlanStep> Steps { get; set; } = [];
    public List<string> Conflicts { get; set; } = [];
    public List<string> Questions { get; set; } = [];
}

public sealed record VideoProjectVersion(
    int VersionNumber,
    string Label,
    string TimelineSnapshotPath,
    string? PreviewPath,
    DateTimeOffset CreatedAtUtc
);

public sealed record VideoCandidateFile(
    int Number,
    string Path,
    string FileName,
    string DirectoryName,
    long SizeBytes,
    double DurationSec
);

public sealed record VideoProjectState
{
    public string ProjectId { get; set; } = "";
    public string ProjectDir { get; set; } = "";
    public string ActiveEditor { get; set; } = "FFmpeg Local Timeline Engine";
    public string? ActiveSequenceName { get; set; }
    public long PlayheadFrame { get; set; }
    public int CurrentVersion { get; set; }
    public string? LastPreviewPath { get; set; }
    public string? LastExportPath { get; set; }
    public string? LastSpeechDedupeKey { get; set; }
    public DateTimeOffset? LastSpeechAtUtc { get; set; }
    public VideoTimeline Timeline { get; set; } = new();
    public List<VideoAssetSpec> Assets { get; set; } = [];
    public List<VideoProjectVersion> Versions { get; set; } = [];
    public List<string> RecentInstructions { get; set; } = [];
    public List<VideoCandidateFile> PendingCandidates { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record VideoValidationResult(
    bool Valid,
    bool NeedsClarification,
    List<string> Errors,
    List<string> Warnings,
    List<string> Questions
);

public static class VideoPlanValidator
{
    public const int MaxBriefChars = 16000;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static VideoValidationResult Validate(VideoJobPlan plan)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var questions = new List<string>(plan.Questions);

        if (plan is null)
            return new VideoValidationResult(false, false, ["Video plan is null."], [], []);

        if ((plan.VerbatimRequest?.Length ?? 0) > MaxBriefChars)
            errors.Add($"Video brief exceeds {MaxBriefChars} characters; save it under a job brief file first.");

        if (PhotoPlanValidator.LooksLikeArbitraryScript(plan.VerbatimRequest))
            errors.Add("Refused: arbitrary executable script content is not allowed inside a video editing brief.");

        // Missing-anchor removal check (Test 7: "cut out five seconds" without specifying start!)
        if (plan.TrimMode == VideoTrimMode.CutOut && plan.TrimStartSec is null && plan.TrimDurationSec is { } d && d > 0)
        {
            questions.Add($"Which start time should I cut out {d:0.#} seconds from? (ఏ టైమ్ దగ్గర నుండి {d:0.#} సెకన్లు తీసేయాలి?)");
        }

        // Photo hold vs exact total duration conflict check (e.g. 10 photos * 3s = 30s > 15s!)
        if (plan.ExpectedPhotoCount is { } pc && pc > 0 &&
            plan.PhotoHoldSeconds is { } hold && hold > 0 &&
            plan.TargetDurationSec is { } targetDur && targetDur > 0 &&
            (plan.ExpectedVideoCount ?? 0) == 0)
        {
            double required = pc * hold;
            if (required > targetDur + 0.05)
            {
                var altHold = targetDur / pc;
                errors.Add($"Duration conflict: {pc} photos × {hold:0.##}s = {required:0.##}s exceeds requested {targetDur:0.##}s sequence. Offer a shorter hold ({altHold:0.##}s each) or longer sequence ({required:0.##}s).");
                questions.Add($"Should I hold each photo for {altHold:0.##}s to fit {targetDur:0.##}s, or make the video {required:0.##}s long?");
            }
        }

        if (plan.PreviewOnly && plan.ExportRequested)
        {
            warnings.Add("Preview-only was requested; stopping at preview before final export.");
            plan.ExportRequested = false;
        }

        if (plan.Conflicts.Count > 0)
            warnings.AddRange(plan.Conflicts);

        if (plan.ExportFormat is not ("mp4" or "mov" or "mkv" or "webm" or "srt" or "mp3"))
            errors.Add($"Unsupported export format '{plan.ExportFormat}'.");

        bool needsClarify = questions.Count > 0 && (plan.TrimMode == VideoTrimMode.CutOut && plan.TrimStartSec is null);
        return new VideoValidationResult(errors.Count == 0, needsClarify, errors, warnings, questions);
    }
}
