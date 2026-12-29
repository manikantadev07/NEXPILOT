using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

public sealed record SupabaseWorkflowStep(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("target")] string? Target = null,
    [property: JsonPropertyName("url")] string? Url = null,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("direction")] string? Direction = null,
    [property: JsonPropertyName("amount")] int Amount = 3,
    [property: JsonPropertyName("delayMs")] int DelayMs = 0
);

public sealed record SupabaseWorkflow(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("app_name")] string AppName,
    [property: JsonPropertyName("triggers")] string[] Triggers,
    [property: JsonPropertyName("steps")] SupabaseWorkflowStep[] Steps
);

public sealed record SupabaseKnowledgeEntry(
    [property: JsonPropertyName("question_norm")] string QuestionNorm,
    [property: JsonPropertyName("question")] string Question,
    [property: JsonPropertyName("answer")] string Answer,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("source_url")] string? SourceUrl = null
);

public sealed record SupabaseAuthSession(
    string AccessToken,
    string RefreshToken,
    string UserId,
    string Email,
    long ExpiresAtUnix
)
{
    public bool IsExpired(long nowUnix) => nowUnix >= ExpiresAtUnix - 30;
}

public sealed record SupabaseTaskHistoryItem(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("goal")] string Goal,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("succeeded")] bool Succeeded,
    [property: JsonPropertyName("step_count")] int StepCount,
    [property: JsonPropertyName("duration_ms")] long DurationMs
);

public sealed record SupabaseBlenderKnowledgeRow(
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("source_title")] string SourceTitle,
    [property: JsonPropertyName("source_url")] string? SourceUrl,
    [property: JsonPropertyName("source_kind")] string SourceKind,
    [property: JsonPropertyName("timestamp_range")] string? TimestampRange,
    [property: JsonPropertyName("instruction")] string Instruction,
    [property: JsonPropertyName("input_context")] string InputContext,
    [property: JsonPropertyName("recipe_text")] string RecipeText,
    [property: JsonPropertyName("tags")] string[] Tags,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("is_public")] bool IsPublic,
    [property: JsonPropertyName("owner_id")] string? OwnerId = null
);

