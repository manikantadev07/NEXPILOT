using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public enum AiProviderKind
{
    Gemini,
    OpenAiCompatible,
    Anthropic
}

public sealed record AiProviderProfile(
    string Id,
    string DisplayName,
    AiProviderKind Kind,
    string DefaultBaseUrl,
    string DefaultModel,
    string CredentialTarget,
    string EnvVarHint,
    string GetKeyUrl,
    bool RequiresKey,
    bool SupportsVision,
    bool SupportsLiveVoice,
    bool EditableBaseUrl = false
);

public static class AiProviderCatalog
{
    public static readonly IReadOnlyList<AiProviderProfile> All =
    [
        new(
            Id: "gemini",
            DisplayName: "Google Gemini",
            Kind: AiProviderKind.Gemini,
            DefaultBaseUrl: "https://generativelanguage.googleapis.com/v1beta",
            DefaultModel: "gemini-helium",
            CredentialTarget: WindowsCredentialStore.GeminiTarget,
            EnvVarHint: "GEMINI_API_KEY",
            GetKeyUrl: "https://aistudio.google.com/apikey",
            RequiresKey: true,
            SupportsVision: true,
            SupportsLiveVoice: true
        ),
        new(
            Id: "openai",
            DisplayName: "OpenAI (ChatGPT)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://api.openai.com/v1",
            DefaultModel: "gpt-4o-mini",
            CredentialTarget: WindowsCredentialStore.OpenAiTarget,
            EnvVarHint: "OPENAI_API_KEY",
            GetKeyUrl: "https://platform.openai.com/api-keys",
            RequiresKey: true,
            SupportsVision: true,
            SupportsLiveVoice: false
        ),
        new(
            Id: "anthropic",
            DisplayName: "Anthropic Claude",
            Kind: AiProviderKind.Anthropic,
            DefaultBaseUrl: "https://api.anthropic.com/v1",
            DefaultModel: "claude-3-5-haiku-latest",
            CredentialTarget: WindowsCredentialStore.AnthropicTarget,
            EnvVarHint: "ANTHROPIC_API_KEY",
            GetKeyUrl: "https://console.anthropic.com/settings/keys",
            RequiresKey: true,
            SupportsVision: true,
            SupportsLiveVoice: false
        ),
        new(
            Id: "openrouter",
            DisplayName: "OpenRouter (Multi-Model)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://openrouter.ai/api/v1",
            DefaultModel: "openai/gpt-4o-mini",
            CredentialTarget: WindowsCredentialStore.OpenRouterTarget,
            EnvVarHint: "OPENROUTER_API_KEY",
            GetKeyUrl: "https://openrouter.ai/keys",
            RequiresKey: true,
            SupportsVision: true,
            SupportsLiveVoice: false
        ),
        new(
            Id: "groq",
            DisplayName: "Groq (Fast Free Tier)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://api.groq.com/openai/v1",
            DefaultModel: "llama-3.3-70b-versatile",
            CredentialTarget: WindowsCredentialStore.GroqTarget,
            EnvVarHint: "GROQ_API_KEY",
            GetKeyUrl: "https://console.groq.com/keys",
            RequiresKey: true,
            SupportsVision: false,
            SupportsLiveVoice: false
        ),
        new(
            Id: "sambanova",
            DisplayName: "SambaNova (Fast Free Tier)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://api.sambanova.ai/v1",
            DefaultModel: "Meta-Llama-3.3-70B-Instruct",
            CredentialTarget: "NexPilot/SambaNova",
            EnvVarHint: "SAMBANOVA_API_KEY",
            GetKeyUrl: "https://cloud.sambanova.ai/apis",
            RequiresKey: true,
            SupportsVision: false,
            SupportsLiveVoice: false
        ),
        new(
            Id: "mistral",
            DisplayName: "Mistral AI (Free Tier)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://api.mistral.ai/v1",
            DefaultModel: "mistral-small-latest",
            CredentialTarget: "NexPilot/Mistral",
            EnvVarHint: "MISTRAL_API_KEY",
            GetKeyUrl: "https://console.mistral.ai/api-keys",
            RequiresKey: true,
            SupportsVision: false,
            SupportsLiveVoice: false
        ),
        new(
            Id: "nvidia",
            DisplayName: "NVIDIA NIM (Vision + Free)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://integrate.api.nvidia.com/v1",
            DefaultModel: "meta/llama-3.3-70b-instruct",
            CredentialTarget: "NexPilot/Nvidia",
            EnvVarHint: "NVIDIA_API_KEY",
            GetKeyUrl: "https://build.nvidia.com",
            RequiresKey: true,
            SupportsVision: true,
            SupportsLiveVoice: false
        ),
        new(
            Id: "huggingface",
            DisplayName: "Hugging Face Router",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://router.huggingface.co/v1",
            DefaultModel: "meta-llama/Llama-3.3-70B-Instruct",
            CredentialTarget: "NexPilot/HuggingFace",
            EnvVarHint: "HF_API_TOKEN",
            GetKeyUrl: "https://huggingface.co/settings/tokens",
            RequiresKey: true,
            SupportsVision: false,
            SupportsLiveVoice: false
        ),
        new(
            Id: "deepseek",
            DisplayName: "DeepSeek",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "https://api.deepseek.com",
            DefaultModel: "deepseek-chat",
            CredentialTarget: WindowsCredentialStore.DeepSeekTarget,
            EnvVarHint: "DEEPSEEK_API_KEY",
            GetKeyUrl: "https://platform.deepseek.com/api_keys",
            RequiresKey: true,
            SupportsVision: false,
            SupportsLiveVoice: false
        ),
        new(
            Id: "ollama",
            DisplayName: "Ollama (Local Free / Cloud Optional)",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "http://localhost:11434/v1",
            DefaultModel: "gemma3:4b",
            CredentialTarget: WindowsCredentialStore.OllamaTarget,
            EnvVarHint: "OLLAMA_API_KEY (optional)",
            GetKeyUrl: "https://ollama.com/download",
            RequiresKey: false,
            SupportsVision: true,
            SupportsLiveVoice: false,
            EditableBaseUrl: true
        ),
        new(
            Id: "custom",
            DisplayName: "Custom OpenAI-Compatible",
            Kind: AiProviderKind.OpenAiCompatible,
            DefaultBaseUrl: "http://localhost:1234/v1",
            DefaultModel: "local-model",
            CredentialTarget: WindowsCredentialStore.CustomAiTarget,
            EnvVarHint: "OPENAI_COMPATIBLE_API_KEY",
            GetKeyUrl: "",
            RequiresKey: false,
            SupportsVision: true,
            SupportsLiveVoice: false,
            EditableBaseUrl: true
        )
    ];

