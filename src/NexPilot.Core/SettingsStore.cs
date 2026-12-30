using System.Text.Json;

namespace NexPilot.Core;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsPath { get; }
    public string DefaultsPath { get; }

    public SettingsStore(string? settingsPath = null, string? defaultsPath = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        SettingsPath = settingsPath ?? Path.Combine(appData, "NexPilot", "settings.json");
        DefaultsPath = defaultsPath ?? Path.Combine(AppContext.BaseDirectory, "runtime.defaults.json");
    }

    public NexPilotSettings Load()
    {
        var settings = new NexPilotSettings();

        if (File.Exists(DefaultsPath))
        {
            TryMergeInto(settings, DefaultsPath);
        }

        if (File.Exists(SettingsPath))
        {
            TryMergeInto(settings, SettingsPath);
        }

        ValidateAndNormalize(settings);
        return settings;
    }

    public void Save(NexPilotSettings settings)
    {
        ValidateAndNormalize(settings);
        var dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = SettingsPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOpts);
        File.WriteAllText(tmp, json);
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    private static void TryMergeInto(NexPilotSettings target, string path)
    {
        try
        {
            var raw = File.ReadAllText(path);
            if (raw.Length > 512_000) return;
            var loaded = JsonSerializer.Deserialize<NexPilotSettings>(raw, JsonOpts);
            if (loaded is null) return;

            if (!string.IsNullOrWhiteSpace(loaded.LiveModel)) target.LiveModel = loaded.LiveModel.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.TextModel)) target.TextModel = loaded.TextModel.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.VoiceShortcut)) target.VoiceShortcut = loaded.VoiceShortcut.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.StopShortcut)) target.StopShortcut = loaded.StopShortcut.Trim();
            target.StartWithWindows = loaded.StartWithWindows;
            target.ShowOnDesktop = loaded.ShowOnDesktop;
            target.ListenOnLaunch = loaded.ListenOnLaunch;
            target.AlwaysListening = loaded.AlwaysListening;
            target.AlwaysShowVirtualCursor = loaded.AlwaysShowVirtualCursor;
            if (!string.IsNullOrWhiteSpace(loaded.SpeedMode)) target.SpeedMode = loaded.SpeedMode.Trim().ToLowerInvariant();
            target.LocalOnly = OfflinePolicy.IsCompileTimeLocalOnly || loaded.LocalOnly;
            if (!string.IsNullOrWhiteSpace(loaded.OfflineModelsDir)) target.OfflineModelsDir = loaded.OfflineModelsDir.Trim();
            if (loaded.OfflineLanguage is "auto" or "te" or "en" or "hi") target.OfflineLanguage = loaded.OfflineLanguage;
            target.OfflineWakeWordEnabled = loaded.OfflineWakeWordEnabled;
            if (!string.IsNullOrWhiteSpace(loaded.SelectedOfflineVoice)) target.SelectedOfflineVoice = loaded.SelectedOfflineVoice.Trim();
            target.ReducedMotion = loaded.ReducedMotion;
            target.VisualSharingEnabled = loaded.VisualSharingEnabled;
            target.GmailMode = loaded.GmailMode;
            target.PreferredBrowser = loaded.PreferredBrowser;
            target.DefaultLanguage = loaded.DefaultLanguage;
            target.SelectedMicDevice = loaded.SelectedMicDevice;
            target.IdleMicTimeoutSeconds = loaded.IdleMicTimeoutSeconds;
            target.ConfirmationTimeoutSeconds = loaded.ConfirmationTimeoutSeconds;
            target.PrivacyConsentAccepted = loaded.PrivacyConsentAccepted;
            target.ScreenControlPermissionGranted = loaded.ScreenControlPermissionGranted;
            target.GmailOAuthClientId = loaded.GmailOAuthClientId;
            if (loaded.ProxyUrl is not null) target.ProxyUrl = loaded.ProxyUrl.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.FirebaseProjectId)) target.FirebaseProjectId = loaded.FirebaseProjectId.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.FirebaseAuthDomain)) target.FirebaseAuthDomain = loaded.FirebaseAuthDomain.Trim();
            if (!string.IsNullOrWhiteSpace(loaded.FirebaseAppId)) target.FirebaseAppId = loaded.FirebaseAppId.Trim();
            target.HasCompletedLogin = loaded.HasCompletedLogin;
            target.HasCompletedFirstTutorial = loaded.HasCompletedFirstTutorial;
            if (loaded.TutorialLanguage is "te" or "en") target.TutorialLanguage = loaded.TutorialLanguage;
            target.CentralManagedMode = loaded.CentralManagedMode;
            if (loaded.SupabaseUrl is not null) target.SupabaseUrl = loaded.SupabaseUrl.Trim();
            target.SupabaseCachePublicQa = loaded.SupabaseCachePublicQa;
            target.SupabaseSyncHistory = loaded.SupabaseSyncHistory;
            target.EnableAutonomousGoals = loaded.EnableAutonomousGoals;
            target.MaxAgentSteps = loaded.MaxAgentSteps;
            if (!string.IsNullOrWhiteSpace(loaded.ActiveAiProvider)) target.ActiveAiProvider = loaded.ActiveAiProvider.Trim().ToLowerInvariant();
            if (loaded.ProviderModels is not null)
            {
                foreach (var (k, v) in loaded.ProviderModels)
                {
                    if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                        target.ProviderModels[k.Trim().ToLowerInvariant()] = v.Trim();
                }
            }
            if (loaded.ProviderBaseUrls is not null)
            {
                foreach (var (k, v) in loaded.ProviderBaseUrls)
                {
                    if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                        target.ProviderBaseUrls[k.Trim().ToLowerInvariant()] = v.Trim();
                }
            }
            if (loaded.AddressBook is not null)
            {
                foreach (var (k, v) in loaded.AddressBook)
                {
                    if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                        target.AddressBook[k.Trim()] = v.Trim();
                }
            }
        }
        catch
        {
            // Keep safe defaults on malformed config files.
        }
    }

    public static void ValidateAndNormalize(NexPilotSettings s)
    {
        s.AppName = "NexPilot";
        if (s.GmailMode is not ("visible" or "api")) s.GmailMode = "visible";
        if (s.PreferredBrowser is not ("chrome" or "edge")) s.PreferredBrowser = "chrome";
        s.SpeedMode = (s.SpeedMode ?? "default").Trim().ToLowerInvariant();
        if (s.SpeedMode is not ("default" or "fastest")) s.SpeedMode = "default";
        s.IdleMicTimeoutSeconds = Math.Clamp(s.IdleMicTimeoutSeconds, 10, 300);
        s.ConfirmationTimeoutSeconds = Math.Clamp(s.ConfirmationTimeoutSeconds, 15, 180);
        s.MaxAgentSteps = Math.Clamp(s.MaxAgentSteps, 3, 25);
        if (string.IsNullOrWhiteSpace(s.VoiceShortcut)) s.VoiceShortcut = "Ctrl+Alt+Space";
        if (string.IsNullOrWhiteSpace(s.StopShortcut)) s.StopShortcut = "Ctrl+Alt+F12";
        if (string.IsNullOrWhiteSpace(s.LiveModel)) s.LiveModel = "gemini-live-1";
        if (string.IsNullOrWhiteSpace(s.TextModel)) s.TextModel = "gemini-helium";
        if (s.OfflineLanguage is not ("auto" or "te" or "en" or "hi")) s.OfflineLanguage = "auto";
#if NEXPILOT_LOCAL_ONLY
        s.LocalOnly = true;
#endif
        if (string.IsNullOrWhiteSpace(s.DefaultLanguage)) s.DefaultLanguage = "te-IN";
        if (s.TutorialLanguage is not ("te" or "en")) s.TutorialLanguage = "te";
        if (string.IsNullOrWhiteSpace(s.ActiveAiProvider)) s.ActiveAiProvider = "gemini";
        else s.ActiveAiProvider = s.ActiveAiProvider.Trim().ToLowerInvariant();
        if (AiProviderCatalog.Find(s.ActiveAiProvider) is null) s.ActiveAiProvider = "gemini";
    }
}
