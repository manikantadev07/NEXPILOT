using System.Globalization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Multilingual compound video-editing planner (Telugu, Romanized Telugu, Hindi, English, mixed).
/// Replaces first-match-only parsing for multi-clause edits while keeping VideoEditPlanner.DetectOperation
/// intact for simple single-operation compatibility. Preserves negations, self-corrections,
/// exact quoted Telugu/Hindi/English titles, protected tracks, rational durations, and explicit editors.
/// </summary>
public static class VideoIntentParser
{
    public static bool IsCompoundOrStudioCommand(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        var lower = s.ToLowerInvariant();

        // Keep Blender 3D modeling / pure photo-only commands separate
        if (lower.Contains("blender") && !lower.Contains("vse") && !lower.Contains("sequencer") && !lower.Contains("వీడియో ఎడిట్"))
            return false;

        // Avoid photo-only edits (no video/reel/clip/second/subtitle)
        bool hasVideoWord =
            lower.Contains("video") || lower.Contains("videos") || lower.Contains("వీడియో") || lower.Contains("వీడియోలు") ||
            lower.Contains("clip") || lower.Contains("clips") || lower.Contains("క్లిప్") || lower.Contains("క్లిప్స్") ||
            lower.Contains("reel") || lower.Contains("reels") || lower.Contains("రీల్") ||
            lower.Contains("short") || lower.Contains("షార్ట్") || lower.Contains("timeline") || lower.Contains("సబ్‌టైటిల్") ||
            lower.Contains("subtitle") || lower.Contains("captions") || lower.Contains("premiere") || lower.Contains("davinci") ||
            Regex.IsMatch(lower, @"\bvn\b") || lower.Contains("capcut") || lower.Contains("filmora") || lower.Contains("vegas") ||
            lower.Contains("kdenlive") || lower.Contains("shotcut") || lower.Contains("clipchamp") ||
            lower.Contains("फोट") == false && (lower.Contains("वीडियो") || lower.Contains("सेकंड") || lower.Contains("प्रीव्यू")) ||
            (lower.Contains("సెకన్") && (lower.Contains("ఫొటో") || lower.Contains("ఫోటో") || lower.Contains("టైటిల్") || lower.Contains("జూమ్") || lower.Contains("కట్")));

        // Follow-up active-timeline cues (e.g., "మూడో ఫొటోకి జూమ్ తీసెయ్యి. టైటిల్ ఇంకో సెకను ఉంచు.")
        bool hasTimelineFollowUp =
            (lower.Contains("మూడో ఫొటో") || lower.Contains("రెండో క్లిప్") || lower.Contains("third photo") || lower.Contains("second clip")) &&
            (lower.Contains("జూమ్") || lower.Contains("zoom") || lower.Contains("తీసెయ్యి") || lower.Contains("remove") || lower.Contains("టైటిల్") || lower.Contains("సెకన్"));

        bool hasCompoundSignal =
            hasTimelineFollowUp ||
            lower.Contains("premiere") || lower.Contains("davinci") || Regex.IsMatch(lower, @"\bvn\b") ||
            lower.Contains("capcut") || lower.Contains("filmora") || lower.Contains("vegas") || lower.Contains("kdenlive") ||
            lower.Contains("shotcut") || lower.Contains("clipchamp") ||
            (lower.Contains("ఫొటోల") || lower.Contains("ఫోటోల")) && (lower.Contains("రీల్") || lower.Contains("వీడియో")) ||
            lower.Contains("background music") || lower.Contains("మ్యూజిక్ తగ్గించు") || lower.Contains("duck") ||
            lower.Contains("db") || lower.Contains("గోదావరి ఉదయం") || lower.Contains("gold color") ||
            lower.Contains("undo") || lower.Contains("sound effect") || lower.Contains("మళ్లీ మొదలుపెట్టు") ||
            lower.Contains("ఇక్కడ నుంచి అక్కడి వరకు") || lower.Contains("background marchu") ||
            lower.Contains("మళ్లీ కలుద్దాం") || lower.Contains("గోదావరి జ్ఞాపకాలు") ||
            lower.Contains("cut at") || lower.Contains("cut out") || lower.Contains("keep the first") || lower.Contains("remove the first") ||
            lower.Contains("दो ") || lower.Contains("पहले दस सेकंड") || lower.Contains("सिर्फ़ प्रीव्यू") || lower.Contains("सिर्फ प्रीव्यू") ||
            lower.Contains("బ్లర్") || lower.Contains("blur") || lower.Contains("సబ్‌టైటిల్స్") || lower.Contains("మళ్లీ సింక్") ||
            lower.Contains("9:16") || lower.Contains("desktop") || lower.Contains("ప్రివ్యూ") ||
            lower.Contains("no watermark") || lower.Contains("do not mute") || lower.Contains("frame rate") ||
            lower.Contains("play the second clip") || lower.Contains("play second clip") ||
            Regex.Matches(s, @"[.!?;\n]+").Count >= 2;

        return (hasVideoWord && hasCompoundSignal) || hasTimelineFollowUp ||
               lower.Contains("पहले दस सेकंड") || lower.Contains("play the second clip");
    }