    public static AiProviderProfile? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return All.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static AiProviderProfile GetOrDefault(string? id) => Find(id) ?? All[0];

    /// <summary>
    /// Automatically detects provider ID from common API key prefixes so users never have to type a model name.
    /// Returns null if the prefix is unknown or ambiguous.
    /// </summary>
    public static string? DetectProviderIdFromKey(string? apiKey)
    {
        var k = apiKey?.Trim() ?? "";
        if (k.Length < 8) return null;
        if (k.StartsWith("AIza", StringComparison.Ordinal)) return "gemini";
        if (k.StartsWith("gsk_", StringComparison.Ordinal)) return "groq";
        if (k.StartsWith("sk-or-", StringComparison.Ordinal)) return "openrouter";
        if (k.StartsWith("sk-ant-", StringComparison.Ordinal)) return "anthropic";
        if (k.StartsWith("nvapi-", StringComparison.Ordinal)) return "nvidia";
        if (k.StartsWith("hf_", StringComparison.Ordinal)) return "huggingface";
        if (k.StartsWith("sk-", StringComparison.Ordinal)) return "openai";
        return null;
    }
}

/// <summary>
/// Real HTTP client for OpenAI, Anthropic Claude, OpenRouter, Groq, DeepSeek, Ollama,
/// and any Custom OpenAI-compatible endpoint. Never logs or prints API keys.
/// </summary>
public sealed class MultiProviderAiClient : IDisposable
{
    private readonly HttpClient _http = GeminiClient.CreatePooledHttpClient(TimeSpan.FromSeconds(12));

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// Allows HTTPS anywhere (no embedded user info) and plain HTTP ONLY for loopback
    /// addresses (localhost / 127.0.0.1 / ::1) so local Ollama / LM Studio / vLLM work safely.
    /// </summary>
    public static bool IsValidProviderBaseUrl(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u)) return false;
        if (!string.IsNullOrEmpty(u.UserInfo)) return false;
        if (u.Scheme == Uri.UriSchemeHttps) return true;
        if (u.Scheme == Uri.UriSchemeHttp)
            return u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                   u.Host.Equals("127.0.0.1", StringComparison.Ordinal) ||
                   u.Host.Equals("::1", StringComparison.Ordinal) ||
                   u.Host.Equals("[::1]", StringComparison.Ordinal);
        return false;
    }

    public static string BuildChatEndpoint(string baseUrl)
    {
        var b = baseUrl.Trim().TrimEnd('/');
        if (b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return b;
        return $"{b}/chat/completions";
    }

    public static string BuildAnthropicEndpoint(string baseUrl)
    {
        var b = baseUrl.Trim().TrimEnd('/');
        if (b.EndsWith("/messages", StringComparison.OrdinalIgnoreCase))
            return b;
        return $"{b}/messages";
    }

    public Task<GeminiTextResult> TestConnectionAsync(
        AiProviderProfile profile,
        string? apiKey,
        string? baseUrl,
        string? model,
        CancellationToken ct = default)
    {
        var chosenModel = string.IsNullOrWhiteSpace(model) ? profile.DefaultModel : model.Trim();
        return GenerateTextAsync(
            profile,
            apiKey,
            baseUrl,
            chosenModel,
            "Reply with the single word: OK",
            "Be concise.",
            ct);
    }

    public async Task<GeminiTextResult> GenerateTextAsync(
        AiProviderProfile profile,
        string? apiKey,
        string? baseUrl,
        string? model,
        string userPrompt,
        string? systemInstruction = null,
        CancellationToken ct = default,
        int maxTokens = 512)
    {
        var effectiveUrl = string.IsNullOrWhiteSpace(baseUrl) ? profile.DefaultBaseUrl : baseUrl.Trim();
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? profile.DefaultModel : model.Trim();
        if (!IsValidProviderBaseUrl(effectiveUrl))
            return new GeminiTextResult(false, "", "Provider URL must use https:// (or http://localhost for local AI).");
        if (profile.RequiresKey && string.IsNullOrWhiteSpace(apiKey))
            return new GeminiTextResult(false, "", $"{profile.DisplayName} API key is not configured.");

        try
        {
            if (profile.Kind == AiProviderKind.Anthropic)
            {
                return await SendAnthropicAsync(effectiveUrl, apiKey?.Trim(), effectiveModel, userPrompt, systemInstruction, null, maxTokens, ct);
            }
            return await SendOpenAiCompatAsync(effectiveUrl, apiKey?.Trim(), effectiveModel, userPrompt, systemInstruction, null, maxTokens, ct);
        }
        catch (TaskCanceledException)
        {
            return new GeminiTextResult(false, "", $"{profile.DisplayName} request timed out.");
        }
        catch (Exception ex)
        {
            return new GeminiTextResult(false, "", ex.Message);
        }
    }

    /// <summary>
    /// Streams token deltas in real time via OpenAI-compatible SSE (`stream: true`) for
    /// Groq, OpenAI, OpenRouter, DeepSeek, Ollama, and Custom providers (~150-300ms first token).
    /// </summary>
    public async Task<GeminiTextResult> StreamTextAsync(
        AiProviderProfile profile,
        string? apiKey,
        string? baseUrl,
        string? model,
        string userPrompt,
        Action<string> onDelta,
        string? systemInstruction = null,
        CancellationToken ct = default,
        int maxTokens = 512)
    {
        if (profile.Kind == AiProviderKind.Anthropic)
        {
            var res = await GenerateTextAsync(profile, apiKey, baseUrl, model, userPrompt, systemInstruction, ct, maxTokens);
            if (res.Ok && !string.IsNullOrEmpty(res.Text)) onDelta(res.Text);
            return res;
        }

        var effectiveUrl = string.IsNullOrWhiteSpace(baseUrl) ? profile.DefaultBaseUrl : baseUrl.Trim();
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? profile.DefaultModel : model.Trim();
        if (!IsValidProviderBaseUrl(effectiveUrl))
            return new GeminiTextResult(false, "", "Provider URL must use https:// (or http://localhost for local AI).");
        if (profile.RequiresKey && string.IsNullOrWhiteSpace(apiKey))
            return new GeminiTextResult(false, "", $"{profile.DisplayName} API key is not configured.");

        var msgs = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemInstruction))
            msgs.Add(new { role = "system", content = systemInstruction });
        msgs.Add(new { role = "user", content = userPrompt });

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, BuildChatEndpoint(effectiveUrl))
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    model = effectiveModel,
                    stream = true,
                    max_tokens = maxTokens,
                    temperature = 0.2,
                    messages = msgs
                }), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(ct);
                return new GeminiTextResult(false, "", ExtractError(errBody) ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}", (int)resp.StatusCode);
            }

            var full = new StringBuilder();
            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                var payload = line[5..].Trim();
                if (payload == "[DONE]") break;
                var delta = GeminiClient.ParseSseDeltaText(payload);
                if (!string.IsNullOrEmpty(delta))
                {
                    full.Append(delta);
                    onDelta(delta);
                }
            }
            var txt = full.ToString().Trim();
            if (string.IsNullOrEmpty(txt))
                return new GeminiTextResult(false, "", $"{profile.DisplayName} returned an empty stream.", (int)resp.StatusCode);
            return new GeminiTextResult(true, txt, HttpStatus: (int)resp.StatusCode);
        }
        catch (TaskCanceledException)
        {
            return new GeminiTextResult(false, "", $"{profile.DisplayName} stream timed out.");
        }
        catch (Exception ex)
        {
            return new GeminiTextResult(false, "", ex.Message);
        }
    }

    public async Task<(bool Ok, string To, string Subject, string Body, string? Error)> DraftEmailAsync(
        AiProviderProfile profile,
        string? apiKey,
        string? baseUrl,
        string? model,
        string instruction,
        IReadOnlyDictionary<string, string> addressBook,
        CancellationToken ct = default)
    {
        var contacts = addressBook.Count == 0
            ? "No contacts saved."
            : string.Join(", ", addressBook.Select(kv => $"{kv.Key}: {kv.Value}"));

        var sys = """
            You draft emails for the NexPilot Windows assistant. Return ONLY valid JSON with keys "to", "subject", "body".
            If the user speaks in Telugu and asks for an English email, write clean natural English in subject and body.
            If the user dictates a spoken email address, normalize it into the exact address in "to" ONLY if unambiguous; otherwise leave "to" empty "". Never invent unrelated addresses.
            """;

        var res = await GenerateTextAsync(
            profile,
            apiKey,
            baseUrl,
            model,
            $"Address book: {contacts}\nInstruction: {instruction}",
            sys,
            ct,
            maxTokens: 700);
        if (!res.Ok) return (false, "", "", "", res.Error);

        try
        {
            var json = GeminiClient.ExtractJsonObject(res.Text);
            if (string.IsNullOrWhiteSpace(json))
                return (false, "", "", "", "Provider did not return valid email JSON.");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return (
                true,
                root.TryGetProperty("to", out var t) ? t.GetString() ?? "" : "",
                root.TryGetProperty("subject", out var s) ? s.GetString() ?? "" : "",
                root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                null
            );
        }
        catch (Exception ex)
        {
            return (false, "", "", "", $"Could not parse drafted email JSON: {ex.Message}");
        }
    }

    public async Task<VisionTargetResult> FindScreenTargetAsync(
        AiProviderProfile profile,
        string? apiKey,
        string? baseUrl,
        string? model,
        byte[] jpegBytes,
        string targetDescription,
        CancellationToken ct = default)
    {
        if (!profile.SupportsVision)
            return new VisionTargetResult(false, false, 0, 0, "", false, $"{profile.DisplayName} does not support screen vision.");
        var effectiveUrl = string.IsNullOrWhiteSpace(baseUrl) ? profile.DefaultBaseUrl : baseUrl.Trim();
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? profile.DefaultModel : model.Trim();
        if (!IsValidProviderBaseUrl(effectiveUrl))
            return new VisionTargetResult(false, false, 0, 0, "", false, "Invalid provider base URL.");
        if (profile.RequiresKey && string.IsNullOrWhiteSpace(apiKey))
            return new VisionTargetResult(false, false, 0, 0, "", false, $"{profile.DisplayName} API key is not configured.");
        if (jpegBytes.Length == 0)
            return new VisionTargetResult(false, false, 0, 0, "", false, "Empty screenshot.");

        var sys = """
            You inspect a Windows desktop screenshot for NexPilot and locate the exact UI target requested.
            Count video cards left-to-right, top-to-bottom when asked for ordinals (1st, 2nd, 5th).
            Return ONLY JSON with keys: "found" (boolean), "x" (integer 0..1000), "y" (integer 0..1000), "label" (string), "isHighRisk" (boolean).
            Set "isHighRisk": true ONLY for Send email, Pay, Purchase, Delete permanently, or password input fields.
            If not clearly visible, set "found": false, "x": 0, "y": 0.
            """;

        GeminiTextResult res;
        try
        {
            res = profile.Kind == AiProviderKind.Anthropic
                ? await SendAnthropicAsync(effectiveUrl, apiKey?.Trim(), effectiveModel, $"Locate: {targetDescription}", sys, jpegBytes, 512, ct)
                : await SendOpenAiCompatAsync(effectiveUrl, apiKey?.Trim(), effectiveModel, $"Locate: {targetDescription}", sys, jpegBytes, 512, ct);
        }
        catch (TaskCanceledException)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, "Screen vision timed out.");
        }
        catch (Exception ex)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, ex.Message);
        }

        if (!res.Ok)
            return new VisionTargetResult(false, false, 0, 0, "", false, res.Error);

        try
        {
            var json = GeminiClient.ExtractJsonObject(res.Text);
            if (string.IsNullOrWhiteSpace(json))
                return new VisionTargetResult(false, false, 0, 0, "", false, "Vision returned empty output.");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool found = root.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
            double rawX = root.TryGetProperty("x", out var xe) && xe.TryGetDouble(out var xv) ? xv : 0.0;
            double rawY = root.TryGetProperty("y", out var ye) && ye.TryGetDouble(out var yv) ? yv : 0.0;
            double x = rawX > 1.0 ? Math.Clamp(rawX / 1000.0, 0.0, 1.0) : Math.Clamp(rawX, 0.0, 1.0);
            double y = rawY > 1.0 ? Math.Clamp(rawY / 1000.0, 0.0, 1.0) : Math.Clamp(rawY, 0.0, 1.0);
            string label = root.TryGetProperty("label", out var le) ? le.GetString() ?? "" : "";
            bool risky = root.TryGetProperty("isHighRisk", out var re) && re.ValueKind == JsonValueKind.True;
            return new VisionTargetResult(true, found, x, y, label, risky);
        }
        catch (Exception ex)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, $"Could not parse vision JSON: {ex.Message}");
        }
    }

    private async Task<GeminiTextResult> SendOpenAiCompatAsync(
        string baseUrl,
        string? apiKey,
        string model,
        string userPrompt,
        string? systemInstruction,
        byte[]? jpegBytes,
        int maxTokens,
        CancellationToken ct)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemInstruction))
            messages.Add(new { role = "system", content = systemInstruction });

        if (jpegBytes is { Length: > 0 })
        {
            messages.Add(new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "text", text = userPrompt },
                    new
                    {
                        type = "image_url",
                        image_url = new { url = $"data:image/jpeg;base64,{Convert.ToBase64String(jpegBytes)}" }
                    }
                }
            });
        }
        else
        {
            messages.Add(new { role = "user", content = userPrompt });
        }

        var payload = new
        {
            model,
            messages,
            max_tokens = maxTokens,
            temperature = jpegBytes is { Length: > 0 } ? 0.0 : 0.2
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, BuildChatEndpoint(baseUrl))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            return new GeminiTextResult(false, "", ExtractError(body) ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}", (int)resp.StatusCode);

        var text = ExtractOpenAiContent(body);
        if (string.IsNullOrWhiteSpace(text))
            return new GeminiTextResult(false, "", "Provider returned an empty response.", (int)resp.StatusCode);
        return new GeminiTextResult(true, text, HttpStatus: (int)resp.StatusCode);
    }

    private async Task<GeminiTextResult> SendAnthropicAsync(
        string baseUrl,
        string? apiKey,
        string model,
        string userPrompt,
        string? systemInstruction,
        byte[]? jpegBytes,
        int maxTokens,
        CancellationToken ct)
    {
        object userContent = jpegBytes is { Length: > 0 }
            ? new object[]
            {
                new { type = "text", text = userPrompt },
                new
                {
                    type = "image",
                    source = new { type = "base64", media_type = "image/jpeg", data = Convert.ToBase64String(jpegBytes) }
                }
            }
            : userPrompt;

        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["messages"] = new[] { new { role = "user", content = userContent } }
        };
        if (!string.IsNullOrWhiteSpace(systemInstruction))
            payload["system"] = systemInstruction;

        using var req = new HttpRequestMessage(HttpMethod.Post, BuildAnthropicEndpoint(baseUrl))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            return new GeminiTextResult(false, "", ExtractError(body) ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}", (int)resp.StatusCode);

        var text = ExtractAnthropicContent(body);
        if (string.IsNullOrWhiteSpace(text))
            return new GeminiTextResult(false, "", "Anthropic returned an empty response.", (int)resp.StatusCode);
        return new GeminiTextResult(true, text, HttpStatus: (int)resp.StatusCode);
    }

    public static string ExtractOpenAiContent(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return "";
            if (!choices[0].TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content))
                return "";
            if (content.ValueKind == JsonValueKind.String)
                return content.GetString() ?? "";
            if (content.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var item in content.EnumerateArray())
                {
                    if (item.TryGetProperty("text", out var t))
                        sb.Append(t.GetString());
                }
                return sb.ToString();
            }
        }
        catch { }
        return "";
    }

    public static string ExtractAnthropicContent(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("content", out var parts) || parts.ValueKind != JsonValueKind.Array)
                return "";
            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("type", out var ty) && ty.GetString() == "text" &&
                    part.TryGetProperty("text", out var t))
                    sb.Append(t.GetString());
            }
            return sb.ToString();
        }
        catch { }
        return "";
    }

    private static string? ExtractError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String) return err.GetString();
                if (err.TryGetProperty("message", out var msg)) return msg.GetString();
            }
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString();
        }
        catch { }
        return null;
    }
}
