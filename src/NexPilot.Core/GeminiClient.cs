using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public sealed record GeminiTextResult(bool Ok, string Text, string? Error = null, int HttpStatus = 0);

public sealed record VisionTargetResult(
    bool Ok,
    bool Found,
    double XNorm,
    double YNorm,
    string Label,
    bool IsHighRisk,
    string? Error = null
);

public sealed class GeminiClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// Validates the user's Gemini API key against the configured text model (default: gemini-helium).
    /// Performs a harmless minimal text request with zero side effects.
    /// </summary>
    public async Task<GeminiTextResult> TestTextConnectionAsync(string apiKey, string model = "gemini-helium", CancellationToken ct = default)
    {
        return await GenerateTextAsync(apiKey, model, "Reply with the single word: OK", systemInstruction: "Be concise.", ct: ct);
    }

    public async Task<GeminiTextResult> GenerateTextAsync(
        string apiKey,
        string model,
        string userPrompt,
        string? systemInstruction = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return new GeminiTextResult(false, "", "Gemini API key is not configured.");

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey.Trim())}";
        var payload = new Dictionary<string, object>
        {
            ["contents"] = new[]
            {
                new { role = "user", parts = new[] { new { text = userPrompt } } }
            },
            ["generationConfig"] = new { maxOutputTokens = 512, temperature = 0.2 }
        };
        if (!string.IsNullOrWhiteSpace(systemInstruction))
        {
            payload["system_instruction"] = new { parts = new[] { new { text = systemInstruction } } };
        }

        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var safeErr = ExtractApiError(body) ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                return new GeminiTextResult(false, "", safeErr, (int)resp.StatusCode);
            }
            var text = ExtractCandidateText(body);
            return new GeminiTextResult(true, text, HttpStatus: (int)resp.StatusCode);
        }
        catch (TaskCanceledException)
        {
            return new GeminiTextResult(false, "", "Gemini request timed out.");
        }
        catch (Exception ex)
        {
            return new GeminiTextResult(false, "", ex.Message);
        }
    }

    /// <summary>
    /// Drafts an email (including English drafting from Telugu instructions) using gemini-helium.
    /// Never sends emails — returns structured To / Subject / Body only.
    /// </summary>
    public async Task<(bool Ok, string To, string Subject, string Body, string? Error)> DraftEmailAsync(
        string apiKey,
        string model,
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
            If the user dictates a spoken email address (e.g. "v krishna 9299 at gmail dot com" or "v krishna 9299 gmail"), normalize it into the exact address in "to" ONLY if unambiguous; if uncertain or missing and not in the address book, leave "to" empty "". Never invent unrelated addresses.
            """;
        var res = await GenerateTextAsync(apiKey, model, $"Address book: {contacts}\nInstruction: {instruction}", sys, ct);
        if (!res.Ok) return (false, "", "", "", res.Error);

        try
        {
            var json = res.Text.Trim();
            if (json.StartsWith("```"))
            {
                var firstNl = json.IndexOf('\n');
                var lastFence = json.LastIndexOf("```", StringComparison.Ordinal);
                if (firstNl > 0 && lastFence > firstNl) json = json[(firstNl + 1)..lastFence].Trim();
            }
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

    /// <summary>
    /// Multimodal screen understanding via gemini-helium: locates a requested UI target
    /// (e.g., YouTube search box, first video thumbnail/title, Gmail Compose/Subject/Body)
    /// and returns normalized coordinates (0.0..1.0) on the screenshot.
    /// </summary>
    public async Task<VisionTargetResult> FindScreenTargetAsync(
        string apiKey,
        string model,
        byte[] jpegBytes,
        string targetDescription,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return new VisionTargetResult(false, false, 0, 0, "", false, "Gemini API key is not configured.");
        if (jpegBytes.Length == 0)
            return new VisionTargetResult(false, false, 0, 0, "", false, "Empty screenshot.");

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey.Trim())}";
        var sys = """
            You inspect a Windows desktop screenshot for NexPilot and locate the exact UI target requested by the user.
            Return ONLY valid JSON with keys:
              "found": boolean,
              "x": number between 0.0 and 1.0 (horizontal center of target),
              "y": number between 0.0 and 1.0 (vertical center of target),
              "label": short string naming what you found,
              "isHighRisk": boolean (true ONLY for Send email, Pay, Purchase, Delete permanently, or password input fields)
            Ignore ads if the user asked for a video result. If not clearly visible, set "found": false.
            """;
        var payload = new Dictionary<string, object>
        {
            ["system_instruction"] = new { parts = new[] { new { text = sys } } },
            ["contents"] = new[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { text = $"Locate: {targetDescription}" },
                        new { inlineData = new { mimeType = "image/jpeg", data = Convert.ToBase64String(jpegBytes) } }
                    }
                }
            },
            ["generationConfig"] = new { maxOutputTokens = 256, temperature = 0.0 }
        };

        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var safeErr = ExtractApiError(body) ?? $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                return new VisionTargetResult(false, false, 0, 0, "", false, safeErr);
            }
            var text = ExtractCandidateText(body).Trim();
            if (text.StartsWith("```"))
            {
                var firstNl = text.IndexOf('\n');
                var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
                if (firstNl > 0 && lastFence > firstNl) text = text[(firstNl + 1)..lastFence].Trim();
            }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            bool found = root.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
            double x = root.TryGetProperty("x", out var xe) && xe.TryGetDouble(out var xv) ? Math.Clamp(xv, 0.0, 1.0) : 0.0;
            double y = root.TryGetProperty("y", out var ye) && ye.TryGetDouble(out var yv) ? Math.Clamp(yv, 0.0, 1.0) : 0.0;
            string label = root.TryGetProperty("label", out var le) ? le.GetString() ?? "" : "";
            bool risky = root.TryGetProperty("isHighRisk", out var re) && re.ValueKind == JsonValueKind.True;
            return new VisionTargetResult(true, found, x, y, label, risky);
        }
        catch (TaskCanceledException)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, "Vision request timed out.");
        }
        catch (Exception ex)
        {
            return new VisionTargetResult(false, false, 0, 0, "", false, ex.Message);
        }
    }

    private static string ExtractCandidateText(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
            return "";
        var parts = cands[0].GetProperty("content").GetProperty("parts");
        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var t))
                sb.Append(t.GetString());
        }
        return sb.ToString();
    }

    private static string? ExtractApiError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                return msg.GetString();
        }
        catch { }
        return null;
    }
}

/// <summary>
/// Bidirectional WebSocket client for Gemini Live 1 (gemini-live-1) real-time voice sessions.
/// Sends 16 kHz mono PCM16 input, receives 24 kHz PCM16 audio output, separate input/output
/// transcriptions, and structured tool calls. Bounded reconnects never replay previous actions.
/// </summary>
public sealed class GeminiLiveSession : IAsyncDisposable
{
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private Task? _recvTask;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public event Action<string>? InputTranscriptReceived;
    public event Action<string>? OutputTranscriptReceived;
    public event Action<byte[]>? AudioOutputReceived;
    public event Action<ActionProposal>? ToolCallReceived;
    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorOccurred;
    public event Action<bool, string>? ConnectionClosed;

    public bool IsConnected => _ws?.State == WebSocketState.Open;

    public async Task<(bool Ok, string? Error)> ConnectAsync(
        string apiKey,
        string model,
        Func<long> currentGeneration,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return (false, "Gemini API key missing.");

        await DisposeAsync();
        _ws = new ClientWebSocket();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var uri = new Uri($"wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key={Uri.EscapeDataString(apiKey.Trim())}");
        try
        {
            await _ws.ConnectAsync(uri, _cts.Token);
            var setup = new
            {
                setup = new
                {
                    model = model.StartsWith("models/") ? model : $"models/{model}",
                    generationConfig = new
                    {
                        responseModalities = new[] { "AUDIO" }
                    },
                    inputAudioTranscription = new { },
                    outputAudioTranscription = new { },
                    systemInstruction = new
                    {
                        parts = new[]
                        {
                            new
                            {
                                text = "You are NexPilot, a fast, helpful Windows voice assistant supporting Telugu, English, and code-switching. " +
                                       "Always stay ready for back-to-back commands. Use the best tool immediately: " +
                                       "for searching or changing the YouTube search bar use search_youtube; " +
                                       "to see the screen and play a YouTube video use play_youtube_video; " +
                                       "to click any visible button/link on screen use click_screen_target; " +
                                       "to replace text set clearExisting=true and set pressEnter=true when submitting; " +
                                       "to draft an email (translate Telugu instruction to English email when asked, normalize spoken email addresses like 'v krishna 9299 at gmail dot com') use draft_email. " +
                                       "Never send emails without fresh explicit user confirmation. Stop immediately if the user says Stop, ఆపు, or ఆపేయ్."
                            }
                        }
                    },
                    tools = new[]
                    {
                        new
                        {
                            functionDeclarations = new object[]
                            {
                                new { name = "open_app", description = "Open an installed Windows app by name.", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING" } }, required = new[] { "name" } } },
                                new { name = "open_site", description = "Open an HTTPS website in Chrome or Edge.", parameters = new { type = "OBJECT", properties = new { url = new { type = "STRING" } }, required = new[] { "url" } } },
                                new { name = "search_youtube", description = "Focus YouTube's search bar (opening YouTube if needed), clear old text, type the query visibly, and press Enter.", parameters = new { type = "OBJECT", properties = new { query = new { type = "STRING" } }, required = new[] { "query" } } },
                                new { name = "play_youtube_video", description = "Look at the real screen and click/play a YouTube video by title or description (e.g. 'first video').", parameters = new { type = "OBJECT", properties = new { description = new { type = "STRING" } }, required = new[] { "description" } } },
                                new { name = "scroll", description = "Scroll active window up or down.", parameters = new { type = "OBJECT", properties = new { direction = new { type = "STRING" }, amount = new { type = "INTEGER" } }, required = new[] { "direction" } } },
                                new { name = "click_named_control", description = "Click a named UI control via Windows UI Automation.", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING" } }, required = new[] { "name" } } },
                                new { name = "click_screen_target", description = "Inspect the real screen with vision and click a visible target described by the user.", parameters = new { type = "OBJECT", properties = new { description = new { type = "STRING" } }, required = new[] { "description" } } },
                                new { name = "type_text", description = "Type Telugu or English text at the active cursor. Optionally clear existing text first and press Enter.", parameters = new { type = "OBJECT", properties = new { text = new { type = "STRING" }, clearExisting = new { type = "BOOLEAN" }, pressEnter = new { type = "BOOLEAN" } }, required = new[] { "text" } } },
                                new { name = "press_key", description = "Press a safe key (enter, escape, tab, backspace, delete, space, up, down, ctrl+a, ctrl+l, slash).", parameters = new { type = "OBJECT", properties = new { key = new { type = "STRING" } }, required = new[] { "key" } } },
                                new { name = "draft_email", description = "Draft an email visibly in Gmail for user review (never sends automatically).", parameters = new { type = "OBJECT", properties = new { to = new { type = "STRING" }, subject = new { type = "STRING" }, body = new { type = "STRING" } }, required = new[] { "body" } } },
                                new { name = "cancel", description = "Immediately stop all active actions.", parameters = new { type = "OBJECT", properties = new { } } }
                            }
                        }
                    }
                }
            };
            await SendJsonAsync(setup, _cts.Token);
            StatusChanged?.Invoke("Connected");
            _recvTask = Task.Run(() => ReceiveLoopAsync(currentGeneration, _cts.Token));
            return (true, null);
        }
        catch (Exception ex)
        {
            var err = $"Live connect failed: {ex.Message}";
            ErrorOccurred?.Invoke(err);
            await DisposeAsync();
            return (false, err);
        }
    }

    public async Task SendPcm16AudioAsync(byte[] pcm16kMono, CancellationToken ct = default)
    {
        if (!IsConnected || pcm16kMono.Length == 0) return;
        var msg = new
        {
            realtimeInput = new
            {
                audio = new
                {
                    mimeType = "audio/pcm;rate=16000",
                    data = Convert.ToBase64String(pcm16kMono)
                }
            }
        };
        await SendJsonAsync(msg, ct);
    }

    public async Task SendToolResponseAsync(string callId, string name, bool ok, string message, CancellationToken ct = default)
    {
        if (!IsConnected) return;
        var msg = new
        {
            toolResponse = new
            {
                functionResponses = new[]
                {
                    new
                    {
                        id = callId,
                        name,
                        response = new { ok, message }
                    }
                }
            }
        };
        await SendJsonAsync(msg, ct);
    }

    private async Task SendJsonAsync(object payload, CancellationToken ct)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        await _sendLock.WaitAsync(ct);
        try
        {
            await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(Func<long> currentGeneration, CancellationToken ct)
    {
        var ws = _ws;
        if (ws is null) return;
        var buf = new byte[32 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(buf, ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        var reason = result.CloseStatusDescription ?? $"Closed ({result.CloseStatus})";
                        StatusChanged?.Invoke("Disconnected");
                        ConnectionClosed?.Invoke(false, reason);
                        return;
                    }
                    ms.Write(buf, 0, result.Count);
                } while (!result.EndOfMessage);

                HandleMessage(Encoding.UTF8.GetString(ms.ToArray()), currentGeneration());
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ConnectionClosed?.Invoke(true, ex.Message);
        }
    }

    private void HandleMessage(string json, long generation)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("serverContent", out var sc))
            {
                if (sc.TryGetProperty("inputTranscription", out var it) && it.TryGetProperty("text", out var itt))
                {
                    var txt = itt.GetString();
                    if (!string.IsNullOrEmpty(txt)) InputTranscriptReceived?.Invoke(txt);
                }
                if (sc.TryGetProperty("outputTranscription", out var ot) && ot.TryGetProperty("text", out var ott))
                {
                    var txt = ott.GetString();
                    if (!string.IsNullOrEmpty(txt)) OutputTranscriptReceived?.Invoke(txt);
                }
                if (sc.TryGetProperty("modelTurn", out var mt) && mt.TryGetProperty("parts", out var parts))
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("inlineData", out var dataObj) && dataObj.TryGetProperty("data", out var b64))
                        {
                            var raw = b64.GetString();
                            if (!string.IsNullOrEmpty(raw))
                                AudioOutputReceived?.Invoke(Convert.FromBase64String(raw));
                        }
                    }
                }
            }

            if (root.TryGetProperty("goAway", out _))
            {
                ConnectionClosed?.Invoke(false, "Server requested session refresh.");
                return;
            }

            if (root.TryGetProperty("toolCall", out var tc) && tc.TryGetProperty("functionCalls", out var fcs))
            {
                foreach (var fc in fcs.EnumerateArray())
                {
                    var callId = fc.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    var name = fc.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var args = fc.TryGetProperty("args", out var aEl) ? aEl : default;
                    var proposal = ParseToolCall(callId, name, args, generation);
                    if (proposal is not null) ToolCallReceived?.Invoke(proposal);
                }
            }
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Live message parse error: {ex.Message}");
        }
    }

    private static ActionProposal? ParseToolCall(string callId, string name, JsonElement args, long generation)
    {
        static string? Str(JsonElement e, string k) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v.GetString() : null;
        static int Int(JsonElement e, string k, int fallback) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.TryGetInt32(out var i) ? i : fallback;

        static bool Bool(JsonElement e, string k, bool fallback = false) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

        return name switch
        {
            "open_app" => new ActionProposal(callId, ActionType.OpenApp, generation, Target: Str(args, "name")),
            "open_site" => new ActionProposal(callId, ActionType.OpenSite, generation, Url: Str(args, "url")),
            "search_youtube" => new ActionProposal(callId, ActionType.SearchYouTube, generation, Text: Str(args, "query"), ClearExisting: true, PressEnter: true),
            "play_youtube_video" => new ActionProposal(callId, ActionType.PlayYouTubeVideo, generation, Target: Str(args, "description") ?? "the first video result on screen"),
            "scroll" => new ActionProposal(callId, ActionType.Scroll, generation, Direction: Str(args, "direction") ?? "down", Amount: Math.Clamp(Int(args, "amount", 3), 1, CommandParser.MaxScrollNotches)),
            "click_named_control" => new ActionProposal(callId, ActionType.ClickNamedControl, generation, Target: Str(args, "name")),
            "click_screen_target" => new ActionProposal(callId, ActionType.ClickScreenTarget, generation, Target: Str(args, "description")),
            "type_text" => new ActionProposal(callId, ActionType.TypeText, generation, Text: Str(args, "text"), ClearExisting: Bool(args, "clearExisting"), PressEnter: Bool(args, "pressEnter")),
            "press_key" => new ActionProposal(callId, ActionType.PressKey, generation, Target: Str(args, "key")),
            "draft_email" => new ActionProposal(callId, ActionType.DraftEmail, generation, To: Str(args, "to"), Subject: Str(args, "subject"), Body: Str(args, "body")),
            "cancel" => new ActionProposal(callId, ActionType.Cancel, generation, Reason: "spoken stop"),
            _ => null
        };
    }

    public async ValueTask DisposeAsync()
    {
        try { _cts?.Cancel(); } catch { }
        if (_ws is not null)
        {
            try
            {
                if (_ws.State == WebSocketState.Open)
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            }
            catch { }
            _ws.Dispose();
            _ws = null;
        }
        _cts?.Dispose();
        _cts = null;
    }
}
