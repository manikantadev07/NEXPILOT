using System.Net;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public sealed record CentralQuotaSnapshot(
    bool Ok,
    bool Shutdown,
    string Plan,
    int TasksUsed,
    int TasksLimit,
    int VisionUsed,
    int VisionLimit,
    int CodeUsed,
    int CodeLimit,
    int VoiceUsed,
    int VoiceLimit,
    string Message
);

/// <summary>
/// Client for NexPilot V12's Centralized Online AI Brain (Supabase Edge Function `ai-brain`).
/// Users authenticate with their own Supabase account JWT; administrator API keys NEVER touch the desktop app.
/// </summary>
public sealed class CentralBrainClient : IDisposable
{
    private readonly HttpClient _http = GeminiClient.CreatePooledHttpClient(TimeSpan.FromSeconds(18));
    private DateTimeOffset _cooldownUntilUtc = DateTimeOffset.MinValue;

    public bool IsInCooldown => DateTimeOffset.UtcNow < _cooldownUntilUtc;

    public void Dispose() => _http.Dispose();

    public static string MapHttpErrorMessage(HttpStatusCode status, string? serverError) => status switch
    {
        HttpStatusCode.Unauthorized => "Please sign in to your NexPilot account to use cloud AI.",
        HttpStatusCode.Forbidden => serverError ?? "Your account is currently blocked by the administrator.",
        HttpStatusCode.TooManyRequests => "Cloud AI is temporarily busy. Local desktop controls and browser search continue to work normally.",
        HttpStatusCode.ServiceUnavailable => "Cloud AI is temporarily busy. Local desktop controls and browser search continue to work normally.",
        _ => string.IsNullOrWhiteSpace(serverError) ? "Cloud AI is temporarily busy. Local desktop controls continue to work normally." : serverError
    };