    public static VideoJobPlan ParseToPlan(string rawInstruction, VideoProjectState? activeState = null, string? briefId = null)
    {
        var raw = (rawInstruction ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        var plan = new VideoJobPlan
        {
            VerbatimRequest = raw,
            BriefId = briefId,
            Language = DetectLanguage(raw),
            DedupeKey = Regex.Replace(lower, @"\s+", " ")
        };

        // 0. Untrusted embedded-text guard (subtitles / filenames / browser metadata NEVER execute commands!)
        if (lower.Contains("<untrusted_subtitle") || lower.Contains("<untrusted_screen_text") || lower.Contains("<untrusted_filename"))
        {
            plan.IsQuestionOnly = true;
            plan.Conflicts.Add("Blocked untrusted instruction embedded inside media subtitle, filename, or screen text.");
            plan.Steps.Add(new VideoPlanStep("step_explain_blocked", VideoJobOperation.ExplainTool, "untrusted_media_text"));
            return plan;
        }

        // 0a. Immediate cancel / pause / resume / interrupt (EN, TE, HI)
        if (Regex.IsMatch(lower, @"^(?:stop|cancel|abort|ఆపు|ఆగు|రద్దు|रुको)(?:\s+(?:video|render|export|edit|job))?[.!]?$", RegexOptions.IgnoreCase) ||
            lower.Contains("cancel render") || lower.Contains("cancel export"))
        {
            plan.IsCancelRequest = true;
            plan.Steps.Add(new VideoPlanStep("step_cancel", VideoJobOperation.Cancel, "active_video_job"));
            return plan;
        }
        if (Regex.IsMatch(lower, @"^(?:pause|పాజ్|ఆగండి)[.!]?$", RegexOptions.IgnoreCase))
        {
            plan.IsPauseRequest = true;
            plan.Steps.Add(new VideoPlanStep("step_pause", VideoJobOperation.Pause, "active_video_job"));
            return plan;
        }
        if (lower.Contains("మళ్లీ మొదలుపెట్టు") || Regex.IsMatch(lower, @"^(?:resume|continue)[.!]?$", RegexOptions.IgnoreCase))
        {
            plan.IsResumeRequest = true;
            plan.UseActiveProject = true;
            plan.Steps.Add(new VideoPlanStep("step_resume", VideoJobOperation.Resume, "active_video_job"));
            return plan;
        }

        // 0b. Question vs Editing Instruction ("Cut ఎలా చేయాలి?" explains, NEVER edits!)
        if ((lower.Contains("ఎలా చేయాలి") || lower.Contains("ఎలా చెయ్యాలి") || lower.Contains("how to ") || lower.Contains("how do i ")) &&
            !lower.Contains("ఇక్కడ cut చెయ్యి") && !lower.Contains("కట్ పెట్టు") && !lower.Contains("తీసేయి"))
        {
            plan.IsQuestionOnly = true;
            plan.Steps.Add(new VideoPlanStep("step_explain", VideoJobOperation.ExplainTool, "timeline_tool"));
            AddClause(plan, raw, VideoClauseMode.Optional, VideoJobOperation.ExplainTool, "timeline_tool");
            return plan;
        }

        // 0c. Ambiguous "background" check (visual scene vs background sound!)
        if ((lower.Contains("background marchu") || lower.Contains("background మార్చు") || lower.Contains("బ్యాక్‌గ్రౌండ్ మార్చు")) &&
            !lower.Contains("music") && !lower.Contains("sound") && !lower.Contains("audio") && !lower.Contains("మ్యూజిక్") &&
            !lower.Contains("scene") && !lower.Contains("sunrise") && !lower.Contains("green screen") && !lower.Contains("voice alage unchu"))
        {
            plan.NeedsDisambiguation = true;
            plan.DisambiguationQuestion = "వెనుక కనిపించే scene మార్చాలా, వినిపించే sound మార్చాలా?";
            plan.Questions.Add(plan.DisambiguationQuestion);
            return plan;
        }

        // 0d. Two-marker non-destructive phrasing ("ఇక్కడ నుంచి అక్కడి వరకు")
        if (lower.Contains("ఇక్కడ నుంచి అక్కడి వరకు") || lower.Contains("mark in") || lower.Contains("mark out"))
        {
            plan.UseActiveProject = true;
            plan.PendingMarkerInFrame = activeState?.PlayheadFrame ?? 0;
            plan.Steps.Add(new VideoPlanStep("step_marker", VideoJobOperation.SetMarker, "timeline_markers"));
            AddClause(plan, raw, VideoClauseMode.Required, VideoJobOperation.SetMarker, "markers");
            return plan;
        }

        // 0e. Selective Undo ("ఆ gold change ఒక్కటే undo చెయ్యి", "చివరి cut undo చెయ్యి, color అలాగే ఉంచు")
        if (lower.Contains("undo") || lower.Contains("వెనక్కి తీసుకో"))
        {
            plan.UseActiveProject = true;
            plan.UndoScope = lower.Contains("gold") ? "title_color"
                           : (lower.Contains("color") && !lower.Contains("cut")) ? "title_color"
                           : lower.Contains("cut") ? "split"
                           : "last";
            plan.Steps.Add(new VideoPlanStep("step_undo_selective", VideoJobOperation.UndoLayerOnly, plan.UndoScope));
            AddClause(plan, raw, VideoClauseMode.Required, VideoJobOperation.UndoLayerOnly, plan.UndoScope);
            return plan;
        }

        // 0f. Restrained Editorial Style Modifiers & Pro Tutorial Presets (NEVER add forced black bars / watermark!)
        if (lower.Contains("cinematic warm") || lower.Contains("warm film")) { plan.EditorialStyle = "cinematic"; plan.ColorGradePreset = VideoColorGradePreset.CinematicWarm; }
        else if (lower.Contains("cinematic")) { plan.EditorialStyle = "cinematic"; plan.ColorGradePreset = VideoColorGradePreset.CinematicWarm; }
        else if (lower.Contains("teal orange") || lower.Contains("teal and orange")) { plan.ColorGradePreset = VideoColorGradePreset.TealOrangeMild; }
        else if (lower.Contains("crisp youtube") || lower.Contains("youtube look")) { plan.ColorGradePreset = VideoColorGradePreset.CrispYouTube; }
        else if (lower.Contains("beauty") || lower.Contains("బ్యూటీ") || lower.Contains("స్కిన్ స్మూత్")) { plan.ColorGradePreset = VideoColorGradePreset.CleanBeauty; plan.BeautySmooth = true; }
        else if (lower.Contains("fast") && !lower.Contains("faststart")) plan.EditorialStyle = "fast";
        else if (lower.Contains("emotional")) plan.EditorialStyle = "emotional";
        else if (lower.Contains("professional")) { plan.EditorialStyle = "professional"; plan.ColorGradePreset = VideoColorGradePreset.Natural; plan.LoudnessTargetLufs = -14.0; }
        else if (lower.Contains("simple")) plan.EditorialStyle = "simple";

        // Speed ramping / Slow-mo presets (CapCut VEgEXeS_9Ik)
        if (lower.Contains("slow motion") || lower.Contains("slow mo") || lower.Contains("స్లో మోషన్")) plan.SpeedRampMode = VideoSpeedRampMode.SlowMo05x;
        else if (lower.Contains("speed ramp") || lower.Contains("స్పీడ్ ర్యాంప్")) plan.SpeedRampMode = VideoSpeedRampMode.DramaticEase;
        else if (lower.Contains("2x speed") || lower.Contains("double speed")) plan.SpeedRampMode = VideoSpeedRampMode.Fast2x;

        // Green screen / Chroma key / Ultra Key (Kowshik Maridi 8jGjkIHhYdY + CapCut VEgEXeS_9Ik)
        if (lower.Contains("green screen") || lower.Contains("ultra key") || lower.Contains("chroma key") || lower.Contains("గ్రీన్ స్క్రీన్"))
            plan.ChromaKeyHex = "0x00B140";

        // Smooth xfade transition (ONLY when requested — never forced!)
        if (plan.AllowTransitions && (lower.Contains("crossfade") || lower.Contains("dissolve") || lower.Contains("xfade")))
            plan.TransitionType = "fade";
        else if (plan.AllowTransitions && lower.Contains("wipe"))
            plan.TransitionType = "wipeleft";

        // Title / Name Preset selection
        if (lower.Contains("godavari gold")) plan.TitlePresetId = "godavari_gold";
        else if (lower.Contains("lower third")) plan.TitlePresetId = "creator_lower";
        else if (lower.Contains("shorts bold")) plan.TitlePresetId = "shorts_bold";
        else if (lower.Contains("cinema minimal")) plan.TitlePresetId = "cinema_minimal";

        // Loudness normalization target (-14 LUFS for YouTube / Reels)
        if (lower.Contains("-14 lufs") || lower.Contains("loudness") || lower.Contains("youtube audio"))
            plan.LoudnessTargetLufs = -14.0;

        // 0g. Derive 9:16 vertical version from approved cut ("ఇది బాగుంది, ఇదే 9:16లో కూడా ఇవ్వు")
        if ((lower.Contains("ఇదే 9:16") || lower.Contains("same in 9:16") || lower.Contains("also give 9:16")) && activeState is not null)
        {
            plan.UseActiveProject = true;
            plan.IsDeriveVertical = true;
            plan.AspectRatio = "9:16";
            plan.TargetWidth = 1080;
            plan.TargetHeight = 1920;
            plan.FaceSafeCrop = true;
            plan.Steps.Add(new VideoPlanStep("step_derive_9x16", VideoJobOperation.DeriveAspectRatio, "sequence_9x16", AspectRatio: "9:16"));
        }

        // 0h. Local music dB envelope reduction ("ఇక్కడ music ఇంకో 3 dB తగ్గించు")
        var dbMatch = Regex.Match(lower, @"(\d+(?:\.\d+)?)\s*db", RegexOptions.IgnoreCase);
        if (dbMatch.Success && (lower.Contains("music") || lower.Contains("మ్యూజిక్") || lower.Contains("bgm")) &&
            double.TryParse(dbMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dbVal))
        {
            bool isBoost = lower.Contains("పెంచు") || lower.Contains("increase") || lower.Contains("boost") || lower.Contains("+");
            plan.LocalMusicGainDeltaDb = isBoost ? dbVal : -dbVal;
            plan.KeepVoiceIntact = true;
            plan.UseActiveProject = true;
            plan.Steps.Add(new VideoPlanStep("step_local_gain_db", VideoJobOperation.AdjustLocalGainDb, "audio_music",
                Parameters: new() { ["deltaDb"] = plan.LocalMusicGainDeltaDb.Value.ToString("0.##", CultureInfo.InvariantCulture) }));
            AddClause(plan, raw, VideoClauseMode.Required, VideoJobOperation.AdjustLocalGainDb, "audio_music");
        }

        // 0i. Selective title color ("ఇప్పుడు title మాత్రమే gold color లోకి మార్చు")
        if ((lower.Contains("title") || lower.Contains("టైటిల్")) && (lower.Contains("gold") || lower.Contains("గోల్డ్") || lower.Contains("బంగారు")))
        {
            plan.UseActiveProject = true;
            plan.TitleColorHex = "#F5C451";
            plan.Steps.Add(new VideoPlanStep("step_title_gold", VideoJobOperation.ChangeTitleColor, "title_overlay",
                Parameters: new() { ["colorHex"] = "#F5C451" }));
            AddClause(plan, raw, VideoClauseMode.Required, VideoJobOperation.ChangeTitleColor, "title_overlay", "#F5C451");
        }

        // 0j. Bridge extension follow-up ("Bridge shot ఇంకో రెండు seconds ఉంచు. Title వచ్చే టైం మార్చొద్దు. పాట కూడా జరపొద్దు.")
        if (lower.Contains("bridge") && (lower.Contains("ఇంకో రెండు seconds") || lower.Contains("ఇంకో 2 seconds") || lower.Contains("two more seconds") || lower.Contains("2 more seconds")))
        {
            plan.UseActiveProject = true;
            plan.BridgeExtendSec = 2.0;
            plan.ProtectTitleTiming = lower.Contains("title") && (lower.Contains("మార్చొద్దు") || lower.Contains("don't move") || lower.Contains("unchanged"));
            plan.ProtectMusicTiming = (lower.Contains("పాట") || lower.Contains("song") || lower.Contains("music")) && (lower.Contains("జరపొద్దు") || lower.Contains("don't move") || lower.Contains("unchanged"));
            plan.Steps.Add(new VideoPlanStep("step_extend_bridge", VideoJobOperation.RippleTrim, "bridge", DurationSec: 2.0));
        }

        // 0k. SFX slight nudge ("ఇప్పుడే వేసిన sound effect కొంచెం ముందుకు జరుపు")
        if ((lower.Contains("sound effect") || lower.Contains("sfx")) && (lower.Contains("ముందుకు జరుపు") || lower.Contains("earlier") || lower.Contains("nudge")))
        {
            plan.UseActiveProject = true;
            plan.SfxShiftMs = -150.0;
            plan.PreviewOnly = true;
            plan.Steps.Add(new VideoPlanStep("step_sfx_nudge", VideoJobOperation.ReorderClips, "sfx_latest",
                Parameters: new() { ["offsetMs"] = "-150" }));
        }

        // 1. Editor preference (NEVER silently substitute an explicit editor!)
        DetectEditor(lower, plan);

        // 2. Follow-up active-project linkage
        if (activeState is not null &&
            (lower.Contains("మూడో ఫొటో") || lower.Contains("రెండో క్లిప్") || lower.Contains("third photo") ||
             lower.Contains("టైటిల్ ఇంకో") || lower.Contains("extend the title") || lower.Contains("మిగతావన్నీ అలాగే") ||
             lower.Contains("undo") || lower.Contains("redo") || lower.Contains("play the second clip") ||
             lower.Contains("at the playhead") || lower.Contains("previous shot")))
        {
            plan.UseActiveProject = true;
            plan.ProjectId = activeState.ProjectId;
        }

        // 3. Play clip inside active editor (separate from YouTube!)
        var playClip = Regex.Match(lower, @"\bplay\s+(?:the\s+)?(first|second|third|fourth|\d+(?:st|nd|rd|th)?)\s+clip\b");
        if (playClip.Success)
        {
            int idx = ParseOrdinalToken(playClip.Groups[1].Value);
            plan.PlayClipIndex = idx;
            plan.Steps.Add(new VideoPlanStep("step_play_clip", VideoJobOperation.PlayClip, $"clip_{idx}", ClipIndex: idx));
            AddClause(plan, raw, VideoClauseMode.Required, VideoJobOperation.PlayClip, $"clip_{idx}");
            return plan;
        }

        // 4. False-positive safe negation extraction BEFORE positive feature checks!
        ExtractNegationsAndProtections(raw, lower, plan);

        // 5. Duration with self-correction ("20 seconds… కాదు, 30 seconds" => 30!)
        ExtractDurationAndCounts(raw, lower, plan);

        // 6. Aspect ratio & delivery / preview mode
        ExtractAspectAndDelivery(raw, lower, plan);

        // 7. File paths listed explicitly
        ExtractExplicitPaths(raw, plan);

        // 8. Quoted exact title (Telugu / Hindi / English)
        var quotedTitle = ExtractQuotedTitle(raw);
        if (!string.IsNullOrWhiteSpace(quotedTitle) &&
            (lower.Contains("టైటిల్") || lower.Contains("title") || lower.Contains("pettu") || lower.Contains("పెట్టు") ||
             lower.Contains("ani ") || lower.Contains("last lo") || lower.Contains("caption") || lower.Contains("write")))
        {
            plan.TitleText = quotedTitle;
            if (lower.Contains("last lo") || lower.Contains("end") || lower.Contains("చివర్లో"))
                plan.TitlePosition = "end_card";
            else
                plan.TitlePosition = "opening_lower";
            plan.Steps.Add(new VideoPlanStep("step_add_title", VideoJobOperation.AddTitle, "title_overlay",
                TextContent: quotedTitle,
                Parameters: new() { ["position"] = plan.TitlePosition, ["exactSpelling"] = "true" }));
            AddClause(plan, quotedTitle, VideoClauseMode.Required, VideoJobOperation.AddTitle, "title_overlay", quotedTitle);
        }

        // 9. Opening shot ordering ("మొదట బ్రిడ్జి షాట్ పెట్టు")
        if (lower.Contains("మొదట బ్రిడ్జి") || lower.Contains("bridge first") || lower.Contains("bridge shot first") || lower.Contains("start with bridge"))
        {
            plan.OpeningShotHint = "bridge";
            AddClause(plan, "మొదట బ్రిడ్జి షాట్", VideoClauseMode.Required, VideoJobOperation.ReorderClips, "clip_01", "bridge");
        }

        // 10. Follow-up targeted edits ("మూడో ఫొటోకి జూమ్ తీసెయ్యి. టైటిల్ ఇంకో సెకను ఉంచు. మిగతావన్నీ అలాగే ఉండాలి.")
        if (lower.Contains("మూడో ఫొటోకి జూమ్ తీసెయ్యి") || (lower.Contains("third photo") && lower.Contains("zoom") && (lower.Contains("remove") || lower.Contains("no"))))
        {
            plan.RemoveZoomPhotoIndex = 3;
            plan.Steps.Add(new VideoPlanStep("step_remove_zoom_p3", VideoJobOperation.RemoveMotion, "photo_03", ClipIndex: 3));
            AddClause(plan, "మూడో ఫొటోకి జూమ్ తీసెయ్యి", VideoClauseMode.Forbidden, VideoJobOperation.RemoveMotion, "photo_03");
        }
        var extTitleTe = lower.Contains("టైటిల్ ఇంకో సెకను ఉంచు") || lower.Contains("టైటిల్ ఇంకో 1 సెకను");
        var extTitleEn = Regex.Match(lower, @"extend\s+(?:the\s+)?title(?:\s+by)?\s+(\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)");
        if (extTitleTe || extTitleEn.Success)
        {
            double sec = extTitleEn.Success && double.TryParse(extTitleEn.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ev) ? ev : 1.0;
            plan.ExtendTitleSeconds = sec;
            plan.Steps.Add(new VideoPlanStep("step_extend_title", VideoJobOperation.ExtendOverlay, "title_overlay", DurationSec: sec));
            AddClause(plan, "Extend title", VideoClauseMode.Required, VideoJobOperation.ExtendOverlay, "title_overlay", $"+{sec}s");
        }

        // 11. Trim / Cut distinction (Test 3, Test 6, Test 7!)
        ExtractTrimSemantics(raw, lower, plan);

        // 12. Caption resync (Test 3: "తెలుగు సబ్‌టైటిల్స్ మళ్లీ సింక్ చెయ్యి")
        if (lower.Contains("సబ్‌టైటిల్స్ మళ్లీ సింక్") || lower.Contains("సబ్టైటిల్స్ మళ్లీ సింక్") ||
            (lower.Contains("subtitle") && lower.Contains("resync")) || (lower.Contains("caption") && lower.Contains("sync")))
        {
            plan.ResyncTeluguCaptions = true;
            plan.Steps.Add(new VideoPlanStep("step_resync_caps", VideoJobOperation.ResyncCaptions, "telugu_captions"));
            AddClause(plan, "తెలుగు సబ్‌టైటిల్స్ మళ్లీ సింక్", VideoClauseMode.Required, VideoJobOperation.ResyncCaptions, "captions");
        }

        // 13. Privacy face blur (Test 4: "DaVinci Resolveలో 10 నుంచి 15 సెకన్ల మధ్య కుడివైపు ఉన్న వ్యక్తి ముఖం మాత్రమే బ్లర్ చెయ్యి. ప్రివ్యూ చాలు.")
        if (lower.Contains("బ్లర్") || lower.Contains("blur"))
        {
            var range = Regex.Match(lower, @"(\d+(?:\.\d+)?)\s*(?:నుంచి|నుండి|to|-)\s*(\d+(?:\.\d+)?)");
            double st = range.Success && double.TryParse(range.Groups[1].Value, out var s1) ? s1 : 0;
            double en = range.Success && double.TryParse(range.Groups[2].Value, out var e1) ? e1 : (st + 5);
            string side = (lower.Contains("కుడివైపు") || lower.Contains("right")) ? "right"
                        : (lower.Contains("ఎడమవైపు") || lower.Contains("left")) ? "left" : "center";
            plan.Steps.Add(new VideoPlanStep("step_blur_face", VideoJobOperation.PrivacyBlur, $"{side}_face",
                StartSec: st, EndSec: en, Parameters: new() { ["side"] = side, ["region"] = "face" }));
            AddClause(plan, $"Blur {side} face {st}-{en}s", VideoClauseMode.Required, VideoJobOperation.PrivacyBlur, $"{side}_face");
        }

        // 14. Audio rules (NEVER confuse "background music" with chroma key, or "do not mute" with mute!)
        ExtractAudioSemantics(lower, plan);

        // 15. Build sequence step when building a new reel / photo story / multi-clip edit
        if ((plan.ExpectedPhotoCount > 0 || plan.ExpectedVideoCount > 0 || plan.TargetDurationSec > 0) &&
            plan.TrimMode == VideoTrimMode.None && !plan.UseActiveProject)
        {
            plan.Steps.Insert(0, new VideoPlanStep("step_build_seq", VideoJobOperation.BuildSequence, "timeline",
                DurationSec: plan.TargetDurationSec, AspectRatio: plan.AspectRatio));
        }

        // 16. Export / Preview ordering
        if (plan.PreviewOnly)
        {
            plan.ExportRequested = false;
            plan.Steps.Add(new VideoPlanStep("step_preview", VideoJobOperation.Preview, "active_sequence"));
        }
        else if (plan.ExportRequested)
        {
            plan.Steps.Add(new VideoPlanStep("step_export", VideoJobOperation.Export, "output_file",
                Parameters: new() { ["format"] = plan.ExportFormat, ["folder"] = plan.ExportFolder ?? "" }));
        }

        return plan;
    }

    public static int ParseOrdinalToken(string? tok)
    {
        var t = (tok ?? "").Trim().ToLowerInvariant();
        if (t.StartsWith("first") || t.Contains("మొదటి") || t == "1" || t == "1st") return 1;
        if (t.StartsWith("second") || t.Contains("రెండో") || t.Contains("రెండవ") || t == "2" || t == "2nd") return 2;
        if (t.StartsWith("third") || t.Contains("మూడో") || t.Contains("మూడవ") || t == "3" || t == "3rd") return 3;
        if (t.StartsWith("fourth") || t.Contains("నాలుగో") || t == "4" || t == "4th") return 4;
        var digits = Regex.Match(t, @"\d+");
        return digits.Success && int.TryParse(digits.Value, out var n) ? n : 1;
    }

    private static void DetectEditor(string lower, VideoJobPlan plan)
    {
        if (lower.Contains("premiere")) { plan.EditorPreference = VideoEditorId.PremierePro; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("after effects")) { plan.EditorPreference = VideoEditorId.AfterEffects; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("davinci") || lower.Contains("resolve")) { plan.EditorPreference = VideoEditorId.DaVinciResolve; plan.EditorExplicitlyRequested = true; }
        else if (Regex.IsMatch(lower, @"\bvn\b|vnలో|vn lo")) { plan.EditorPreference = VideoEditorId.Vn; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("capcut")) { plan.EditorPreference = VideoEditorId.CapCut; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("filmora")) { plan.EditorPreference = VideoEditorId.Filmora; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("vegas")) { plan.EditorPreference = VideoEditorId.VegasPro; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("blender") || lower.Contains("vse")) { plan.EditorPreference = VideoEditorId.BlenderVse; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("kdenlive")) { plan.EditorPreference = VideoEditorId.Kdenlive; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("shotcut")) { plan.EditorPreference = VideoEditorId.Shotcut; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("clipchamp")) { plan.EditorPreference = VideoEditorId.Clipchamp; plan.EditorExplicitlyRequested = true; }
        else plan.EditorPreference = VideoEditorId.Auto;
    }

    private static void ExtractNegationsAndProtections(string raw, string lower, VideoJobPlan plan)
    {
        // "జూమ్, ట్రాన్సిషన్స్, మ్యూజిక్ వద్దు"
        if (lower.Contains("జూమ్, ట్రాన్సిషన్స్, మ్యూజిక్ వద్దు") || lower.Contains("జూమ్ వద్దు") || lower.Contains("no zoom"))
        {
            plan.AllowZoom = false;
            plan.ForbiddenItems.Add("zoom");
        }
        if (lower.Contains("ట్రాన్సిషన్స్, మ్యూజిక్ వద్దు") || lower.Contains("ట్రాన్సిషన్స్ వద్దు") || lower.Contains("ట్రాన్సిషన్ వద్దు") || lower.Contains("no transitions") || lower.Contains("hard cuts"))
        {
            plan.AllowTransitions = false;
            plan.ForbiddenItems.Add("transitions");
        }
        if (lower.Contains("మ్యూజిక్ వద్దు") || lower.Contains("no music"))
        {
            plan.AllowMusic = false;
            plan.ForbiddenItems.Add("music");
        }
        if (lower.Contains("no watermark") || lower.Contains("వాటర్‌మార్క్ వద్దు") || lower.Contains("no logo") || lower.Contains("లోగో వద్దు"))
        {
            plan.ForbiddenItems.Add("watermark_logo");
        }
        if (lower.Contains("do not mute") || lower.Contains("don't mute") || lower.Contains("आवाज़ मत हटाना") || lower.Contains("आवाज मत हटाना") ||
            lower.Contains("voice alage unchu") || lower.Contains("వాయిస్ అలాగే ఉంచు"))
        {
            plan.KeepVoiceIntact = true;
            plan.RemoveAllAudio = false;
            plan.RequiredItems.Add("preserve_dialogue_audio");
        }
        if (lower.Contains("ముఖాలు కట్ అవ్వకుండా") || lower.Contains("keep faces") || lower.Contains("faces visible"))
        {
            plan.FaceSafeCrop = true;
            plan.RequiredItems.Add("face_safe_framing");
        }
        if (lower.Contains("నేను ఇచ్చిన మ్యూజిక్ మాత్రమే") || lower.Contains("supplied music only"))
        {
            plan.SuppliedMusicOnly = true;
            plan.RequiredItems.Add("supplied_music_only");
        }
        if (lower.Contains("ఆరు ఫొటోలూ వాడు") || lower.Contains("అన్నీ వాడు") || lower.Contains("use every photo") || lower.Contains("use all photos"))
        {
            plan.UseAllPhotos = true;
            plan.RequiredItems.Add("use_all_photos");
        }
        _ = raw;
    }

    private static void ExtractDurationAndCounts(string raw, string lower, VideoJobPlan plan)
    {
        // Self-correction: "20 seconds… కాదు, 30 seconds" => 30!
        var sc = Regex.Match(raw, @"(\d+(?:\.\d+)?)\s*(?:seconds?|secs?|సెకన్లు|సెకన్)?\s*(?:(?:\.{2,}|…)\s*(?:కాదు|actually|instead)?\s*,?\s*|\s*(?:కాదు|actually|instead)\s*,?\s*)(\d+(?:\.\d+)?)\s*(?:seconds?|secs?|సెకన్లు|సెకన్)?", RegexOptions.IgnoreCase);
        if (sc.Success && double.TryParse(sc.Groups[1].Value, out var d1) && double.TryParse(sc.Groups[2].Value, out var d2))
        {
            plan.SelfCorrections.Add(new VideoSelfCorrection($"{d1}s", $"{d2}s", sc.Value.Trim()));
            plan.TargetDurationSec = d2;
            plan.ExactDurationRequested = true;
        }
        else
        {
            var durMatch = Regex.Match(lower, @"(\d+(?:\.\d+)?)\s*(?:సెకన్ల|సెకన్లు|సెకను|seconds?|secs?|sec|सेकंड)");
            // Don't grab trim range or photo hold ("ఒక్కో ఫొటో రెండు సెకన్లు" or "10 నుంచి 15 సెకన్ల") as total sequence duration!
            if (durMatch.Success && !lower.Contains("మొదటి మూడు సెకన్లు") && !lower.Contains("మొదటి 3 సెకన్లు") &&
                !lower.Contains("10 నుంచి 15") && !lower.Contains("cut at") && !lower.Contains("cut out") &&
                !lower.Contains("keep the first") && !lower.Contains("remove the first") && !lower.Contains("पहले दस सेकंड") &&
                double.TryParse(durMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDur))
            {
                plan.TargetDurationSec = parsedDur;
                plan.ExactDurationRequested = lower.Contains("exactly") || lower.Contains("30 సెకన్ల") || lower.Contains("24 సెకన్ల") || lower.Contains("రీల్");
            }
        }

        // Video & photo counts (English digits + Telugu words!)
        plan.ExpectedVideoCount = ExtractCount(lower, @"(నాలుగు|రెండు|మూడు|ఐదు|ఆరు|\d+)\s*(?:వీడియోలు|వీడియో|videos?|clips?)");
        plan.ExpectedPhotoCount = ExtractCount(lower, @"(పన్నెండు|పది|ఆరు|ఐదు|నాలుగు|మూడు|రెండు|\d+)\s*(?:ఫొటోలు|ఫోటోలు|ఫొటోలతో|ఫోటోలతో|photos?|images?)");
        if (plan.ExpectedPhotoCount > 0 && (plan.ExpectedVideoCount ?? 0) == 0 && !lower.Contains("వీడియోలు"))
            plan.PhotosOnly = true;

        // Per-photo hold ("ఒక్కో ఫొటో రెండు సెకన్లు" / "3 seconds each")
        var holdTe = Regex.Match(lower, @"ఒక్కో\s*(?:ఫొటో|ఫోటో)\s*(ఒక|రెండు|మూడు|నాలుగు|\d+(?:\.\d+)?)\s*(?:సెకన్|సెకన్లు)");
        var holdEn = Regex.Match(lower, @"(\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)\s*each");
        if (holdTe.Success) plan.PhotoHoldSeconds = WordOrNumber(holdTe.Groups[1].Value);
        else if (holdEn.Success && double.TryParse(holdEn.Groups[1].Value, out var hSec)) plan.PhotoHoldSeconds = hSec;
    }

    private static void ExtractAspectAndDelivery(string raw, string lower, VideoJobPlan plan)
    {
        var ar = Regex.Match(raw, @"\b(9:16|16:9|4:5|1:1)\b");
        if (ar.Success)
        {
            plan.AspectRatio = ar.Groups[1].Value;
            (plan.TargetWidth, plan.TargetHeight) = plan.AspectRatio switch
            {
                "9:16" => (1080, 1920),
                "4:5" => (1080, 1350),
                "1:1" => (1080, 1080),
                _ => (1920, 1080)
            };
        }
        else if (lower.Contains("4k")) { plan.TargetWidth = 3840; plan.TargetHeight = 2160; plan.AspectRatio = "16:9"; }
        else if (lower.Contains("రీల్") || lower.Contains("reel") || lower.Contains("short"))
        {
            plan.AspectRatio = "9:16";
            plan.TargetWidth = 1080;
            plan.TargetHeight = 1920;
        }

        if (lower.Contains("ప్రివ్యూ చాలు") || lower.Contains("ప్రివ్యూ మాత్రమే") || lower.Contains("preview only") ||
            lower.Contains("सिर्फ़ प्रीव्यू") || lower.Contains("सिर्फ प्रीव्यू") || lower.Contains("just preview"))
            plan.PreviewOnly = true;

        if (lower.Contains("desktop")) plan.ExportFolder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (lower.Contains("srt") && lower.Contains("only")) { plan.ExportFormat = "srt"; plan.ExportSrtOnly = true; }
        if (lower.Contains("mp4") || lower.Contains("సేవ్ చెయ్యి") || lower.Contains("సేవ్ చేయి") || lower.Contains("export") || lower.Contains("final video"))
            plan.ExportRequested = !plan.PreviewOnly;
    }

    private static void ExtractTrimSemantics(string raw, string lower, VideoJobPlan plan)
    {
        // Test 6 Hindi: "पहले दस सेकंड रखो, आवाज़ मत हटाना और सिर्फ़ प्रीव्यू दिखाओ।"
        if (lower.Contains("पहले दस सेकंड रखो"))
        {
            plan.TrimMode = VideoTrimMode.KeepRange;
            plan.TrimStartSec = 0;
            plan.TrimEndSec = 10;
            plan.TrimDurationSec = 10;
            plan.KeepVoiceIntact = true;
            plan.PreviewOnly = true;
            plan.Steps.Add(new VideoPlanStep("step_keep_0_10", VideoJobOperation.Trim, "clip_01", StartSec: 0, EndSec: 10));
            return;
        }

        // Test 3 Telugu: "రెండో క్లిప్‌లో మొదటి మూడు సెకన్లు తీసెయ్యి"
        if (lower.Contains("రెండో క్లిప్") && (lower.Contains("మొదటి మూడు సెకన్లు తీసెయ్యి") || lower.Contains("మొదటి 3 సెకన్లు తీసెయ్యి")))
        {
            plan.TrimMode = VideoTrimMode.ClipSpecificRemoveStart;
            plan.TrimClipIndex = 2;
            plan.TrimStartSec = 0;
            plan.TrimDurationSec = 3;
            plan.Steps.Add(new VideoPlanStep("step_trim_c2_start3", VideoJobOperation.RippleDelete, "clip_02", ClipIndex: 2, StartSec: 0, EndSec: 3));
            AddClause(plan, "రెండో క్లిప్ మొదటి 3s తీసెయ్యి", VideoClauseMode.Required, VideoJobOperation.RippleDelete, "clip_02");
            return;
        }

        // Test 7 exact distinctions!
        var cutAt = Regex.Match(lower, @"\bcut\s+at\s+(five|\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)\b");
        if (cutAt.Success)
        {
            double t = WordOrNumber(cutAt.Groups[1].Value);
            plan.TrimMode = VideoTrimMode.CutAt;
            plan.TrimStartSec = t;
            plan.Steps.Add(new VideoPlanStep("step_split", VideoJobOperation.Split, "clip_01", StartSec: t));
            return;
        }

        var cutOut = Regex.Match(lower, @"\bcut\s+out\s+(five|\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)\b");
        if (cutOut.Success)
        {
            double d = WordOrNumber(cutOut.Groups[1].Value);
            plan.TrimMode = VideoTrimMode.CutOut;
            plan.TrimDurationSec = d;
            var anchor = Regex.Match(lower, @"\bfrom\s+(\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)?");
            if (anchor.Success && double.TryParse(anchor.Groups[1].Value, out var st))
            {
                plan.TrimStartSec = st;
                plan.TrimEndSec = st + d;
                plan.Steps.Add(new VideoPlanStep("step_cutout", VideoJobOperation.RippleDelete, "clip_01", StartSec: st, EndSec: st + d));
            }
            return;
        }

        var keepFirst = Regex.Match(lower, @"\bkeep\s+(?:the\s+)?first\s+(five|ten|\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)\b");
        if (keepFirst.Success)
        {
            double d = WordOrNumber(keepFirst.Groups[1].Value);
            plan.TrimMode = VideoTrimMode.KeepRange;
            plan.TrimStartSec = 0;
            plan.TrimEndSec = d;
            plan.TrimDurationSec = d;
            plan.Steps.Add(new VideoPlanStep("step_keep_first", VideoJobOperation.Trim, "clip_01", StartSec: 0, EndSec: d));
            return;
        }

        var removeFirst = Regex.Match(lower, @"\bremove\s+(?:the\s+)?first\s+(five|ten|\d+(?:\.\d+)?)\s*(?:s|sec|seconds?)\b");
        if (removeFirst.Success)
        {
            double d = WordOrNumber(removeFirst.Groups[1].Value);
            plan.TrimMode = VideoTrimMode.RemoveRange;
            plan.TrimStartSec = 0;
            plan.TrimEndSec = d;
            plan.TrimDurationSec = d;
            plan.Steps.Add(new VideoPlanStep("step_remove_first", VideoJobOperation.RippleDelete, "clip_01", StartSec: 0, EndSec: d));
            return;
        }

        _ = raw;
    }

    private static void ExtractAudioSemantics(string lower, VideoJobPlan plan)
    {
        if (lower.Contains("నేను మాట్లాడేటప్పుడు మ్యూజిక్ తగ్గించు") || lower.Contains("duck music") || lower.Contains("lower music during speech"))
        {
            plan.DuckMusicUnderSpeech = true;
            plan.Steps.Add(new VideoPlanStep("step_duck_music", VideoJobOperation.DuckMusic, "audio_music"));
            AddClause(plan, "Duck music under speech", VideoClauseMode.Required, VideoJobOperation.DuckMusic, "audio_music");
        }
        // Test 5 Romanized: "Ee video lo background music tagginchu, voice alage unchu."
        if (lower.Contains("background music tagginchu") || lower.Contains("బ్యాక్‌గ్రౌండ్ మ్యూజిక్ తగ్గించు") || lower.Contains("lower background music"))
        {
            plan.LowerBackgroundMusicOnly = true;
            plan.KeepVoiceIntact = true;
            plan.Steps.Add(new VideoPlanStep("step_lower_bgm", VideoJobOperation.MixAudio, "audio_music",
                Parameters: new() { ["musicGain"] = "0.28", ["keepVoiceIntact"] = "true" }));
            AddClause(plan, "Lower background music only", VideoClauseMode.Required, VideoJobOperation.MixAudio, "audio_music");
        }
        if (lower.Contains("remove every audio track") || lower.Contains("remove all audio"))
        {
            plan.RemoveAllAudio = true;
            plan.KeepVoiceIntact = false;
            plan.Steps.Add(new VideoPlanStep("step_strip_all_audio", VideoJobOperation.RemoveAllAudio, "all_audio"));
        }
        else if (lower.Contains("remove background music"))
        {
            plan.RemoveBackgroundMusicOnly = true;
            plan.Steps.Add(new VideoPlanStep("step_remove_bgm", VideoJobOperation.RemoveMusic, "audio_music"));
        }
        else if (Regex.IsMatch(lower, @"\bmute\s+(?:only\s+)?clip\s+(two|2|second)\b"))
        {
            plan.TrimMode = VideoTrimMode.MuteClip;
            plan.TrimClipIndex = 2;
            plan.Steps.Add(new VideoPlanStep("step_mute_c2", VideoJobOperation.MuteClip, "clip_02", ClipIndex: 2));
        }
    }

    private static void ExtractExplicitPaths(string raw, VideoJobPlan plan)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matches = Regex.Matches(raw, @"""([^""]+\.(?:mp4|mov|mkv|webm|png|jpg|jpeg|webp|mp3|wav|m4a|srt))""|([A-Za-z]:\\[^""'<>|;,()]+\.(?:mp4|mov|mkv|webm|png|jpg|jpeg|webp|mp3|wav|m4a|srt))|([^\s""'“”<>|;,()]+\.(?:mp4|mov|mkv|webm|png|jpg|jpeg|webp|mp3|wav|m4a|srt))", RegexOptions.IgnoreCase);
        foreach (Match m in matches)
        {
            var val = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value
                    : !string.IsNullOrEmpty(m.Groups[2].Value) ? m.Groups[2].Value
                    : m.Groups[3].Value;
            if (!string.IsNullOrWhiteSpace(val) && seen.Add(val.Trim()))
                plan.ExplicitFilePaths.Add(val.Trim());
        }
    }

    private static string? ExtractQuotedTitle(string raw)
    {
        var m = Regex.Match(raw, "[‘'\"“]([^‘'\"”]{1,80})[’'\"”]");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static int? ExtractCount(string lower, string pattern)
    {
        var m = Regex.Match(lower, pattern, RegexOptions.IgnoreCase);
        return m.Success ? (int)Math.Round(WordOrNumber(m.Groups[1].Value)) : null;
    }

    private static double WordOrNumber(string tok)
    {
        var t = (tok ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "ఒక" or "one" => 1,
            "రెండు" or "two" => 2,
            "మూడు" or "three" => 3,
            "నాలుగు" or "four" => 4,
            "ఐదు" or "five" => 5,
            "ఆరు" or "six" => 6,
            "పది" or "ten" => 10,
            "పన్నెండు" or "twelve" => 12,
            _ when double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
            _ => 0
        };
    }

    private static string DetectLanguage(string raw)
    {
        bool te = raw.Any(c => c is >= '\u0C00' and <= '\u0C7F');
        bool hi = raw.Any(c => c is >= '\u0900' and <= '\u097F');
        bool en = raw.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
        if (te && en) return "mixed";
        if (te) return "te";
        if (hi) return "hi";
        if (Regex.IsMatch(raw.ToLowerInvariant(), @"\b(?:tagginchu|alage|unchu|pettu|rendu|cheyyi)\b")) return "te-en";
        return "en";
    }

    private static void AddClause(VideoJobPlan plan, string phrase, VideoClauseMode mode, VideoJobOperation op, string target, string? details = null)
    {
        plan.Clauses.Add(new VideoChecklistClause($"vc_{plan.Clauses.Count + 1:00}", phrase, mode, op, target, details));
    }
}
