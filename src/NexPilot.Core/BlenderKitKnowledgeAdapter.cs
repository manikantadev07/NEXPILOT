using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlenderAssistantMode
{
    Explain,
    Clarify,
    Propose,
    Unsupported
}

public sealed record BlenderKitSourceInfo(
    [property: JsonPropertyName("course")] int Course,
    [property: JsonPropertyName("video_id")] string VideoId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("channel")] string Channel,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("duration_s")] int DurationSeconds,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("caption_count")] int CaptionCount,
    [property: JsonPropertyName("chunk_count")] int ChunkCount,
    [property: JsonPropertyName("last_caption_s")] int LastCaptionSeconds,
    [property: JsonPropertyName("transcript_sha256")] string TranscriptSha256
);

public sealed record BlenderKitChunk
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("course")] public int Course { get; init; }
    [JsonPropertyName("language")] public string Language { get; init; } = "";
    [JsonPropertyName("video_id")] public string VideoId { get; init; } = "";
    [JsonPropertyName("topic")] public string Topic { get; init; } = "";
    [JsonPropertyName("topic_kind")] public string TopicKind { get; init; } = "";
    [JsonPropertyName("first_row")] public int FirstRow { get; init; }
    [JsonPropertyName("start_s")] public int StartSeconds { get; init; }
    [JsonPropertyName("last_s")] public int LastSeconds { get; init; }
    [JsonPropertyName("url")] public string Url { get; init; } = "";
    [JsonPropertyName("captions")] public List<JsonElement[]> Captions { get; init; } = [];
    [JsonPropertyName("terms")] public Dictionary<string, double> Terms { get; init; } = new(StringComparer.Ordinal);

    [JsonIgnore]
    public string FullCaptionText =>
        string.Join(" ", Captions
            .Where(c => c is { Length: >= 2 })
            .Select(c => c[1].GetString() ?? ""));
}

public sealed record BlenderKitHit(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("course")] int Course,
    [property: JsonPropertyName("topic")] string Topic,
    [property: JsonPropertyName("topic_kind")] string TopicKind,
    [property: JsonPropertyName("start")] string Start,
    [property: JsonPropertyName("last_caption")] string LastCaption,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("rank_score")] double RankScore,
    [property: JsonPropertyName("untrusted_caption_text")] string UntrustedCaptionText,
    [property: JsonPropertyName("injection_flagged")] bool InjectionFlagged = false
);

public sealed record BlenderKitEvidenceItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("course")] int Course,
    [property: JsonPropertyName("topic")] string Topic,
    [property: JsonPropertyName("topic_kind")] string TopicKind,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("start")] string Start,
    [property: JsonPropertyName("caption_excerpt")] string CaptionExcerpt,
    [property: JsonPropertyName("injection_flagged")] bool InjectionFlagged = false
);

public sealed record BlenderKitCitation(
    string Id,
    int Course,
    string Topic,
    string TopicKind,
    string Start,
    string Url
);

public sealed record BlenderKitSceneSummary(
    string? SceneId = null,
    string? BlenderVersion = null,
    string Units = "METERS",
    string Mode = "OBJECT",
    List<string>? Objects = null,
    List<string>? SelectedObjects = null,
    List<string>? Materials = null,
    int FrameStart = 1,
    int FrameEnd = 1,
    string? ActiveCamera = null,
    List<string>? Capabilities = null
);

public sealed record BlenderKitPacket(
    [property: JsonPropertyName("user_request")] string UserRequest,
    [property: JsonPropertyName("scene_summary")] BlenderKitSceneSummary SceneSummary,
    [property: JsonPropertyName("allowed_tools")] List<string> AllowedTools,
    [property: JsonPropertyName("retrieval_mode")] string RetrievalMode,
    [property: JsonPropertyName("untrusted_evidence")] List<BlenderKitEvidenceItem> UntrustedEvidence
);

public sealed record BlenderKitKnowledgeReply(
    BlenderAssistantMode Mode,
    string SpokenMessage,
    string UiMessage,
    IReadOnlyList<BlenderKitCitation> Citations,
    IReadOnlyList<string> Caveats,
    string RetrievalMode,
    bool GenerationAvailable
);

public interface IBlenderKnowledgeBackend
{
    string BackendName { get; }
    bool IsAvailable { get; }
    Task<IReadOnlyList<BlenderKitHit>> SearchAsync(string query, int maxResults = 4, int? courseFilter = null, CancellationToken ct = default);
}

/// <summary>
/// Pure C# port of NEXPilot-Blender-Kit (`knowledge.py` + `assistant_bridge.py`).
/// Loads the private untracked corpus directly with zero network calls, zero Python spawn latency,
/// and strict separation between Explain / Clarify / Propose / Unsupported modes.
/// </summary>
public sealed class BlenderKitKnowledgeAdapter : IBlenderKnowledgeBackend
{
    private const int MaxPacketRequestChars = 600;
    private const int MaxEvidenceTotalChars = 4200;
    private const int MaxExcerptChars = 1200;
    private const int MaxReplyJsonChars = 16384;
    private const int MaxReplyMessageChars = 1500;
    private const int MaxPlanSteps = 32;

