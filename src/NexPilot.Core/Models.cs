using System.Text.Json.Serialization;

namespace NexPilot.Core;

public enum AssistantState
{
    Ready,
    Listening,
    Opening,
    Thinking,
    Typing,
    Scrolling,
    WaitingConfirmation,
    Speaking,
    Done,
    Interrupted,
    Error
}

public enum CapabilityStatus
{
    Unknown,
    Ready,
    Failed,
    Disabled,
    MissingKey
}

public enum ActionType
{
    OpenApp,
    FocusWindow,
    WindowAction,
    OpenSite,
    Scroll,
    SwitchTab,
    ClickNamedControl,
    ClickScreenTarget,
    DoubleClickScreenTarget,
    RightClickScreenTarget,
    MoveMouseToTarget,
    HighlightTarget,
    DragMouseBetweenTargets,
    SystemVolume,
    SystemBrightness,
    BatteryStatus,
    ReadScreenText,
    RunAgentGoal,
    CreateBlenderScene,
    CreateUnityProject,
    Search3DAssets,
    Import3DAsset,
    SearchInstallApp,
    LinuxLesson,
    EditVideo,
    GenerateWebsite,
    ChangeWallpaper,
    EditPhoto,
    ResearchNotes,
    TranslateText,
    JobAssist,
    TypeText,
    PressKey,
    SearchYouTube,
    PlayYouTubeVideo,
    DraftEmail,
    RequestSendReview,
    Cancel,
    Clarify
}

public sealed record ActionProposal(
    string CallId,
    ActionType Type,
    long Generation,
    string? Target = null,
    string? TargetTo = null,
    string? Url = null,
    string? Text = null,
    string? Direction = null,
    int Amount = 3,
    bool Continuous = false,
    bool ClearExisting = false,
    bool PressEnter = false,
    string? To = null,
    string? Subject = null,
    string? Body = null,
    string? Reason = null
);

public sealed record ActionResult(
    bool Ok,
    AssistantState State,
    string Message,
    string? Error = null,
    bool NeedsConfirmation = false,
    EmailReviewDraft? PendingDraft = null
);

public sealed record EmailReviewDraft(
    string Id,
    string Channel, // "visible" | "gmail_api"
    string Account,
    string To,
    string Subject,
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string TargetWindowSignature,
    IReadOnlyList<string> Attachments
)
{
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;
}

public sealed record ServiceHealth(
    CapabilityStatus LocalActions,
    CapabilityStatus Microphone,
    CapabilityStatus GeminiText,
    CapabilityStatus GeminiLive,
    CapabilityStatus Gmail,
    string Details = ""
);

public sealed record InstalledAppEntry(
    string Name,
    string LaunchTarget,
    string Source, // "StartMenu" | "AppPaths" | "Packaged"
    string? AppUserModelId = null
);

public sealed class CustomApiKeyEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string ProviderId { get; set; } = "gemini";
    public string Label { get; set; } = "";
    public string? BaseUrl { get; set; }
    public string? Model { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string CredentialTarget => $"{WindowsCredentialStore.CustomVaultPrefix}{Id}";
}

public sealed class NexPilotSettings
{
    public string AppName { get; set; } = "NexPilot";
    public string Version { get; set; } = "1.0.0";
    public string LiveModel { get; set; } = "gemini-live-1";
    public string TextModel { get; set; } = "gemini-helium";
    public string VoiceShortcut { get; set; } = "Ctrl+Alt+Space";
    public string StopShortcut { get; set; } = "Ctrl+Alt+F12";
    public bool StartWithWindows { get; set; } = true;
    public bool ShowOnDesktop { get; set; } = true;
    public bool ListenOnLaunch { get; set; } = true;
    public bool AlwaysListening { get; set; } = true;
    public bool AlwaysShowVirtualCursor { get; set; } = true;
    public string SpeedMode { get; set; } = "default"; // "default" | "fastest"
    public bool LocalOnly { get; set; } = OfflinePolicy.IsCompileTimeLocalOnly;
    public string? OfflineModelsDir { get; set; }
    public string OfflineLanguage { get; set; } = "auto"; // "auto" | "te" | "en" | "hi"
    public bool OfflineWakeWordEnabled { get; set; } = false;
    public string? SelectedOfflineVoice { get; set; }
    public bool ReducedMotion { get; set; }
    public bool VisualSharingEnabled { get; set; } = true;
    public string GmailMode { get; set; } = "visible"; // "visible" | "api"
    public string PreferredBrowser { get; set; } = "chrome"; // "chrome" | "edge"
    public string DefaultLanguage { get; set; } = "te-IN";
    public string? SelectedMicDevice { get; set; }
    public int IdleMicTimeoutSeconds { get; set; } = 45;
    public int ConfirmationTimeoutSeconds { get; set; } = 60;
    public bool PrivacyConsentAccepted { get; set; }
    public bool ScreenControlPermissionGranted { get; set; } = true;
    public string? GmailOAuthClientId { get; set; }
    public string? GmailOAuthClientSecretKeyName { get; set; }
    public string? ProxyUrl { get; set; }
    public string? FirebaseProjectId { get; set; }
    public string? FirebaseAuthDomain { get; set; }
    public string? FirebaseAppId { get; set; }
    public bool HasCompletedLogin { get; set; }
    public bool HasCompletedFirstTutorial { get; set; }
    public string TutorialLanguage { get; set; } = "te"; // "te" | "en"
    /// <summary>
    /// When true (admin-distributed SaaS builds), end users cannot enter personal API keys;
    /// all AI calls route centrally through ProxyUrl with server-side quota enforcement.
    /// </summary>
    public bool CentralManagedMode { get; set; }
    public string? SupabaseUrl { get; set; }
    public bool SupabaseCachePublicQa { get; set; }
    public bool SupabaseSyncHistory { get; set; }
    public bool EnableAutonomousGoals { get; set; } = true;
    public int MaxAgentSteps { get; set; } = 12;
    public string ActiveAiProvider { get; set; } = "gemini";
    public List<CustomApiKeyEntry> CustomApiKeys { get; set; } = new();
    public Dictionary<string, string> ProviderModels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ProviderBaseUrls { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> AddressBook { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsValidGmailMode => GmailMode is "visible" or "api";
}

public sealed class ExecutionContextSnapshot
{
    public long Generation { get; init; }
    public string? ActiveWindowTitle { get; init; }
    public string? ActiveProcessName { get; init; }
    public IntPtr ActiveWindowHandle { get; init; }
    public bool IsPasswordFieldFocused { get; init; }
    public bool IsSecureOrBlockedApp { get; init; }
}
