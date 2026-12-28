using System.IO;
using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class OfflineModeTests
{
    [Fact]
    public void OfflinePolicy_RuntimeLocalOnlyBlocksNetwork()
    {
        var s = new NexPilotSettings { LocalOnly = true };
        Assert.True(OfflinePolicy.IsLocalOnly(s));
        Assert.False(OfflinePolicy.AllowsNetwork(s));
        Assert.Equal(NexPilotRuntimeMode.LocalOnly, OfflinePolicy.ResolveMode(s));
    }

    [Theory]
    [InlineData("ఆపు", true, "cancel_all")]
    [InlineData("Stop", true, "cancel_all")]
    [InlineData("రెండర్ ఆపు", true, "stop_render")]
    [InlineData("stop listening", true, "stop_listening")]
    [InlineData("pause playback", true, "pause_playback")]
    [InlineData("క్యాలిక్యులేటర్ ఓపెన్ చేయి", false, "none")]
    public void OfflinePolicy_ClassifiesHighPriorityStop(string utterance, bool expectedStop, string expectedScope)
    {
        var res = OfflinePolicy.ClassifyHighPriorityStop(utterance);
        Assert.Equal(expectedStop, res.IsStop);
        Assert.Equal(expectedScope, res.Scope);
    }

    [Fact]
    public void OfflinePolicy_RefusesOnlineOnlyButAllowsLocalDraftAndFiles()
    {
        Assert.True(OfflinePolicy.CheckOnlineOnlyRequest("send email to ravi now").RequiresInternet);
        Assert.True(OfflinePolicy.CheckOnlineOnlyRequest("search google for weather today").RequiresInternet);
        Assert.True(OfflinePolicy.CheckOnlineOnlyRequest("download model from sketchfab").RequiresInternet);
        Assert.True(OfflinePolicy.CheckOnlineOnlyRequest("book train ticket").RequiresInternet);

        Assert.False(OfflinePolicy.CheckOnlineOnlyRequest("draft email to ravi").RequiresInternet);
        Assert.False(OfflinePolicy.CheckOnlineOnlyRequest("ఈమెయిల్ డ్రాఫ్ట్ రాయి").RequiresInternet);
        Assert.False(OfflinePolicy.CheckOnlineOnlyRequest("క్యాలిక్యులేటర్ ఓపెన్ చేయి").RequiresInternet);
    }

    [Fact]
    public void OfflineManifest_PinsExactSha256AndRejectsEnglishOnlyWhisper()
    {
        var whisper = OfflineManifest.StarterModels.First(m => m.Id == "whisper-small-multilingual");
        var qwen = OfflineManifest.StarterModels.First(m => m.Id == "qwen3-4b-q4km-planner");

        Assert.Equal("ggml-small.bin", whisper.FileName);
        Assert.Equal("1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b", whisper.ExpectedSha256);
        Assert.Equal("Qwen3-4B-Q4_K_M.gguf", qwen.FileName);
        Assert.Equal("7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5", qwen.ExpectedSha256);

        Assert.True(OfflineManifest.IsForbiddenEnglishOnlyWhisper("ggml-small.en.bin"));
        Assert.True(OfflineManifest.IsForbiddenEnglishOnlyWhisper(@"C:\models\ggml-base.en.bin"));
        Assert.False(OfflineManifest.IsForbiddenEnglishOnlyWhisper("ggml-small.bin"));
    }

    [Fact]
    public void OfflineManifest_DetectsHashMismatch()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"np-off-hash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tmpDir, "ggml-small.bin"), [1, 2, 3, 4, 5]);
            var spec = OfflineManifest.StarterModels.First(m => m.Id == "whisper-small-multilingual");
            var res = OfflineManifest.VerifyModel(spec, tmpDir, computeFullHash: true);
            Assert.Equal(OfflineReadinessStatus.Failed, res.Status);
            Assert.Contains("SHA-256 mismatch", res.Message);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void OfflineActionPlanValidator_ValidatesStrictJsonAndRejectsAttacks()
    {
        var validJson = """
            {
              "jobId": "job-01",
              "sourceIds": ["img_01"],
              "delivery": "preview",
              "constraints": ["do not change faces"],
              "steps": [
                { "id": "s1", "op": "photo.inspect", "source": "img_01" },
                { "id": "s2", "op": "photo.recolor", "input": "s1", "target": "left shirt", "color": "blue" },
                { "id": "s3", "op": "photo.preview", "input": "s2", "destination": "project_previews" }
              ]
            }
            """;
        var ok = OfflineActionPlanValidator.ValidateJson(validJson, ["img_01"]);
        Assert.True(ok.Valid, string.Join("; ", ok.Errors));

        // Reject unknown root field
        var badField = validJson.Replace("\"jobId\": \"job-01\",", "\"jobId\": \"job-01\", \"exec\": \"cmd\",");
        Assert.False(OfflineActionPlanValidator.ValidateJson(badField, ["img_01"]).Valid);

        // Reject invented source ID
        var badSrc = validJson.Replace("\"img_01\"", "\"fake_99\"");
        Assert.False(OfflineActionPlanValidator.ValidateJson(badSrc, ["img_01"]).Valid);

        // Reject undeclared op
        var badOp = validJson.Replace("photo.inspect", "shell.run");
        Assert.False(OfflineActionPlanValidator.ValidateJson(badOp, ["img_01"]).Valid);

        // Reject invalid frame range exceeding source
        var badFrames = """
            {"jobId":"j","sourceIds":["v1"],"delivery":"final","constraints":[],"steps":[{"id":"s1","op":"video.keep_range","source":"v1","startFrame":0,"endFrameExclusive":500}]}
            """;
        Assert.False(OfflineActionPlanValidator.ValidateJson(badFrames, ["v1"], maxKnownFrames: 300).Valid);

        // Reject arbitrary script text
        var badScript = """
            {"jobId":"j","sourceIds":[],"delivery":"preview","constraints":[],"steps":[{"id":"s1","op":"photo.add_text","text":"import subprocess; os.system('calc')"}]}
            """;
        Assert.False(OfflineActionPlanValidator.ValidateJson(badScript, []).Valid);
    }

    [Fact]
    public void OfflineActionPlanValidator_ResolvesTeluguDurationSelfCorrection()
    {
        var dur = OfflineActionPlanValidator.ExtractCorrectedDurationSeconds("ఇరవై కాదు ముప్పై సెకన్లు");
        Assert.Equal(30, dur);
    }

    [Fact]
    public void OfflineVoiceBuffer_VadWakeDedupeAndSuppression()
    {
        var buf = new OfflineVoiceBuffer(preRollSec: 0.2, maxUtteranceSec: 2.0, endSilenceSec: 0.2, energyThreshold: 0.02f);

        var loud = MakePcm16Tone(samples: 640, amplitude: 12000);
        var silence = new byte[1280];

        // While assistant is speaking, output must be suppressed!
        Assert.Null(buf.PushChunk(loud, assistantSpeaking: true));
        Assert.False(buf.IsInSpeech);

        // Speak then pause -> finalize single in-memory utterance
        Assert.Null(buf.PushChunk(silence, assistantSpeaking: false));
        for (int i = 0; i < 8; i++) buf.PushChunk(loud, assistantSpeaking: false);
        OfflineUtteranceEvent? finalized = null;
        for (int i = 0; i < 12 && finalized is null; i++)
            finalized = buf.PushChunk(silence, assistantSpeaking: false);

        Assert.NotNull(finalized);
        Assert.True(finalized!.DurationSec >= 0.25);

        // Clipping detector
        var clippedBuf = new OfflineVoiceBuffer(endSilenceSec: 0.12);
        var clippedChunk = MakePcm16Tone(samples: 640, amplitude: 32700);
        for (int i = 0; i < 8; i++) clippedBuf.PushChunk(clippedChunk, false);
        OfflineUtteranceEvent? clipEv = null;
        for (int i = 0; i < 10 && clipEv is null; i++) clipEv = clippedBuf.PushChunk(silence, false);
        Assert.NotNull(clipEv);
        Assert.True(clipEv!.Clipped);

        // Wake phrase & dedupe
        var wake = OfflineVoiceBuffer.CheckWakePhrase("హే నెక్స్ పైలట్ క్యాలిక్యులేటర్ ఓపెన్ చేయి");
        Assert.True(wake.Matched);
        Assert.Equal("క్యాలిక్యులేటర్ ఓపెన్ చేయి", wake.Remainder);

        var now = DateTimeOffset.UtcNow;
        Assert.False(buf.ShouldDeduplicateTranscript("Stop", now));
        Assert.True(buf.ShouldDeduplicateTranscript("stop", now.AddSeconds(1)));
        Assert.False(buf.ShouldDeduplicateTranscript("stop", now.AddSeconds(4)));
    }

    [Fact]
    public void ReleaseFixtures_DeterministicParserChecks()
    {
        // 1. Calculator without planner loaded
        var calc = CommandParser.TryParseLocal("క్యాలిక్యులేటర్ ఓపెన్ చేయి", 1);
        Assert.NotNull(calc);
        Assert.Equal(ActionType.OpenApp, calc!.Type);
        Assert.Equal("Calculator", calc.Target);

        // 2. AlwaysShowVirtualCursor defaults true
        Assert.True(new NexPilotSettings().AlwaysShowVirtualCursor);

        // 3. Wooden 3-leg stool with exact cm dimensions and BOTH BLEND & GLB
        var stoolPlan = BlenderIntentParser.ParseToPlan(
            "బ్లెండర్‌లో చెక్కతో మూడు కాళ్ల స్టూల్ తయారు చేయి. ఎత్తు 45 సెంటీమీటర్లు. సీటు వ్యాసం 32 సెంటీమీటర్లు. BLEND, GLB రెండూ సేవ్ చేయి.");
        Assert.Equal(BlenderOperation.BuildModel, stoolPlan.Operation);
        Assert.Single(stoolPlan.Objects);
        var stool = stoolPlan.Objects[0];
        Assert.Equal("stool", stool.Kind);
        Assert.Equal("0.45", stool.InferredDefaults!["height_m"]);
        Assert.Equal("0.32", stool.InferredDefaults["seat_diameter_m"]);
        Assert.Equal("3", stool.InferredDefaults["leg_count"]);
        Assert.Contains("BLEND", stoolPlan.ExportFormats);
        Assert.Contains("GLB", stoolPlan.ExportFormats);

        // 4. Telugu title rain-glass 10s 24fps (240 frames), no gold, no arrow
        var titlePlan = BlenderIntentParser.ParseToPlan(
            "ఆరా అనే టైటిల్ వర్షం పడుతున్న అద్దంలో కనిపించేలా పది సెకన్ల వీడియో చేయి. బంగారం, బాణం వద్దు.");
        Assert.Equal(BlenderOperation.CreateTitle, titlePlan.Operation);
        Assert.Equal("ఆరా", titlePlan.Title!.ScreenText);
        Assert.Equal(240, titlePlan.Render.FrameEnd);
        Assert.False(titlePlan.Title.AllowGold);
        Assert.False(titlePlan.Title.AllowArrow);

        // 5. Video 6 photos 12s 30fps, no music, 1080p MP4 (360 frames, 60f each, AllowMusic=False)
        var videoPlan = VideoIntentParser.ParseToPlan(
            "నేను ఎంచుకున్న ఆరు ఫొటోలతో 12 సెకన్ల వీడియో చేయి. ఒక్కో ఫొటో రెండు సెకన్లు ఉంచు. మ్యూజిక్ వద్దు. 1080p MP4గా సేవ్ చేయి.");
        Assert.Equal(6, videoPlan.ExpectedPhotoCount);
        Assert.Equal(12.0, videoPlan.TargetDurationSec);
        Assert.Equal(2.0, videoPlan.PhotoHoldSeconds);
        Assert.False(videoPlan.AllowMusic);
        Assert.Equal("mp4", videoPlan.ExportFormat);
        Assert.True(VideoPlanValidator.Validate(videoPlan).Valid);
    }

    private static byte[] MakePcm16Tone(int samples, short amplitude)
    {
        var bytes = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            short v = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 16000.0) * amplitude);
            bytes[i * 2] = (byte)(v & 0xFF);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        return bytes;
    }
}
