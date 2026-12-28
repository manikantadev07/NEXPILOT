using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

public sealed record OfflinePlanStep
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("op")] public string Op { get; init; } = "";
    [JsonPropertyName("source")] public string? Source { get; init; }
    [JsonPropertyName("input")] public string? Input { get; init; }
    [JsonPropertyName("startFrame")] public long? StartFrame { get; init; }
    [JsonPropertyName("endFrameExclusive")] public long? EndFrameExclusive { get; init; }
    [JsonPropertyName("container")] public string? Container { get; init; }
    [JsonPropertyName("destination")] public string? Destination { get; init; }
    [JsonPropertyName("expectedFrames")] public long? ExpectedFrames { get; init; }
    [JsonPropertyName("expectAudio")] public bool? ExpectAudio { get; init; }
    [JsonPropertyName("target")] public string? Target { get; init; }
    [JsonPropertyName("color")] public string? Color { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("aspectRatio")] public string? AspectRatio { get; init; }
}

public sealed record OfflineActionPlan
{
    [JsonPropertyName("jobId")] public string JobId { get; init; } = "";
    [JsonPropertyName("sourceIds")] public List<string> SourceIds { get; init; } = [];
    [JsonPropertyName("delivery")] public string Delivery { get; init; } = "preview"; // preview | final
    [JsonPropertyName("constraints")] public List<string> Constraints { get; init; } = [];
    [JsonPropertyName("steps")] public List<OfflinePlanStep> Steps { get; init; } = [];
    [JsonPropertyName("question")] public string? Question { get; init; }
    [JsonPropertyName("missingCapability")] public string? MissingCapability { get; init; }
}

public sealed record OfflinePlanValidationResult(bool Valid, List<string> Errors);

/// <summary>
/// Strict offline planner contract, constrained GBNF JSON grammar for llama.cpp,
/// Telugu/Hindi/English number correction normalizer, and deterministic host-side validator.
/// </summary>
public static class OfflineActionPlanValidator
{
    public const string SystemInstruction =
        "You are NexPilot's offline editing planner. Return a single valid JSON plan using only the supplied capabilities and resource IDs. " +
        "Preserve every requested edit and every restriction. Never invent an asset, a file path, a visual observation, an available tool or a completed action. " +
        "Request inspection before making a choice that depends on unseen content. Ask one brief question in the user's language only if a material ambiguity remains. " +
        "A preview request ends at preview. A final request includes verification. If an action is unavailable, identify the missing capability. Return no shell commands or source code.";

    public const string PlannerJsonGrammar = """
        root   ::= object
        object ::= "{" ws "\"jobId\":" ws string "," ws "\"sourceIds\":" ws strarr "," ws "\"delivery\":" ws delivery "," ws "\"constraints\":" ws strarr "," ws "\"steps\":" ws steparr ws "}"
        delivery ::= "\"preview\"" | "\"final\""
        strarr ::= "[" ws (string ("," ws string)*)? ws "]"
        steparr ::= "[" ws (step ("," ws step)*)? ws "]"
        step ::= "{" ws "\"id\":" ws string "," ws "\"op\":" ws string ("," ws "\"source\":" ws string)? ("," ws "\"input\":" ws string)? ("," ws "\"startFrame\":" ws integer)? ("," ws "\"endFrameExclusive\":" ws integer)? ("," ws "\"container\":" ws string)? ("," ws "\"destination\":" ws string)? ("," ws "\"expectedFrames\":" ws integer)? ("," ws "\"expectAudio\":" ws bool)? ws "}"
        string ::= "\"" ([^"\\\x7F\x00-\x1F] | "\\" ["\\/bfnrt])* "\""
        integer ::= [0-9]+
        bool ::= "true" | "false"
        ws ::= [ \t\n\r]*
        """;

    public static readonly HashSet<string> AllowedOperations = new(StringComparer.OrdinalIgnoreCase)
    {
        "photo.inspect", "photo.crop", "photo.recolor", "photo.replace_background", "photo.remove_background",
        "photo.remove_object", "photo.add_text", "photo.dslr_bokeh", "photo.preview", "photo.export", "photo.verify",
        "video.inspect", "video.keep_range", "video.remove_range", "video.mute_range", "video.montage",
        "video.add_title", "video.remove_zoom", "video.duck_music", "video.preview", "video.export", "video.verify",
        "blender.build_model", "blender.edit_part", "blender.create_title", "blender.import", "blender.export", "blender.verify",
        "app.open", "system.cancel"
    };

