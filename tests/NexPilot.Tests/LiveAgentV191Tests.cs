using System.Diagnostics;
using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class LiveAgentV191Tests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "runtime.defaults.json")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate NexPilot repository root.");
    }

    [Fact]
    public void SentenceStreamSplitter_EmitsSentencesIncrementally_AndSkipsDecimalsAndJson()
    {
        var splitter = new SentenceStreamSplitter();
        Assert.Empty(splitter.Push("Version 18."));
        Assert.Empty(splitter.Push("9 is "));
        var s1 = splitter.Push("ready now. Next ");
        Assert.Single(s1);
        Assert.Equal("Version 18.9 is ready now.", s1[0]);

        var s2 = splitter.Push("sentence arrives! ");
        Assert.Single(s2);
        Assert.Equal("Next sentence arrives!", s2[0]);

        // Telugu danda + sentence boundary
        var s3 = splitter.Push("నమస్కారం! మీరు ఎలా ఉన్నారు? ");
        Assert.Equal(2, s3.Count);
        Assert.Equal("నమస్కారం!", s3[0]);
        Assert.Equal("మీరు ఎలా ఉన్నారు?", s3[1]);

        // JSON action line must NEVER be spoken aloud
        Assert.Empty(splitter.Push("{\"action\":\"open_app\",\"target\":\"Chrome\"}\n"));

        // Markdown formatting is cleaned and remaining tail flushes cleanly
        Assert.Empty(splitter.Push("**Done** opening `Chrome`"));
        var tail = splitter.Flush();
        Assert.Single(tail);
        Assert.Equal("Done opening Chrome", tail[0]);
    }

    [Fact]
    public void OllamaModelSelector_SelectsVisionCapableModelDistinctFromFastTextModel()
    {
        Assert.True(OllamaModelSelector.IsVisionCapable("gemma4:e4b"));
        Assert.True(OllamaModelSelector.IsVisionCapable("gemma4:e2b"));
        Assert.True(OllamaModelSelector.IsVisionCapable("gemma3:4b"));
        Assert.True(OllamaModelSelector.IsVisionCapable("qwen2.5vl:7b"));
        Assert.True(OllamaModelSelector.IsVisionCapable("llava:7b"));

        Assert.False(OllamaModelSelector.IsVisionCapable("gemma3:1b"));
        Assert.False(OllamaModelSelector.IsVisionCapable("qwen3:1.7b"));
        Assert.False(OllamaModelSelector.IsVisionCapable("qwen3:8b"));
        Assert.False(OllamaModelSelector.IsVisionCapable("llama3.2:3b"));

        var installed = new[] { "gemma3:1b", "qwen3:8b", "gemma4:e4b" };
        Assert.Equal("gemma3:1b", OllamaModelSelector.SelectSmallIntentTag(installed));
        Assert.Equal("gemma4:e4b", OllamaModelSelector.SelectVisionTag(installed));
        Assert.Null(OllamaModelSelector.SelectVisionTag(["gemma3:1b", "qwen3:1.7b"]));
    }

    [Fact]
    public void OllamaModelSelector_ParsesLiveMouseAndDragActionLines()
    {
        var dbl = OllamaModelSelector.ParseActionLine("{\"action\":\"double_click\",\"target\":\"README.md\"}", 1);
        Assert.NotNull(dbl);
        Assert.Equal(ActionType.DoubleClickScreenTarget, dbl!.Type);

        var rclick = OllamaModelSelector.ParseActionLine("{\"action\":\"right_click\",\"target\":\"Desktop\"}", 2);
        Assert.NotNull(rclick);
        Assert.Equal(ActionType.RightClickScreenTarget, rclick!.Type);

        var mv = OllamaModelSelector.ParseActionLine("{\"action\":\"move_mouse\",\"target\":\"Export\"}", 3);
        Assert.NotNull(mv);
        Assert.Equal(ActionType.MoveMouseToTarget, mv!.Type);

        var drag = OllamaModelSelector.ParseActionLine("{\"action\":\"drag_mouse\",\"target\":\"Clip 1\",\"targetTo\":\"Timeline\"}", 4);
        Assert.NotNull(drag);
        Assert.Equal(ActionType.DragMouseBetweenTargets, drag!.Type);
        Assert.Equal("Timeline", drag.TargetTo);
    }

    [Fact]
    public void SafetyGuard_FlagsDeleteSendAndPaymentActions_WithoutFalsePositives()
    {
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "Delete file"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "డిలీట్"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "Send message"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "మెసేజ్ పంపు"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "Place order"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "Checkout"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "చెల్లించు"));
        Assert.True(SafetyGuard.RequiresSensitiveConfirmation("delete_file", "notes.txt"));

        Assert.False(SafetyGuard.RequiresSensitiveConfirmation("click_screen_target", "Like button"));
        Assert.False(SafetyGuard.RequiresSensitiveConfirmation("open_app", "Google Chrome"));
        Assert.False(SafetyGuard.RequiresSensitiveConfirmation("switch_tab", "next"));
    }

    [Fact]
    public void FastRuleBenchmark_All20CommonCommandsResolveLocallyWithTimingReport()
    {
        string[] commands =
        [
            "open chrome", "open notepad", "open calculator", "next tab", "previous tab",
            "scroll down", "scroll up", "volume up", "volume down", "mute",
            "unmute", "battery percentage", "minimize window", "maximize window", "close tab",
            "క్రోమ్ ఓపెన్ చేయి", "నోట్పాడ్ ఓపెన్ చేయి", "పక్క ట్యాబ్", "కిందకి స్క్రోల్ చేయి", "వాల్యూమ్ పెంచు"
        ];

        var timer = new StageTimer();
        foreach (var cmd in commands)
        {
            var trace = timer.StartTrace(cmd);
            var sw = Stopwatch.StartNew();
            var prop = CommandParser.TryParseLocal(cmd, 1);
            sw.Stop();
            trace.MarkIntentMs(sw.ElapsedMilliseconds);
            trace.SetRoute("local_rule");
            var rec = trace.Complete();

            Assert.NotNull(prop);
            Assert.True(rec.TotalMs < 500, $"Expected fast local rule for '{cmd}', got {rec.TotalMs} ms");
        }

        var report = timer.BuildSummaryReport();
        Assert.Contains("NexPilot Timing Report (20 commands)", report);
        Assert.Contains("Slowest stage:", report);
        Assert.Contains("<=5s total: 100%", report);
    }

    [Fact]
    public void SourceWiring_HasVisionStreamingTakeoverMonitorAndQueuedTts()
    {
        var root = FindRepoRoot();

        var downloader = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "ResourceDownloaderService.cs"));
        Assert.Contains("StreamVisionChatAsync(", downloader);
        Assert.Contains("FindScreenTargetAsync(", downloader);
        Assert.Contains("SelectVisionTag(", downloader);
        Assert.Contains("num_gpu", downloader);

        var win32 = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "Win32Interop.cs"));
        Assert.Contains("UserTakeoverMonitor", win32);
        Assert.Contains("WH_MOUSE_LL", win32);
        Assert.Contains("WH_KEYBOARD_LL", win32);
        Assert.Contains("RunWithSyntheticMouseGuard", win32);

        var agent = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AgentLoopService.cs"));
        Assert.Contains("UserTakeoverMonitor(", agent);
        Assert.Contains("ObserveScreenWithFrameAsync(", agent);
        Assert.Contains("PREFER DIRECT TOOLS", agent);
        Assert.Contains("RequiresSensitiveConfirmation(", agent);

        var audio = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AudioService.cs"));
        Assert.Contains("EnqueueSentence(", audio);
        Assert.Contains("__QUEUE__:", audio);
        Assert.Contains("public bool IsSpeaking", audio);

        var controller = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("SentenceStreamSplitter", controller);
        Assert.Contains("StreamVisionChatAsync(", controller);
        Assert.Contains("_speech.EnqueueSentence(", controller);
        Assert.Contains("_bargeInFrames", controller);
        Assert.Contains("ShowLiveAgentStatus(", controller);
        Assert.Contains("ConfirmSensitiveAction", controller);
    }
}
