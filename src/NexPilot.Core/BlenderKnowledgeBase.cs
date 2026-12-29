using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

public sealed record BlenderTutorialSource(
    string Id,
    string Title,
    string SourceKind, // "youtube_captions" | "local_srt" | "local_text" | "local_media_whisper"
    string SourceRef,
    string Language,
    int ChunkCount,
    DateTimeOffset ImportedAtUtc
);

public sealed record BlenderTutorialChunk(
    string Id,
    string SourceId,
    string SourceTitle,
    string? TimestampRange,
    string Text,
    List<string> Tags
);

public sealed record BlenderKnowledgeIndex
{
    public List<BlenderTutorialSource> Sources { get; set; } = [];
    public List<BlenderTutorialChunk> Chunks { get; set; } = [];
}

/// <summary>
/// Zero-API-key, local JSON Retrieval-Augmented Generation (RAG) store for long Blender
/// YouTube tutorials (captions/transcripts) and local .srt/.vtt/.txt/.mp4 files.
/// Note: Stores searchable step-by-step tutorial chunks locally (does NOT modify LLM weights).
/// </summary>
public sealed class BlenderKnowledgeStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static readonly (string Pattern, string Tag)[] TagPatterns =
    [
        ("bevel", "bevel"), ("subsurf", "subsurf"), ("subdivision", "subsurf"),
        ("extrude", "extrude"), ("boolean", "boolean"), ("array", "array"),
        ("mirror", "mirror"), ("solidify", "solidify"), ("modifier", "modifier"),
        ("geometry node", "geometry_nodes"), ("shader", "shader"), ("principled bsdf", "material"),
        ("material", "material"), ("roughness", "material"), ("metallic", "material"),
        ("wood", "wood"), ("చెక్క", "wood"), ("glass", "glass"), ("water", "water"), ("నది", "water"),
        ("lighting", "lighting"), ("light", "lighting"), ("camera", "camera"),
        ("rig", "rigging"), ("armature", "rigging"), ("keyframe", "animation"), ("animate", "animation"),
        ("sculpt", "sculpt"), ("uv", "uv"), ("texture", "texture"), ("glb", "export"), ("fbx", "export"),
        ("vse", "vse"), ("eevee", "render"), ("cycles", "render"), ("stool", "furniture"), ("స్టూల్", "furniture"),
        ("chair", "furniture"), ("table", "furniture"), ("car", "vehicle"), ("house", "architecture"),
        ("building", "architecture"), ("title", "title"), ("టైటిల్", "title"), ("veena", "instrument"), ("వీణ", "instrument")
    ];

    public string StorePath { get; }

    public BlenderKnowledgeStore(string? rootDirOverride = null)
    {
        var dir = string.IsNullOrWhiteSpace(rootDirOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NexPilot", "BlenderKnowledge")
            : rootDirOverride;
        StorePath = Path.Combine(dir, "knowledge.json");
    }

    public BlenderKnowledgeIndex Load()
    {
        try
        {
            if (!File.Exists(StorePath)) return new BlenderKnowledgeIndex();
            var raw = File.ReadAllText(StorePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<BlenderKnowledgeIndex>(raw) ?? new BlenderKnowledgeIndex();
        }
        catch
        {
            return new BlenderKnowledgeIndex();
        }
    }

    public void Save(BlenderKnowledgeIndex index)
    {
        var dir = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        var tmp = StorePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(index, JsonOpts), new UTF8Encoding(false));
        File.Move(tmp, StorePath, overwrite: true);
    }

    public (int Sources, int Chunks) GetCounts()
    {
        var idx = Load();
        return (idx.Sources.Count, idx.Chunks.Count);
    }

    public IReadOnlyList<BlenderTutorialSource> ListSources() => Load().Sources;

    public BlenderTutorialSource ImportTranscript(
        string title,
        string sourceKind,
        string sourceRef,
        string rawText,
        bool isSrtOrVtt,
        string language = "auto")
    {
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? "Untitled Tutorial" : title.Trim();
        var segments = isSrtOrVtt ? ParseSrtOrVtt(rawText) : ParsePlainText(rawText);
        var chunksRaw = GroupSegmentsIntoChunks(segments, targetChars: 650);

        var idx = Load();
        var existing = idx.Sources.FirstOrDefault(s => s.SourceRef.Equals(sourceRef, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            idx.Sources.RemoveAll(s => s.Id == existing.Id);
            idx.Chunks.RemoveAll(c => c.SourceId == existing.Id);
        }

        var sourceId = $"tut-{Guid.NewGuid():N}"[..12];
        var chunks = new List<BlenderTutorialChunk>();
        for (int i = 0; i < chunksRaw.Count; i++)
        {
            var (ts, text) = chunksRaw[i];
            if (string.IsNullOrWhiteSpace(text)) continue;
            chunks.Add(new BlenderTutorialChunk(
                Id: $"{sourceId}_{i + 1:000}",
                SourceId: sourceId,
                SourceTitle: cleanTitle,
                TimestampRange: ts,
                Text: text,
                Tags: ExtractBlenderTags(text)));
        }

        var detectedLang = language == "auto" ? DetectLanguage(rawText) : language;
        var source = new BlenderTutorialSource(sourceId, cleanTitle, sourceKind, sourceRef, detectedLang, chunks.Count, DateTimeOffset.UtcNow);
        idx.Sources.Add(source);
        idx.Chunks.AddRange(chunks);
        Save(idx);
        return source;
    }

    public bool RemoveSource(string sourceId)
    {
        var idx = Load();
        int removed = idx.Sources.RemoveAll(s => s.Id == sourceId);
        idx.Chunks.RemoveAll(c => c.SourceId == sourceId);
        if (removed > 0) Save(idx);
        return removed > 0;
    }

    public List<BlenderTutorialChunk> SearchRelevantChunks(string query, int maxResults = 3)
    {
        if (string.IsNullOrWhiteSpace(query) || maxResults <= 0) return [];
        var idx = Load();
        if (idx.Chunks.Count == 0) return [];

        var qTokens = Tokenize(query);
        var qTags = ExtractBlenderTags(query);
        if (qTokens.Count == 0 && qTags.Count == 0) return [];

        var scored = new List<(BlenderTutorialChunk Chunk, double Score)>();
        foreach (var c in idx.Chunks)
        {
            double score = 0;
            var lower = c.Text.ToLowerInvariant();
            foreach (var tok in qTokens)
            {
                if (lower.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    score += 1.5;
                if (c.SourceTitle.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    score += 0.8;
            }
            foreach (var tag in qTags)
            {
                if (c.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    score += 2.2;
            }
            if (score > 0.1)
                scored.Add((c, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(maxResults)
            .Select(x => x.Chunk)
            .ToList();
    }

    public static string FormatPromptContext(IReadOnlyList<BlenderTutorialChunk> chunks, int maxChars = 2200)
    {
        if (chunks.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("Relevant steps from user's imported local Blender tutorials:");
        foreach (var c in chunks)
        {
            var stamp = string.IsNullOrWhiteSpace(c.TimestampRange) ? "" : $" @ {c.TimestampRange}";
            var block = $"- [{c.SourceTitle}{stamp}]: {c.Text}";
            if (sb.Length + block.Length > maxChars) break;
            sb.AppendLine(block);
        }
        return sb.ToString().TrimEnd();
    }

    public int ExportTrainingDatasetJsonl(string outputPath)
    {
        var idx = Load();
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        int count = 0;
        using var sw = new StreamWriter(outputPath, append: false, new UTF8Encoding(false));
        foreach (var c in idx.Chunks)
        {
            var tagHint = c.Tags.Count > 0 ? $" using {string.Join(", ", c.Tags.Take(4))}" : "";
            var row = new
            {
                instruction = $"Explain and execute the Blender 5.x workflow step from '{c.SourceTitle}'{tagHint}.",
                input = string.IsNullOrWhiteSpace(c.TimestampRange) ? "Blender 5.x" : $"Timestamp: {c.TimestampRange}",
                output = c.Text
            };
            sw.WriteLine(JsonSerializer.Serialize(row));
            count++;
        }
        return count;
    }

    public static string? ExtractYouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var s = url.Trim();
        var patterns = new[]
        {
            @"(?:youtube\.com/watch\?.*?v=)([A-Za-z0-9_-]{11})",
            @"(?:youtu\.be/)([A-Za-z0-9_-]{11})",
            @"(?:youtube\.com/shorts/)([A-Za-z0-9_-]{11})",
            @"(?:youtube\.com/embed/)([A-Za-z0-9_-]{11})"
        };
        foreach (var p in patterns)
        {
            var m = Regex.Match(s, p, RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    public static List<(string? Timestamp, string Text)> ParseSrtOrVtt(string raw)
    {
        var results = new List<(string? Timestamp, string Text)>();
        if (string.IsNullOrWhiteSpace(raw)) return results;

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        string? curTs = null;
        var buf = new List<string>();
        string lastEmitted = "";

        void Flush()
        {
            if (buf.Count == 0) return;
            var merged = Regex.Replace(string.Join(" ", buf), @"\s+", " ").Trim();
            if (!string.IsNullOrWhiteSpace(merged) && !merged.Equals(lastEmitted, StringComparison.OrdinalIgnoreCase))
            {
                results.Add((curTs, merged));
                lastEmitted = merged;
            }
            buf.Clear();
            curTs = null;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) { Flush(); continue; }
            if (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Kind:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Language:", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(line, @"^\d+$"))
                continue;

            var tsMatch = Regex.Match(line, @"^(\d{1,2}:\d{2}(?::\d{2})?)[.,]\d{3}\s*-->\s*(\d{1,2}:\d{2}(?::\d{2})?)[.,]\d{3}");
            if (tsMatch.Success)
            {
                curTs = $"{tsMatch.Groups[1].Value}-{tsMatch.Groups[2].Value}";
                continue;
            }

            // Strip HTML/VTT inline cue tags like <c> </c> <i> </i> <00:01:02.000>
            var stripped = Regex.Replace(line, @"<[^>]+>", "").Trim();
            stripped = System.Net.WebUtility.HtmlDecode(stripped);
            if (!string.IsNullOrWhiteSpace(stripped))
                buf.Add(stripped);
        }
        Flush();
        return results;
    }

    public static List<(string? Timestamp, string Text)> ParsePlainText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        return raw.Replace("\r\n", "\n")
            .Split(["\n\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Regex.Replace(s.Trim(), @"\s+", " "))
            .Where(s => s.Length > 0)
            .Select(s => ((string?)null, s))
            .ToList();
    }

    private static List<(string? Timestamp, string Text)> GroupSegmentsIntoChunks(
        List<(string? Timestamp, string Text)> segments, int targetChars)
    {
        var chunks = new List<(string? Timestamp, string Text)>();
        var sb = new StringBuilder();
        string? startTs = null;
        string? endTs = null;

        void Emit()
        {
            if (sb.Length == 0) return;
            string? ts = startTs is null ? null : (endTs is null || endTs == startTs ? startTs : $"{startTs.Split('-')[0]}-{endTs.Split('-')[^1]}");
            chunks.Add((ts, sb.ToString().Trim()));
            sb.Clear();
            startTs = endTs = null;
        }

        foreach (var (ts, txt) in segments)
        {
            if (sb.Length > 0 && sb.Length + txt.Length + 1 > targetChars)
                Emit();
            if (startTs is null) startTs = ts;
            if (ts is not null) endTs = ts;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(txt);
        }
        Emit();
        return chunks;
    }

    public static List<string> ExtractBlenderTags(string text)
    {
        var lower = (text ?? "").ToLowerInvariant();
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pat, tag) in TagPatterns)
        {
            if (lower.Contains(pat, StringComparison.OrdinalIgnoreCase))
                tags.Add(tag);
        }
        return tags.ToList();
    }

    private static List<string> Tokenize(string text) =>
        Regex.Matches((text ?? "").ToLowerInvariant(), @"[\p{L}\p{N}_]{2,}")
            .Select(m => m.Value)
            .Where(w => w is not ("the" or "and" or "for" or "with" or "into" or "make" or "create" or "build" or "చేయి" or "తయారు" or "ఒక" or "ఇది" or "నాకు" or "కోసం"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string DetectLanguage(string text)
    {
        if (text.Any(c => c is >= '\u0C00' and <= '\u0C7F')) return "te";
        if (text.Any(c => c is >= '\u0900' and <= '\u097F')) return "hi";
        return "en";
    }
}
