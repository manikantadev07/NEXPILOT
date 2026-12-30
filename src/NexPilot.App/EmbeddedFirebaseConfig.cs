using System.IO;
using System.Reflection;
using System.Text.Json;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Reads the gitignored runtime.local.json embedded into NexPilot.exe at publish time so end users
/// never have to paste a Firebase Web API key or Vercel Proxy token manually to use NexPilot.
/// </summary>
internal static class EmbeddedFirebaseConfig
{
    public sealed record Config(string ApiKey, string AuthDomain, string ProjectId, string AppId, string ProxyUrl = "", string ProxyToken = "");

    private static Config? _cached;

    public static Config Load(NexPilotSettings settings, ICredentialStore creds)
    {
        EnsureLoaded();

        var apiKey = !string.IsNullOrWhiteSpace(creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget))
            ? creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget)!.Trim()
            : _cached!.ApiKey;
        var projectId = !string.IsNullOrWhiteSpace(settings.FirebaseProjectId)
            ? settings.FirebaseProjectId.Trim()
            : (!string.IsNullOrWhiteSpace(_cached!.ProjectId) ? _cached.ProjectId : "nexpilotdesktop");
        var authDomain = !string.IsNullOrWhiteSpace(settings.FirebaseAuthDomain)
            ? settings.FirebaseAuthDomain.Trim()
            : (!string.IsNullOrWhiteSpace(_cached!.AuthDomain) ? _cached.AuthDomain : $"{projectId}.firebaseapp.com");
        var appId = !string.IsNullOrWhiteSpace(settings.FirebaseAppId)
            ? settings.FirebaseAppId.Trim()
            : _cached!.AppId;
        var rawProxyUrl = !string.IsNullOrWhiteSpace(settings.ProxyUrl)
            ? settings.ProxyUrl.Trim()
            : _cached!.ProxyUrl.Trim();
        if (!string.IsNullOrWhiteSpace(rawProxyUrl) && !rawProxyUrl.Contains("://", StringComparison.Ordinal))
            rawProxyUrl = "https://" + rawProxyUrl;
        var proxyUrl = GeminiClient.IsValidProxyUrl(rawProxyUrl)
            ? rawProxyUrl.TrimEnd('/')
            : "https://nexpilot-proxy.vercel.app";
        var proxyToken = !string.IsNullOrWhiteSpace(creds.Read(WindowsCredentialStore.ProxyTokenTarget))
            ? creds.Read(WindowsCredentialStore.ProxyTokenTarget)!.Trim()
            : _cached!.ProxyToken;

        return new Config(apiKey, authDomain, projectId, appId, proxyUrl, proxyToken);
    }

    public static (string? ProxyUrl, string? ProxyToken) LoadProxyAuth(NexPilotSettings settings, ICredentialStore creds)
    {
        var cfg = Load(settings, creds);
        var url = string.IsNullOrWhiteSpace(cfg.ProxyUrl) ? null : cfg.ProxyUrl;
        var tok = string.IsNullOrWhiteSpace(cfg.ProxyToken) ? null : cfg.ProxyToken;
        return (url, tok);
    }

    private static void EnsureLoaded()
    {
        _cached ??= TryLoadFromEmbeddedResource() ?? TryLoadFromDisk() ?? new Config("", "", "", "");
    }

    private static Config? TryLoadFromEmbeddedResource()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("runtime.local.json");
            if (stream is null) return null;
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch
        {
            return null;
        }
    }

    private static Config? TryLoadFromDisk()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "runtime.local.json");
            if (!File.Exists(path)) return null;
            return Parse(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static Config? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        return new Config(
            r.TryGetProperty("firebaseApiKey", out var k) ? k.GetString()?.Trim() ?? "" : "",
            r.TryGetProperty("firebaseAuthDomain", out var d) ? d.GetString()?.Trim() ?? "" : "",
            r.TryGetProperty("firebaseProjectId", out var p) ? p.GetString()?.Trim() ?? "" : "",
            r.TryGetProperty("firebaseAppId", out var a) ? a.GetString()?.Trim() ?? "" : "",
            r.TryGetProperty("proxyUrl", out var pu) ? pu.GetString()?.Trim() ?? "" : "",
            r.TryGetProperty("proxyToken", out var pt) ? pt.GetString()?.Trim() ?? "" : ""
        );
    }
}
