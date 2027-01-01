using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class LocalOllamaStreamingV190Tests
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
    public void OllamaModelSelector_PicksGemma4On6GbGpu_AndCompactCpuModelWithoutGpu()
    {
        var gpuHw = new HardwareProfile(TotalRamGb: 16, FreeDiskGb: 60, CpuCores: 8, GpuName: "RTX 3060", GpuVramGb: 6.0);
        var gpuCandidates = OllamaModelSelector.BuildCandidateTags(gpuHw);
        Assert.Equal("gemma4:e4b", gpuCandidates[0]);
        Assert.Contains("qwen3:8b", gpuCandidates);

        var cpuHw = new HardwareProfile(TotalRamGb: 8, FreeDiskGb: 30, CpuCores: 4, GpuName: null, GpuVramGb: null);
        var cpuCandidates = OllamaModelSelector.BuildCandidateTags(cpuHw);
        Assert.Equal("gemma3:1b", cpuCandidates[0]);
        Assert.Contains("qwen3:1.7b", cpuCandidates);
        Assert.Contains("llama3.2:3b", cpuCandidates);
    }

    [Fact]
    public void OllamaModelSelector_SelectsSmallestInstalledIntentModel()
    {
        var picked = OllamaModelSelector.SelectSmallIntentTag(["qwen3:8b", "gemma4:e4b", "gemma3:1b"]);
        Assert.Equal("gemma3:1b", picked);
        Assert.Null(OllamaModelSelector.SelectSmallIntentTag([]));
    }

    [Fact]
    public void OllamaModelSelector_ParsesSafeActionLines_AndRejectsUnsafeOnes()
    {
        var openApp = OllamaModelSelector.ParseActionLine("{\"action\":\"open_app\",\"target\":\"Chrome\"}", 1);
        Assert.NotNull(openApp);
        Assert.Equal(ActionType.OpenApp, openApp!.Type);
        Assert.Equal("Chrome", openApp.Target);

        var tab = OllamaModelSelector.ParseActionLine("{\"action\":\"switch_tab\",\"direction\":\"next\"}", 2);
        Assert.NotNull(tab);
        Assert.Equal(ActionType.SwitchTab, tab!.Type);

        var vol = OllamaModelSelector.ParseActionLine("{\"action\":\"system_volume\",\"direction\":\"set\",\"amount\":40}", 3);
        Assert.NotNull(vol);
        Assert.Equal(ActionType.SystemVolume, vol!.Type);
        Assert.Equal(40, vol.Amount);

        Assert.Null(OllamaModelSelector.ParseActionLine("Just a friendly reply.", 4));
        Assert.Null(OllamaModelSelector.ParseActionLine("{\"action\":\"press_key\",\"target\":\"alt+f4\"}", 5));
        Assert.Null(OllamaModelSelector.ParseActionLine("{\"action\":\"open_site\",\"url\":\"http://evil.example\"}", 6));
    }

    [Fact]
    public void OllamaModelSelector_FriendlyErrorsAvoidTechnicalJargon()
    {
        Assert.Contains("Setup screen", OllamaModelSelector.FriendlyOllamaError("connection refused"));
        Assert.Contains("shorter command", OllamaModelSelector.FriendlyOllamaError("timed out"));
        Assert.Contains("1B-3B", OllamaModelSelector.FriendlyOllamaError("CUDA out of memory"));
        Assert.Contains("Download Offline Model", OllamaModelSelector.FriendlyOllamaError("HTTP 404 not found"));
    }

    [Fact]
    public void StageTimer_RecordsStagesAndReportsSlowestStep()
    {
        var timer = new StageTimer();
        var t1 = timer.StartTrace("open chrome", voiceInputMs: 80);
        t1.SetRoute("local_rule");
        t1.MarkIntentMs(2);
        t1.AddActionMs(45);
        t1.Complete();

        var t2 = timer.StartTrace("short question", voiceInputMs: 120);
        t2.SetRoute("ollama_stream");
        t2.MarkIntentMs(3);
        t2.MarkFirstToken();
        t2.MarkModelMs(620);
        t2.Complete();

        var report = timer.BuildSummaryReport();
        Assert.Contains("NexPilot Timing Report (2 commands)", report);
        Assert.Contains("Slowest stage:", report);
        Assert.Contains("intent_detection", report);
        Assert.Contains("first_token", report);
        Assert.Contains("action_execution", report);
        Assert.Contains("<=5s total:", report);
    }

    [Fact]
    public void SourceWiring_IncludesStreamingCancelWarmupAndOptionalAdvancedKeys()
    {
        var root = FindRepoRoot();
        var downloader = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "ResourceDownloaderService.cs"));
        Assert.Contains("StreamChatAsync(", downloader);
        Assert.Contains("EnsureServerRunningAsync(", downloader);
        Assert.Contains("ResolveBestOllamaTagAsync(", downloader);
        Assert.Contains("keep_alive", downloader);
        Assert.Contains("stream\"] = true", downloader);

        var controller = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("StageTimer _perf", controller);
        Assert.Contains("CancelActiveStream()", controller);
        Assert.Contains("LocalOllamaClient.StreamChatAsync(", controller);
        Assert.Contains("OllamaModelSelector.ParseActionLine(", controller);

        var lwXaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "LaunchWindow.xaml"));
        Assert.Contains("Advanced — Optional API Keys", lwXaml);
        Assert.Contains("DlEngineOllama", lwXaml);
    }
}
