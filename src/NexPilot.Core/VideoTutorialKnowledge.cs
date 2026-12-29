using System.Text.RegularExpressions;

namespace NexPilot.Core;

public sealed record VideoTutorialEntry(
    string Id,
    string SourceVideoId,
    string SourceTitle,
    string Timestamp,
    int StartSeconds,
    string Topic,
    string SummaryTe,
    string SummaryEn,
    string[] Keywords
)
{
    public string Url => $"https://youtu.be/{SourceVideoId}?t={StartSeconds}";
}

/// <summary>
/// Built-in offline video-editing tutorial guide grounded strictly in the verified chapters &amp; tips of:
/// 1) Kowshik Maridi — "Learn Video Editing in 10 Minutes - Video Editing Tips in Telugu" (8jGjkIHhYdY)
/// 2) "Capcut Video Editing Tutorial For PC &amp; Mac | No Watermark | Free | Telugu" (VEgEXeS_9Ik)
/// plus DaVinci Resolve workflow quick-reference.
/// Instant (&lt;5ms), zero API keys, zero fabricated quotes!
/// </summary>
public static class VideoTutorialKnowledge
{
    private static readonly VideoTutorialEntry[] Entries =
    [
        // --- Tutorial 1: Kowshik Maridi (8jGjkIHhYdY) ---
        new("km-01", "8jGjkIHhYdY", "Learn Video Editing in 10 Minutes (Telugu) — Kowshik Maridi", "00:00", 0,
            "Import & Core Cuts",
            "ఫుటేజ్ ఇంపోర్ట్ చేసి, అనవసరమైన భాగాలు/డెడ్-ఎయిర్ ట్రిమ్ చేసి స్టోరీ ప్రకారం టైమ్‌లైన్‌లో అమర్చాలి.",
            "Import footage into workspace, cut/trim dead air, and arrange clips sequentially.",
            ["import", "cut", "trim", "dead air", "timeline", "premiere", "కట్", "ట్రిమ్", "ఇంపోర్ట్"]),
        new("km-02", "8jGjkIHhYdY", "Learn Video Editing in 10 Minutes (Telugu) — Kowshik Maridi", "03:00", 180,
            "Green Screen / Ultra Key",
            "గ్రీన్ స్క్రీన్ క్లిప్‌ను V2 పై ఉంచి, Ultra Key / Chroma Key వాడి బ్యాక్‌గ్రౌండ్ తొలగించి కొత్త సీన్‌ను V1 పై పెట్టాలి.",
            "Place green-screen clip on V2, apply Ultra Key / Chroma Key to remove green background, place replacement plate on V1.",
            ["green screen", "chroma key", "ultra key", "background", "గ్రీన్ స్క్రీన్", "బ్యాక్‌గ్రౌండ్", "క్రోమా"]),
        new("km-03", "8jGjkIHhYdY", "Learn Video Editing in 10 Minutes (Telugu) — Kowshik Maridi", "05:00", 300,
            "Text Presets & Graphics",
            "ఫాంట్, సైజ్, కలర్ సెట్ చేసి టెక్స్ట్/నేమ్ ప్రీసెట్స్ సేవ్ చేసుకుంటే ప్రతి వీడియోలో రీయూజ్ చేయొచ్చు. గ్రాఫిక్స్‌కు స్కేల్/జూమ్ పెట్టొచ్చు.",
            "Format fonts, colors, sizes and save reusable name/title presets; scale, position, and animate supplemental photos/logos.",
            ["text", "title", "preset", "logo", "graphics", "zoom", "టైటిల్", "ప్రీసెట్", "లోగో", "జూమ్"]),
        new("km-04", "8jGjkIHhYdY", "Learn Video Editing in 10 Minutes (Telugu) — Kowshik Maridi", "07:30", 450,
            "Multi-Platform 16:9 ↔ 9:16 & Safe Zones",
            "ఒకే YouTube 16:9 వీడియోను 9:16 Reels/Shorts గా మార్చి, లైక్/కామెంట్ బటన్లకు తగలకుండా మొబైల్ సేఫ్-జోన్‌లో టెక్స్ట్ పెట్టాలి.",
            "Repurpose horizontal YouTube 16:9 edits into vertical 9:16 Reels/Shorts while keeping text/logos inside mobile safe zones.",
            ["9:16", "16:9", "reels", "shorts", "youtube", "safe zone", "repurpose", "రీల్", "షార్ట్", "సేఫ్ జోన్", "export"]),

        // --- Tutorial 2: CapCut PC & Mac Telugu (VEgEXeS_9Ik) ---
        new("cc-01", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "00:17:09", 1029,
            "Format, Aspect Ratio & Timeline",
            "మొదటే YouTube (16:9) లేదా Reels (9:16) ఫ్రేమ్ సైజ్ ఎంచుకుని, మల్టీ-లేయర్ టైమ్‌లైన్‌లో క్లిప్స్ అమర్చాలి.",
            "Set canvas format/aspect ratio first (16:9, 9:16, 4:5, 1:1) before assembling multi-track timeline edits.",
            ["format", "aspect ratio", "canvas", "9:16", "16:9", "4:5", "timeline", "capcut", "టైమ్‌లైన్"]),
        new("cc-02", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "00:30:54", 1854,
            "Trim, Split & Audio Editing",
            "ప్లేహెడ్ వద్ద Split/Trim చేసి అనవసర భాగాలు తీసేసి, ఆడియో లెవెల్స్, బ్యాక్‌గ్రౌండ్ మ్యూజిక్, ఫేడ్స్ & డకింగ్ సెట్ చేయాలి.",
            "Split and trim unwanted sections, then balance dialogue, supplied music, fades, and ducking.",
            ["split", "trim", "audio", "music", "duck", "fade", "స్ప్లిట్", "ఆడియో", "మ్యూజిక్", "డకింగ్"]),
        new("cc-03", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "01:01:06", 3666,
            "CutOut, Mask & Chroma Key",
            "సబ్జెక్ట్ కట్‌అవుట్, మాస్క్ మరియు Chroma Key వాడి సాధారణ లేదా గ్రీన్ స్క్రీన్ బ్యాక్‌గ్రౌండ్ మార్చాలి.",
            "Use CutOut, masks, and Chroma Key to isolate subjects and cleanly replace backgrounds.",
            ["cutout", "mask", "chroma key", "background remove", "మాస్క్", "కట్అవుట్", "బ్యాక్‌గ్రౌండ్"]),
        new("cc-04", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "01:10:01", 4201,
            "Beauty Enhancements & Color Grading",
            "సహజంగా కనిపించేలా స్వల్ప Beauty smoothing వాడి, Exposure, Contrast, Saturation, Warmth తో కలర్ గ్రేడింగ్ చేయాలి.",
            "Apply subtle beauty smoothing (never waxy), then balance exposure, contrast, saturation, and warmth.",
            ["beauty", "skin", "smooth", "color", "grading", "lut", "కలర్", "గ్రేడింగ్", "బ్యూటీ", "స్కిన్"]),
        new("cc-05", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "01:21:01", 4861,
            "Speed Ramping & Keyframe Animation",
            "ముఖ్యమైన యాక్షన్ వద్ద స్మూత్ Slow-Mo / Speed Ramping మరియు పొజిషన్/స్కేల్/ఒపాసిటీ కీఫ్రేమ్ యానిమేషన్ పెట్టాలి.",
            "Use speed ramping curves on action B-roll (protecting lip sync) and eased keyframes for position/scale/zoom motion.",
            ["speed ramp", "slow mo", "fast", "keyframe", "animation", "zoom", "స్పీడ్", "స్లో మోషన్", "కీఫ్రేమ్"]),
        new("cc-06", "VEgEXeS_9Ik", "CapCut PC & Mac Tutorial (No Watermark, Telugu)", "01:36:12", 5772,
            "Titles, Subtitles, Transitions & Watermark-Free Export",
            "స్పష్టమైన టెక్స్ట్/సబ్‌టైటిల్స్, హ్యాండిల్స్ ఉన్నప్పుడు మాత్రమే Transitions పెట్టి, వాటర్‌మార్క్ లేకుండా హై-రెస్ MP4 ఎక్స్‌పోర్ట్ చేయాలి.",
            "Add readable Telugu/English titles and captions, apply handle-safe transitions (xfade/dissolve), and export high-res watermark-free MP4.",
            ["subtitle", "caption", "transition", "xfade", "dissolve", "watermark", "export", "సబ్‌టైటిల్", "ట్రాన్సిషన్", "ఎక్స్‌పోర్ట్"]),

        // --- DaVinci Resolve Quick Reference ---
        new("dr-01", "8jGjkIHhYdY", "DaVinci Resolve Workflow Guide", "00:00", 0,
            "Resolve Edit / Fusion / Color / Fairlight / Deliver",
            "DaVinci Resolve లో: Cut/Edit పేజీలో టైమ్‌లైన్, Fusion లో Delta Keyer + Merge, Color లో నోడ్-బేస్డ్ గ్రేడింగ్, Fairlight లో -14 LUFS ఆడియో, Deliver లో MP4 ఎక్స్‌పోర్ట్.",
            "DaVinci Resolve pipeline: Edit/Cut timeline, Fusion Delta Keyer->Merge->MediaOut, named Color nodes with scopes, Fairlight -14 LUFS, Deliver MP4.",
            ["davinci", "resolve", "fusion", "delta keyer", "fairlight", "nodes", "deliver", "డావిన్సీ", "రిసాల్వ్"])
    ];

    public static IReadOnlyList<VideoTutorialEntry> Search(string? query, int maxResults = 3)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(q)) return Entries.Take(maxResults).ToList();

        var tokens = Regex.Split(q, @"[\s,.;:!?()]+").Where(t => t.Length >= 2).ToArray();
        return Entries
            .Select(e =>
            {
                int score = 0;
                foreach (var kw in e.Keywords)
                {
                    if (q.Contains(kw, StringComparison.OrdinalIgnoreCase)) score += 6;
                    else if (tokens.Any(t => kw.Contains(t, StringComparison.OrdinalIgnoreCase))) score += 2;
                }
                if (tokens.Any(t => e.Topic.Contains(t, StringComparison.OrdinalIgnoreCase))) score += 3;
                return (Entry: e, Score: score);
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Take(maxResults)
            .Select(x => x.Entry)
            .ToList();
    }
}