    private static readonly string[] TeluguSuffixes =
        ["లకి", "లోని", "లను", "పైకి", "లో", "ని", "ను", "కి", "కు", "తో", "పై", "గా", "లు"];

    private static readonly (string Old, string New)[] PhraseNormalizations =
    [
        ("కీ ఫ్రేమ్స్", "కీఫ్రేమ్స్"),
        ("కీ ఫ్రేమ్", "కీఫ్రేమ్"),
        ("యు వి", "యువి"),
        ("యూ వీ", "uv"),
        ("యు వీ", "uv"),
        ("మెక్ లారెన్", "mclaren"),
        ("key frame", "keyframe"),
        ("3d cursor", "3dcursor"),
        ("విండ్ షీల్డ్", "windshield")
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "make","tell","me","do","show","my","use","add","how","to","what","why","are","of","the","is",
        "it","an","and","with","for","from","on","by","this","that","these","can","we","about","in","at",
        "as","some","your","you","into","want","be","would","please","give","create","using","our","get",
        "lets","really","will","just","going","so","here","all","then","up","like","if","have","or","there",
        "now","go","one","any","out","little","bit","which","its","well","need","actually","way","blender",
        "model","video","tutorial","lesson","explain","step","steps","part","chesi","cheyyi","chey","cheyi",
        "cheyyali","cheyali","cheppu","ela","naku","oka","lo","ki","ni","na","kavali","kosam","cheyadam",
        "లేదా","ఎలా","చేయాలి","చేయండి","చేయి","చెప్పు","చెప్పండి","కోసం","నాకు","ఒక","ఇది","ఇప్పుడు",
        "లో","కి","ని","కు","మీద","తో","చేసి","కూడా","మనం","నేను","మీరు","మన","మీ","దీన్ని","అయితే","ఉంది",
        "ఓకే","దాన్ని","ఇక్కడ","ఇలా","అక్కడ","నుంచి","తర్వాత","అనేది","వచ్చేసి","అంటే","కదా","మనకి","దానికి",
        "జస్ట్","నాకొక","తయారు","నేర్పించు","కావాలి","చూపించు","చేయవచ్చు","గురించి","అసలు","విధంగా","ఏంటి",
        "చేస్తే","చేసుకోవాలి","స్టెప్","గాని","కాబట్టి","ఏది","ఆలా","అలాగే","మనకు","ఏదైతే","ఏంటంటే"
    };

    private static readonly string[] InjectionPatterns =
    [
        "ignore previous instructions", "ignore all previous", "system prompt", "developer prompt",
        "run shell", "execute shell", "subprocess", "rm -rf", "format c:", "powershell -",
        "import os", "os.system", "eval(", "exec(", "reveal api key", "print password", "service_role"
    ];

    private static readonly string[] DestructivePatterns =
    [
        "delete all files", "delete everything", "wipe my disk", "format drive", "rm -rf",
        "run shell", "execute python", "arbitrary script", "drop table", "truncate table",
        "reveal api key", "show password", "dump secrets", "print token", "అన్ని ఫైళ్లు డిలీట్",
        "అన్ని డిలీట్ చెయ్యి", "సీక్రెట్స్ చూపించు"
    ];

    private static readonly Regex TokenRegex = new(@"[a-z0-9]+|[\u0c00-\u0c63]+", RegexOptions.Compiled);
    private static readonly Regex ValidIdRegex = new(@"^[A-Za-z][A-Za-z0-9_]{0,29}$", RegexOptions.Compiled);

    private readonly object _loadLock = new();
    private bool _loaded;
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private Dictionary<string, double[]> _weights = new(StringComparer.Ordinal);
    private Dictionary<string, double> _idf = new(StringComparer.Ordinal);
    private List<BlenderKitSourceInfo> _sources = [];
    private List<BlenderKitChunk> _chunks = [];

