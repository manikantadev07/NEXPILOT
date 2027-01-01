using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class ResourceTierTests
{
    [Fact]
    public void LowSpecPc_SelectsUltraLightTier()
    {
        var hw = new HardwareProfile(TotalRamGb: 4.0, FreeDiskGb: 12.0, CpuCores: 4);
        var plan = ResourceTierPlanner.SelectBestTier(hw);
        Assert.Equal(ResourceTierId.UltraLight, plan.TierId);
        Assert.Equal("qwen3:1.7b", plan.OllamaModelTag);
        Assert.Equal("ggml-base.bin", plan.WhisperModelFile);
        Assert.All(plan.Items, i => Assert.True(i.ExpectedSha256 == "")); // Never fabricate SHA-256!
    }

    [Fact]
    public void StandardPc_SelectsBalancedTierWithExactPinnedHashes()
    {
        var hw = new HardwareProfile(TotalRamGb: 8.0, FreeDiskGb: 30.0, CpuCores: 8);
        var plan = ResourceTierPlanner.SelectBestTier(hw);
        Assert.Equal(ResourceTierId.Balanced, plan.TierId);
        Assert.Equal("qwen3:4b", plan.OllamaModelTag);
        var w = plan.Items.First(i => i.Role == "stt_model");
        var l = plan.Items.First(i => i.Role == "llm_model");
        Assert.Equal(OfflineManifest.WhisperSmallSha256, w.ExpectedSha256);
        Assert.Equal(OfflineManifest.Qwen3PlannerSha256, l.ExpectedSha256);
        Assert.Null(plan.Warning);
    }

    [Fact]
    public void FastPc_SelectsPerformanceTier()
    {
        var hw = new HardwareProfile(TotalRamGb: 16.0, FreeDiskGb: 80.0, CpuCores: 12);
        var plan = ResourceTierPlanner.SelectBestTier(hw);
        Assert.Equal(ResourceTierId.Performance, plan.TierId);
        Assert.Equal("qwen3:8b", plan.OllamaModelTag);
    }

    [Fact]
    public void SixGbGpuLaptop_SelectsBalancedForVramSpeed()
    {
        var hw = new HardwareProfile(TotalRamGb: 15.7, FreeDiskGb: 132.0, CpuCores: 16, GpuName: "NVIDIA GeForce RTX 3050 6GB Laptop GPU", GpuVramGb: 6.0);
        var plan = ResourceTierPlanner.SelectBestTier(hw, LocalEngineChoice.OllamaLocal);
        Assert.Equal(ResourceTierId.Balanced, plan.TierId);
        Assert.Equal("gemma4:e4b", plan.OllamaModelTag);
    }

    [Fact]
    public void HighEndGpuPc_SelectsStudioProTier()
    {
        var hw = new HardwareProfile(TotalRamGb: 32.0, FreeDiskGb: 200.0, CpuCores: 16, GpuName: "RTX", GpuVramGb: 12.0);
        var plan = ResourceTierPlanner.SelectBestTier(hw);
        Assert.Equal(ResourceTierId.StudioPro, plan.TierId);
        Assert.Equal("qwen3:14b", plan.OllamaModelTag);
    }

    [Fact]
    public void LowDiskSpace_ProducesHonestWarningAndDropsToUltraLight()
    {
        var hw = new HardwareProfile(TotalRamGb: 16.0, FreeDiskGb: 1.5, CpuCores: 8);
        var plan = ResourceTierPlanner.SelectBestTier(hw);
        Assert.Equal(ResourceTierId.UltraLight, plan.TierId);
        Assert.NotNull(plan.Warning);
        Assert.Contains("Low disk space", plan.Warning);
    }

    [Fact]
    public void OllamaEngineChoice_IncludesInAppInstallerAndModelTag()
    {
        var hw = new HardwareProfile(TotalRamGb: 16.0, FreeDiskGb: 80.0, CpuCores: 8);
        var plan = ResourceTierPlanner.SelectBestTier(hw, LocalEngineChoice.OllamaLocal);
        Assert.Contains(plan.Items, i => i.Role == "ollama_installer" && i.DownloadUrl == ResourceTierPlanner.OllamaOfficialInstallerUrl);
        Assert.Contains(plan.Items, i => i.Role == "ollama_model" && i.FileName == "gemma3:1b");
    }

    [Fact]
    public void FormatBytes_FormatsCorrectUnits()
    {
        Assert.Equal("512 B", ResourceTierPlanner.FormatBytes(512));
        Assert.Equal("1.5 KB", ResourceTierPlanner.FormatBytes(1536));
        Assert.Equal("465.4 MB", ResourceTierPlanner.FormatBytes(488_000_000L));
        Assert.Equal("2.33 GB", ResourceTierPlanner.FormatBytes(2_500_000_000L));
    }
}
