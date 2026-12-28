using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public class VideoStudioTests
{
    [Fact]
    public void Scenario1_OpeningGodavari30sReelAndFollowUpSelectiveRevision()
    {
        var prompt = "నేను సెలెక్ట్ చేసిన నాలుగు వీడియోలు, ఆరు ఫొటోలతో Premiere Proలో గోదావరి ట్రిప్‌కి 30 సెకన్ల రీల్ చేయి. మొదట బ్రిడ్జి షాట్ పెట్టు. ఆరు ఫొటోలూ వాడు. నేను మాట్లాడేటప్పుడు మ్యూజిక్ తగ్గించు. నేను ఇచ్చిన మ్యూజిక్ మాత్రమే వాడు. ‘గోదావరి జ్ఞాపకాలు’ అని తెలుగులో టైటిల్ పెట్టు. ముఖాలు కట్ అవ్వకుండా 9:16లో చేసి, Desktopలో MP4గా సేవ్ చెయ్యి.";
        var prop = CommandParser.TryParseLocal(prompt, 1);
        Assert.NotNull(prop);
        Assert.Equal(ActionType.EditVideo, prop.Type);
        Assert.Null(ActionDispatcher.ValidateProposal(prop));

        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.Equal(VideoEditorId.PremierePro, plan.EditorPreference);
        Assert.True(plan.EditorExplicitlyRequested);
        Assert.Equal(4, plan.ExpectedVideoCount);
        Assert.Equal(6, plan.ExpectedPhotoCount);
        Assert.Equal(30.0, plan.TargetDurationSec);
        Assert.True(plan.UseAllPhotos);
        Assert.True(plan.DuckMusicUnderSpeech);
        Assert.True(plan.SuppliedMusicOnly);
        Assert.True(plan.FaceSafeCrop);
        Assert.Equal("bridge", plan.OpeningShotHint);
        Assert.Equal("గోదావరి జ్ఞాపకాలు", plan.TitleText);
        Assert.Equal("9:16", plan.AspectRatio);
        Assert.Equal(1080, plan.TargetWidth);
        Assert.Equal(1920, plan.TargetHeight);
        Assert.True(plan.ExportRequested);
        Assert.False(plan.PreviewOnly);
        Assert.True(VideoPlanValidator.Validate(plan).Valid);

        // Follow-up: remove zoom ONLY on photo 3 + extend title by +1s conflict check against exact 30s (900f) runtime!
        var tl = new VideoTimeline
        {
            Fps = new RationalFps(30, 1),
            TotalFrames = 900,
            Clips = Enumerable.Range(1, 6).Select(i =>
                new VideoTimelineClip($"p_{i}", $"a_{i}", $"p{i}.png", VideoClipKind.Photo, 0, 0, 60, (i - 1) * 60, i * 60, EnableZoom: true, ZoomFactor: 1.08)).ToList(),
            Titles = [new VideoTitleSpec("t1", "గోదావరి జ్ఞాపకాలు", "Nirmala UI", 810, 900)]
        };
        var state = new VideoProjectState { ProjectId = plan.ProjectId, Timeline = tl };
        var fu = VideoIntentParser.ParseToPlan("మూడో ఫొటోకి జూమ్ తీసెయ్యి. టైటిల్ ఇంకో సెకను ఉంచు. మిగతావన్నీ అలాగే ఉండాలి.", state);
        Assert.Equal(3, fu.RemoveZoomPhotoIndex);
        Assert.Equal(1.0, fu.ExtendTitleSeconds);

        var rz = VideoProjectRegistry.RemoveZoomOnPhoto(tl, 3);
        Assert.True(rz.Ok);
        Assert.False(tl.Clips[2].EnableZoom); // photo 3 zoom removed
        Assert.True(tl.Clips[0].EnableZoom);  // photo 1 untouched
        Assert.True(tl.Clips[3].EnableZoom);  // photo 4 untouched

        // Title ends at 900f (exact 30s limit) -> must report conflict honestly!
        var ext = VideoProjectRegistry.ExtendTitleOverlay(tl, 1.0, exactSequenceDurationProtected: true, protectedMaxFrames: 900);
        Assert.False(ext.Ok);
        Assert.Contains("Conflict", ext.Message);
    }

    [Fact]
    public void Scenario2_Vn12Photos24sHardCutsNoZoomNoTransitionsNoMusic()
    {
        var prompt = "VNలో నేను ఇచ్చిన 12 ఫొటోలతో 24 సెకన్ల వీడియో చేయి. ఒక్కో ఫొటో రెండు సెకన్లు ఉండాలి. జూమ్, ట్రాన్సిషన్స్, మ్యూజిక్ వద్దు.";
        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.Equal(VideoEditorId.Vn, plan.EditorPreference);
        Assert.Equal(12, plan.ExpectedPhotoCount);
        Assert.Equal(24.0, plan.TargetDurationSec);
        Assert.Equal(2.0, plan.PhotoHoldSeconds);
        Assert.True(plan.PhotosOnly);
        Assert.False(plan.AllowZoom);
        Assert.False(plan.AllowTransitions);
        Assert.False(plan.AllowMusic);
        Assert.True(VideoPlanValidator.Validate(plan).Valid);
    }

    [Fact]
    public void Scenario3_Clip2RemoveFirst3sAndResyncTeluguCaptions()
    {
        var prompt = "రెండో క్లిప్‌లో మొదటి మూడు సెకన్లు తీసెయ్యి. మిగతా క్లిప్స్ మార్చొద్దు. తెలుగు సబ్‌టైటిల్స్ మళ్లీ సింక్ చెయ్యి.";
        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.Equal(VideoTrimMode.ClipSpecificRemoveStart, plan.TrimMode);
        Assert.Equal(2, plan.TrimClipIndex);
        Assert.Equal(3.0, plan.TrimDurationSec);
        Assert.True(plan.ResyncTeluguCaptions);

        var tl = new VideoTimeline
        {
            Fps = new RationalFps(30, 1),
            Clips =
            [
                new("c1", "a1", "v1.mp4", VideoClipKind.Video, 0, 0, 300, 0, 300),
                new("c2", "a2", "v2.mp4", VideoClipKind.Video, 0, 0, 300, 300, 600),
                new("c3", "a3", "v3.mp4", VideoClipKind.Video, 0, 0, 300, 600, 900)
            ],
            Captions =
            [
                new("cap1", 60, 180, "మొదటి డైలాగ్"),
                new("cap2", 420, 540, "రెండో డైలాగ్"),
                new("cap3", 660, 780, "మూడో డైలాగ్")
            ]
        };
        var (clips, caps, removed) = VideoProjectRegistry.RemoveIntervalWithRipple(tl, targetClipIndex: 1, 0, 90);
        Assert.Equal(90, removed);
        Assert.Equal(300, clips[0].DurationFrames);
        Assert.Equal(210, clips[1].DurationFrames); // clip 2 lost first 3s (90f)
        Assert.Equal(510, clips[2].TimelineInFrame); // clip 3 shifted left cleanly!
        Assert.Equal(60, caps[0].StartFrame);        // cap 1 unchanged
        Assert.Equal(330, caps[1].StartFrame);       // cap 2 rippled left by 90f!
        Assert.Equal(570, caps[2].StartFrame);       // cap 3 rippled left by 90f!
    }

    [Fact]
    public void Scenario4_DaVinciRightFaceBlurPreviewOnly()
    {
        var prompt = "DaVinci Resolveలో 10 నుంచి 15 సెకన్ల మధ్య కుడివైపు ఉన్న వ్యక్తి ముఖం మాత్రమే బ్లర్ చెయ్యి. ప్రివ్యూ చాలు.";
        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.Equal(VideoEditorId.DaVinciResolve, plan.EditorPreference);
        Assert.True(plan.PreviewOnly);
        Assert.False(plan.ExportRequested);
        Assert.Contains(plan.Steps, s => s.Operation == VideoJobOperation.PrivacyBlur && s.StartSec == 10 && s.EndSec == 15 && s.Target == "right_face");
    }

    [Fact]
    public void Scenario5_RomanizedMusicLowerKeepVoiceExactTitleNotChromaKey()
    {
        var prompt = "Ee video lo background music tagginchu, voice alage unchu. Last lo ‘మళ్లీ కలుద్దాం’ ani pettu.";
        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.True(plan.LowerBackgroundMusicOnly);
        Assert.True(plan.KeepVoiceIntact);
        Assert.Equal("మళ్లీ కలుద్దాం", plan.TitleText);
        Assert.Equal("end_card", plan.TitlePosition);
        // Must NOT trigger chroma key!
        Assert.DoesNotContain(plan.Steps, s => s.Operation == VideoJobOperation.Reframe);
    }

    [Fact]
    public void Scenario6_HindiKeepFirst10sKeepAudioPreviewOnly()
    {
        var prompt = "पहले दस सेकंड रखो, आवाज़ मत हटाना और सिर्फ़ प्रीव्यू दिखाओ।";
        var plan = VideoIntentParser.ParseToPlan(prompt);
        Assert.Equal(VideoTrimMode.KeepRange, plan.TrimMode);
        Assert.Equal(0, plan.TrimStartSec);
        Assert.Equal(10, plan.TrimEndSec);
        Assert.True(plan.KeepVoiceIntact);
        Assert.False(plan.RemoveAllAudio);
        Assert.True(plan.PreviewOnly);
        Assert.False(plan.ExportRequested);
    }

    [Fact]
    public void Scenario7_RationalFrameMathAndCutDistinctionsAndDurationConflict()
    {
        var fps = new RationalFps(30, 1);
        var full20s = new VideoTimelineClip("c1", "a1", "clip.mp4", VideoClipKind.Video, 0, 0, 600, 0, 600);

        // Keep [00:05, 00:12) => EXACTLY 210 frames
        Assert.Equal(210, VideoProjectRegistry.KeepInterval(full20s, 150, 360).DurationFrames);

        // Remove [00:05, 00:12) from 20s => EXACTLY 390 frames
        var tl = new VideoTimeline { Fps = fps, Clips = [full20s] };
        var (afterRipple, _, rem) = VideoProjectRegistry.RemoveIntervalWithRipple(tl, 0, 150, 360);
        Assert.Equal(210, rem);
        Assert.Equal(390, afterRipple.Sum(c => c.DurationFrames));

        // Mute keeps ALL 600 frames!
        VideoProjectRegistry.MuteClipOnly(tl, 0);
        Assert.Equal(600, tl.TotalFrames);
        Assert.True(tl.Clips[0].Muted);

        // Cut distinctions
        Assert.Equal(VideoTrimMode.CutAt, VideoIntentParser.ParseToPlan("cut at five seconds").TrimMode);
        var cutOutNoAnchor = VideoIntentParser.ParseToPlan("cut out five seconds");
        Assert.Equal(VideoTrimMode.CutOut, cutOutNoAnchor.TrimMode);
        Assert.True(VideoPlanValidator.Validate(cutOutNoAnchor).NeedsClarification);
        Assert.Equal(VideoTrimMode.KeepRange, VideoIntentParser.ParseToPlan("keep the first five seconds").TrimMode);
        Assert.Equal(VideoTrimMode.RemoveRange, VideoIntentParser.ParseToPlan("remove the first five seconds").TrimMode);

        // 10 photos × 3s = 30s > 15s conflict rejected BEFORE render!
        var conflict = VideoIntentParser.ParseToPlan("Make a 15 second video with 10 photos, 3 seconds each.");
        var val = VideoPlanValidator.Validate(conflict);
        Assert.False(val.Valid);
        Assert.Contains(val.Errors, e => e.Contains("Duration conflict"));
    }

    [Fact]
    public void SelfCorrectionFalsePositivesCancelDedupeLongBriefAndDslrBokeh()
    {
        var sc = VideoIntentParser.ParseToPlan("Make a 20 seconds… కాదు, 30 seconds reel.");
        Assert.Equal(30.0, sc.TargetDurationSec);
        Assert.Single(sc.SelfCorrections);

        var safeNeg = VideoIntentParser.ParseToPlan("In this video do not mute audio, no watermark, keep frame rate.");
        Assert.False(safeNeg.RemoveAllAudio);
        Assert.True(safeNeg.KeepVoiceIntact);
        Assert.Contains("watermark_logo", safeNeg.ForbiddenItems);

        Assert.True(VideoIntentParser.ParseToPlan("रुको").IsCancelRequest);
        Assert.True(VideoIntentParser.ParseToPlan("ఆపు").IsCancelRequest);

        var playSecond = VideoIntentParser.ParseToPlan("play the second clip");
        Assert.Equal(2, playSecond.PlayClipIndex);

        var dslr = PhotoIntentParser.ParseToPlan("ఈ ఫోటోను DSLR లాగా బొకే బ్యాక్‌గ్రౌండ్ బ్లర్ ఎడిట్ చెయ్.");
        Assert.Contains(dslr.Steps, s => s.Operation == PhotoOperation.SetEffect && s.Target == "dslr_portrait_bokeh");

        var attack = new ActionProposal("v1", ActionType.EditVideo, 1, Text: "powershell -c bad");
        Assert.NotNull(ActionDispatcher.ValidateProposal(attack));

        var briefsDir = Path.Combine(Path.GetTempPath(), $"nexpilot_vbrief_{Guid.NewGuid():N}");
        try
        {
            var longText = "Edit video: " + new string('v', 1500) + " end at 30 seconds.";
            VideoProjectRegistry.SaveLongBrief("vid-long-01", longText, briefsDir);
            Assert.Equal(longText, VideoProjectRegistry.LoadLongBrief("vid-long-01", briefsDir));
        }
        finally { try { Directory.Delete(briefsDir, true); } catch { } }
    }
}