/// <summary>
/// Lightweight Supabase PostgREST client for shared zero-AI workflows and opt-in public Q&A caching.
/// Never stores or sends private browser history, passwords, cookies, or personal emails.
/// </summary>
public sealed class SupabaseClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public void Dispose() => _http.Dispose();

    public static bool IsValidSupabaseUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps &&
        string.IsNullOrEmpty(u.UserInfo);

    public static string NormalizeQuestionKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var chars = raw.Trim().Where(ch =>
            char.IsLetterOrDigit(ch) ||
            char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark ||
            char.IsWhiteSpace(ch)).ToArray();
        return Regex.Replace(new string(chars), @"\s+", " ").Trim().ToLowerInvariant();
    }

    public static SupabaseWorkflow? TryMatchWorkflow(IReadOnlyList<SupabaseWorkflow> workflows, string input)
    {
        var norm = NormalizeQuestionKey(input);
        if (string.IsNullOrEmpty(norm) || workflows.Count == 0) return null;
        foreach (var wf in workflows)
        {
            if (wf.Triggers is null) continue;
            foreach (var trig in wf.Triggers)
            {
                if (string.IsNullOrWhiteSpace(trig)) continue;
                if (string.Equals(NormalizeQuestionKey(trig), norm, StringComparison.Ordinal))
                    return wf;
            }
        }
        return null;
    }

    private static HttpRequestMessage BuildRequest(HttpMethod method, string baseUrl, string pathAndQuery, string anonKey, string? bodyJson = null)
    {
        var root = baseUrl.Trim().TrimEnd('/');
        var req = new HttpRequestMessage(method, $"{root}{pathAndQuery}");
        req.Headers.Add("apikey", anonKey.Trim());
        req.Headers.Add("Authorization", $"Bearer {anonKey.Trim()}");
        req.Headers.Add("Accept", "application/json");
        if (bodyJson is not null)
            req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        return req;
    }

    public async Task<(bool Ok, int WorkflowCount, string Message)> TestConnectionAsync(string supabaseUrl, string anonKey, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl))
            return (false, 0, "Supabase URL must start with https://");
        if (string.IsNullOrWhiteSpace(anonKey))
            return (false, 0, "Supabase anon key is missing.");
        try
        {
            var res = await FetchPublicWorkflowsAsync(supabaseUrl, anonKey, ct);
            if (!res.Ok)
                return (false, 0, res.Error ?? "Could not query Supabase workflows table.");
            return (true, res.Workflows.Count, $"Connected! Loaded {res.Workflows.Count} shared workflow(s).");
        }
        catch (Exception ex)
        {
            return (false, 0, ex.Message);
        }
    }

    public async Task<(bool Ok, IReadOnlyList<SupabaseWorkflow> Workflows, string? Error)> FetchPublicWorkflowsAsync(
        string supabaseUrl,
        string anonKey,
        CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return (false, Array.Empty<SupabaseWorkflow>(), "Supabase URL or key missing.");
        try
        {
            using var req = BuildRequest(
                HttpMethod.Get,
                supabaseUrl,
                "/rest/v1/workflows?is_public=eq.true&select=id,slug,title,app_name,triggers,steps&order=title.asc&limit=100",
                anonKey);
            using var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, Array.Empty<SupabaseWorkflow>(), ExtractPostgrestError(body) ?? $"HTTP {(int)resp.StatusCode}");
            var items = JsonSerializer.Deserialize<List<SupabaseWorkflow>>(body) ?? [];
            return (true, items, null);
        }
        catch (Exception ex)
        {
            return (false, Array.Empty<SupabaseWorkflow>(), ex.Message);
        }
    }

    public async Task<SupabaseKnowledgeEntry?> LookupKnowledgeAsync(
        string supabaseUrl,
        string anonKey,
        string question,
        CancellationToken ct = default)
    {
        var norm = NormalizeQuestionKey(question);
        if (string.IsNullOrEmpty(norm) || !IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return null;
        try
        {
            var encoded = Uri.EscapeDataString(norm);
            using var req = BuildRequest(
                HttpMethod.Get,
                supabaseUrl,
                $"/rest/v1/knowledge_cache?question_norm=eq.{encoded}&select=question_norm,question,answer,language,source_url&limit=1",
                anonKey);
            // Fast cap (1.2s): a slow Q&A cache must NEVER stall user commands!
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1200);
            using var resp = await _http.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var list = JsonSerializer.Deserialize<List<SupabaseKnowledgeEntry>>(body);
            return list is { Count: > 0 } ? list[0] : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> SaveKnowledgeAsync(
        string supabaseUrl,
        string anonKey,
        string question,
        string answer,
        string language = "en",
        string? sourceUrl = null,
        CancellationToken ct = default)
    {
        var norm = NormalizeQuestionKey(question);
        if (string.IsNullOrEmpty(norm) || string.IsNullOrWhiteSpace(answer) || !IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return false;
        if (question.Length > 400 || answer.Length > 2000) return false;
        try
        {
            var entry = new SupabaseKnowledgeEntry(norm, question.Trim(), answer.Trim(), language, sourceUrl);
            var json = JsonSerializer.Serialize(entry);
            using var req = BuildRequest(HttpMethod.Post, supabaseUrl, "/rest/v1/knowledge_cache", anonKey, json);
            req.Headers.Add("Prefer", "resolution=ignore-duplicates,return=minimal");
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<SupabaseBlenderKnowledgeRow>> SearchBlenderKnowledgeAsync(
        string supabaseUrl,
        string anonKey,
        string query,
        string? accessToken = null,
        int limit = 3,
        CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(query))
            return Array.Empty<SupabaseBlenderKnowledgeRow>();

        var keywords = Regex.Matches(query.ToLowerInvariant(), @"[a-z0-9]{3,}")
            .Select(m => m.Value)
            .Distinct()
            .Take(5)
            .ToArray();
        if (keywords.Length == 0) return Array.Empty<SupabaseBlenderKnowledgeRow>();

        try
        {
            var tsQuery = Uri.EscapeDataString(string.Join(" | ", keywords));
            var path = $"/rest/v1/blender_knowledge?tsv=fts(simple).{tsQuery}&select=slug,source_title,source_url,source_kind,timestamp_range,instruction,input_context,recipe_text,tags,language,is_public&limit={Math.Clamp(limit, 1, 8)}";
            using var req = BuildRequest(HttpMethod.Get, supabaseUrl, path, anonKey);
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                req.Headers.Remove("Authorization");
                req.Headers.Add("Authorization", $"Bearer {accessToken.Trim()}");
            }
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1500);
            using var resp = await _http.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode) return Array.Empty<SupabaseBlenderKnowledgeRow>();
            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return JsonSerializer.Deserialize<List<SupabaseBlenderKnowledgeRow>>(body) ?? [];
        }
        catch
        {
            return Array.Empty<SupabaseBlenderKnowledgeRow>();
        }
    }

    public async Task<bool> UpsertPrivateBlenderKnowledgeAsync(
        string supabaseUrl,
        string anonKey,
        string accessToken,
        SupabaseBlenderKnowledgeRow row,
        CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(accessToken))
            return false;
        try
        {
            var safeRow = row with { IsPublic = false };
            var json = JsonSerializer.Serialize(safeRow);
            using var req = BuildRequest(HttpMethod.Post, supabaseUrl, "/rest/v1/blender_knowledge?on_conflict=slug", anonKey, json);
            req.Headers.Remove("Authorization");
            req.Headers.Add("Authorization", $"Bearer {accessToken.Trim()}");
            req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(bool Ok, SupabaseAuthSession? Session, string Message)> SignUpAsync(
        string supabaseUrl, string anonKey, string email, string password, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return (false, null, "Supabase URL and anon key are required.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || string.IsNullOrWhiteSpace(password) || password.Length < 6)
            return (false, null, "Enter a valid email and a password of at least 6 characters.");
        try
        {
            var payload = JsonSerializer.Serialize(new { email = email.Trim(), password });
            using var req = BuildRequest(HttpMethod.Post, supabaseUrl, "/auth/v1/signup", anonKey, payload);
            using var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, null, ExtractPostgrestError(body) ?? $"HTTP {(int)resp.StatusCode}");
            var session = ParseAuthSession(body);
            return session is not null
                ? (true, session, $"Signed up as {session.Email}.")
                : (true, null, "Account created! Confirm your email, then sign in.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public async Task<(bool Ok, SupabaseAuthSession? Session, string Message)> SignInAsync(
        string supabaseUrl, string anonKey, string email, string password, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
            return (false, null, "Supabase URL and anon key are required.");
        try
        {
            var payload = JsonSerializer.Serialize(new { email = email.Trim(), password });
            using var req = BuildRequest(HttpMethod.Post, supabaseUrl, "/auth/v1/token?grant_type=password", anonKey, payload);
            using var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, null, ExtractPostgrestError(body) ?? $"HTTP {(int)resp.StatusCode}");
            var session = ParseAuthSession(body);
            return session is not null
                ? (true, session, $"Signed in as {session.Email}.")
                : (false, null, "Sign-in response did not include a session token.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public async Task<SupabaseAuthSession?> RefreshSessionAsync(
        string supabaseUrl, string anonKey, string refreshToken, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(refreshToken))
            return null;
        try
        {
            var payload = JsonSerializer.Serialize(new { refresh_token = refreshToken.Trim() });
            using var req = BuildRequest(HttpMethod.Post, supabaseUrl, "/auth/v1/token?grant_type=refresh_token", anonKey, payload);
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return ParseAuthSession(await resp.Content.ReadAsStringAsync(ct));
        }
        catch { return null; }
    }

    public async Task<bool> SignOutAsync(string supabaseUrl, string anonKey, string accessToken, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(accessToken))
            return false;
        try
        {
            var root = supabaseUrl.Trim().TrimEnd('/');
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{root}/auth/v1/logout");
            req.Headers.Add("apikey", anonKey.Trim());
            req.Headers.Add("Authorization", $"Bearer {accessToken.Trim()}");
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<bool> SaveTaskHistoryAsync(
        string supabaseUrl, string anonKey, string accessToken, SupabaseTaskHistoryItem item, CancellationToken ct = default)
    {
        if (!IsValidSupabaseUrl(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(accessToken))
            return false;
        try
        {
            var root = supabaseUrl.Trim().TrimEnd('/');
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{root}/rest/v1/task_history")
            {
                Content = new StringContent(JsonSerializer.Serialize(item), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("apikey", anonKey.Trim());
            req.Headers.Add("Authorization", $"Bearer {accessToken.Trim()}");
            req.Headers.Add("Prefer", "return=minimal");
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public static SupabaseAuthSession? ParseAuthSession(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var access = root.TryGetProperty("access_token", out var at) ? at.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(access)) return null;
            var refresh = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "";
            long expiresAt = root.TryGetProperty("expires_at", out var ea) && ea.TryGetInt64(out var eav)
                ? eav
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (root.TryGetProperty("expires_in", out var ei) && ei.TryGetInt64(out var eiv) ? eiv : 3600);
            string uid = "";
            string email = "";
            if (root.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                uid = u.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                email = u.TryGetProperty("email", out var emEl) ? emEl.GetString() ?? "" : "";
            }
            return new SupabaseAuthSession(access, refresh, uid, email, expiresAt);
        }
        catch { return null; }
    }

    private static string? ExtractPostgrestError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error_description", out var ed)) return ed.GetString();
            if (doc.RootElement.TryGetProperty("msg", out var ms)) return ms.GetString();
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString();
            if (doc.RootElement.TryGetProperty("hint", out var h)) return h.GetString();
        }
        catch { }
        return null;
    }
}
