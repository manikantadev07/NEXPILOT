using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class VideoV182Tests
{
    [Fact]
    public void ColorGradeAndBeautyFilters_BuildRestrainedValidFfmpegChains()
    {
        var none = VideoProPresets.ResolveColorGrade(VideoColorGradePreset.None);
        Assert.Equal("", VideoProPresets.BuildColorGradeFilter(none));

        var warm = VideoProPresets.ResolveColorGrade(VideoColorGradePreset.CinematicWarm, beautySmooth: true);
        var f = VideoProPresets.BuildColorGradeFilter(warm);
        Assert.Contains("hqdn3d=", f);
        Assert.Contains("eq=brightness=", f);
        Assert.Contains("colorbalance=rm=", f);
    }

    [Fact]
    public void ChromaKeyAndSpeedRampAndXfade_ValidateBoundsHonestly()
    {
        var ck = VideoProPresets.BuildChromaKeyFilter(new VideoChromaKeySpec("#00B140", Similarity: 0.99, Blend: 0.01, Despill: true));
        Assert.Contains("chromakey=0x00B140:0.45:0.01", ck);
        Assert.Contains("despill=", ck);

        var (sf, pts, af) = VideoProPresets.BuildSpeedRampFilters(VideoSpeedRampMode.SlowMo05x);
        Assert.Equal(0.5, sf);
        Assert.Equal("setpts=2.0*PTS", pts);
        Assert.Equal("atempo=0.5", af);

        var badXfade = VideoProPresets.ResolveSafeXfade("dissolve", 0.3, 0.3, 0.8);
        Assert.False(badXfade.Ok);
        Assert.Equal("none", badXfade.TransitionName);

        var goodXfade = VideoProPresets.ResolveSafeXfade("crossfade", 4.0, 4.0, 0.5);
        Assert.True(goodXfade.Ok);
        Assert.Equal("fade", goodXfade.TransitionName);
        Assert.Equal(0.5, goodXfade.DurationSec, 2);
    }

    [Fact]
    public void MobileSafeZone_AndTitlePresets_AndMultiPlatformRepurpose()
    {
        var sz = VideoProPresets.ComputeMobileSafeBounds(1080, 1920, "9:16");
        Assert.True(sz.TopPx >= 200);
        Assert.True(sz.RightReservedRatio >= 0.14);
        Assert.True(sz.BottomReservedRatio >= 0.22);

        var preset = VideoProPresets.GetTitlePreset("godavari_gold");
        Assert.Equal("#F5C451", preset.TextColorHex);

        var tmpDir = Path.Combine(Path.GetTempPath(), $"np-vpreset-{Guid.NewGuid():N}");
        try
        {
            VideoProPresets.SaveCustomTitlePreset(new VideoTitlePreset("brand_cyan", "Brand Cyan", "Nirmala UI", "#22D3EE", "#22D3EE", "safe_lower"), tmpDir);
            var loaded = VideoProPresets.LoadAllTitlePresets(tmpDir);
            Assert.Contains(loaded, p => p.PresetId == "brand_cyan" && p.TextColorHex == "#22D3EE");
        }
        finally { try { Directory.Delete(tmpDir, true); } catch { } }

        var master = new VideoJobPlan { JobId = "ep01", TitleText = "తెలుగు టెస్ట్" };
        var (yt, shorts) = VideoProPresets.BuildMultiPlatformRepurpose(master);
        Assert.Equal("16:9", yt.AspectRatio);
        Assert.Equal(1920, yt.TargetWidth);
        Assert.Equal("9:16", shorts.AspectRatio);
        Assert.Equal(1080, shorts.TargetWidth);
        Assert.Equal(1920, shorts.TargetHeight);
        Assert.True(shorts.UseMobileSafeZone);
        Assert.Equal(-14.0, shorts.LoudnessTargetLufs);
    }

    [Fact]
    public void TutorialKnowledge_CitesBothSuppliedTeluguVideosAndDaVinciResolve()
    {
        var greenHits = VideoTutorialKnowledge.Search("green screen chroma key ఎలా", maxResults: 3);
        Assert.Contains(greenHits, h => h.SourceVideoId == "8jGjkIHhYdY");
        Assert.Contains(greenHits, h => h.SourceVideoId == "VEgEXeS_9Ik");

        var rampHits = VideoTutorialKnowledge.Search("speed ramp keyframe animation", maxResults: 2);
        Assert.Contains(rampHits, h => h.SourceVideoId == "VEgEXeS_9Ik" && h.Url.Contains("t="));

        var resHits = VideoTutorialKnowledge.Search("DaVinci Resolve Fusion Delta Keyer", maxResults: 2);
        Assert.Contains(resHits, h => h.Id == "dr-01");
    }

    [Fact]
    public void IntentParser_PicksUpTutorialFeaturesAndVersionIs18_2()
    {
        var p = VideoIntentParser.ParseToPlan("Make a cinematic warm beauty green screen 9:16 reel with crossfade, speed ramp, godavari gold title, and -14 lufs loudness");
        Assert.Equal(VideoColorGradePreset.CinematicWarm, p.ColorGradePreset);
        Assert.Equal("0x00B140", p.ChromaKeyHex);
        Assert.Equal("fade", p.TransitionType);
        Assert.Equal(VideoSpeedRampMode.DramaticEase, p.SpeedRampMode);
        Assert.Equal("godavari_gold", p.TitlePresetId);
        Assert.Equal(-14.0, p.LoudnessTargetLufs);
    }
}