    private static readonly HashSet<string> AllowedDestinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "project_exports", "project_previews", "desktop", "pictures", "videos", "documents"
    };

    private static readonly HashSet<string> AllowedRootFields = new(StringComparer.Ordinal)
    {
        "jobId", "sourceIds", "delivery", "constraints", "steps", "question", "missingCapability"
    };

    private static readonly HashSet<string> AllowedStepFields = new(StringComparer.Ordinal)
    {
        "id", "op", "source", "input", "startFrame", "endFrameExclusive", "container", "destination",
        "expectedFrames", "expectAudio", "target", "color", "text", "aspectRatio"
    };

    private static readonly Dictionary<string, int> IndicNumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["పది"] = 10, ["ఇరవై"] = 20, ["ముప్పై"] = 30, ["నలభై"] = 40, ["యాభై"] = 50,
        ["అరవై"] = 60, ["పన్నెండు"] = 12, ["మూడు"] = 3, ["నాలుగు"] = 4, ["ఐదు"] = 5, ["ఆరు"] = 6,
        ["రెండు"] = 2, ["ఒక"] = 1,
        ["दस"] = 10, ["बीस"] = 20, ["तीस"] = 30, ["पांच"] = 5, ["तीन"] = 3, ["दो"] = 2,
        ["ten"] = 10, ["twenty"] = 20, ["thirty"] = 30, ["five"] = 5, ["three"] = 3, ["six"] = 6, ["twelve"] = 12
    };

    /// <summary>
    /// Resolves spoken self-corrections like "ఇరవై కాదు ముప్పై సెకన్లు" => 30 seconds!
    /// </summary>
    public static double? ExtractCorrectedDurationSeconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"([^\s,.]+)\s*(?:కాదు|actually|instead|नहीं)\s*,?\s*([^\s,.]+)\s*(?:సెకన్లు|సెకన్ల|సెకను|seconds?|secs?|सेकंड)?", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var chosen = TryParseWordOrNumber(m.Groups[2].Value);
            if (chosen.HasValue) return chosen;
        }
        var d = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*(?:సెకన్లు|సెకన్ల|seconds?|secs?|सेकंड)", RegexOptions.IgnoreCase);
        if (d.Success && double.TryParse(d.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            return val;
        return null;
    }

    public static double? TryParseWordOrNumber(string token)
    {
        var t = (token ?? "").Trim().Trim(',', '.', '!', '।');
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return n;
        if (IndicNumberWords.TryGetValue(t, out var w)) return w;
        return null;
    }

    public static OfflinePlanValidationResult ValidateJson(string rawJson, IReadOnlyCollection<string> knownSourceIds, long? maxKnownFrames = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(rawJson))
            return new OfflinePlanValidationResult(false, ["Planner returned empty JSON."]);

        if (PhotoPlanValidator.LooksLikeArbitraryScript(rawJson))
            return new OfflinePlanValidationResult(false, ["Refused: planner output contains executable script text."]);

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new OfflinePlanValidationResult(false, ["Plan root must be a JSON object."]);

            foreach (var prop in root.EnumerateObject())
            {
                if (!AllowedRootFields.Contains(prop.Name))
                    errors.Add($"Unknown root field '{prop.Name}'.");
            }

            if (root.TryGetProperty("steps", out var stepsEl) && stepsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var st in stepsEl.EnumerateArray())
                {
                    if (st.ValueKind != JsonValueKind.Object) { errors.Add("Step must be an object."); continue; }
                    foreach (var sp in st.EnumerateObject())
                    {
                        if (!AllowedStepFields.Contains(sp.Name))
                            errors.Add($"Unknown step field '{sp.Name}'.");
                    }
                }
            }

            var plan = JsonSerializer.Deserialize<OfflineActionPlan>(rawJson);
            if (plan is null)
                return new OfflinePlanValidationResult(false, ["Could not deserialize plan."]);

            if (string.IsNullOrWhiteSpace(plan.JobId))
                errors.Add("jobId is required.");

            if (plan.Delivery is not ("preview" or "final"))
                errors.Add($"Invalid delivery mode '{plan.Delivery}'.");

            foreach (var sid in plan.SourceIds)
            {
                if (!knownSourceIds.Contains(sid))
                    errors.Add($"Invented or unknown source ID '{sid}'.");
            }

            var stepIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in plan.Steps)
            {
                if (string.IsNullOrWhiteSpace(s.Id) || !stepIds.Add(s.Id))
                    errors.Add($"Duplicate or empty step id '{s.Id}'.");

                if (!AllowedOperations.Contains(s.Op))
                    errors.Add($"Undeclared operation '{s.Op}'.");

                if (!string.IsNullOrWhiteSpace(s.Source) && !knownSourceIds.Contains(s.Source))
                    errors.Add($"Step '{s.Id}' references unknown source '{s.Source}'.");

                if (!string.IsNullOrWhiteSpace(s.Input) && !stepIds.Contains(s.Input) && !knownSourceIds.Contains(s.Input))
                    errors.Add($"Step '{s.Id}' references unknown input '{s.Input}'.");

                if (s.StartFrame.HasValue || s.EndFrameExclusive.HasValue)
                {
                    if ((s.StartFrame ?? 0) < 0 || s.EndFrameExclusive <= s.StartFrame)
                        errors.Add($"Step '{s.Id}' has invalid frame range [{s.StartFrame}, {s.EndFrameExclusive}).");
                    if (maxKnownFrames.HasValue && s.EndFrameExclusive > maxKnownFrames.Value)
                        errors.Add($"Step '{s.Id}' frame end {s.EndFrameExclusive} exceeds source length {maxKnownFrames.Value}.");
                }

                if (!string.IsNullOrWhiteSpace(s.Destination) && !AllowedDestinations.Contains(s.Destination))
                    errors.Add($"Step '{s.Id}' uses disallowed destination '{s.Destination}'.");

                if (!string.IsNullOrWhiteSpace(s.Text) && PhotoPlanValidator.LooksLikeArbitraryScript(s.Text))
                    errors.Add($"Step '{s.Id}' contains unsafe script text.");
            }

            return new OfflinePlanValidationResult(errors.Count == 0, errors);
        }
        catch (JsonException ex)
        {
            return new OfflinePlanValidationResult(false, [$"Invalid JSON plan: {ex.Message}"]);
        }
    }
}
