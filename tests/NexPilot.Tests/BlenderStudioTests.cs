using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public class BlenderStudioTests
{
    [Fact]
    public void VeenaNoDownloadTeluguRequestPreservesConstraints()
    {
        var prompt = "ఎలాంటి మోడల్ డౌన్‌లోడ్ చేయకు. చెక్కతో ఒక వీణ తయారు చేయి. తీగలు, మెట్లు, బిరడాలు విడివిడిగా ఎడిట్ చేయగలగాలి.";
        var plan = BlenderIntentParser.ParseToPlan(prompt);
        Assert.Equal(BlenderOperation.BuildModel, plan.Operation);
        Assert.True(plan.NoDownload);
        Assert.Contains("download", plan.NegativeConstraints);
        Assert.Single(plan.Objects);
        Assert.Equal("veena", plan.Objects[0].Kind);
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void FlyingFishLibraryUnseenComboParsesAndValidates()
    {
        var prompt = "చేప ఆకారంలో ఎగిరే లైబ్రరీ చేయి. రెక్కలు సోలార్ ప్యానెల్స్‌లా తెరుచుకోవాలి. లోపల పుస్తకాల అరలు కనిపించాలి.";
        var plan = BlenderIntentParser.ParseToPlan(prompt);
        Assert.Equal(BlenderOperation.BuildModel, plan.Operation);
        Assert.Contains(plan.Objects, o => o.Kind == "flying_library");
        Assert.True(plan.Render.FrameEnd >= 48);
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void RiverbankCountsAndTargetedSecondBoatOnlyEditResolveCleanly()
    {
        var create = BlenderIntentParser.ParseToPlan("నది ఒడ్డున మూడు పడవలు, రెండు ఇళ్లు, ఒక వంతెన పెట్టు.");
        Assert.Equal(3, create.Objects.First(o => o.Kind == "boat").Count);
        Assert.Equal(2, create.Objects.First(o => o.Kind == "house").Count);
        Assert.Equal(1, create.Objects.First(o => o.Kind == "bridge").Count);

        var state = new BlenderProjectState
        {
            ProjectId = create.ProjectId,
            ActiveBlendPath = @"C:\Temp\river.blend",
            Objects =
            [
                new("boat_01", "boat_01", "boat", ["boat", "పడవ", "boat 1"], 1),
                new("boat_02", "boat_02", "boat", ["boat", "పడవ", "boat 2"], 2),
                new("boat_03", "boat_03", "boat", ["boat", "పడవ", "boat 3"], 3),
                new("house_01", "house_01", "house", ["house", "ఇల్లు"], 4)
            ]
        };

        var edit = BlenderIntentParser.ParseToPlan("రెండో పడవకి మాత్రమే నీలం రంగు వేయి.", state);
        Assert.Equal(BlenderOperation.EditPart, edit.Operation);
        Assert.True(edit.Edit!.OnlyScope);
        Assert.NotNull(edit.Edit.ColorRgba);
        Assert.True(edit.Edit.ColorRgba!.B > edit.Edit.ColorRgba.R);

        var resolved = BlenderSceneRegistry.ResolveReference(state, edit.Edit.ObjectRef!);
        Assert.True(resolved.Found);
        Assert.False(resolved.Ambiguous);
        Assert.Equal("boat_02", resolved.Matches[0].ObjectId);

        // Ambiguous reference must ask one short question instead of guessing!
        var amb = BlenderSceneRegistry.ResolveReference(state, "పడవకి రంగు వేయి");
        Assert.True(amb.Found);
        Assert.True(amb.Ambiguous);
        Assert.NotNull(amb.Question);
    }

    [Fact]
    public void BowAndArrowWithoutLettersProducesBothObjectsAndNoTitle()
    {
        var plan = BlenderIntentParser.ParseToPlan("బంగారు ధనుస్సు అడ్డంగా, దాని మధ్యలో బాణం పైకి చూపించేలా 3D మోడల్ చేయి. అక్షరాలు వద్దు.");
        Assert.Equal(BlenderOperation.BuildModel, plan.Operation);
        Assert.False(plan.AllowLetters);
        Assert.Contains("letters", plan.NegativeConstraints);
        Assert.Contains(plan.Objects, o => o.Kind == "bow_and_arrow");
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void AaraTeluguTitlePreservesScriptAndBlocksGoldAndArrow()
    {
        var plan = BlenderIntentParser.ParseToPlan("ఆరా అనే తెలుగు మిస్టరీ సినిమాకి 12 సెకన్ల టైటిల్ వీడియో చేయి. వాన చినుకులు పడుతుంటే అద్దంలో అక్షరాలు కనిపించాలి. బంగారం, బాణం వద్దు.");
        Assert.Equal(BlenderOperation.CreateTitle, plan.Operation);
        Assert.Equal("ఆరా", plan.Title!.ScreenText);
        Assert.Equal("rain_glass_mirror", plan.Title.Motif);
        Assert.False(plan.Title.AllowGold);
        Assert.False(plan.Title.AllowArrow);
        Assert.Equal(288, plan.Render.FrameEnd);
        Assert.Equal(24, plan.Render.Fps);
        Assert.Equal("16:9", plan.Title.AspectRatio);
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);

        // Follow-up same scene vertical 9:16 edit preserving conjunct text 'దృష్టి'
        var ctx = new BlenderProjectState { ProjectId = plan.ProjectId, ActiveBlendPath = @"C:\Temp\aara.blend", AspectRatio = "16:9" };
        var vert = BlenderIntentParser.ParseToPlan("Use the same scene. Change only the title to 'దృష్టి'. Export a vertical 9:16 version.", ctx);
        Assert.Equal(BlenderOperation.CreateTitle, vert.Operation);
        Assert.True(vert.UseSameScene);
        Assert.Equal(plan.ProjectId, vert.ProjectId);
        Assert.Equal("దృష్టి", vert.Title!.ScreenText);
        Assert.Equal("9:16", vert.Title.AspectRatio);
        Assert.Equal(1080, vert.Render.Width);
        Assert.Equal(1920, vert.Render.Height);
    }

    [Fact]
    public void Hindi30SecondThreeSceneFilmBuildsThreeShots()
    {
        var plan = BlenderIntentParser.ParseToPlan("मेरी 30 सेकंड की रिकॉर्डिंग से तीन दृश्यों वाली छोटी फ़िल्म बनाओ।");
        Assert.Equal(BlenderOperation.CreateFilm, plan.Operation);
        Assert.Equal(30.0, plan.Film!.TotalDurationSec);
        Assert.Equal(3, plan.Film.Shots!.Count);
        Assert.Equal(720, plan.Render.FrameEnd);
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void BlenderVseConcatTrimAndFadeParsesCleanly()
    {
        var plan = BlenderIntentParser.ParseToPlan("బ్లెండర్‌లో ఈ రెండు వీడియోలు కలిపి, మొదటి క్లిప్‌లో మొదటి రెండు సెకన్లు తీసెయ్యి. చివర్లో ఫేడ్ అవుట్ పెట్టు.");
        Assert.Equal(BlenderOperation.EditVse, plan.Operation);
        Assert.Equal(2.0, plan.Vse!.Clips[0].TrimStartSec);
        Assert.True(plan.Vse.FadeOutSec > 0);
        Assert.True(plan.Vse.PreserveSource);
    }

    [Fact]
    public void NamedCarGlbImportNeverSubstitutesAndRequestsSelectedOnlyFbx()
    {
        var plan = BlenderIntentParser.ParseToPlan("Downloads లోని Car.glb ని ఈ సీన్‌లోకి తీసుకురా. ముందు చక్రాలు తిప్పి, కారుని మాత్రమే FBX గా ఎక్స్‌పోర్ట్ చెయ్యి.");
        Assert.Equal(BlenderOperation.ImportAsset, plan.Operation);
        Assert.Equal("Car.glb", plan.Asset!.FileName);
        Assert.True(plan.Asset.NoSubstitute);
        Assert.True(plan.SelectedOnlyExport);
        Assert.Contains("FBX", plan.ExportFormats);
        Assert.Equal("wheel", plan.Asset.IsolatePartKeyword);

        var tempDir = Path.Combine(Path.GetTempPath(), $"np-missing-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "UnrelatedOther.glb"), "x");
            Assert.Null(BlenderSceneRegistry.ResolveNamedAssetInFolder(tempDir, "Car.glb", noSubstitute: true));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ValidatorRejectsUnknownShapeAndConflictingNoLettersTitleAndRemoteDownloadWhenNoDownload()
    {
        var badShape = new BlenderScenePlan
        {
            ProjectName = "bad",
            Objects = [new("x", "X", "custom", Parts: [new("p1", "P1", "exec_python_evil", new(0, 0, 0), new(1, 1, 1))])]
        };
        Assert.False(BlenderPlanValidator.Validate(badShape).Valid);

        var conflict = new BlenderScenePlan
        {
            ProjectName = "badtitle",
            Operation = BlenderOperation.CreateTitle,
            AllowLetters = false,
            Title = new BlenderTitleSpec("TEST")
        };
        Assert.False(BlenderPlanValidator.Validate(conflict).Valid);

        var badDl = new BlenderScenePlan
        {
            ProjectName = "baddl",
            Operation = BlenderOperation.ImportAsset,
            NoDownload = true,
            Asset = new BlenderAssetRequest("import", SourcePreference: "https://example.com/model.glb")
        };
        Assert.False(BlenderPlanValidator.Validate(badDl).Valid);
    }

    [Fact]
    public void LongScreenplayIsNotRejectedByShortCommandLimit()
    {
        var longScript = new string('A', 6500);
        var p = new ActionProposal("b-long", ActionType.CreateBlenderScene, 1, Text: longScript, Reason: "brief-001");
        Assert.Null(ActionDispatcher.ValidateProposal(p));
    }

    [Fact]
    public void UnfamiliarObjectNeverRejectedByMissingPreset()
    {
        var plan = BlenderIntentParser.ParseToPlan("build a clockwork origami submarine with brass periscope");
        Assert.Equal(BlenderOperation.BuildModel, plan.Operation);
        Assert.Single(plan.Objects);
        Assert.Equal("generic_assembly", plan.Objects[0].Kind);
        Assert.True(BlenderPlanValidator.Validate(plan).Valid);
    }
}
