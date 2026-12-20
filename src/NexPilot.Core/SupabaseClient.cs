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
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadAsStringAsync(ct);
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

    private static string? ExtractPostgrestError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString();
            if (doc.RootElement.TryGetProperty("hint", out var h)) return h.GetString();
        }
        catch { }
        return null;
    }
}