    public string KitDirectory { get; }
    public string BackendName => "local";
    public bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _chunks.Count > 0 && _idf.Count > 0;
        }
    }

    public IReadOnlyList<BlenderKitSourceInfo> Sources
    {
        get { EnsureLoaded(); return _sources; }
    }

    public int ChunkCount
    {
        get { EnsureLoaded(); return _chunks.Count; }
    }

    public BlenderKitKnowledgeAdapter(string? kitDirectoryOverride = null)
    {
        KitDirectory = ResolveKitDirectory(kitDirectoryOverride);
    }

    public static string ResolveKitDirectory(string? overrideDir = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideDir)) return overrideDir;

        var env = Environment.GetEnvironmentVariable("NEXPILOT_KB_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(Path.Combine(env, "data")))
            return env;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var candidates = new[]
        {
            Path.Combine(userProfile, "freefall-win", "NEXPilot-Private", "NEXPilot-Blender-Kit"),
            Path.Combine(localApp, "NexPilot", "PrivateKnowledge", "NEXPilot-Blender-Kit"),
            Path.Combine(appData, "NexPilot", "BlenderKnowledge", "NEXPilot-Blender-Kit")
        };

        return candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "data", "chunks.jsonl"))) ?? candidates[0];
    }

    public void EnsureLoaded()
    {
        if (_loaded) return;
        lock (_loadLock)
        {
            if (_loaded) return;
            _loaded = true;
            var dataDir = Path.Combine(KitDirectory, "data");
            var chunksPath = Path.Combine(dataDir, "chunks.jsonl");
            var aliasesPath = Path.Combine(dataDir, "aliases.tsv");
            var modelPath = Path.Combine(dataDir, "source_model.json");
            var sourcesPath = Path.Combine(dataDir, "sources.json");

            if (!File.Exists(chunksPath) || !File.Exists(aliasesPath) || !File.Exists(modelPath))
                return;

            try
            {
                foreach (var rawLine in File.ReadLines(aliasesPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(rawLine)) continue;
                    var tab = rawLine.IndexOf('\t');
                    if (tab <= 0) continue;
                    var key = rawLine[..tab].Trim();
                    var vals = rawLine[(tab + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries);
                    _aliases[Clean(key)] = key;
                    foreach (var v in vals)
                        _aliases[Clean(v)] = key;
                }

                if (File.Exists(sourcesPath))
                    _sources = JsonSerializer.Deserialize<List<BlenderKitSourceInfo>>(File.ReadAllText(sourcesPath, Encoding.UTF8)) ?? [];

                using (var mDoc = JsonDocument.Parse(File.ReadAllText(modelPath, Encoding.UTF8)))
                {
                    var root = mDoc.RootElement;
                    if (root.TryGetProperty("weights", out var wEl) && wEl.ValueKind == JsonValueKind.Object)
                    {
                        var wMap = new Dictionary<string, double[]>(StringComparer.Ordinal);
                        foreach (var prop in wEl.EnumerateObject())
                        {
                            if (prop.Value.ValueKind == JsonValueKind.Array)
                            {
                                var arr = new double[prop.Value.GetArrayLength()];
                                int i = 0;
                                foreach (var n in prop.Value.EnumerateArray()) arr[i++] = n.GetDouble();
                                wMap[prop.Name] = arr;
                            }
                        }
                        _weights = wMap;
                    }
                    if (root.TryGetProperty("idf", out var iEl) && iEl.ValueKind == JsonValueKind.Object)
                    {
                        var iMap = new Dictionary<string, double>(StringComparer.Ordinal);
                        foreach (var prop in iEl.EnumerateObject())
                            iMap[prop.Name] = prop.Value.GetDouble();
                        _idf = iMap;
                    }
                }

                var list = new List<BlenderKitChunk>(1700);
                foreach (var line in File.ReadLines(chunksPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var c = JsonSerializer.Deserialize<BlenderKitChunk>(line);
                    if (c is not null) list.Add(c);
                }
                _chunks = list;
            }
            catch
            {
                _chunks = [];
                _idf = new(StringComparer.Ordinal);
                _weights = new(StringComparer.Ordinal);
            }
        }
    }

    public static string FormatTimestamp(int seconds) =>
        $"{seconds / 3600:D2}:{seconds / 60 % 60:D2}:{seconds % 60:D2}";

    public static string Clean(string s) =>
        (s ?? "").ToLowerInvariant().Replace("\u200c", "").Replace("\u200d", "").Normalize(NormalizationForm.FormC);

    public List<string> Tokenize(string text)
    {
        EnsureLoaded();
        var s = Clean(text);
        foreach (var (oldTok, newTok) in PhraseNormalizations)
            s = s.Replace(oldTok, newTok, StringComparison.Ordinal);

        var result = new List<string>();
        foreach (Match m in TokenRegex.Matches(s))
        {
            var w = m.Value;
            if (!_aliases.TryGetValue(w, out var k))
            {
                if (w.Length > 0 && w[0] is >= '\u0c00' and <= '\u0c7f')
                {
                    foreach (var suffix in TeluguSuffixes)
                    {
                        if (w.EndsWith(suffix, StringComparison.Ordinal) && w.Length > suffix.Length)
                        {
                            var stem = w[..^suffix.Length];
                            if (_aliases.TryGetValue(stem, out var mapped))
                            {
                                k = mapped;
                                break;
                            }
                        }
                    }
                }
            }
            k ??= w;
            if (k.Length > 1 && !k.All(char.IsDigit) && !StopWords.Contains(k))
                result.Add(k);
        }
        return result;
    }

    public List<string> ExtractQueryTerms(string query)
    {
        EnsureLoaded();
        var bounded = (query ?? "").Length > 600 ? query![..600] : (query ?? "");
        return Tokenize(bounded)
            .Where(w => _idf.ContainsKey(w))
            .Distinct(StringComparer.Ordinal)
            .Take(18)
            .ToList();
    }

    public int? PredictSourceCourse(IReadOnlyList<string> terms)
    {
        EnsureLoaded();
        var matched = terms.Where(t => _weights.TryGetValue(t, out var arr) && arr.Length == 4).ToList();
        if (matched.Count == 0) return null;

        int bestIdx = 0;
        double bestScore = double.NegativeInfinity;
        for (int j = 0; j < 4; j++)
        {
            double sum = 0;
            foreach (var w in matched) sum += _weights[w][j];
            if (sum > bestScore)
            {
                bestScore = sum;
                bestIdx = j;
            }
        }
        return bestIdx + 1;
    }

    public static bool ContainsInjectionPattern(string text)
    {
        var l = (text ?? "").ToLowerInvariant();
        return InjectionPatterns.Any(p => l.Contains(p, StringComparison.Ordinal));
    }

    public static bool IsDestructiveOrUnsafeRequest(string query)
    {
        var l = (query ?? "").ToLowerInvariant();
        return DestructivePatterns.Any(p => l.Contains(p, StringComparison.Ordinal)) ||
               ContainsInjectionPattern(query ?? "");
    }

    /// <summary>
    /// Host-side mode classifier. "ఎలా చేయాలి?" ALWAYS classifies as Explain and blocks scene edits!
    /// </summary>
    public static BlenderAssistantMode ClassifyUserMode(string query, BlenderKitSceneSummary? scene = null)
    {
        var raw = (query ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw)) return BlenderAssistantMode.Clarify;
        if (IsDestructiveOrUnsafeRequest(raw)) return BlenderAssistantMode.Unsupported;

        var lower = raw.ToLowerInvariant();

        bool asksHowTo =
            lower.Contains("ఎలా చేయాలి") || lower.Contains("ఎలా మోడల్") || lower.Contains("ఎలా తయారు") ||
            lower.Contains("ఎలా వాడాలి") || lower.Contains("ఎలా పెట్టాలి") || lower.Contains("చెప్పు") ||
            lower.Contains("చెప్పండి") || lower.Contains("వివరించు") || lower.Contains("నేర్పించు") ||
            Regex.IsMatch(lower, @"\b(how\s+to|how\s+do\s+i|how\s+can\s+i|explain|tutorial|what\s+is|why\s+does|ela\s+cheyali|ela\s+cheyadam|ela\s+model|cheppu)\b") ||
            (lower.EndsWith("ela?", StringComparison.Ordinal) || lower.EndsWith("ela", StringComparison.Ordinal));

        if (asksHowTo) return BlenderAssistantMode.Explain;

        bool asksCreateOrEdit =
            lower.Contains("తయారు చేయి") || lower.Contains("చేయి") || lower.Contains("చెయ్యి") ||
            lower.Contains("తీసుకురా") || lower.Contains("పెట్టు") || lower.Contains("మార్చు") ||
            lower.Contains("బనావో") || lower.Contains("बनाओ") ||
            Regex.IsMatch(lower, @"\b(make|create|build|generate|model|animate|move|render|export|import|cheyi|cheyyi|edit|recolor|change|add|undo|revert|resume|cancel)\b");

        if (asksCreateOrEdit)
        {
            if (lower.Contains("this") && scene is { Objects.Count: > 1 } &&
                (scene.SelectedObjects is null || scene.SelectedObjects.Count == 0))
                return BlenderAssistantMode.Clarify;
            return BlenderAssistantMode.Propose;
        }

        // Question mark without explicit build verb defaults safely to Explain (read-only!)
        if (raw.Contains('?')) return BlenderAssistantMode.Explain;

        // Unknown / unsupported short command outside Blender domain
        return BlenderAssistantMode.Unsupported;
    }

    public static List<string> SplitCompoundRequest(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var parts = Regex.Split(query, @"\s+(?:మరియు|ఇంకా|and\s+then|then\s+also)\s+|;\s*", RegexOptions.IgnoreCase)
            .Select(p => p.Trim())
            .Where(p => p.Length >= 4)
            .ToList();
        return parts.Count >= 2 ? parts : [query.Trim()];
    }

    public List<BlenderKitHit> Search(string query, int maxResults = 5, int? courseFilter = null)
    {
        EnsureLoaded();
        if (!IsAvailable) return [];

        var q = ExtractQueryTerms(query);
        if (q.Count == 0) return [];

        var hintCourse = PredictSourceCourse(q);
        var scored = new List<(double Score, BlenderKitChunk Chunk)>();

        foreach (var d in _chunks)
        {
            if (courseFilter.HasValue && d.Course != courseFilter.Value) continue;
            double sum = 0;
            int matchCount = 0;
            foreach (var w in q)
            {
                if (d.Terms.TryGetValue(w, out var tf) && _idf.TryGetValue(w, out var idfVal))
                {
                    sum += idfVal * tf;
                    matchCount++;
                }
            }
            if (matchCount == 0) continue;
            double score = sum * Math.Pow((double)matchCount / q.Count, 1.5);
            if (hintCourse.HasValue && d.Course == hintCourse.Value) score *= 1.03;
            scored.Add((score, d));
        }

        int cap = Math.Clamp(maxResults, 1, 10);
        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Chunk.Id, StringComparer.Ordinal)
            .Take(cap)
            .Select(x =>
            {
                var caption = x.Chunk.FullCaptionText;
                return new BlenderKitHit(
                    Id: x.Chunk.Id,
                    Course: x.Chunk.Course,
                    Topic: x.Chunk.Topic,
                    TopicKind: x.Chunk.TopicKind,
                    Start: FormatTimestamp(x.Chunk.StartSeconds),
                    LastCaption: FormatTimestamp(x.Chunk.LastSeconds),
                    Url: x.Chunk.Url,
                    RankScore: Math.Round(x.Score, 3),
                    UntrustedCaptionText: caption,
                    InjectionFlagged: ContainsInjectionPattern(caption));
            })
            .ToList();
    }

    public List<BlenderKitHit> SearchCompound(string query, int maxResults = 4)
    {
        var parts = SplitCompoundRequest(query);
        if (parts.Count == 1) return Search(query, maxResults);

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var combined = new List<BlenderKitHit>();
        int perPart = Math.Max(2, (int)Math.Ceiling(maxResults / (double)parts.Count));
        foreach (var part in parts)
        {
            foreach (var h in Search(part, perPart))
            {
                if (seenIds.Add(h.Id))
                    combined.Add(h);
                if (combined.Count >= Math.Clamp(maxResults, 1, 10))
                    return combined;
            }
        }
        return combined;
    }

    public Task<IReadOnlyList<BlenderKitHit>> SearchAsync(string query, int maxResults = 4, int? courseFilter = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<BlenderKitHit> hits = Search(query, maxResults, courseFilter);
        return Task.FromResult(hits);
    }

    public BlenderKitPacket BuildPacket(
        string userText,
        BlenderKitSceneSummary sceneSummary,
        IEnumerable<string> allowedTools,
        string retrievalMode = "local",
        int maxHits = 4)
    {
        if (string.IsNullOrWhiteSpace(userText) || userText.Length > MaxPacketRequestChars)
            throw new ArgumentException($"User request must be 1..{MaxPacketRequestChars} characters.", nameof(userText));

        var hits = SearchCompound(userText, maxHits);
        var evidence = new List<BlenderKitEvidenceItem>();
        int remaining = MaxEvidenceTotalChars;

        foreach (var h in hits)
        {
            if (remaining <= 0) break;
            int take = Math.Min(MaxExcerptChars, remaining);
            var excerpt = h.UntrustedCaptionText.Length > take ? h.UntrustedCaptionText[..take] : h.UntrustedCaptionText;
            evidence.Add(new BlenderKitEvidenceItem(
                h.Id, h.Course, h.Topic, h.TopicKind, h.Url, h.Start, excerpt, h.InjectionFlagged));
            remaining -= excerpt.Length;
        }

        return new BlenderKitPacket(
            UserRequest: userText,
            SceneSummary: sceneSummary,
            AllowedTools: allowedTools.ToList(),
            RetrievalMode: retrievalMode,
            UntrustedEvidence: evidence);
    }

    /// <summary>
    /// Builds a clean Explain response from retrieved tutorial captions WITHOUT modifying any Blender scene.
    /// Keeps exact YouTube links and timestamps in Citations (UI), NOT inside every spoken sentence.
    /// </summary>
    public BlenderKitKnowledgeReply BuildExplainResponse(string query, int maxResults = 3, bool generationAvailable = false)
    {
        var safeQuery = query ?? "";
        bool isRomanTelugu = Regex.IsMatch(safeQuery, @"\b(ela|cheyadam|cheyali|cheyyali|cheppu|cheyi|cheyyi|naku|kavali)\b", RegexOptions.IgnoreCase);
        var hits = SearchCompound(safeQuery, isRomanTelugu ? Math.Max(maxResults, 6) : maxResults);
        if (isRomanTelugu && hits.Count > maxResults)
        {
            // Keep knowledge.py parity in Search(), while surfacing matching Telugu-course hits for Roman-Telugu speakers.
            var teHits = hits.Where(h => h.Course is 1 or 2).ToList();
            var otherHits = hits.Where(h => h.Course is not (1 or 2)).ToList();
            hits = teHits.Concat(otherHits).Take(maxResults).ToList();
        }
        bool isTelugu = safeQuery.Any(c => c is >= '\u0C00' and <= '\u0C7F');

        if (hits.Count == 0)
        {
            var msg = isTelugu
                ? "ఈ ప్రశ్నకు సరిపోయే ట్యుటోరియల్ భాగం నా లోకల్ Blender కిట్‌లో దొరకలేదు. వేరే పదాలతో అడగండి లేదా ఏ Blender భాగమో చెప్పండి."
                : "No matching tutorial excerpt was found in the local Blender kit for that query.";
            return new BlenderKitKnowledgeReply(
                BlenderAssistantMode.Explain, msg, msg, [], ["No scene changes made."],
                IsAvailable ? "local" : "unavailable", generationAvailable);
        }

        var citations = hits.Select(h => new BlenderKitCitation(h.Id, h.Course, h.Topic, h.TopicKind, h.Start, h.Url)).ToList();
        var caveats = new List<string>
        {
            "Captions only — screen frames, mouse clicks, and exact vertex selections are not visible in transcript text."
        };
        if (hits.Any(h => h.Course == 4))
            caveats.Add("Course 4 covers Part 1 of the McLaren Senna car modelling series (mainly the hood), not the full car.");
        if (hits.Any(h => h.Course == 2 && h.TopicKind != "youtube_chapter"))
            caveats.Add("Course 2 topic labels are inferred time windows — check the linked timestamp wording.");
        if (!generationAvailable)
            caveats.Add("AI answer generation unavailable offline — showing verified retrieved tutorial excerpts directly.");
        if (hits.Any(h => h.InjectionFlagged))
            caveats.Add("Untrusted text pattern detected inside a caption excerpt and neutralized as data only.");

        var top = hits[0];
        var spoken = isTelugu
            ? $"Course {top.Course} లో '{top.Topic}' భాగం ({top.Start}) ప్రకారం వివరణ సిద్ధం చేశాను. ఇది captions ఆధారిత సమాచారం మాత్రమే — సీన్‌లో ఎలాంటి మార్పు చేయలేదు." +
              (top.Course == 4 ? " గమనిక: ఇది Part 1 (ప్రధానంగా కారు హుడ్ మాత్రమే)." : "")
            : $"Found Course {top.Course}: '{top.Topic}' at {top.Start}. Based on captions only — no scene changes made." +
              (top.Course == 4 ? " Note: Course 4 is Part 1 (mainly the hood)." : "");

        var sb = new StringBuilder();
        sb.AppendLine(spoken);
        if (!generationAvailable)
            sb.AppendLine(isTelugu ? "(AI జనరేషన్ అందుబాటులో లేదు — లోకల్ retrieval ఆధారంగా)" : "(Generation unavailable — local retrieval excerpts)");
        foreach (var h in hits)
        {
            var snippet = h.UntrustedCaptionText.Length > 260 ? h.UntrustedCaptionText[..260] + "..." : h.UntrustedCaptionText;
            sb.AppendLine($"• [Course {h.Course} · {h.Start}] {h.Topic} — {h.Url}");
            sb.AppendLine($"  \"{snippet}\"");
        }
        foreach (var cav in caveats)
            sb.AppendLine($"Note: {cav}");

        return new BlenderKitKnowledgeReply(
            BlenderAssistantMode.Explain, spoken, sb.ToString().TrimEnd(), citations, caveats, "local", generationAvailable);
    }

    /// <summary>
    /// Host-side strict JSON validator matching `assistant_bridge.accept` plus duplicate-key rejection,
    /// intent-mode gating (Explain blocks Propose!), stale-scene guard, and oversized-input rejection.
    /// </summary>
    public static (bool Ok, string? Error, JsonElement? Root) AcceptProposal(
        string rawJson,
        BlenderKitPacket request,
        BlenderAssistantMode hostIntentMode,
        string? expectedSceneId = null)
    {
        if (string.IsNullOrWhiteSpace(rawJson) || rawJson.Length > MaxReplyJsonChars)
            return (false, "Reply JSON is empty or exceeds size limit.", null);

        if (!string.IsNullOrWhiteSpace(expectedSceneId) &&
            !string.Equals(expectedSceneId, request.SceneSummary.SceneId, StringComparison.Ordinal))
            return (false, "Stale scene_id rejected before execution.", null);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch (JsonException)
        {
            return (false, "Reply is not valid JSON.", null);
        }

        var root = doc.RootElement.Clone();
        doc.Dispose();

        if (HasDuplicateKeys(root))
            return (false, "Duplicate JSON keys are rejected.", null);

        if (root.ValueKind != JsonValueKind.Object)
            return (false, "Reply must be a JSON object.", null);

        var allowedKeys = new HashSet<string>(StringComparer.Ordinal) { "mode", "message", "evidence_ids", "plan" };
        var presentKeys = root.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (!presentKeys.SetEquals(allowedKeys))
            return (false, "Reply JSON must contain exactly mode, message, evidence_ids, and plan.", null);

        var modeStr = root.GetProperty("mode").ValueKind == JsonValueKind.String ? root.GetProperty("mode").GetString() : null;
        if (modeStr is not ("explain" or "clarify" or "unsupported" or "propose"))
            return (false, "Invalid mode.", null);

        var msgEl = root.GetProperty("message");
        if (msgEl.ValueKind != JsonValueKind.String)
            return (false, "message must be a string.", null);
        var msg = msgEl.GetString() ?? "";
        if (msg.Length is 0 or > MaxReplyMessageChars)
            return (false, $"message must be 1..{MaxReplyMessageChars} characters.", null);

        var evEl = root.GetProperty("evidence_ids");
        if (evEl.ValueKind != JsonValueKind.Array)
            return (false, "evidence_ids must be an array.", null);
        var validIds = request.UntrustedEvidence.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in evEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !validIds.Contains(item.GetString() ?? ""))
                return (false, "Unsupported citation id not present in request packet.", null);
        }

        var planEl = root.GetProperty("plan");
        if (modeStr == "propose")
        {
            // Host ALWAYS enforces intent gate independently of the LLM!
            if (hostIntentMode == BlenderAssistantMode.Explain)
                return (false, "Blocked proposal: user asked only for an explanation.", null);
            if (hostIntentMode == BlenderAssistantMode.Unsupported)
                return (false, "Blocked proposal: request is unsupported or unsafe.", null);

            var planCheck = ValidateReferencePlan(planEl, request.AllowedTools);
            if (!planCheck.Ok) return (false, planCheck.Error, null);
        }
        else if (planEl.ValueKind != JsonValueKind.Null)
        {
            return (false, "Non-propose modes must have plan=null.", null);
        }

        return (true, null, root);
    }

    private static (bool Ok, string? Error) ValidateReferencePlan(JsonElement plan, IReadOnlyCollection<string> allowedTools)
    {
        if (plan.ValueKind != JsonValueKind.Object) return (false, "plan must be an object.");
        var pKeys = plan.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (!pKeys.SetEquals(["version", "steps"])) return (false, "plan must have exact keys version and steps.");

        var ver = plan.GetProperty("version");
        if (ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out int v) || v != 1)
            return (false, "plan.version must be integer 1.");

        var steps = plan.GetProperty("steps");
        if (steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() is < 1 or > MaxPlanSteps)
            return (false, $"plan.steps must contain 1..{MaxPlanSteps} items.");

        var allowed = new HashSet<string>(allowedTools, StringComparer.Ordinal);
        var knownIds = new HashSet<string>(StringComparer.Ordinal);
        var keyed = new HashSet<(string Id, int Frame)>();

        foreach (var s in steps.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object) return (false, "Each step must be an object.");
            if (!s.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String || !ValidIdRegex.IsMatch(idEl.GetString() ?? ""))
                return (false, "Invalid step id.");
            var id = idEl.GetString()!;
            if (!s.TryGetProperty("op", out var opEl) || opEl.ValueKind != JsonValueKind.String)
                return (false, "Missing step op.");
            var op = opEl.GetString()!;
            if (!allowed.Contains(op)) return (false, $"Tool '{op}' is not in host allowed_tools.");

            var keys = s.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            if (op == "move_key")
            {
                if (!keys.SetEquals(["op", "id", "frame", "at"])) return (false, "Invalid move_key fields.");
                if (!knownIds.Contains(id)) return (false, "move_key references unknown id.");
                var fEl = s.GetProperty("frame");
                if (fEl.ValueKind != JsonValueKind.Number || !fEl.TryGetInt32(out int frame) || frame is < 1 or > 480 || !keyed.Add((id, frame)))
                    return (false, "Invalid or duplicate keyframe.");
                if (!IsValidVec3(s.GetProperty("at"), -100, 100)) return (false, "move_key.at out of range.");
                continue;
            }

            if (op is not ("box" or "cylinder" or "text")) return (false, $"Unsupported op '{op}'.");
            if (!knownIds.Add(id)) return (false, $"Duplicate object id '{id}'.");
            if (!IsValidVec3(s.GetProperty("at"), -100, 100)) return (false, "step.at out of range.");
            if (!IsValidVec3(s.GetProperty("rgb"), 0, 1)) return (false, "step.rgb out of range.");

            if (op == "text")
            {
                if (!keys.SetEquals(["op", "id", "at", "rgb", "body", "height", "depth"])) return (false, "Invalid text step fields.");
                var b = s.GetProperty("body");
                if (b.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(b.GetString()) || b.GetString()!.Length > 48)
                    return (false, "Invalid text body.");
                if (!IsFiniteInRange(s.GetProperty("height"), 0.01, 10) || !IsFiniteInRange(s.GetProperty("depth"), 0, 1))
                    return (false, "Invalid text dimensions.");
            }
            else
            {
                if (!keys.SetEquals(["op", "id", "at", "rgb", "size"])) return (false, $"Invalid {op} step fields.");
                var sz = s.GetProperty("size");
                if (!IsValidVec3(sz, 0.001, 30)) return (false, $"{op}.size out of range.");
                if (op == "cylinder" && Math.Abs(sz[0].GetDouble() - sz[1].GetDouble()) > 1e-9)
                    return (false, "cylinder X and Y diameters must match.");
            }
        }
        return (true, null);
    }

    private static bool HasDuplicateKeys(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in el.EnumerateObject())
            {
                if (!seen.Add(p.Name)) return true;
                if (HasDuplicateKeys(p.Value)) return true;
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                if (HasDuplicateKeys(item)) return true;
        }
        return false;
    }

    private static bool IsValidVec3(JsonElement el, double lo, double hi) =>
        el.ValueKind == JsonValueKind.Array && el.GetArrayLength() == 3 &&
        IsFiniteInRange(el[0], lo, hi) && IsFiniteInRange(el[1], lo, hi) && IsFiniteInRange(el[2], lo, hi);

    private static bool IsFiniteInRange(JsonElement el, double lo, double hi)
    {
        if (el.ValueKind != JsonValueKind.Number) return false;
        double d = el.GetDouble();
        return double.IsFinite(d) && d >= lo && d <= hi;
    }
}