    private async Task<(bool Ok, string RawJson, HttpStatusCode Status, string? Error)> CallAsync(
        string supabaseUrl,
        string anonKey,
        string userAccessToken,
        object payload,
        CancellationToken ct)
    {
        if (!SupabaseClient.IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return (false, "", HttpStatusCode.ServiceUnavailable, "NexPilot server URL is not configured.");
        if (string.IsNullOrWhiteSpace(userAccessToken))
            return (false, "", HttpStatusCode.Unauthorized, "Please sign in to your NexPilot account first.");

        if (IsInCooldown && !string.Equals(JsonSerializer.Serialize(payload), "{\"action\":\"quota\"}", StringComparison.Ordinal))
            return (false, "", HttpStatusCode.ServiceUnavailable, "Cloud AI is cooling down after a network error. Local controls and browser search stay instant.");

        try
        {
            var root = supabaseUrl.Trim().TrimEnd('/');
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{root}/functions/v1/ai-brain")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("apikey", anonKey.Trim());
            req.Headers.Add("Authorization", $"Bearer {userAccessToken.Trim()}");

            using var resp = await _http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                if (resp.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout)
                    _cooldownUntilUtc = DateTimeOffset.UtcNow.AddSeconds(20);
                string? err = null;
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.TryGetProperty("error", out var e)) err = e.GetString();
                }
                catch { }
                return (false, raw, resp.StatusCode, MapHttpErrorMessage(resp.StatusCode, err));
            }
            _cooldownUntilUtc = DateTimeOffset.MinValue;
            return (true, raw, resp.StatusCode, null);
        }
        catch (TaskCanceledException)
        {
            _cooldownUntilUtc = DateTimeOffset.UtcNow.AddSeconds(20);
            return (false, "", HttpStatusCode.RequestTimeout, "Central AI request timed out.");
        }
        catch (Exception ex)
        {
            _cooldownUntilUtc = DateTimeOffset.UtcNow.AddSeconds(20);
            return (false, "", HttpStatusCode.BadGateway, ex.Message);
        }
    }

    public async Task<CentralQuotaSnapshot> GetQuotaAsync(string supabaseUrl, string anonKey, string userAccessToken, CancellationToken ct = default)
    {
        var (ok, raw, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "quota" }, ct);
        if (!ok)
            return new CentralQuotaSnapshot(false, false, "unknown", 0, 0, 0, 0, 0, 0, 0, 0, err ?? "Unavailable");
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            bool shutdown = root.TryGetProperty("shutdown", out var sd) && sd.ValueKind == JsonValueKind.True;
            var q = root.TryGetProperty("quota", out var qe) ? qe : default;
            static int I(JsonElement e, string k, int fb = 0) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.TryGetInt32(out var iv) ? iv : fb;
            string plan = q.ValueKind == JsonValueKind.Object && q.TryGetProperty("plan", out var pe) ? pe.GetString() ?? "free" : "free";
            int tu = I(q, "used_today"), tl = I(q, "daily_limit", 10);
            int vu = I(q, "used_vision_today"), vl = I(q, "daily_vision_limit", 20);
            int cu = I(q, "used_code_today"), cl = I(q, "daily_code_limit", 5);
            int vou = I(q, "used_voice_today"), vol = I(q, "daily_voice_limit", 15);
            var msg = shutdown ? "Cloud AI paused by admin (local controls active)." : $"{plan.ToUpperInvariant()} — Tasks {tu}/{tl}, Vision {vu}/{vl}, Code {cu}/{cl}, Voice {vou}/{vol}";
            return new CentralQuotaSnapshot(true, shutdown, plan, tu, tl, vu, vl, cu, cl, vou, vol, msg);
        }
        catch (Exception ex)
        {
            return new CentralQuotaSnapshot(false, false, "unknown", 0, 0, 0, 0, 0, 0, 0, 0, ex.Message);
        }
    }

    public async Task<GeminiTextResult> GenerateTextAsync(string supabaseUrl, string anonKey, string userAccessToken, string prompt, CancellationToken ct = default)
    {
        var (ok, raw, status, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "text", prompt }, ct);
        if (!ok) return new GeminiTextResult(false, "", err, (int)status);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return new GeminiTextResult(true, doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "", HttpStatus: (int)status);
        }
        catch (Exception ex) { return new GeminiTextResult(false, "", ex.Message); }
    }

    public async Task<GeminiTextResult> PlanAsync(string supabaseUrl, string anonKey, string userAccessToken, string systemPrompt, string prompt, CancellationToken ct = default)
    {
        var (ok, raw, status, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "plan", systemPrompt, prompt }, ct);
        if (!ok) return new GeminiTextResult(false, "", err, (int)status);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return new GeminiTextResult(true, doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "", HttpStatus: (int)status);
        }
        catch (Exception ex) { return new GeminiTextResult(false, "", ex.Message); }
    }

    public async Task<VisionTargetResult> FindScreenTargetAsync(string supabaseUrl, string anonKey, string userAccessToken, byte[] jpegBytes, string targetDescription, CancellationToken ct = default)
    {
        var (ok, raw, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new
        {
            action = "vision",
            imageBase64 = Convert.ToBase64String(jpegBytes),
            targetDescription
        }, ct);
        if (!ok) return new VisionTargetResult(false, false, 0, 0, "", false, err);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            bool found = r.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
            double x = r.TryGetProperty("x", out var xe) && xe.TryGetDouble(out var xv) ? Math.Clamp(xv, 0, 1) : 0;
            double y = r.TryGetProperty("y", out var ye) && ye.TryGetDouble(out var yv) ? Math.Clamp(yv, 0, 1) : 0;
            return new VisionTargetResult(true, found, x, y, r.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "", r.TryGetProperty("isHighRisk", out var hr) && hr.ValueKind == JsonValueKind.True);
        }
        catch (Exception ex) { return new VisionTargetResult(false, false, 0, 0, "", false, ex.Message); }
    }

    public async Task<(bool Ok, string To, string Subject, string Body, string? Error)> DraftEmailAsync(
        string supabaseUrl, string anonKey, string userAccessToken, string instruction, IReadOnlyDictionary<string, string> addressBook, CancellationToken ct = default)
    {
        var contacts = addressBook.Count == 0 ? "No contacts." : string.Join(", ", addressBook.Select(kv => $"{kv.Key}: {kv.Value}"));
        var (ok, raw, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "draft_email", instruction, contacts }, ct);
        if (!ok) return (false, "", "", "", err);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            return (true,
                r.TryGetProperty("to", out var t) ? t.GetString() ?? "" : "",
                r.TryGetProperty("subject", out var s) ? s.GetString() ?? "" : "",
                r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                null);
        }
        catch (Exception ex) { return (false, "", "", "", ex.Message); }
    }

    public async Task<(bool Ok, string Script, string Summary, string? Error)> GenerateBlenderScriptAsync(
        string supabaseUrl, string anonKey, string userAccessToken, string prompt, string outputPath, CancellationToken ct = default)
    {
        var (ok, raw, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "generate_blender", prompt, outputPath }, ct);
        if (!ok) return (false, "", "", err);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            return (true,
                r.TryGetProperty("script", out var sc) ? sc.GetString() ?? "" : "",
                r.TryGetProperty("summary", out var sm) ? sm.GetString() ?? "Blender script ready." : "Blender script ready.",
                null);
        }
        catch (Exception ex) { return (false, "", "", ex.Message); }
    }

    public async Task<(bool Ok, string Token, string Model, string? Error)> MintVoiceTokenAsync(string supabaseUrl, string anonKey, string userAccessToken, CancellationToken ct = default)
    {
        using var voiceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        voiceCts.CancelAfter(TimeSpan.FromSeconds(10));
        var (ok, raw, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "voice_token" }, voiceCts.Token);
        if (!ok) return (false, "", "", err);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var tok = doc.RootElement.TryGetProperty("token", out var te) ? te.GetString() ?? "" : "";
            var model = doc.RootElement.TryGetProperty("model", out var me) ? me.GetString() ?? "gemini-live-1" : "gemini-live-1";
            return !string.IsNullOrWhiteSpace(tok)
                ? (true, tok, model, null)
                : (false, "", "", "Central server did not return a voice token.");
        }
        catch (Exception ex) { return (false, "", "", ex.Message); }
    }

    public async Task<(bool Ok, string Message)> DeleteAccountAsync(string supabaseUrl, string anonKey, string userAccessToken, CancellationToken ct = default)
    {
        var (ok, _, _, err) = await CallAsync(supabaseUrl, anonKey, userAccessToken, new { action = "delete_account" }, ct);
        return ok ? (true, "Account deleted permanently.") : (false, err ?? "Account deletion failed.");
    }
}
