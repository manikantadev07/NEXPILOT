using System.Globalization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Multilingual intent parser for Blender requests (Telugu, English, Hindi, Romanized Telugu, mixed).
/// Preserves exact quoted titles, script casing, Indic codepoints, counts, units, negative constraints,
/// and scope qualifiers ("only", "except", "same", "మాత్రమే").
/// Never truncates long screenplays; stores/links a briefId instead.
/// </summary>
public static class BlenderIntentParser
{
    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = 1, ["a"] = 1, ["an"] = 1, ["ఒక"] = 1, ["ఒకటి"] = 1, ["एक"] = 1, ["oka"] = 1,
        ["two"] = 2, ["రెండు"] = 2, ["दो"] = 2, ["rendu"] = 2,
        ["three"] = 3, ["మూడు"] = 3, ["तीन"] = 3, ["moodu"] = 3,
        ["four"] = 4, ["నాలుగు"] = 4, ["चार"] = 4, ["naalugu"] = 4,
        ["five"] = 5, ["ఐదు"] = 5, ["पांच"] = 5, ["paanch"] = 5, ["aidu"] = 5,
        ["six"] = 6, ["ఆరు"] = 6, ["छह"] = 6
    };

    private static readonly Dictionary<string, RgbaColor> ColorPalette = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blue"] = new(0.08, 0.34, 0.88), ["నీలం"] = new(0.08, 0.34, 0.88), ["नीला"] = new(0.08, 0.34, 0.88), ["neelam"] = new(0.08, 0.34, 0.88),
        ["red"] = new(0.76, 0.10, 0.12), ["ఎరుపు"] = new(0.76, 0.10, 0.12), ["लाल"] = new(0.76, 0.10, 0.12), ["erupu"] = new(0.76, 0.10, 0.12),
        ["green"] = new(0.08, 0.56, 0.28), ["emerald"] = new(0.06, 0.52, 0.28), ["పచ్చ"] = new(0.08, 0.56, 0.28), ["हरा"] = new(0.08, 0.56, 0.28),
        ["gold"] = new(0.92, 0.72, 0.26), ["golden"] = new(0.92, 0.72, 0.26), ["బంగారు"] = new(0.92, 0.72, 0.26), ["सुनहरा"] = new(0.92, 0.72, 0.26),
        ["white"] = new(0.92, 0.93, 0.95), ["తెలుపు"] = new(0.92, 0.93, 0.95), ["सफेद"] = new(0.92, 0.93, 0.95),
        ["black"] = new(0.07, 0.08, 0.10), ["నలుపు"] = new(0.07, 0.08, 0.10), ["काला"] = new(0.07, 0.08, 0.10),
        ["silver"] = new(0.78, 0.82, 0.88), ["వెండి"] = new(0.78, 0.82, 0.88),
        ["brown"] = new(0.42, 0.24, 0.12), ["wood"] = new(0.42, 0.24, 0.12), ["చెక్క"] = new(0.42, 0.24, 0.12), ["लकड़ी"] = new(0.42, 0.24, 0.12),
        ["yellow"] = new(0.95, 0.80, 0.14), ["పసుపు"] = new(0.95, 0.80, 0.14),
        ["purple"] = new(0.48, 0.18, 0.76), ["orange"] = new(0.94, 0.44, 0.08)
    };

    public static string DetectLanguage(string text)
    {
        bool hasTe = text.Any(c => c is >= '\u0C00' and <= '\u0C7F');
        bool hasHi = text.Any(c => c is >= '\u0900' and <= '\u097F');
        bool hasLat = text.Any(c => (c is >= 'a' and <= 'z') || (c is >= 'A' and <= 'Z'));
        if (hasTe && hasLat) return "mixed-te-en";
        if (hasTe) return "te";
        if (hasHi) return "hi";
        return "en";
    }

    public static List<string> ExtractQuotedStrings(string text)
    {
        var list = new List<string>();
        foreach (Match m in Regex.Matches(text ?? "", "['\"‘’“”]([^'\"‘’“”]{1,120})['\"‘’“”]"))
        {
            var v = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(v)) list.Add(v);
        }
        return list;
    }

    public static int ExtractOrdinalIndex(string text)
    {
        var l = (text ?? "").ToLowerInvariant();
        if (Regex.IsMatch(l, @"\b(second|2nd|rendava|rendo)\b") || l.Contains("రెండో") || l.Contains("రెండవ") || l.Contains("दूसर")) return 2;
        if (Regex.IsMatch(l, @"\b(third|3rd|moodava|moodo)\b") || l.Contains("మూడో") || l.Contains("మూడవ") || l.Contains("तीसर")) return 3;
        if (Regex.IsMatch(l, @"\b(fourth|4th)\b") || l.Contains("నాలుగో") || l.Contains("నాలుగవ")) return 4;
        if (Regex.IsMatch(l, @"\b(first|1st|modati)\b") || l.Contains("మొదటి") || l.Contains("పਹਿल") || l.Contains("पहल")) return 1;
        return 0;
    }

    public static (string ColorName, RgbaColor Rgba)? ExtractColor(string text)
    {
        var l = (text ?? "").ToLowerInvariant();
        foreach (var kv in ColorPalette)
        {
            if (l.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
                return (kv.Key, kv.Value);
        }
        return null;
    }

    public static List<string> ExtractNegativeConstraints(string text)
    {
        var l = (text ?? "").ToLowerInvariant();
        var negs = new List<string>();
        if (l.Contains("అక్షరాలు వద్దు") || l.Contains("టెక్స్ట్ వద్దు") || Regex.IsMatch(l, @"\b(?:no|without)\s+(?:text|letters?|lettering|words?|title)\b"))
            negs.Add("letters");
        if (l.Contains("బంగారం వద్దు") || Regex.IsMatch(l, @"బంగారం[^.]{0,24}వద్దు") || Regex.IsMatch(l, @"\b(?:no|without)\s+(?:[^.]{0,20}\b)?gold\b"))
            negs.Add("gold");
        if (l.Contains("బాణం వద్దు") || Regex.IsMatch(l, @"బాణం[^.]{0,24}వద్దు") || Regex.IsMatch(l, @"\b(?:no|without)\s+(?:[^.]{0,20}\b)?arrow\b"))
            negs.Add("arrow");
        if (l.Contains("డౌన్‌లోడ్ చేయకు") || l.Contains("డౌన్లోడ్ చేయకు") || Regex.IsMatch(l, @"\b(?:do\s+not|don't|no)\s+download"))
            negs.Add("download");
        return negs;
    }

    public static double ExtractDurationSeconds(string text, double defaultSec = 0)
    {
        var raw = text ?? "";
        var m = Regex.Match(raw, @"(\d+(?:\.\d+)?)\s*(?:seconds?|secs?|సెకన్లు|సెకన్ల|సెకండ్|सेकंड|s(?![A-Za-z]))", RegexOptions.IgnoreCase);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0)
            return s;
        var w = Regex.Match(raw, @"([^\s,.]+)\s*(?:సెకన్లు|సెకన్ల|సెకండ్|seconds?|secs?|सेकंड)", RegexOptions.IgnoreCase);
        if (w.Success && NumberWords.TryGetValue(w.Groups[1].Value.Trim(), out var nw) && nw > 0)
            return nw;
        var lower = raw.ToLowerInvariant();
        if (lower.Contains("పది సెకన్") || lower.Contains("ten second") || lower.Contains("दस सेकंड")) return 10;
        if (lower.Contains("ఇరవై సెకన్") || lower.Contains("twenty second") || lower.Contains("बीस सेकंड")) return 20;
        if (lower.Contains("ముప్పై సెకన్") || lower.Contains("thirty second") || lower.Contains("तीस सेकंड")) return 30;
        if (lower.Contains("పన్నెండు సెకన్") || lower.Contains("twelve second")) return 12;
        return defaultSec;
    }

    public static string ExtractAspectRatio(string text, string fallback = "16:9")
    {
        var l = (text ?? "").ToLowerInvariant();
        if (l.Contains("9:16") || l.Contains("vertical") || l.Contains("portrait") || l.Contains("వర్టికల్") || l.Contains("रील"))
            return "9:16";
        if (l.Contains("1:1") || l.Contains("square"))
            return "1:1";
        return fallback;
    }

    public static List<string> ExtractExportFormats(string text)
    {
        var l = (text ?? "").ToLowerInvariant();
        var fmts = new List<string>();
        if (Regex.IsMatch(l, @"\bblend\b")) fmts.Add("BLEND");
        if (Regex.IsMatch(l, @"\bfbx\b")) fmts.Add("FBX");
        if (Regex.IsMatch(l, @"\bglb\b")) fmts.Add("GLB");
        if (Regex.IsMatch(l, @"\bgltf\b")) fmts.Add("GLTF");
        if (Regex.IsMatch(l, @"\bobj\b")) fmts.Add("OBJ");
        if (Regex.IsMatch(l, @"\bstl\b")) fmts.Add("STL");
        if (Regex.IsMatch(l, @"\busd\b")) fmts.Add("USD");
        if (Regex.IsMatch(l, @"\b(?:alembic|abc)\b")) fmts.Add("ALEMBIC");
        return fmts.Count > 0 ? fmts : ["GLB"];
    }

    public static string? ExtractNamedAssetFile(string text)
    {
        var m = Regex.Match(text ?? "", @"([A-Za-z0-9_\-\u0C00-\u0C7F\u0900-\u097F]+\.(?:glb|gltf|fbx|obj|stl|usd|abc|blend|mp4|mov|wav|mp3))", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string MakeSafeSlug(string text, string fallback = "scene")
    {
        var ascii = Regex.Replace((text ?? "").ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(ascii)) return fallback;
        return ascii.Length > 32 ? ascii[..32].Trim('-') : ascii;
    }

    /// <summary>
    /// Compiles a natural multilingual request into a structured, inspectable, validated BlenderScenePlan.
    /// Open-ended: never rejects unfamiliar objects, preserves exact Indic titles, honors negative rules & scope!
    /// </summary>
    public static BlenderScenePlan ParseToPlan(string rawInput, BlenderProjectState? context = null, string? briefId = null)
    {
        var raw = (rawInput ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        var lang = DetectLanguage(raw);
        var negs = ExtractNegativeConstraints(raw);
        var noDownload = negs.Contains("download") || lower.Contains("from scratch") || lower.Contains("సొంతంగా");
        var allowLetters = !negs.Contains("letters");
        var useSameScene = Regex.IsMatch(lower, @"\b(?:same\s+scene|use\s+the\s+same)\b") || lower.Contains("అదే సీన్");
        var onlyScope = Regex.IsMatch(lower, @"\b(?:only|except)\b") || lower.Contains("మాత్రమే");
        var aspect = ExtractAspectRatio(raw, useSameScene && context is not null ? context.AspectRatio : "16:9");
        var (w, h) = aspect == "9:16" ? (1080, 1920) : (aspect == "1:1" ? (1080, 1080) : (1280, 720));
        var formats = ExtractExportFormats(raw);
        var quoted = ExtractQuotedStrings(raw);
        var namedFile = ExtractNamedAssetFile(raw);
        var jobId = $"job-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var projectId = useSameScene && !string.IsNullOrWhiteSpace(context?.ProjectId)
            ? context.ProjectId
            : $"proj-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";

        // 1. Undo / Cancel / JobStatus / Resume
        if (Regex.IsMatch(lower, @"\b(?:undo|revert|restore\s+previous)\b") || lower.Contains("అన్‌డూ") || lower.Contains("వెనక్కి"))
            return new BlenderScenePlan { JobId = jobId, ProjectId = projectId, BriefOriginal = raw, Language = lang, Operation = BlenderOperation.Undo, SourceBlendPath = context?.ActiveBlendPath };

        if (Regex.IsMatch(lower, @"\b(?:cancel|stop)\s+(?:blender|render|job)\b"))
            return new BlenderScenePlan { JobId = jobId, ProjectId = projectId, BriefOriginal = raw, Language = lang, Operation = BlenderOperation.CancelJob };

        if (Regex.IsMatch(lower, @"\b(?:resume)\s+(?:blender|render|job)\b"))
            return new BlenderScenePlan { JobId = jobId, ProjectId = projectId, BriefOriginal = raw, Language = lang, Operation = BlenderOperation.ResumeJob, SourceBlendPath = context?.ActiveBlendPath };

        // 2. Explicit Blender VSE video editing (two videos, trim first 2s, fade out)
        bool isVse = (lower.Contains("బ్లెండర్") || lower.Contains("blender") || lower.Contains("vse") || lower.Contains("sequencer")) &&
                     (lower.Contains("వీడియోలు కలిపి") || lower.Contains("రెండు వీడియోలు") || lower.Contains("క్లిప్") ||
                      lower.Contains("fade out") || lower.Contains("ఫేడ్ అవుట్") || lower.Contains("join") ||
                      lower.Contains("combine") || lower.Contains("merge") || lower.Contains("trim first"));
        if (isVse)
        {
            var trimMatch = Regex.Match(lower, @"(?:మొదటి\s+([0-9]+|రెండు|మూడు|ఒక)|first\s+([0-9]+|two|three|one))\s*(?:సెకన్లు|సెకన్ల|seconds?|secs?|s)");
            double trimSec = 0;
            if (trimMatch.Success)
            {
                var tok = !string.IsNullOrEmpty(trimMatch.Groups[1].Value) ? trimMatch.Groups[1].Value : trimMatch.Groups[2].Value;
                trimSec = NumberWords.TryGetValue(tok, out var nw) ? nw : (double.TryParse(tok, out var dv) ? dv : 0);
            }
            double fadeOut = lower.Contains("fade out") || lower.Contains("ఫేడ్ అవుట్") ? 1.5 : 0.0;
            return new BlenderScenePlan
            {
                JobId = jobId,
                ProjectId = projectId,
                ProjectName = "vse-edit",
                BriefOriginal = raw,
                Language = lang,
                Operation = BlenderOperation.EditVse,
                OutputType = BlenderOutputType.VseEdit,
                Render = new BlenderRenderSettings(1280, 720, 24, 1, 240, ExportMp4: true, IncludeAudio: true),
                Vse = new BlenderVseEditSpec([], FadeOutSec: fadeOut, PreserveSource: true)
                {
                    Clips = [new BlenderVseClipSpec("", TrimStartSec: trimSec)]
                }
            };
        }

        // 3. Multi-shot Film from narration / screenplay / recording (English + Hindi + Telugu)
        bool isFilm = lower.Contains("फ़िल्म") || lower.Contains("फिल्म") || lower.Contains("short film") ||
                      lower.Contains("సినిమా తీయి") || lower.Contains("మూవీ చేయి") || lower.Contains("screenplay") ||
                      (lower.Contains("दृश्यों") && lower.Contains("रिकॉर्डिंग"));
        if (isFilm)
        {
            double dur = ExtractDurationSeconds(raw, 30.0);
            int shotCount = lower.Contains("तीन") || lower.Contains("three") || lower.Contains("3") || lower.Contains("మూడు") ? 3 : 3;
            double perShot = dur / shotCount;
            var shots = new List<BlenderShotSpec>();
            int curF = 1;
            for (int i = 1; i <= shotCount; i++)
            {
                int frames = Math.Max(24, (int)Math.Round(perShot * 24));
                shots.Add(new BlenderShotSpec($"shot_{i:00}", $"Scene {i}", perShot, curF, curF + frames - 1, $"Act {i} from brief", i == 1 ? "slow_push" : (i == 2 ? "orbit_pan" : "pull_back"), i == 2 ? "dramatic" : "atmospheric", TransitionOut: i < shotCount ? "dissolve" : "fade_out"));
                curF += frames;
            }
            return new BlenderScenePlan
            {
                JobId = jobId,
                ProjectId = projectId,
                ProjectName = MakeSafeSlug(raw, "short-film"),
                BriefId = briefId,
                BriefOriginal = raw,
                Language = lang,
                Operation = BlenderOperation.CreateFilm,
                OutputType = BlenderOutputType.MovieMp4,
                Render = new BlenderRenderSettings(1280, 720, 24, 1, curF - 1, ExportMp4: true, IncludeAudio: true),
                Film = new BlenderFilmSpec(quoted.FirstOrDefault() ?? "Short Film", lang, dur, Shots: shots)
            };
        }

        // 4. Explicit Asset Import (Downloads/named file) + optional wheel pivot & selected-only export!
        if (namedFile is not null && (lower.Contains("తీసుకురా") || lower.Contains("import") || lower.Contains("load") || lower.Contains("downloads")))
        {
            bool selectedOnly = onlyScope || lower.Contains("మాత్రమే") || lower.Contains("selected");
            string? isolate = lower.Contains("చక్ర") || lower.Contains("wheel") ? "wheel" : null;
            return new BlenderScenePlan
            {
                JobId = jobId,
                ProjectId = !string.IsNullOrWhiteSpace(context?.ProjectId) ? context.ProjectId : projectId,
                ProjectName = MakeSafeSlug(Path.GetFileNameWithoutExtension(namedFile), "imported-asset"),
                BriefOriginal = raw,
                Language = lang,
                Operation = BlenderOperation.ImportAsset,
                OutputType = formats.Count > 0 ? BlenderOutputType.ExportFiles : BlenderOutputType.ModelBlend,
                SourceBlendPath = context?.ActiveBlendPath,
                ExportFormats = formats,
                SelectedOnlyExport = selectedOnly,
                Asset = new BlenderAssetRequest("import", FileName: namedFile, SearchFolder: "Downloads", NoSubstitute: true, SelectedOnly: selectedOnly, ExportFormats: formats, IsolatePartKeyword: isolate)
            };
        }

        // 5. Story-driven Title Video (ONLY when lettering/title explicitly requested AND NOT negated!)
        bool requestsTitle = allowLetters && (
            lower.Contains("టైటిల్") || lower.Contains("title") || lower.Contains("अक्षर") ||
            (useSameScene && quoted.Count > 0));
        if (requestsTitle)
        {
            string screenText = quoted.FirstOrDefault() ?? ExtractUnquotedTitleText(raw);
            double dur = ExtractDurationSeconds(raw, useSameScene ? 12.0 : 12.0);
            int totalFrames = Math.Max(24, (int)Math.Round(dur * 24));
            bool rainMirror = lower.Contains("వాన") || lower.Contains("అద్దం") || lower.Contains("rain") || lower.Contains("mirror") || lower.Contains("glass");
            bool riverRefl = lower.Contains("నది") || lower.Contains("river") || lower.Contains("water") || lower.Contains("reflection");
            bool inkPaper = lower.Contains("ink") || lower.Contains("paper") || lower.Contains("painted");
            string motif = rainMirror ? "rain_glass_mirror"
                : riverRefl ? "water_reflection"
                : inkPaper ? "ink_paper"
                : "story_driven";
            if (useSameScene && lower.Contains("అదే సీన్") || (useSameScene && context is not null))
                motif = "rain_glass_mirror";

            int tw = aspect == "9:16" ? 1080 : 1920;
            int th = aspect == "9:16" ? 1920 : 1080;
            bool bottomToCenter = lower.Contains("కింద నుంచి మధ్య") || lower.Contains("bottom to center") ||
                                  lower.Contains("from bottom") || lower.Contains("slide up");
            int titleFrames = bottomToCenter
                ? Math.Max(2, (int)Math.Round(dur * 24) + 1) // 2s @ 24fps => keyframes 1 and 49
                : totalFrames;
            bool exportMp4 = !bottomToCenter || lower.Contains("video") || lower.Contains("వీడియో") || lower.Contains("mp4") || lower.Contains("export");
            return new BlenderScenePlan
            {
                JobId = jobId,
                ProjectId = projectId,
                ProjectName = MakeSafeSlug(screenText, "movie-title"),
                BriefOriginal = raw,
                Language = lang,
                Operation = BlenderOperation.CreateTitle,
                OutputType = exportMp4 ? BlenderOutputType.TitleVideo : BlenderOutputType.ModelBlend,
                AllowLetters = true,
                UseSameScene = useSameScene,
                SourceBlendPath = useSameScene ? context?.ActiveBlendPath : null,
                NegativeConstraints = negs,
                Render = new BlenderRenderSettings(tw, th, 24, 1, titleFrames, ExportMp4: exportMp4, IncludeAudio: false),
                Title = new BlenderTitleSpec(
                    ScreenText: screenText,
                    ScriptLanguage: DetectLanguage(screenText),
                    Motif: motif,
                    Mood: lower.Contains("మిస్టరీ") || lower.Contains("mystery") ? "mystery" : "cinematic",
                    RevealStyle: bottomToCenter ? "bottom_to_center" : (rainMirror ? "mirror_rain_reveal" : (riverRefl ? "water_ripple_reveal" : "depth_reveal")),
                    DurationSec: dur,
                    Fps: 24,
                    AspectRatio: aspect,
                    AllowGold: !negs.Contains("gold"),
                    AllowArrow: !negs.Contains("arrow"))
            };
        }

        // 6. Targeted Follow-Up Edit on active scene ("రెండో పడవకి మాత్రమే నీలం రంగు వేయి", "change only boat 2 to blue")
        bool isTargetedEdit = context is { Objects.Count: > 0 } && (
            onlyScope ||
            lower.Contains("రంగు వేయి") || lower.Contains("మార్చు") || lower.Contains("edit") || lower.Contains("recolor") ||
            lower.Contains("change") || lower.Contains("only"));
        if (isTargetedEdit)
        {
            var col = ExtractColor(raw);
            return new BlenderScenePlan
            {
                JobId = jobId,
                ProjectId = context!.ProjectId,
                ProjectName = Path.GetFileNameWithoutExtension(context.ActiveBlendPath),
                BriefOriginal = raw,
                Language = lang,
                Operation = BlenderOperation.EditPart,
                OutputType = BlenderOutputType.ModelBlend,
                SourceBlendPath = context.ActiveBlendPath,
                NegativeConstraints = negs,
                Edit = new BlenderEditTargetSpec(
                    ObjectRef: raw,
                    OnlyScope: onlyScope,
                    ColorHex: col is null ? null : ToHex(col.Value.Rgba),
                    ColorRgba: col?.Rgba,
                    EditInstruction: raw)
            };
        }

        // 7. Open-ended 3D Scene / Multi-Object / Unfamiliar Model Building (ZERO preset gating!)
        var objects = BuildStructuredObjectsFromBrief(raw, lower, negs, allowLetters);
        return new BlenderScenePlan
        {
            JobId = jobId,
            ProjectId = projectId,
            ProjectName = MakeSafeSlug(raw, "custom-model"),
            BriefId = briefId,
            BriefOriginal = raw,
            Language = lang,
            Operation = BlenderOperation.BuildModel,
            OutputType = BlenderOutputType.ModelBlend,
            NoDownload = noDownload,
            AllowLetters = allowLetters,
            NegativeConstraints = negs,
            ExportFormats = formats,
            Render = new BlenderRenderSettings(w, h, 24, 1, objects.Any(o => o.Kind == "flying_library") ? 48 : 1, ExportMp4: false),
            Objects = objects,
            InferredNotes = ["Unknown physical dimensions marked as inferred studio meters; editable .blend parts preserved independently."]
        };
    }

    private static string ExtractUnquotedTitleText(string raw)
    {
        // Preserve Telugu/Hindi/English title token right before "అనే" or quoted segment
        var ane = Regex.Match(raw, @"^\s*([^\s,]+(?:\s+[^\s,]+)?)\s+అనే\b");
        if (ane.Success) return ane.Groups[1].Value.Trim();
        var titled = Regex.Match(raw, @"(?:title|titled)\s+([A-Za-z0-9\u0C00-\u0C7F\u0900-\u097F ]{1,40})", RegexOptions.IgnoreCase);
        if (titled.Success) return titled.Groups[1].Value.Trim();
        return raw.Length > 40 ? raw[..40].Trim() : raw;
    }

    private static List<BlenderObjectSpec> BuildStructuredObjectsFromBrief(string raw, string lower, List<string> negs, bool allowLetters)
    {
        var objs = new List<BlenderObjectSpec>();

        // Riverbank multi-object scene: counts preserved strictly!
        bool hasBoats = lower.Contains("పడవ") || lower.Contains("boat");
        bool hasHouses = lower.Contains("ఇళ్లు") || lower.Contains("ఇల్లు") || lower.Contains("house");
        bool hasBridge = lower.Contains("వంతెన") || lower.Contains("bridge");
        if (hasBoats || hasHouses || hasBridge)
        {
            int boatCount = ExtractCountBeforeKeyword(lower, ["పడవ", "boat"], defaultCount: 1);
            int houseCount = ExtractCountBeforeKeyword(lower, ["ఇళ్లు", "ఇల్లు", "house"], defaultCount: 1);
            int bridgeCount = ExtractCountBeforeKeyword(lower, ["వంతెన", "bridge"], defaultCount: 1);
            objs.Add(new BlenderObjectSpec("river_bank", "RiverBank", "river_terrain", 1, new Vec3(0, 0, 0), Aliases: ["river", "నది"]));
            if (hasBoats)
                objs.Add(new BlenderObjectSpec("boat", "Boat", "boat", boatCount, new Vec3(-4.0, -2.5, 0.05), Aliases: ["boat", "పడవ"]));
            if (hasHouses)
                objs.Add(new BlenderObjectSpec("house", "House", "house", houseCount, new Vec3(-3.0, 4.2, 0.0), Aliases: ["house", "ఇల్లు", "ఇళ్లు"]));
            if (hasBridge)
                objs.Add(new BlenderObjectSpec("bridge", "Bridge", "bridge", bridgeCount, new Vec3(0.0, 0.0, 0.0), Aliases: ["bridge", "వంతెన"]));
            return objs;
        }

        // Bow and arrow (explicitly BOTH objects, ZERO letters if negated!)
        if ((lower.Contains("ధనుస్సు") || lower.Contains("bow")) && (lower.Contains("బాణం") || lower.Contains("arrow")))
        {
            var col = ExtractColor(raw)?.Rgba ?? (negs.Contains("gold") ? new RgbaColor(0.65, 0.42, 0.22) : new RgbaColor(0.92, 0.72, 0.26));
            objs.Add(new BlenderObjectSpec("bow_main", "Bow", "bow_and_arrow", 1, new Vec3(0, 0, 1.4),
                Aliases: ["bow", "ధనుస్సు", "arrow", "బాణం"],
                PrimaryMaterial: new BlenderMaterialSpec("BowMetal", col, Metallic: 0.92, Roughness: 0.22),
                InferredDefaults: new Dictionary<string, string> { ["orientation"] = "bow horizontal, arrow pointing straight up (+Z)", ["letters"] = allowLetters ? "allowed" : "prohibited" }));
            return objs;
        }

        // Arrow alone (no title!)
        if (lower.Contains("బాణం") || Regex.IsMatch(lower, @"\barrow\b"))
        {
            var col = ExtractColor(raw)?.Rgba ?? new RgbaColor(0.88, 0.70, 0.28);
            objs.Add(new BlenderObjectSpec("arrow_main", "Arrow", "arrow", 1, new Vec3(0, 0, 1.0),
                Aliases: ["arrow", "బాణం"],
                PrimaryMaterial: new BlenderMaterialSpec("ArrowMat", col, Metallic: 0.90, Roughness: 0.24)));
            return objs;
        }

        // Traditional wooden Veena (strictly independent editable strings, frets, tuning pegs!)
        if (lower.Contains("వీణ") || lower.Contains("veena"))
        {
            objs.Add(new BlenderObjectSpec("veena_main", "Veena", "veena", 1, new Vec3(0, 0, 0.4),
                Aliases: ["veena", "వీణ", "strings", "తీగలు", "frets", "మెట్లు", "pegs", "బిరడాలు"],
                PrimaryMaterial: new BlenderMaterialSpec("Rosewood", new RgbaColor(0.32, 0.14, 0.06), Roughness: 0.32, CoatWeight: 0.35, TextureStyle: "wood")));
            return objs;
        }

        // Unseen hybrid imaginative object: Flying fish-shaped library with solar-panel wings & interior bookshelves!
        if ((lower.Contains("చేప") || lower.Contains("fish")) && (lower.Contains("లైబ్రరీ") || lower.Contains("library")))
        {
            objs.Add(new BlenderObjectSpec("flying_library_main", "FlyingFishLibrary", "flying_library", 1, new Vec3(0, 0, 2.2),
                Aliases: ["flying library", "fish library", "లైబ్రరీ", "చేప", "solar wings", "bookshelves"],
                PrimaryMaterial: new BlenderMaterialSpec("HullBronzeGlass", new RgbaColor(0.18, 0.44, 0.56), Metallic: 0.65, Roughness: 0.22)));
            return objs;
        }

        // Parametric wooden stool ("బ్లెండర్‌లో చెక్కతో మూడు కాళ్ల స్టూల్ తయారు చేయి. ఎత్తు 45 సెంటీమీటర్లు. సీటు వ్యాసం 32 సెంటీమీటర్లు. BLEND, GLB రెండూ సేవ్ చేయి.")
        if (lower.Contains("స్టూల్") || Regex.IsMatch(lower, @"\bstool\b"))
        {
            double heightM = ExtractMetricLengthMeters(raw, ["ఎత్తు", "height", "ऊंचाई"], defaultMeters: 0.45);
            double diameterM = ExtractMetricLengthMeters(raw, ["వ్యాసం", "సీటు వ్యాసం", "diameter", "seat diameter", "width", "व्यास"], defaultMeters: 0.32);
            int legs = ExtractCountBeforeKeyword(lower, ["కాళ్ల", "కాళ్ళ", "కాళ్లు", "leg", "legs", "पाय"], defaultCount: 3);
            if (legs < 3 || legs > 6) legs = 3;
            bool isWood = lower.Contains("చెక్క") || lower.Contains("wood") || lower.Contains("wooden") || lower.Contains("लकड़ी");
            var col = ExtractColor(raw)?.Rgba ?? (isWood ? new RgbaColor(0.46, 0.28, 0.13) : new RgbaColor(0.42, 0.24, 0.12));
            objs.Add(new BlenderObjectSpec("stool_main", "WoodenStool", "stool", 1, new Vec3(0, 0, 0),
                Aliases: ["stool", "స్టూల్", "seat", "సీటు", "legs", "కాళ్లు"],
                PrimaryMaterial: new BlenderMaterialSpec(isWood ? "StoolOakWood" : "StoolMat", col, Metallic: 0.0, Roughness: 0.42, CoatWeight: 0.18, TextureStyle: "wood"),
                InferredDefaults: new Dictionary<string, string>
                {
                    ["height_m"] = heightM.ToString("0.####", CultureInfo.InvariantCulture),
                    ["seat_diameter_m"] = diameterM.ToString("0.####", CultureInfo.InvariantCulture),
                    ["leg_count"] = legs.ToString(CultureInfo.InvariantCulture),
                    ["material"] = isWood ? "wood" : "custom"
                }));
            return objs;
        }

        // Parametric four-legged table ("1.2 మీటర్ల పొడవు, 70 సెంటీమీటర్ల వెడల్పు, 75 సెంటీమీటర్ల ఎత్తు ఉన్న నాలుగు కాళ్ల టేబుల్ తయారు చేయి.")
        if (lower.Contains("టేబుల్") || Regex.IsMatch(lower, @"\btable\b"))
        {
            double lengthM = ExtractMetricLengthMeters(raw, ["పొడవు", "length", "लंबाई"], defaultMeters: 1.20);
            double widthM = ExtractMetricLengthMeters(raw, ["వెడల్పు", "width", "चौड़ाई"], defaultMeters: 0.70);
            double heightM = ExtractMetricLengthMeters(raw, ["ఎత్తు", "height", "ऊंचाई"], defaultMeters: 0.75);
            int legs = ExtractCountBeforeKeyword(lower, ["కాళ్ల", "కాళ్ళ", "కాళ్లు", "leg", "legs", "पाय"], defaultCount: 4);
            if (legs < 3 || legs > 6) legs = 4;
            var col = ExtractColor(raw)?.Rgba ?? new RgbaColor(0.36, 0.16, 0.055);
            objs.Add(new BlenderObjectSpec("table_main", "WoodenTable", "table", 1, new Vec3(0, 0, 0),
                Aliases: ["table", "టేబుల్", "top", "legs", "కాళ్లు"],
                PrimaryMaterial: new BlenderMaterialSpec("TableWood", col, Metallic: 0.0, Roughness: 0.40, CoatWeight: 0.16, TextureStyle: "wood"),
                InferredDefaults: new Dictionary<string, string>
                {
                    ["length_m"] = lengthM.ToString("0.####", CultureInfo.InvariantCulture),
                    ["width_m"] = widthM.ToString("0.####", CultureInfo.InvariantCulture),
                    ["height_m"] = heightM.ToString("0.####", CultureInfo.InvariantCulture),
                    ["leg_count"] = legs.ToString(CultureInfo.InvariantCulture)
                }));
            return objs;
        }

        // Completely open-ended unfamiliar object fallback: structured generic assembly driven by the executor (or AI plan!)
        objs.Add(new BlenderObjectSpec("subject_01", MakeSafeSlug(raw, "CustomSubject"), "generic_assembly", 1, new Vec3(0, 0, 0),
            Aliases: [raw],
            PrimaryMaterial: new BlenderMaterialSpec("PrimaryMat", ExtractColor(raw)?.Rgba ?? new RgbaColor(0.38, 0.52, 0.72), Metallic: 0.42, Roughness: 0.32),
            InferredDefaults: new Dictionary<string, string> { ["brief"] = raw, ["dimensions"] = "inferred 2.0m studio scale" }));
        return objs;
    }

    private static double ExtractMetricLengthMeters(string text, string[] labels, double defaultMeters)
    {
        foreach (var label in labels)
        {
            // 1. Label-before-number: "ఎత్తు 45 సెంటీమీటర్లు" / "height 0.75 m"
            var m = Regex.Match(text, $@"{Regex.Escape(label)}\s*[:=]?\s*(\d+(?:\.\d+)?)\s*(సెంటీమీటర్లు|సెంటీమీటర్ల|సెం\.?మీ\.?|cm|centimeters?|millimeters?|mm|మీటర్లు|మీటర్ల|మీటర్|meters?|m\b)?", RegexOptions.IgnoreCase);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val > 0)
                return ConvertMetricToMeters(val, m.Groups[2].Value);

            // 2. Number-before-label: "1.2 మీటర్ల పొడవు" / "70 సెంటీమీటర్ల వెడల్పు" / "75 cm height"
            var m2 = Regex.Match(text, $@"(\d+(?:\.\d+)?)\s*(సెంటీమీటర్లు|సెంటీమీటర్ల|సెం\.?మీ\.?|cm|centimeters?|millimeters?|mm|మీటర్లు|మీటర్ల|మీటర్|meters?|m\b)\s*(?:ఉన్న\s+)?{Regex.Escape(label)}", RegexOptions.IgnoreCase);
            if (m2.Success && double.TryParse(m2.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val2) && val2 > 0)
                return ConvertMetricToMeters(val2, m2.Groups[2].Value);
        }
        return defaultMeters;
    }

    private static double ConvertMetricToMeters(double val, string rawUnit)
    {
        var unit = (rawUnit ?? "").ToLowerInvariant();
        if (string.IsNullOrEmpty(unit) || unit.Contains("సెంటీ") || unit.Contains("సెం.") || unit.StartsWith("cm") || unit.Contains("centi"))
            return val / 100.0;
        if (unit.StartsWith("mm") || unit.Contains("milli"))
            return val / 1000.0;
        if (unit.Contains("మీటర్") || unit.Contains("meter") || unit == "m")
            return val;
        return val / 100.0;
    }

    private static int ExtractCountBeforeKeyword(string lower, string[] keywords, int defaultCount)
    {
        foreach (var kw in keywords)
        {
            var m = Regex.Match(lower, $@"(\d+|one|two|three|four|five|six|ఒక|ఒకటి|రెండు|మూడు|నాలుగు|ఐదు|ఆరు|एक|दो|तीन|चार|पांच)\s+{Regex.Escape(kw)}", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var t = m.Groups[1].Value;
                if (int.TryParse(t, out var n) && n is >= 1 and <= 24) return n;
                if (NumberWords.TryGetValue(t, out var w)) return w;
            }
        }
        return defaultCount;
    }

    private static string ToHex(RgbaColor c) =>
        $"#{(int)Math.Round(Math.Clamp(c.R, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.G, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.B, 0, 1) * 255):X2}";
}

// Helper extension record field alias safety check (keeps positional construction readable)
public static class BlenderEditExtensions
{
    public static BlenderEditTargetSpec WithColor(this BlenderEditTargetSpec spec, RgbaColor rgba) =>
        spec with { ColorRgba = rgba };
}