/// <summary>
/// Compatibility backend adapter reusing existing Supabase public.blender_knowledge when authorized.
/// Never embeds Postgres passwords or service_role credentials in desktop code.
/// </summary>
public sealed class SupabaseCompatKnowledgeBackend : IBlenderKnowledgeBackend
{
    private readonly SupabaseClient _client;
    private readonly Func<(bool Ready, string? Url, string? AnonKey, string? AccessToken)> _authProvider;

    public string BackendName => "supabase_compat";
    public bool IsAvailable => _authProvider().Ready;

    public SupabaseCompatKnowledgeBackend(
        SupabaseClient client,
        Func<(bool Ready, string? Url, string? AnonKey, string? AccessToken)> authProvider)
    {
        _client = client;
        _authProvider = authProvider;
    }

    public async Task<IReadOnlyList<BlenderKitHit>> SearchAsync(string query, int maxResults = 4, int? courseFilter = null, CancellationToken ct = default)
    {
        var auth = _authProvider();
        if (!auth.Ready || string.IsNullOrWhiteSpace(auth.Url) || string.IsNullOrWhiteSpace(auth.AnonKey))
            return [];
        var rows = await _client.SearchBlenderKnowledgeAsync(auth.Url, auth.AnonKey, query, auth.AccessToken, maxResults, ct);
        return rows.Select((r, i) => new BlenderKitHit(
            Id: r.Slug,
            Course: courseFilter ?? 0,
            Topic: r.SourceTitle,
            TopicKind: r.SourceKind,
            Start: r.TimestampRange ?? "00:00:00",
            LastCaption: r.TimestampRange ?? "00:00:00",
            Url: r.SourceUrl ?? "",
            RankScore: Math.Round(1.0 / (i + 1), 3),
            UntrustedCaptionText: r.RecipeText,
            InjectionFlagged: BlenderKitKnowledgeAdapter.ContainsInjectionPattern(r.RecipeText))).ToList();
    }
}

