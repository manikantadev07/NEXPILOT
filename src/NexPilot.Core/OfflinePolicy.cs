using System.Text.RegularExpressions;

namespace NexPilot.Core;

public enum NexPilotRuntimeMode
{
    Standard,
    LocalOnly
}

public sealed record OfflineStopClassification(
    bool IsStop,
    string Scope, // cancel_all, stop_render, pause_playback, stop_listening
    string MatchedPhrase
);

/// <summary>
/// Single enforced runtime privacy & offline policy.
/// When compiled with NEXPILOT_LOCAL_ONLY (OfflineBuild=true), LocalOnly is LOCKED true
/// so saved API keys, proxy tokens, old configs, UI actions, or model failures can
/// NEVER reactivate ANY cloud, HTTP, localhost daemon, WebSocket, or telemetry path.
/// </summary>
public static class OfflinePolicy
{
#if NEXPILOT_LOCAL_ONLY
    public const bool IsCompileTimeLocalOnly = true;
#else
    public const bool IsCompileTimeLocalOnly = false;
#endif

    private static readonly string[] HighPriorityStopTokens =
    [
        "ఆపు", "ఆపేయ్", "ఆపేయి", "ఆగు", "రద్దు", "stop", "cancel", "abort", "freeze", "रुको", "रद्द"
    ];

    public static NexPilotRuntimeMode ResolveMode(NexPilotSettings? settings) =>
        IsCompileTimeLocalOnly || settings?.LocalOnly == true
            ? NexPilotRuntimeMode.LocalOnly
            : NexPilotRuntimeMode.Standard;

    public static bool IsLocalOnly(NexPilotSettings? settings) =>
        ResolveMode(settings) == NexPilotRuntimeMode.LocalOnly;

    public static bool AllowsNetwork(NexPilotSettings? settings) =>
        !IsLocalOnly(settings);

    /// <summary>
    /// Fast (&lt;1ms) runtime network check for the unified online+offline build.
    /// Automatically switches to local offline execution when Wi-Fi/data is disconnected
    /// without requiring a separate EXE or manual toggle.
    /// </summary>
    public static bool HasActiveNetwork()
    {
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
        }
        catch
        {
            return false;
        }
    }

    public static bool CanUseCloudNow(NexPilotSettings? settings) =>
        AllowsNetwork(settings) && HasActiveNetwork();

    public static OfflineStopClassification ClassifyHighPriorityStop(string? utterance)
    {
        var raw = (utterance ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(lower))
            return new OfflineStopClassification(false, "none", "");

        if (lower.Contains("రెండర్ ఆపు") || lower.Contains("stop render") || lower.Contains("stop export"))
            return new OfflineStopClassification(true, "stop_render", raw);

        if (lower.Contains("ప్లేబ్యాక్ ఆపు") || lower.Contains("pause playback") || lower.Contains("పాజ్"))
            return new OfflineStopClassification(true, "pause_playback", raw);

        if (lower.Contains("వినడం ఆపు") || lower.Contains("stop listening") || lower.Contains("mic off"))
            return new OfflineStopClassification(true, "stop_listening", raw);

        foreach (var tok in HighPriorityStopTokens)
        {
            if (lower.Equals(tok, StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(lower, $@"(?:^|\s){Regex.Escape(tok)}(?:\s|[.!?,।]|$)", RegexOptions.IgnoreCase))
                return new OfflineStopClassification(true, "cancel_all", tok);
        }
        return new OfflineStopClassification(false, "none", "");
    }

    /// <summary>
    /// Detects requests that genuinely require live internet connectivity.
    /// Offline mode reports this honestly instead of silently fabricating results or opening a browser.
    /// Local drafting and local file search remain allowed!
    /// </summary>
    public static (bool RequiresInternet, string? CapabilityName, string? OfflineReplyTe) CheckOnlineOnlyRequest(string? text)
    {
        var lower = (text ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(lower)) return (false, null, null);

        // Local email drafting & local file search stay allowed!
        bool isDraftOnly = lower.Contains("draft") || lower.Contains("డ్రాఫ్ట్") || lower.Contains("రాయి");
        if (!isDraftOnly && (lower.Contains("send email") || lower.Contains("send mail") || lower.Contains("మెయిల్ పంపు") || lower.Contains("ఇప్పుడే పంపు")))
            return (true, "send_email", "ఈమెయిల్ పంపడానికి ఇంటర్నెట్ కనెక్షన్ అవసరం. లోకల్‌గా డ్రాఫ్ట్ మాత్రమే సేవ్ చేయగలను.");

        if (lower.Contains("search google") || lower.Contains("google search") || lower.Contains("web search") ||
            lower.Contains("గూగుల్‌లో వెతుకు") || lower.Contains("ఆన్లైన్ వెతుకు") || lower.Contains("weather today") ||
            lower.Contains("latest news") || lower.Contains("stock price"))
            return (true, "web_search", "వెబ్ సెర్చ్ కోసం ఇంటర్నెట్ కనెక్షన్ అవసరం. ఈ లోకల్-ఓన్లీ బిల్డ్‌లో ఆన్లైన్ సెర్చ్ నిలిపివేయబడింది.");

        if (lower.Contains("book train") || lower.Contains("irctc") || lower.Contains("book flight") ||
            lower.Contains("order on swiggy") || lower.Contains("order on zomato") ||
            lower.Contains("రైలు టికెట్") || lower.Contains("ఫ్లైట్ టికెట్") || lower.Contains("ఆర్డర్ చేయి"))
            return (true, "online_booking", "టికెట్ లేదా ఫుడ్ బుకింగ్‌కు ఇంటర్నెట్ కనెక్షన్ అవసరం. లోకల్-ఓన్లీ మోడ్‌లో ఆన్లైన్ బుకింగ్ పనిచేయదు.");

        if ((lower.Contains("download") || lower.Contains("డౌన్‌లోడ్") || lower.Contains("డౌన్లోడ్")) &&
            (lower.Contains("model") || lower.Contains("asset") || lower.Contains("from google") || lower.Contains("గూగుల్") || lower.Contains("sketchfab") || lower.Contains("pixabay")))
            return (true, "fetch_new_assets", "కొత్త ఆన్లైన్ ఫైళ్లను డౌన్‌లోడ్ చేయడానికి ఇంటర్నెట్ అవసరం. ఇప్పటికే ఈ కంప్యూటర్‌లో ఉన్న ఫైళ్లను మాత్రమే వాడగలను.");

        if (lower.Contains("publish") || lower.Contains("upload to youtube") || lower.Contains("social upload"))
            return (true, "online_publish", "ఆన్లైన్ అప్‌లోడ్ / పబ్లిష్ చేయడానికి ఇంటర్నెట్ కనెక్షన్ అవసరం.");

        return (false, null, null);
    }
}
