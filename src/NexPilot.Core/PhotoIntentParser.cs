using System.Globalization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Multilingual natural-language photo-editing planner supporting Telugu, Romanized Telugu,
/// English, Hindi and mixed speech. Treats subjects, filenames, quoted text, colors and numbers
/// strictly as data — never hard-codes a single photo, person or app.
/// </summary>
public static class PhotoIntentParser
{
    private static readonly Dictionary<string, PhotoRgba> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["navy blue"] = new(24, 48, 98),
        ["navy"] = new(24, 48, 98),
        ["నేవీ బ్లూ"] = new(24, 48, 98),
        ["నేవీ"] = new(24, 48, 98),
        ["blue"] = new(40, 108, 210),
        ["నీలం"] = new(40, 108, 210),
        ["red"] = new(198, 42, 48),
        ["రెడ్"] = new(198, 42, 48),
        ["ఎరుపు"] = new(198, 42, 48),
        ["लाल"] = new(198, 42, 48),
        ["green"] = new(36, 138, 76),
        ["గ్రీన్"] = new(36, 138, 76),
        ["పచ్చ"] = new(36, 138, 76),
        ["हरा"] = new(36, 138, 76),
        ["emerald"] = new(20, 148, 108),
        ["yellow"] = new(230, 192, 46),
        ["పసుపు"] = new(230, 192, 46),
        ["black"] = new(28, 30, 34),
        ["నలుపు"] = new(28, 30, 34),
        ["white"] = new(240, 242, 245),
        ["తెలుపు"] = new(240, 242, 245),
        ["purple"] = new(122, 54, 178),
        ["violet"] = new(118, 62, 192),
        ["orange"] = new(226, 112, 34),
        ["pink"] = new(218, 92, 142),
        ["maroon"] = new(128, 28, 38),
        ["teal"] = new(26, 136, 138),
        ["gold"] = new(212, 168, 62),
        ["బంగారు"] = new(212, 168, 62),
        ["grey"] = new(128, 132, 138),
        ["gray"] = new(128, 132, 138),
        ["brown"] = new(124, 78, 44)
    };

    private static readonly string[] ColorTokensOrder =
        NamedColors.Keys.OrderByDescending(k => k.Length).ToArray();

    public static bool IsRichPhotoEditCommand(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        var lower = s.ToLowerInvariant();

        // Keep explicit video-only requests out of photo parser
        if ((lower.Contains("video") || lower.Contains("వీడియో") || lower.Contains("టైటిల్ వీడియో") || lower.Contains("film") || lower.Contains("फ़िल्म")) &&
            !lower.Contains("photo") && !lower.Contains("ఫోటో") && !lower.Contains("ఫొటో"))
            return false;

        // Keep Blender 3D requests out of photo parser
        if (lower.Contains("blender") || lower.Contains("బ్లెండర్") || lower.Contains("3d") || lower.Contains("3D"))
            return false;

        bool hasPhotoWord =
            Regex.IsMatch(lower, @"\b(?:photo(?!shop)|photos|image|images|pic|pics|picture|pictures|portrait|selfie)\b", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(lower, @"ఫోటో(?!షాప్)|ఫొటో(?!షాప్)|ఇమేజ్|ఫోటోలు|फोटो|तस्वीर");

        bool hasPhotoEditor =
            lower.Contains("photoshop") || lower.Contains("ఫోటోషాప్") || lower.Contains("lightroom") ||
            lower.Contains("gimp") || lower.Contains("affinity") || lower.Contains("paint.net") ||
            lower.Contains("krita") || lower.Contains("ms paint");

        bool hasPhotoFollowUp =
            lower.Contains("షర్ట్") || lower.Contains("shirt") || lower.Contains("బ్యాక్‌గ్రౌండ్") || lower.Contains("బ్యాక్గ్రౌండ్") ||
            lower.Contains("background") || lower.Contains("బాటిల్") || lower.Contains("bottle") ||
            lower.Contains("ముఖాలు") || lower.Contains("faces") || lower.Contains("ప్రివ్యూ") ||
            lower.Contains("4:5") || lower.Contains("transparent png") || lower.Contains("transparent jpeg") ||
            lower.Contains("show version") || lower.Contains("reduce the effect") || lower.Contains("ఇంకొంచెం తగ్గించు") ||
            lower.Contains("మొదటిది") || lower.Contains("రెండోది") || lower.Contains("అదే లుక్") ||
            lower.Contains("dslr") || lower.Contains("డిఎస్ఎల్ఆర్") || lower.Contains("డిఎస్ఎల్‌ఆర్") ||
            lower.Contains("bokeh") || lower.Contains("బొకే") || lower.Contains("portrait mode") ||
            lower.Contains("png గా desktop") || lower.Contains("desktop లో సేవ్") ||
            (lower.Contains("save") && (lower.Contains("png") || lower.Contains("jpg") || lower.Contains("jpeg")));

        // Catch Telugu/mixed title-on-photo prompts (e.g., "ఈ ఫోటో మీద 'ఆరా' అని పెట్టు. 4:5 ప్రివ్యూ మాత్రమే చూపించు.")
        if (hasPhotoWord && (hasPhotoEditor || hasPhotoFollowUp ||
                             lower.Contains("edit") || lower.Contains("ఎడిట్") || lower.Contains("మార్చు") ||
                             lower.Contains("పెట్టు") || lower.Contains("తీసెయ్యి") || lower.Contains("remove") ||
                             lower.Contains("replace") || lower.Contains("add cheyyi") || lower.Contains("warm") ||
                             lower.Contains("bright") || lower.Contains("recolor") || lower.Contains("crop") ||
                             lower.Contains("retouch") || lower.Contains("export") || lower.Contains("save") ||
                             lower.Contains("undo") || lower.Contains("look") || lower.Contains("effect") ||
                             lower.Contains("बनाओ") || lower.Contains("बदलो")))
            return true;

        if (hasPhotoEditor && (hasPhotoWord || lower.Contains("edit") || lower.Contains("import") || lower.Contains("షర్ట్") || lower.Contains("బ్యాక్")))
            return true;

        if (hasPhotoFollowUp && (lower.Contains("అలాగే ఉంచు") || lower.Contains("మాత్రమే") || lower.Contains("వద్దు") ||
                                 lower.Contains("కొంచెం") || lower.Contains("లైట్") || lower.Contains("చూపించు") ||
                                 lower.Contains("సేవ్") || lower.Contains("undo") || lower.Contains("reduce") ||
                                 lower.Contains("version") || lower.Contains("transparent") || lower.Contains("replace")))
            return true;

        return false;
    }

    public static PhotoEditPlan ParseToPlan(string rawInstruction, PhotoProjectState? activeState = null, string? briefId = null)
    {
        var raw = (rawInstruction ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        var plan = new PhotoEditPlan
        {
            BriefOriginal = raw,
            BriefId = briefId,
            Language = DetectLanguage(raw),
            DedupeKey = ComputeDedupeKey(raw)
        };

        // 0. Immediate cancel/stop check
        if (Regex.IsMatch(lower, @"^(?:stop|cancel|abort|ఆపు|ఆగు|ఆపేయ్|రద్దు)(?:\s+(?:batch|editing|photo|job))?[.!]?$", RegexOptions.IgnoreCase) ||
            lower.Contains("cancel batch") || lower.Contains("బ్యాచ్ ఆపు"))
        {
            plan.IsCancelRequest = true;
            plan.Steps.Add(new PhotoPlanStep("step_cancel", PhotoOperation.Cancel, "active_job",
                ExpectedResult: "Active photo job cancelled safely without touching source files."));
            return plan;
        }

        // 1. Editor preference (never silently replace an explicitly named editor!)
        DetectEditorPreference(lower, plan);

        // 2. Check for active-project follow-up references & numbered candidate disambiguation
        if (activeState is not null)
        {
            bool explicitNew = lower.Contains("new photo") || lower.Contains("కొత్త ఫోటో") ||
                               (lower.Contains("downloads") && (lower.Contains("ఓపెన్") || lower.Contains("open")));
            if (!explicitNew)
            {
                plan.UseActiveProject = true;
                plan.ProjectId = activeState.ProjectId;
            }

            if (activeState.PendingCandidates.Count > 0)
            {
                int cand = ExtractOrdinal(raw);
                if (cand > 0 && cand <= activeState.PendingCandidates.Count)
                {
                    plan.SelectedCandidateNumber = cand;
                    plan.Steps.Add(new PhotoPlanStep("step_select_candidate", PhotoOperation.Select, $"candidate_{cand}",
                        ExpectedResult: $"Selected candidate #{cand}: {activeState.PendingCandidates[cand - 1].FileName}"));
                }
            }
        }

        // 3. Visible steps flag
        if (lower.Contains("show me") || lower.Contains("watch") || lower.Contains("step by step") ||
            lower.Contains("చూపిస్తూ") || lower.Contains("విడివిడిగా చూపించు"))
            plan.ShowVisibleSteps = true;

        // 4. Negative constraints & protected regions (MUST run before edits so conflicts are caught!)
        ExtractConstraintsAndProtected(raw, lower, plan);

        // 5. Preview-only vs final export & format/folder detection
        DetectOutputAndFormat(raw, lower, plan);

        // 6. Version inspection / Redo / Full Undo / Selective Undo ("ఈ బ్యాక్‌గ్రౌండ్ వద్దు. ముందు ఉన్నదే పెట్టు. షర్ట్ కలర్ అలాగే ఉంచు.")
        if (TryParseUndoOrVersion(raw, lower, plan, activeState))
            return plan;

        // 7. Batch style transfer ("అదే లుక్ మిగతా ఫొటోలకి పెట్టు")
        if (lower.Contains("అదే లుక్") || lower.Contains("other photos") || lower.Contains("all photos") ||
            lower.Contains("batch") || lower.Contains("మిగతా ఫొటోలకి") || lower.Contains("మిగతా ఫోటోలకి"))
        {
            plan.IsBatchRequest = true;
            plan.Steps.Add(new PhotoPlanStep("step_batch", PhotoOperation.Batch, "selected_photos",
                Parameters: new() { ["reDetectMasksPerImage"] = "true", ["preserveExceptions"] = "true" },
                ExpectedResult: "Apply style recipe to each photo with per-image re-detected masks.",
                ReadbackCheck: "Each output file verified independently with per-file status."));
            AddChecklist(plan, raw, null, "selected_photos", PhotoOperation.Batch, null, false,
                "Transfer look while adapting exposure, crop and masks independently per photo.");
        }

        // 8. Parse explicit file paths / named inputs / roles
        ExtractInputs(raw, lower, plan, activeState);

        // 9. Self-corrections ("blue… actually green" / "రెడ్ కాదు నేవీ బ్లూ")
        var (effectiveColor, colorName) = ExtractColorWithSelfCorrection(raw, plan);

        // 10. Two-photo compositing ("Rendu photos lo second photo nunchi person ni first photo lo add cheyyi")
        if (IsTwoPhotoComposite(lower))
        {
            plan.Inputs.Clear();
            plan.Inputs.Add(new PhotoInputSpec("src_01", ExtractNamedFileHint(raw, "first") ?? "first photo", PhotoRole.Subject, PersonId: "person_01"));
            plan.Inputs.Add(new PhotoInputSpec("src_02", ExtractNamedFileHint(raw, "second") ?? "second photo", PhotoRole.Subject, PersonId: "person_02"));

            plan.Steps.Add(new PhotoPlanStep("step_open_base", PhotoOperation.Open, "src_01", SourceInputId: "src_01",
                ExpectedResult: "Primary base photo opened on protected source layer."));
            plan.Steps.Add(new PhotoPlanStep("step_extract_p2", PhotoOperation.Mask, "person_from_src_02", SourceInputId: "src_02",
                Parameters: new() { ["role"] = "subject", ["keepOriginalFace"] = "true" },
                ExpectedResult: "Only subject extracted cleanly from second photo with alpha mask."));
            plan.Steps.Add(new PhotoPlanStep("step_place_p2", PhotoOperation.Place, "person_02", LayerId: "layer_person_02", SourceInputId: "src_02",
                Parameters: new() { ["matchScale"] = "true", ["addContactShadow"] = "true", ["matchLight"] = "true", ["preserveFaces"] = "true" },
                ExpectedResult: "Second person placed on separate editable layer beside first person with contact shadow."));
            AddChecklist(plan, raw, "src_02", "person_02", PhotoOperation.Place, null, false,
                "Extract only the person from photo 2 and composite into photo 1 on a separate editable layer.");
        }

        // 11. Transparent background removal ("Remove the background and save a transparent PNG")
        bool wantsBgRemove = Regex.IsMatch(lower, @"\b(?:remove|erase|delete|cut\s*out)\s+(?:the\s+)?(?:photo\s+|image\s+)?background\b|\bno\s+background\b", RegexOptions.IgnoreCase) ||
                             lower.Contains("బ్యాక్‌గ్రౌండ్ రిమూవ్") || lower.Contains("బ్యాక్గ్రౌండ్ రిమూవ్") ||
                             lower.Contains("బ్యాక్‌గ్రౌండ్ తీసెయ్యి") || lower.Contains("బ్యాక్గ్రౌండ్ తీసెయ్యి");

        bool wantsBgReplace = !wantsBgRemove &&
                              (lower.Contains("బ్యాక్‌గ్రౌండ్ మాత్రమే మార్చు") || lower.Contains("బ్యాక్గ్రౌండ్ మాత్రమే మార్చు") ||
                               lower.Contains("బ్యాక్‌గ్రౌండ్ మార్చు") || lower.Contains("బ్యాక్గ్రౌండ్ మార్చు") ||
                               lower.Contains("బ్యాక్‌గ్రౌండ్ పెట్టు") || lower.Contains("బ్యాక్గ్రౌండ్ పెట్టు") ||
                               lower.Contains("బ్యాక్‌గ్రౌండ్ వెయ్యి") || lower.Contains("బ్యాక్గ్రౌండ్ వెయ్యి") ||
                               lower.Contains("replace background") || lower.Contains("change background") ||
                               lower.Contains("change the background") || lower.Contains("వెనుక") ||
                               lower.Contains("behind them") || lower.Contains("behind him") || lower.Contains("behind her") ||
                               (lower.Contains("బ్రిడ్జి") && (lower.Contains("పెట్టు") || lower.Contains("మార్చు"))) ||
                               (lower.Contains("bridge") && lower.Contains("background")));

        if (wantsBgRemove)
        {
            plan.TransparentOutput = true;
            if (string.IsNullOrWhiteSpace(plan.ExportFormat)) plan.ExportFormat = "png";
            plan.Steps.Add(new PhotoPlanStep("step_mask_fg", PhotoOperation.Mask, "foreground_subjects",
                LayerId: "layer_subject_cutout",
                Parameters: new() { ["mode"] = "remove_background", ["refineEdges"] = "true", ["inspectWhiteBlack"] = "true" },
                ExpectedResult: "Foreground isolated with clean transparent alpha channel.",
                ReadbackCheck: "Independent reload confirms meaningful alpha pixels (>0 transparent and >0 opaque)."));
            AddChecklist(plan, raw, null, "background", PhotoOperation.Mask, null, false,
                "Remove background and produce clean transparent cutout edges checked on white & black.");
        }
        else if (wantsBgReplace)
        {
            var bgInput = plan.Inputs.FirstOrDefault(i => i.Role == PhotoRole.Background);
            if (bgInput is null)
            {
                var bgQuery = ExtractBackgroundHint(raw);
                bgInput = new PhotoInputSpec("bg_01", bgQuery, PhotoRole.Background, ExplicitlyNamed: bgQuery.Contains('.'));
                plan.Inputs.Add(bgInput);
            }
            plan.Steps.Add(new PhotoPlanStep("step_mask_people", PhotoOperation.Mask, "subjects_protected",
                Parameters: new() { ["protectSubjects"] = "true", ["refineHairEdges"] = "true" },
                ExpectedResult: "Both/all foreground people protected with separate editable masks."));
            plan.Steps.Add(new PhotoPlanStep("step_replace_bg", PhotoOperation.Place, "background", LayerId: "layer_background",
                SourceInputId: bgInput.InputId, OnlyScope: lower.Contains("మాత్రమే") || lower.Contains("only"),
                Parameters: new() { ["matchPerspective"] = "true", ["matchLight"] = "true", ["preserveSubjects"] = "true" },
                ExpectedResult: "Replacement background fitted behind subjects while keeping subjects & faces unchanged.",
                ReadbackCheck: "Background layer separate from subjects; protected faces diff within threshold."));
            AddChecklist(plan, raw, bgInput.InputId, "background", PhotoOperation.Place, null, false,
                "Replace only the background; keep people and faces preserved with clean edges.");
        }

        // 12. Shirt / clothing recolor or follow-up lighten/darken
        bool mentionsShirt = lower.Contains("shirt") || lower.Contains("షర్ట్") || lower.Contains("t-shirt") ||
                             lower.Contains("టీ-షర్ట్") || lower.Contains("టీషర్ట్") || lower.Contains("top") ||
                             lower.Contains("dress") || lower.Contains("jacket") || lower.Contains("kurta");

        bool isLightenFollowUp = mentionsShirt && (lower.Contains("లైట్") || lower.Contains("lighter") || lower.Contains("brighter") ||
                                                   lower.Contains("తక్కువ డార్క్") || lower.Contains("కొంచెం") || lower.Contains("dark") ||
                                                   lower.Contains("darker") || lower.Contains("by ") || lower.Contains("percent") || lower.Contains("%"));

        if (mentionsShirt && (effectiveColor is not null || isLightenFollowUp))
        {
            string shirtClause = FindClauseContaining(raw, "షర్ట్", "shirt", "t-shirt", "టీ-షర్ట్", "టీషర్ట్", "top", "dress", "jacket", "kurta") ?? raw;
            string side = DetectViewerSide(shirtClause.ToLowerInvariant(), activeState?.LastTargetPersonId ?? "person_01");
            bool onlyScope = shirtClause.Contains("మాత్రమే") || shirtClause.Contains("only", StringComparison.OrdinalIgnoreCase) || lower.Contains("మిగతాది అలాగే");
            var (strength, isRelative, relMult) = ExtractStrength(raw, lower);

            bool darken = lower.Contains("dark") || lower.Contains("darker") || lower.Contains("డార్క్");
            bool lighten = lower.Contains("లైట్") || lower.Contains("lighter") || lower.Contains("brighter") || lower.Contains("తెలుపు వైపు");

            var p = new Dictionary<string, string>
            {
                ["preserveTexture"] = "true",
                ["preserveShadows"] = "true",
                ["protectSkin"] = "true",
                ["side"] = side == "person_02" ? "right" : "left"
            };
            if (lighten) p["deltaLightness"] = (isRelative && strength != 1.0 ? strength : 0.16).ToString("0.###", CultureInfo.InvariantCulture);
            if (darken) p["deltaLightness"] = (-(isRelative && strength != 1.0 ? strength : 0.16)).ToString("0.###", CultureInfo.InvariantCulture);
            if (effectiveColor is not null) p["colorHex"] = effectiveColor.ToHex();
            if (activeState is not null && isLightenFollowUp && effectiveColor is null) p["adjustExistingLayerOnly"] = "true";

            plan.Steps.Add(new PhotoPlanStep("step_recolor_shirt", PhotoOperation.Adjust, $"{side}_shirt",
                LayerId: $"layer_{side}_shirt",
                Color: effectiveColor,
                ColorName: colorName,
                Strength: strength,
                IsRelative: isRelative,
                RelativeMultiplier: relMult,
                OnlyScope: onlyScope,
                Parameters: p,
                ExpectedResult: effectiveColor is not null
                    ? $"Recolor only {side}'s shirt to {colorName} while keeping fabric texture, folds, skin and neighbor intact."
                    : $"Adjust brightness of existing {side}'s shirt correction layer only, leaving rest unchanged.",
                ReadbackCheck: "Shirt mask hue/lightness changed; neighbor person and face pixels preserved."));
            AddChecklist(plan, raw, null, $"{side}_shirt", PhotoOperation.Adjust, strength, isRelative,
                effectiveColor is not null ? $"Recolor {side} shirt to {colorName} only." : $"Refine existing {side} shirt lightness only.");
        }

        // 13. Object removal (e.g. "కుడివైపు వ్యక్తి చేతిలో ఉన్న బాటిల్ మాత్రమే తీసెయ్యి")
        bool wantsObjectRemove = lower.Contains("బాటిల్") || lower.Contains("bottle") ||
                                 ((lower.Contains("తీసెయ్యి") || lower.Contains("తీసేయి") || lower.Contains("remove") || lower.Contains("erase")) &&
                                  !wantsBgRemove && !lower.Contains("background") && !lower.Contains("బ్యాక్"));
        if (wantsObjectRemove && !plan.Steps.Any(s => s.Operation == PhotoOperation.Retouch))
        {
            string objClause = FindClauseContaining(raw, "బాటిల్", "bottle", "తీసెయ్యి", "తీసేయి", "remove", "erase") ?? raw;
            string side = DetectViewerSide(objClause.ToLowerInvariant(), "person_02");
            string objName = lower.Contains("బాటిల్") || lower.Contains("bottle") ? "bottle" : "selected_object";
            bool removeRightPerson = lower.Contains("person on the right") || lower.Contains("కుడివైపు వ్యక్తిని తీసెయ్యి");
            string target = removeRightPerson ? "person_02" : $"{side}_hand_{objName}";

            plan.Steps.Add(new PhotoPlanStep("step_retouch_remove", PhotoOperation.Retouch, target,
                LayerId: $"layer_retouch_{objName}",
                OnlyScope: objClause.Contains("మాత్రమే") || objClause.Contains("only", StringComparison.OrdinalIgnoreCase),
                Parameters: new() { ["mode"] = "remove_object", ["flagApproximate"] = "true", ["showCloseupCrop"] = "true", ["protectFingers"] = "true" },
                ExpectedResult: $"Remove only {target} using local texture reconstruction; preserve fingers, face and clothing.",
                ReadbackCheck: "100% crop around repaired region saved for visual inspection; neighboring clothes unchanged."));
            AddChecklist(plan, raw, null, target, PhotoOperation.Retouch, null, false,
                $"Remove only {target}; flag approximate reconstruction and inspect fingers/edges.");
        }

        // 14. Relative effect reduction ("reduce the effect by half" / "ఇంకొంచెం తగ్గించు")
        if (lower.Contains("reduce the effect") || lower.Contains("by half") || lower.Contains("సగానికి") ||
            lower.Contains("ఇంకొంచెం తగ్గించు") || lower.Contains("కొంచెం తగ్గించు"))
        {
            double mult = (lower.Contains("half") || lower.Contains("సగానికి")) ? 0.5 : 0.7;
            plan.Steps.Add(new PhotoPlanStep("step_reduce_effect", PhotoOperation.SetEffect,
                activeState?.LastTargetLayerId ?? "last_effect_layer",
                Strength: mult,
                IsRelative: true,
                RelativeMultiplier: mult,
                Parameters: new() { ["adjustExistingLayerOnly"] = "true" },
                ExpectedResult: $"Scale last editable adjustment/effect strength by {mult:0.##}x without touching other layers."));
            AddChecklist(plan, raw, null, activeState?.LastTargetLayerId ?? "last_effect", PhotoOperation.SetEffect, mult, true,
                $"Reduce previous effect by {((1.0 - mult) * 100):0}% relative.");
        }

        // 15. General tone / warm / brighten / "make it professional" / conflict check with protected faces
        bool wantsWarm = lower.Contains("warm") || lower.Contains("వెచ్చ");
        bool wantsCool = lower.Contains("cool") || lower.Contains("చల్ల");
        bool wantsPro = lower.Contains("make it professional") || lower.Contains("ప్రొఫెషనల్") || lower.Contains("enhance");
        bool wantsWholeImage = lower.Contains("whole image") || lower.Contains("entire image") || lower.Contains("మొత్తం ఫోటో") || lower.Contains("all over");

        if (wantsWarm || wantsCool || wantsPro)
        {
            var (strength, isRel, _) = ExtractStrength(raw, lower);
            bool protectFaces = plan.ProtectedRegions.Any(p => p.Contains("face", StringComparison.OrdinalIgnoreCase));
            if (wantsWholeImage && protectFaces)
            {
                plan.Conflicts.Add("Requested whole-image tone adjustment conflicted with leaving faces unchanged; faces are automatically masked out.");
            }

            var p = new Dictionary<string, string>
            {
                ["protectFaces"] = protectFaces ? "true" : "false",
                ["noBeautyFilter"] = "true",
                ["noSkinWhitening"] = "true"
            };
            if (wantsWarm) p["temperatureShift"] = "0.18";
            if (wantsCool) p["temperatureShift"] = "-0.18";
            if (wantsPro)
            {
                p["exposure"] = "0.04";
                p["contrast"] = "1.08";
                p["saturation"] = "1.08";
            }

            plan.Steps.Add(new PhotoPlanStep("step_tone_adjust", PhotoOperation.Adjust,
                wantsWholeImage ? "whole_image" : "scene_tone",
                LayerId: "layer_tone_adjust",
                Strength: strength,
                IsRelative: isRel,
                Parameters: p,
                ExpectedResult: protectFaces
                    ? "Restrained light/color balance applied while masking out protected faces."
                    : "Restrained light/color balance applied on a separate editable adjustment layer."));
        }

        // 15b. DSLR portrait bokeh mode ("DSLR లాగా ఎడిట్ చెయ్" / "portrait mode background blur")
        bool wantsDslr = lower.Contains("dslr") || lower.Contains("డిఎస్ఎల్ఆర్") || lower.Contains("డిఎస్ఎల్‌ఆర్") ||
                         lower.Contains("bokeh") || lower.Contains("బొకే") || lower.Contains("portrait mode") ||
                         lower.Contains("background blur") || lower.Contains("బ్యాక్‌గ్రౌండ్ బ్లర్") || lower.Contains("బ్యాక్గ్రౌండ్ బ్లర్");
        if (wantsDslr)
        {
            plan.Steps.Add(new PhotoPlanStep("step_dslr_bokeh", PhotoOperation.SetEffect, "dslr_portrait_bokeh",
                LayerId: "layer_dslr_bokeh",
                Parameters: new() { ["mode"] = "dslr_bokeh", ["blurRadius"] = "14", ["subjectCrispness"] = "1.12", ["noBeautyFilter"] = "true" },
                ExpectedResult: "Apply natural DSLR shallow depth-of-field bokeh ONLY to the background while keeping subjects & faces sharp.",
                ReadbackCheck: "Foreground faces remain sharp; background variance reduced smoothly."));
            AddChecklist(plan, raw, null, "background", PhotoOperation.SetEffect, 1.0, false,
                "DSLR portrait bokeh blur on background only; subjects crisp & natural.");
        }

        // 16. Quoted text overlay ("ఈ ఫోటో మీద ‘ఆరా’ అని పెట్టు. 4:5 ప్రివ్యూ మాత్రమే చూపించు.")
        var quotedText = ExtractQuotedDisplayText(raw);
        if (!string.IsNullOrWhiteSpace(quotedText) &&
            (lower.Contains("పెట్టు") || lower.Contains("రాయి") || lower.Contains("write") || lower.Contains("add text") ||
             lower.Contains("put ") || lower.Contains("title") || lower.Contains("text") || lower.Contains("పేరు") || lower.Contains("మీద")))
        {
            bool isIndic = quotedText.Any(c => c is >= '\u0900' and <= '\u0D7F');
            plan.Steps.Add(new PhotoPlanStep("step_edit_text", PhotoOperation.EditText, "text_layer",
                LayerId: "layer_text_01",
                TextContent: quotedText,
                FontFamily: isIndic ? "Nirmala UI" : "Segoe UI",
                AspectRatio: plan.AspectRatio,
                Parameters: new() { ["preserveExactSpelling"] = "true", ["separateLayer"] = "true" },
                ExpectedResult: $"Add exact text '{quotedText}' on a separate editable layer with verified script shaping.",
                ReadbackCheck: "Exact Unicode text stored in layer spec; font coverage verified via DirectWrite."));
            AddChecklist(plan, raw, null, "text_layer", PhotoOperation.EditText, null, false,
                $"Render exact text '{quotedText}' on its own editable layer.");
        }

        // 17. Aspect ratio crop (e.g. "4:5", "16:9", "9:16", "1:1")
        if (!string.IsNullOrWhiteSpace(plan.AspectRatio))
        {
            plan.Steps.Add(new PhotoPlanStep("step_crop_ratio", PhotoOperation.Transform, "canvas_crop",
                LayerId: "layer_crop",
                AspectRatio: plan.AspectRatio,
                Parameters: new() { ["protectHeads"] = "true", ["protectEdges"] = "true" },
                ExpectedResult: $"Crop composition safely to {plan.AspectRatio} preserving heads and subjects."));
        }

        // 18. Unfamiliar descriptive effect ("dreamy twilight cyan rim haze", "cinematic teal orange", "double exposure", etc.)
        if (TryExtractUnfamiliarEffect(raw, lower, plan, out var effName, out var effParams))
        {
            plan.UnknownEffects.Add(effName);
            plan.Steps.Add(new PhotoPlanStep("step_effect_custom", PhotoOperation.SetEffect, "custom_effect",
                LayerId: "layer_effect_custom",
                Parameters: effParams,
                ExpectedResult: $"Approximate descriptive effect '{effName}' using editable tint, contrast, vignette, glow and grain parameters."));
            AddChecklist(plan, raw, null, "custom_effect", PhotoOperation.SetEffect, 1.0, false,
                $"Build editable approximation for '{effName}' (disclose any missing external preset/plug-in).");
        }

        // 19. Export-only follow-up ("ఇప్పుడు PNG గా Desktop లో సేవ్ చేయి") or final export step
        if (plan.FinalExportRequested && !plan.PreviewOnly)
        {
            plan.Steps.Add(new PhotoPlanStep("step_export", PhotoOperation.Export, "output_file",
                Parameters: new()
                {
                    ["format"] = plan.ExportFormat ?? (plan.TransparentOutput ? "png" : "png"),
                    ["transparent"] = plan.TransparentOutput ? "true" : "false",
                    ["folder"] = plan.ExportFolder ?? ""
                },
                ExpectedResult: "Export verified new version without overwriting source.",
                ReadbackCheck: "Independently reload exported file and verify decode, dimensions, orientation and alpha."));
        }

        // 20. Ensure preview & compare step when requested or when no explicit export was asked
        if (plan.PreviewOnly || (!plan.FinalExportRequested && plan.Steps.Count > 0))
        {
            plan.PreviewOnly = true;
            plan.Steps.Add(new PhotoPlanStep("step_preview_compare", PhotoOperation.Compare, "before_after",
                ExpectedResult: "Show side-by-side before/after comparison and 100% edge/face crops, then stop at preview."));
        }

        // 21. If still no concrete edit step matched, treat as inspect-and-preview
        if (plan.Steps.Count == 0 && !plan.IsCancelRequest && !plan.IsBatchRequest && plan.SelectedCandidateNumber is null)
        {
            plan.Steps.Add(new PhotoPlanStep("step_inspect", PhotoOperation.Inspect, "active_photo",
                ExpectedResult: "Inspect image format, dimensions, orientation, alpha, color profile and layers."));
        }

        return plan;
    }

    public static int ExtractOrdinal(string text)
    {
        var lower = (text ?? "").ToLowerInvariant();
        if (lower.Contains("మొదటి") || lower.Contains("modati") || lower.Contains("first") || Regex.IsMatch(lower, @"\b(?:option\s*)?1\b") || lower.Contains("पहला")) return 1;
        if (lower.Contains("రెండో") || lower.Contains("రెండవ") || lower.Contains("rendo") || lower.Contains("second") || Regex.IsMatch(lower, @"\b(?:option\s*)?2\b") || lower.Contains("दूसरा")) return 2;
        if (lower.Contains("మూడో") || lower.Contains("మూడవ") || lower.Contains("moodo") || lower.Contains("third") || Regex.IsMatch(lower, @"\b(?:option\s*)?3\b") || lower.Contains("तीसरा")) return 3;
        if (lower.Contains("నాలుగో") || lower.Contains("fourth") || Regex.IsMatch(lower, @"\b(?:option\s*)?4\b")) return 4;
        return 0;
    }

    public static string ComputeDedupeKey(string raw)
    {
        var norm = Regex.Replace((raw ?? "").Trim().ToLowerInvariant(), @"\s+", " ");
        return norm;
    }

    private static string DetectLanguage(string raw)
    {
        bool te = raw.Any(c => c is >= '\u0C00' and <= '\u0C7F');
        bool hi = raw.Any(c => c is >= '\u0900' and <= '\u097F');
        bool en = raw.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
        if (te && en) return "mixed";
        if (te) return "te";
        if (hi) return "hi";
        if (Regex.IsMatch(raw.ToLowerInvariant(), @"\b(?:rendu|cheyyi|chey|nunchi|lo|pett|alage|vaddu|matrame)\b")) return "te-en";
        return "en";
    }

    private static void DetectEditorPreference(string lower, PhotoEditPlan plan)
    {
        if (lower.Contains("photoshop") || lower.Contains("ఫోటోషాప్")) { plan.EditorPreference = "photoshop"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("lightroom")) { plan.EditorPreference = "lightroom"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("gimp")) { plan.EditorPreference = "gimp"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("affinity")) { plan.EditorPreference = "affinity"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("paint.net")) { plan.EditorPreference = "paint.net"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("krita")) { plan.EditorPreference = "krita"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("ms paint") || lower.Contains("mspaint")) { plan.EditorPreference = "mspaint"; plan.EditorExplicitlyRequested = true; }
        else if (lower.Contains("nexpilot local") || lower.Contains("local engine")) { plan.EditorPreference = "local"; plan.EditorExplicitlyRequested = true; }
        else plan.EditorPreference = "auto";
    }

    private static void ExtractConstraintsAndProtected(string raw, string lower, PhotoEditPlan plan)
    {
        // Faces protected ("ముఖాలు అలాగే ఉంచు", "leave the faces unchanged", "preserve faces")
        if (lower.Contains("ముఖాలు అలాగే") || lower.Contains("ముఖం అలాగే") || lower.Contains("ముఖం మార్చొద్దు") ||
            lower.Contains("faces unchanged") || lower.Contains("face unchanged") || lower.Contains("leave the faces") ||
            lower.Contains("keep faces") || lower.Contains("preserve faces") || lower.Contains("faces intact") ||
            lower.Contains("ఇద్దరినీ అలాగే"))
            AddUnique(plan.ProtectedRegions, "faces");

        // Right person protected ("కుడివైపు వ్యక్తిని అసలు మార్చొద్దు")
        if (lower.Contains("కుడివైపు వ్యక్తిని అసలు మార్చొద్దు") || lower.Contains("కుడివైపు వ్యక్తిని మార్చొద్దు") ||
            lower.Contains("do not change the right person") || lower.Contains("don't touch the right person") ||
            lower.Contains("keep right person unchanged") || lower.Contains("leave the right person"))
            AddUnique(plan.ProtectedRegions, "person_02");

        // Left person protected
        if (lower.Contains("ఎడమవైపు వ్యక్తిని అసలు మార్చొద్దు") || lower.Contains("ఎడమవైపు వ్యక్తిని మార్చొద్దు") ||
            lower.Contains("do not change the left person") || lower.Contains("don't touch the left person") ||
            lower.Contains("keep left person unchanged"))
            AddUnique(plan.ProtectedRegions, "person_01");

        // Both people preserved ("ఇద్దరినీ అలాగే ఉంచి")
        if (lower.Contains("ఇద్దరినీ అలాగే") || lower.Contains("keep both people") || lower.Contains("preserve both") || lower.Contains("both subjects unchanged"))
        {
            AddUnique(plan.ProtectedRegions, "person_01");
            AddUnique(plan.ProtectedRegions, "person_02");
            AddUnique(plan.ProtectedRegions, "faces");
        }

        // Preserve shirt color during undo / background change ("షర్ట్ కలర్ అలాగే ఉంచు")
        if (lower.Contains("షర్ట్ కలర్ అలాగే") || lower.Contains("షర్ట్ అలాగే ఉంచు") || lower.Contains("keep shirt") || lower.Contains("preserve shirt"))
            AddUnique(plan.ProtectedRegions, "shirt_edit");

        // Never auto beauty filters / logos / text unless requested
        AddUnique(plan.NegativeConstraints, "no_auto_beauty_filter");
        AddUnique(plan.NegativeConstraints, "no_skin_whitening");
        if (lower.Contains("text వద్దు") || lower.Contains("no text") || lower.Contains("అక్షరాలు వద్దు"))
            AddUnique(plan.NegativeConstraints, "no_text");
        if (lower.Contains("logo వద్దు") || lower.Contains("no logo") || lower.Contains("లోగో వద్దు"))
            AddUnique(plan.NegativeConstraints, "no_logo");
        if (lower.Contains("background వద్దు") || lower.Contains("ఈ బ్యాక్‌గ్రౌండ్ వద్దు") || lower.Contains("ఈ బ్యాక్గ్రౌండ్ వద్దు"))
            AddUnique(plan.NegativeConstraints, "reject_current_background");
        if (lower.Contains("మిగతాది అలాగే") || lower.Contains("everything else unchanged") || lower.Contains("rest unchanged"))
            AddUnique(plan.NegativeConstraints, "only_requested_change");

        // Named exceptions ("except IMG_02.jpg")
        var exc = Regex.Match(raw, @"\bexcept\s+([^\.,;]+)", RegexOptions.IgnoreCase);
        if (exc.Success) plan.Exceptions.Add(exc.Groups[1].Value.Trim());
    }

    private static void DetectOutputAndFormat(string raw, string lower, PhotoEditPlan plan)
    {
        if (lower.Contains("ప్రివ్యూ మాత్రమే") || lower.Contains("preview only") || lower.Contains("ముందు ప్రివ్యూ") ||
            lower.Contains("just preview") || lower.Contains("only preview") || lower.Contains("show preview first"))
            plan.PreviewOnly = true;

        var ar = Regex.Match(raw, @"\b(4:5|16:9|9:16|1:1|3:2|2:3|4:3|5:4)\b");
        if (ar.Success) plan.AspectRatio = ar.Groups[1].Value;

        if (lower.Contains("transparent")) plan.TransparentOutput = true;

        // Strip source filenames like "friends_photo.png" so source extensions never override the requested EXPORT format!
        var fmtSearch = Regex.Replace(lower, @"[^\s""'“”<>|;,()]+\.(?:png|jpg|jpeg|webp|tiff?|bmp|heic|psd)", " ", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(fmtSearch, @"\bjpeg\b", RegexOptions.IgnoreCase)) plan.ExportFormat = "jpeg";
        else if (Regex.IsMatch(fmtSearch, @"\bjpg\b", RegexOptions.IgnoreCase)) plan.ExportFormat = "jpg";
        else if (Regex.IsMatch(fmtSearch, @"\bpng\b", RegexOptions.IgnoreCase)) plan.ExportFormat = "png";
        else if (Regex.IsMatch(fmtSearch, @"\bwebp\b", RegexOptions.IgnoreCase)) plan.ExportFormat = "webp";
        else if (Regex.IsMatch(fmtSearch, @"\btiff?\b", RegexOptions.IgnoreCase)) plan.ExportFormat = "tiff";

        if (lower.Contains("desktop")) plan.ExportFolder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        else if (lower.Contains("downloads")) plan.ExportFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        else if (lower.Contains("pictures")) plan.ExportFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

        bool explicitlySave = lower.Contains("సేవ్ చేయి") || lower.Contains("సేవ్ చెయ్") || lower.Contains("export") ||
                              lower.Contains("save a ") || lower.Contains("save as ") || lower.Contains("save it") ||
                              lower.Contains("save transparent") || lower.Contains("desktop లో సేవ్");
        if (explicitlySave && !plan.PreviewOnly)
            plan.FinalExportRequested = true;
    }

    private static bool TryParseUndoOrVersion(string raw, string lower, PhotoEditPlan plan, PhotoProjectState? activeState)
    {
        // Selective background undo preserving shirt edit!
        bool rejectBg = lower.Contains("ఈ బ్యాక్‌గ్రౌండ్ వద్దు") || lower.Contains("ఈ బ్యాక్గ్రౌండ్ వద్దు") ||
                        lower.Contains("undo only the background") || lower.Contains("undo only background") ||
                        lower.Contains("undo background") || (lower.Contains("ముందు ఉన్నదే పెట్టు") && lower.Contains("బ్యాక్"));
        if (rejectBg)
        {
            plan.UndoTargetLayer = "background";
            plan.Steps.Add(new PhotoPlanStep("step_undo_bg_only", PhotoOperation.UndoLayerOnly, "background",
                LayerId: "layer_background",
                Parameters: new()
                {
                    ["preserveShirtEdit"] = plan.ProtectedRegions.Contains("shirt_edit") || lower.Contains("షర్ట్") ? "true" : "true",
                    ["restorePreviousBackground"] = "true"
                },
                ExpectedResult: "Restore only the previous background layer while preserving all independent later edits (e.g. shirt color).",
                ReadbackCheck: "Background matches prior version; shirt adjustment layer still present and applied."));
            AddChecklist(plan, raw, null, "background", PhotoOperation.UndoLayerOnly, null, false,
                "Undo only the background change and keep shirt color edit intact.");
            return true;
        }

        // Show version N ("show version two", "వెర్షన్ 2 చూపించు")
        var vm = Regex.Match(lower, @"(?:show\s+version|version|వెర్షన్)\s+(one|two|three|four|five|\d+)", RegexOptions.IgnoreCase);
        if (vm.Success)
        {
            int v = vm.Groups[1].Value switch
            {
                "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
                var digits when int.TryParse(digits, out var n) => n,
                _ => 1
            };
            plan.RequestedVersion = v;
            plan.Steps.Add(new PhotoPlanStep("step_show_version", PhotoOperation.ShowVersion, $"version_{v}",
                Parameters: new() { ["version"] = v.ToString(CultureInfo.InvariantCulture) },
                ExpectedResult: $"Display saved project version {v}."));
            return true;
        }

        if (Regex.IsMatch(lower, @"^(?:redo|రీడూ)(?:\s+last)?[.!]?$", RegexOptions.IgnoreCase))
        {
            plan.Steps.Add(new PhotoPlanStep("step_redo", PhotoOperation.Redo, "active_project",
                ExpectedResult: "Reapply undone photo edit step."));
            return true;
        }

        if (Regex.IsMatch(lower, @"^(?:undo|అన్డూ|వెనక్కి)(?:\s+(?:last|last change))?[.!]?$", RegexOptions.IgnoreCase))
        {
            plan.Steps.Add(new PhotoPlanStep("step_undo", PhotoOperation.Undo, "active_project",
                ExpectedResult: "Revert only the latest checkpoint."));
            return true;
        }

        _ = activeState;
        return false;
    }

    private static void ExtractInputs(string raw, string lower, PhotoEditPlan plan, PhotoProjectState? activeState)
    {
        // Quoted paths (may contain spaces) OR rooted paths OR single filename tokens (never swallow surrounding sentence words!)
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fileMatches = Regex.Matches(raw, @"""([^""]+\.(?:png|jpg|jpeg|webp|tiff?|bmp|heic|psd|raw|cr2|nef|arw))""|([A-Za-z]:\\[^""'<>|;,()]+\.(?:png|jpg|jpeg|webp|tiff?|bmp|heic|psd|raw|cr2|nef|arw))|([^\s""'“”<>|;,()]+\.(?:png|jpg|jpeg|webp|tiff?|bmp|heic|psd|raw|cr2|nef|arw))", RegexOptions.IgnoreCase);
        int idx = 1;
        foreach (Match m in fileMatches)
        {
            var candidate = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value
                          : !string.IsNullOrEmpty(m.Groups[2].Value) ? m.Groups[2].Value
                          : m.Groups[3].Value;
            candidate = candidate.Trim().Trim('"', '\'', '“', '”');
            if (string.IsNullOrWhiteSpace(candidate) || !seen.Add(candidate)) continue;
            var fileNameLower = Path.GetFileName(candidate).ToLowerInvariant();
            var role = fileNameLower.Contains("bridge") || fileNameLower.Contains("bg") || fileNameLower.Contains("background") || fileNameLower.Contains("బ్రిడ్జి")
                ? PhotoRole.Background
                : fileNameLower.Contains("logo") || fileNameLower.Contains("లోగో")
                    ? PhotoRole.Logo
                    : fileNameLower.Contains("texture")
                        ? PhotoRole.Texture
                        : fileNameLower.Contains("style") || fileNameLower.Contains("ref")
                            ? PhotoRole.StyleRef
                            : PhotoRole.Subject;
            plan.Inputs.Add(new PhotoInputSpec($"src_{idx:00}", candidate, role, ExplicitlyNamed: true));
            idx++;
        }

        // Check for spoken missing-file references (e.g., "with missing_bridge.jpg" already caught above, or "గోదావరి బ్రిడ్జి")
        if (!plan.Inputs.Any(i => i.Role == PhotoRole.Background) &&
            (lower.Contains("గోదావరి బ్రిడ్జి") || lower.Contains("godavari bridge")))
        {
            plan.Inputs.Add(new PhotoInputSpec("bg_01", "godavari bridge", PhotoRole.Background, ExplicitlyNamed: true));
        }

        if (plan.Inputs.Count == 0 && activeState is not null && !string.IsNullOrWhiteSpace(activeState.OriginalSourcePath))
        {
            plan.Inputs.Add(new PhotoInputSpec("src_01", activeState.OriginalSourcePath, PhotoRole.Subject,
                ResolvedPath: activeState.OriginalSourcePath));
        }
    }

    private static (PhotoRgba? Color, string? Name) ExtractColorWithSelfCorrection(string raw, PhotoEditPlan plan)
    {
        var lower = raw.ToLowerInvariant();
        // Detect self-correction connector: "X... actually Y" / "X కాదు Y" / "not X, Y"
        var scMatch = Regex.Match(raw, @"(\w[\w\s]{0,16}?)(?:\.{2,}|…|\s*కాదు\s*|\s*actually\s*|\s*instead\s*)\s*([A-Za-z\u0C00-\u0C7F\u0900-\u097F\s]{2,20})", RegexOptions.IgnoreCase);
        if (scMatch.Success)
        {
            var leftColor = FindColorToken(scMatch.Groups[1].Value.ToLowerInvariant());
            var rightColor = FindColorToken(scMatch.Groups[2].Value.ToLowerInvariant());
            if (rightColor.Color is not null)
            {
                if (leftColor.Name is not null && !leftColor.Name.Equals(rightColor.Name, StringComparison.OrdinalIgnoreCase))
                    plan.SelfCorrections.Add(new PhotoSelfCorrection(leftColor.Name, rightColor.Name!, scMatch.Value.Trim()));
                return rightColor;
            }
        }

        return FindColorToken(lower);
    }

    private static (PhotoRgba? Color, string? Name) FindColorToken(string lower)
    {
        foreach (var tok in ColorTokensOrder)
        {
            if (lower.Contains(tok, StringComparison.OrdinalIgnoreCase))
                return (NamedColors[tok], tok);
        }
        return (null, null);
    }

    private static (double Strength, bool IsRelative, double? RelativeMultiplier) ExtractStrength(string raw, string lower)
    {
        var relBy = Regex.Match(raw, @"\b(?:by|increase\s+by|decrease\s+by|adjust\s+by)\s+(\d{1,3})\s*%", RegexOptions.IgnoreCase);
        if (relBy.Success && double.TryParse(relBy.Groups[1].Value, out var byPct))
            return (byPct / 100.0, true, null);

        var setTo = Regex.Match(raw, @"\b(?:to|at|opacity)\s+(\d{1,3})\s*%", RegexOptions.IgnoreCase);
        if (setTo.Success && double.TryParse(setTo.Groups[1].Value, out var toPct))
            return (toPct / 100.0, false, null);

        var barePct = Regex.Match(raw, @"(\d{1,3})\s*%");
        if (barePct.Success && double.TryParse(barePct.Groups[1].Value, out var pct))
        {
            bool rel = lower.Contains("పెంచు") || lower.Contains("తగ్గించు") || lower.Contains("more") || lower.Contains("less");
            return (pct / 100.0, rel, null);
        }

        if (lower.Contains("కొంచెం") || lower.Contains("slightly") || lower.Contains("a bit") || lower.Contains("subtle"))
            return (0.18, true, null);

        return (1.0, false, null);
    }

    private static bool IsTwoPhotoComposite(string lower)
    {
        return (lower.Contains("rendu photos") && lower.Contains("add cheyyi")) ||
               (lower.Contains("two photos") && (lower.Contains("second photo") || lower.Contains("first photo"))) ||
               (lower.Contains("second photo") && lower.Contains("first photo")) ||
               (lower.Contains("రెండు ఫోటో") && lower.Contains("రెండో")) ||
               (lower.Contains("person from photo two") && lower.Contains("photo one"));
    }

    private static string? FindClauseContaining(string raw, params string[] keywords)
    {
        var clauses = Regex.Split(raw, @"[.!?;\n]+").Select(c => c.Trim()).Where(c => c.Length > 0);
        foreach (var c in clauses)
        {
            if (keywords.Any(k => c.Contains(k, StringComparison.OrdinalIgnoreCase)))
                return c;
        }
        return null;
    }

    private static string DetectViewerSide(string lower, string defaultId)
    {
        if (lower.Contains("ఎడమవైపు") || lower.Contains("left person") || lower.Contains("person on the left") || lower.Contains("left side"))
            return "person_01";
        if (lower.Contains("కుడివైపు") || lower.Contains("right person") || lower.Contains("person on the right") || lower.Contains("right side"))
            return "person_02";
        return defaultId;
    }

    private static string ExtractBackgroundHint(string raw)
    {
        var file = Regex.Match(raw, @"([^\s""'“”<>|;,()]+\.(?:png|jpg|jpeg|webp))", RegexOptions.IgnoreCase);
        if (file.Success) return file.Groups[1].Value.Trim();
        if (raw.Contains("గోదావరి", StringComparison.Ordinal) || raw.Contains("godavari", StringComparison.OrdinalIgnoreCase))
            return "godavari bridge";
        if (raw.Contains("beach", StringComparison.OrdinalIgnoreCase) || raw.Contains("బీచ్", StringComparison.Ordinal))
            return "beach";
        if (raw.Contains("sunset", StringComparison.OrdinalIgnoreCase) || raw.Contains("సాయంత్రం", StringComparison.Ordinal))
            return "sunset background";
        return "replacement_background";
    }

    private static string? ExtractNamedFileHint(string raw, string which)
    {
        var m = Regex.Matches(raw, @"([A-Za-z0-9_\-]+\.(?:png|jpg|jpeg|webp))", RegexOptions.IgnoreCase);
        if (m.Count >= 2) return which == "first" ? m[0].Groups[1].Value : m[1].Groups[1].Value;
        return null;
    }

    private static string? ExtractQuotedDisplayText(string raw)
    {
        var m = Regex.Match(raw, "[‘'\"“]([^‘'\"”]{1,64})[’'\"”]");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static bool TryExtractUnfamiliarEffect(string raw, string lower, PhotoEditPlan plan, out string name, out Dictionary<string, string> parameters)
    {
        name = "";
        parameters = new Dictionary<string, string>();
        // Skip if already handled as plain warm/cool/pro/recolor/text without decorative mood keywords
        bool hasMood = lower.Contains("dreamy") || lower.Contains("haze") || lower.Contains("rim") || lower.Contains("grain") ||
                       lower.Contains("cinematic") || lower.Contains("bokeh") || lower.Contains("double exposure") ||
                       lower.Contains("glow") || lower.Contains("vintage") || lower.Contains("noir") ||
                       lower.Contains("black and white") || lower.Contains("cyberpunk") || lower.Contains("twilight") ||
                       lower.Contains("glassy") || lower.Contains("ether") || lower.Contains("mist") || lower.Contains("moody");
        if (!hasMood) return false;

        name = raw.Length > 80 ? raw[..80] : raw;
        if (lower.Contains("cyan") || lower.Contains("teal") || lower.Contains("twilight")) parameters["tintHex"] = "#38BDF8";
        else if (lower.Contains("golden") || lower.Contains("amber") || lower.Contains("sunset")) parameters["tintHex"] = "#F59E0B";
        else if (lower.Contains("magenta") || lower.Contains("cyberpunk")) parameters["tintHex"] = "#D946EF";
        else parameters["tintHex"] = "#8AB4F8";

        parameters["glow"] = (lower.Contains("glow") || lower.Contains("dreamy") || lower.Contains("haze") || lower.Contains("mist")) ? "0.28" : "0.10";
        parameters["vignette"] = (lower.Contains("moody") || lower.Contains("cinematic") || lower.Contains("noir") || lower.Contains("twilight")) ? "0.35" : "0.15";
        parameters["grain"] = lower.Contains("grain") || lower.Contains("vintage") || lower.Contains("film") ? "0.14" : "0.0";
        parameters["desaturate"] = (lower.Contains("black and white") || lower.Contains("noir")) ? "1.0" : (lower.Contains("vintage") ? "0.25" : "0.0");
        parameters["contrast"] = (lower.Contains("cinematic") || lower.Contains("moody") || lower.Contains("noir")) ? "1.14" : "1.06";
        parameters["discloseMissingPreset"] = "true";
        _ = plan;
        return true;
    }

    private static void AddChecklist(PhotoEditPlan plan, string userPhrase, string? sourceId, string target, PhotoOperation op,
        double? strength, bool isRelative, string expected)
    {
        plan.Checklist.Add(new PhotoEditChecklistItem(
            $"chk_{plan.Checklist.Count + 1:00}",
            userPhrase,
            sourceId,
            target,
            op,
            strength,
            isRelative,
            new List<string>(plan.ProtectedRegions),
            null,
            plan.Checklist.Count + 1,
            expected,
            "Reload output & verify protected-region diff and metadata."
        ));
    }

    private static void AddUnique(List<string> list, string val)
    {
        if (!list.Contains(val, StringComparer.OrdinalIgnoreCase)) list.Add(val);
    }
}