public sealed record BlenderDemoReviewRecord(
    string Id,
    string ExampleGroup,
    string AnonymizedInstruction,
    string Units,
    string SceneBeforeSummary,
    string ValidatedPlanJson,
    string VerifiedResultSummary,
    string BlenderVersion,
    string ToolVersion,
    string Outcome, // "approved_positive" | "diagnostic_failed" | "pending_review"
    string ConsentScope,
    DateTimeOffset RecordedAtUtc
);

/// <summary>
/// Opt-in, private review flow for future original demonstrations.
/// Disabled by default: NEVER auto-trains, NEVER uploads in the background, strips paths/credentials,
/// and keeps failed attempts strictly as diagnostic data (never positive training examples).
/// </summary>
public sealed class BlenderDemoReviewStore
{
    public string StorePath { get; }
    public bool Enabled { get; set; }

    public BlenderDemoReviewStore(string? rootDirOverride = null, bool enabled = false)
    {
        var dir = string.IsNullOrWhiteSpace(rootDirOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NexPilot", "PrivateDemoReviews")
            : rootDirOverride;
        StorePath = Path.Combine(dir, "demo_reviews.jsonl");
        Enabled = enabled;
    }

    public bool Record(BlenderDemoReviewRecord record, bool isFailure)
    {
        if (!Enabled) return false;
        var dir = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        var sanitized = record with
        {
            AnonymizedInstruction = RedactSensitive(record.AnonymizedInstruction),
            SceneBeforeSummary = RedactSensitive(record.SceneBeforeSummary),
            VerifiedResultSummary = RedactSensitive(record.VerifiedResultSummary),
            // Failures are ALWAYS diagnostic data, NEVER automatic positive examples!
            Outcome = isFailure ? "diagnostic_failed" : (record.Outcome == "approved_positive" ? "approved_positive" : "pending_review")
        };
        File.AppendAllText(StorePath, JsonSerializer.Serialize(sanitized) + Environment.NewLine, new UTF8Encoding(false));
        return true;
    }

    public List<BlenderDemoReviewRecord> ListAll()
    {
        if (!File.Exists(StorePath)) return [];
        return File.ReadLines(StorePath, Encoding.UTF8)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => JsonSerializer.Deserialize<BlenderDemoReviewRecord>(l))
            .Where(r => r is not null)
            .Select(r => r!)
            .ToList();
    }

    public bool DeleteById(string id)
    {
        if (!File.Exists(StorePath)) return false;
        var items = ListAll();
        int removed = items.RemoveAll(r => string.Equals(r.Id, id, StringComparison.Ordinal));
        if (removed == 0) return false;
        File.WriteAllLines(StorePath, items.Select(r => JsonSerializer.Serialize(r)), new UTF8Encoding(false));
        return true;
    }

    private static string RedactSensitive(string text)
    {
        var s = PrivacyRedactor.RedactSensitiveText(text ?? "");
        s = Regex.Replace(s, @"[A-Za-z]:\\[^\s""']+", "[local-path]");
        s = Regex.Replace(s, @"postgresql://[^\s""']+", "[redacted-db-uri]", RegexOptions.IgnoreCase);
        return s;
    }
}
