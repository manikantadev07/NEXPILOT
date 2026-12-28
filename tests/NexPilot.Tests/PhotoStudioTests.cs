using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public class PhotoStudioTests
{
    [Fact]
    public void ComplexGodavariBridgeTeluguPromptPreservesAllConstraintsAndPreviewStop()
    {
        var prompt = "Downloads లో ఉన్న ఇద్దరు ఫ్రెండ్స్ ఫొటోను Photoshop లో ఓపెన్ చెయ్యి. ఎడమవైపు ఉన్న వ్యక్తి షర్ట్ మాత్రమే నేవీ బ్లూగా మార్చు. కుడివైపు వ్యక్తిని అసలు మార్చొద్దు. ఇద్దరి వెనుక సాయంత్రం గోదావరి బ్రిడ్జి కనిపించేలా నేను ఇచ్చిన ఫొటో పెట్టు. ముఖాలు అలాగే ఉంచు. ముందు ప్రివ్యూ చూపించు.";
        var proposal = CommandParser.TryParseLocal(prompt, 1);
        Assert.NotNull(proposal);
        Assert.Equal(ActionType.EditPhoto, proposal.Type);
        Assert.Equal("studio", proposal.Direction);
        Assert.Null(ActionDispatcher.ValidateProposal(proposal));

        var plan = PhotoIntentParser.ParseToPlan(prompt);
        Assert.Equal("photoshop", plan.EditorPreference);
        Assert.True(plan.EditorExplicitlyRequested);
        Assert.True(plan.PreviewOnly);
        Assert.False(plan.FinalExportRequested);
        Assert.Contains("faces", plan.ProtectedRegions);
        Assert.Contains("person_02", plan.ProtectedRegions);
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Adjust && s.Target == "person_01_shirt" && s.OnlyScope && s.ColorName == "నేవీ బ్లూ");
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Place && s.Target == "background");
        Assert.True(PhotoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario1_KeepBothPeopleReplaceBackgroundOnly()
    {
        var prompt = "ఈ ఫొటోలో ఇద్దరినీ అలాగే ఉంచి బ్యాక్‌గ్రౌండ్ మాత్రమే మార్చు.";
        var plan = PhotoIntentParser.ParseToPlan(prompt);
        Assert.Contains("person_01", plan.ProtectedRegions);
        Assert.Contains("person_02", plan.ProtectedRegions);
        Assert.Contains("faces", plan.ProtectedRegions);
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Place && s.Target == "background" && s.OnlyScope);
        Assert.True(PhotoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario2_LeftShirtRedAndRemoveRightHandBottleOnly()
    {
        var prompt = "ఎడమవైపు వ్యక్తి షర్ట్ రెడ్ చేయి. కుడివైపు వ్యక్తి చేతిలో ఉన్న బాటిల్ మాత్రమే తీసెయ్యి.";
        var plan = PhotoIntentParser.ParseToPlan(prompt);
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Adjust && s.Target == "person_01_shirt" && s.ColorName == "రెడ్");
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Retouch && s.Target == "person_02_hand_bottle" && s.OnlyScope);
        Assert.True(PhotoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario3_RomanizedTwoPhotoCompositeSeparatesRoles()
    {
        var prompt = "Rendu photos lo second photo nunchi person ni first photo lo add cheyyi.";
        var plan = PhotoIntentParser.ParseToPlan(prompt);
        Assert.Equal(2, plan.Inputs.Count);
        Assert.All(plan.Inputs, i => Assert.Equal(PhotoRole.Subject, i.Role));
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.Place && s.Target == "person_02");
        Assert.True(PhotoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario4_SelectiveUndoBackgroundPreservesShirtEdit()
    {
        var state = new PhotoProjectState
        {
            ProjectId = "p-test-01",
            RecipeSteps =
            [
                new("s1", PhotoOperation.Place, "background", LayerId: "layer_background", Enabled: true),
                new("s2", PhotoOperation.Adjust, "person_01_shirt", LayerId: "layer_person_01_shirt", ColorName: "red", Enabled: true)
            ]
        };

        var undoPrompt = "ఈ బ్యాక్‌గ్రౌండ్ వద్దు. ముందు ఉన్నదే పెట్టు. షర్ట్ కలర్ అలాగే ఉంచు.";
        var plan = PhotoIntentParser.ParseToPlan(undoPrompt, state);
        Assert.Equal("background", plan.UndoTargetLayer);
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.UndoLayerOnly && s.Target == "background");

        var replayed = PhotoProjectRegistry.DisableLayerOnly(state.RecipeSteps, "background");
        Assert.False(replayed[0].Enabled);
        Assert.True(replayed[1].Enabled); // Shirt recolor survives untouched!
    }

    [Fact]
    public void Scenario5_AaraTelugu4x5PreviewOnlyStopsBeforeExport()
    {
        var prompt = "ఈ ఫోటో మీద ‘ఆరా’ అని పెట్టు. 4:5 ప్రివ్యూ మాత్రమే చూపించు.";
        var plan = PhotoIntentParser.ParseToPlan(prompt);
        Assert.True(plan.PreviewOnly);
        Assert.False(plan.FinalExportRequested);
        Assert.Equal("4:5", plan.AspectRatio);
        Assert.Contains(plan.Steps, s => s.Operation == PhotoOperation.EditText && s.TextContent == "ఆరా" && s.FontFamily == "Nirmala UI");
        Assert.DoesNotContain(plan.Steps, s => s.Operation == PhotoOperation.Export);
        Assert.True(PhotoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario6_TransparentPngAcceptedAndTransparentJpegRejectedHonestly()
    {
        var pngPlan = PhotoIntentParser.ParseToPlan("Remove the background and save a transparent PNG.");
        Assert.True(pngPlan.TransparentOutput);
        Assert.Equal("png", pngPlan.ExportFormat);
        Assert.True(pngPlan.FinalExportRequested);
        Assert.True(PhotoPlanValidator.Validate(pngPlan).Valid);

        var jpgPlan = PhotoIntentParser.ParseToPlan("Remove the background and save a transparent JPEG.");
        Assert.True(jpgPlan.TransparentOutput);
        Assert.Equal("jpeg", jpgPlan.ExportFormat);
        var val = PhotoPlanValidator.Validate(jpgPlan);
        Assert.False(val.Valid);
        Assert.Contains(val.Errors, e => e.Contains("JPEG", StringComparison.OrdinalIgnoreCase) && e.Contains("PNG", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelfCorrectionAndRelativeVsAbsolutePercentagesAndConflictResolution()
    {
        var scPlan = PhotoIntentParser.ParseToPlan("Change left shirt to blue... actually green.");
        Assert.Single(scPlan.SelfCorrections);
        Assert.Equal("blue", scPlan.SelfCorrections[0].Discarded);
        Assert.Equal("green", scPlan.SelfCorrections[0].Chosen);
        Assert.Contains(scPlan.Steps, s => s.Operation == PhotoOperation.Adjust && s.ColorName == "green");

        var byPct = PhotoIntentParser.ParseToPlan("Lighten left shirt by 10%.");
        var byStep = byPct.Steps.First(s => s.Operation == PhotoOperation.Adjust);
        Assert.True(byStep.IsRelative);
        Assert.Equal(0.10, byStep.Strength, 3);

        var toPct = PhotoIntentParser.ParseToPlan("Set left shirt green to 10%.");
        var toStep = toPct.Steps.First(s => s.Operation == PhotoOperation.Adjust);
        Assert.False(toStep.IsRelative);
        Assert.Equal(0.10, toStep.Strength, 3);

        var conflict = PhotoIntentParser.ParseToPlan("Warm the whole image but leave the faces unchanged.");
        Assert.Contains("faces", conflict.ProtectedRegions);
        Assert.NotEmpty(conflict.Conflicts);
        Assert.True(PhotoPlanValidator.Validate(conflict).Warnings.Count > 0);
    }

    [Fact]
    public void NamedPhotoResolverNeverSubstitutesMissingFileAndHandlesDuplicatesAndUnicode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nexpilot_photo_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var recent = Path.Combine(tempDir, "recent_selfie.png");
            var dup1 = Path.Combine(tempDir, "friends_trip_1.png");
            var dup2 = Path.Combine(tempDir, "friends_trip_2.png");
            var teFile = Path.Combine(tempDir, "మణికంఠ_ఫోటో.png");
            File.WriteAllText(recent, "x");
            File.WriteAllText(dup1, "x");
            File.WriteAllText(dup2, "x");
            File.WriteAllText(teFile, "x");

            // Missing named file MUST fail cleanly — never substitute recent_selfie.png!
            var missing = PhotoProjectRegistry.ResolveNamedPhoto("missing_bridge.jpg", [tempDir], explicitlyNamed: true);
            Assert.False(missing.Found);
            Assert.True(missing.MissingExplicitFile);
            Assert.Empty(missing.Candidates);

            // Two matching files MUST ask numbered disambiguation question ("మొదటిదా, రెండోదా?")
            var dup = PhotoProjectRegistry.ResolveNamedPhoto("friends trip", [tempDir], explicitlyNamed: false);
            Assert.True(dup.Found);
            Assert.True(dup.Ambiguous);
            Assert.Equal(2, dup.Candidates.Count);
            Assert.Contains("మొదటిదా, రెండోదా?", dup.Question);

            // Unicode Telugu filename resolves accurately!
            var te = PhotoProjectRegistry.ResolveNamedPhoto("మణికంఠ_ఫోటో.png", [tempDir], explicitlyNamed: true);
            Assert.True(te.Found);
            Assert.False(te.Ambiguous);
            Assert.Equal(teFile, te.Candidates[0].Path);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void UnfamiliarEffectBatchCancelSpeechDedupeAndScriptInjectionGuard()
    {
        var fx = PhotoIntentParser.ParseToPlan("Apply a dreamy twilight cyan rim haze with soft film grain on this photo.");
        Assert.NotEmpty(fx.UnknownEffects);
        Assert.Contains(fx.Steps, s => s.Operation == PhotoOperation.SetEffect);

        var cancel = PhotoIntentParser.ParseToPlan("cancel batch");
        Assert.True(cancel.IsCancelRequest);

        var scriptAttack = new ActionProposal("c1", ActionType.EditPhoto, 1, Direction: "studio", Text: "eval(alert(1)) photo");
        Assert.NotNull(ActionDispatcher.ValidateProposal(scriptAttack));

        // Bare "open photoshop" MUST stay OpenApp (not hijacked by PhotoStudio!)
        var openPs = CommandParser.TryParseLocal("open photoshop", 1);
        Assert.NotNull(openPs);
        Assert.Equal(ActionType.OpenApp, openPs.Type);

        // Repeated speech within 3s window deduplicates cleanly
        var now = DateTimeOffset.UtcNow;
        var st = new PhotoProjectState { LastSpeechDedupeKey = "hello photo", LastSpeechAtUtc = now.AddSeconds(-1) };
        Assert.True(PhotoProjectRegistry.ShouldSkipDuplicateSpeech(st, "hello photo", now));
        Assert.False(PhotoProjectRegistry.ShouldSkipDuplicateSpeech(st, "hello photo", now.AddSeconds(5)));

        // Long brief stored safely under jobId without truncation (hermetic temp dir in unit test)
        var briefsDir = Path.Combine(Path.GetTempPath(), $"nexpilot_briefs_{Guid.NewGuid():N}");
        try
        {
            var longBrief = "Edit photo: " + new string('a', 1500);
            var path = PhotoProjectRegistry.SaveLongBrief("job-long-01", longBrief, briefsDir);
            Assert.Equal(longBrief, PhotoProjectRegistry.LoadLongBrief("job-long-01", briefsDir));
            Assert.True(File.Exists(path));
        }
        finally
        {
            try { Directory.Delete(briefsDir, true); } catch { }
        }
    }
}
