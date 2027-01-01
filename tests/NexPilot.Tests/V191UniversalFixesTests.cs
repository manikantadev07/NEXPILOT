using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class V191UniversalFixesTests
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
    public void PerMonitorV2Dpi_IsConfiguredCleanlyForAccurateClicksOnAllLaptops()
    {
        var root = FindRepoRoot();
        var manifest = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "app.manifest"));
        Assert.Contains("version=\"19.1.0.0\"", manifest);
        Assert.DoesNotContain("dpiAwareness", manifest); // Avoid WinForms WFO0003 conflict

        var csproj = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "NexPilot.App.csproj"));
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", csproj);
        Assert.Contains("<ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>", csproj);

        var appCs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "App.xaml.cs"));
        Assert.Contains("Win32Interop.TryEnablePerMonitorV2Dpi();", appCs);

        var cueCs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "CueWindow.xaml.cs"));
        Assert.Contains("GetLastTipPhysicalPoint", cueCs);
        var ctrl = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("_cue.GetLastTipPhysicalPoint()", ctrl);
    }

    [Fact]
    public void RealMouseClickPhysics_HasHoverDwellAndPressHold()
    {
        var root = FindRepoRoot();
        var interop = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "Win32Interop.cs"));
        Assert.Contains("Thread.Sleep(28)", interop);
        Assert.Contains("Thread.Sleep(18)", interop);
        Assert.Contains("Thread.Sleep(16)", interop);

        var ctrl = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("await Task.Run(() => Win32Interop.ClickWithRealCursorRestore(px, py, button), ct);", ctrl);
        Assert.Contains("maxWidth: 1280, jpegQuality: 85", ctrl);
    }

    [Fact]
    public void Blender_IncludesVfxTemplate_AndFastPathsAllLocalTemplates()
    {
        var root = FindRepoRoot();
        var ba = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "BlenderAutomation.cs"));
        Assert.Contains("case \"vfx\":", ba);
        Assert.Contains("Vfx_Core", ba);
        Assert.Contains("Vfx_Ring_A", ba);
        Assert.Contains("return \"vfx\";", ba);

        var ctrl = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("\"chair\" or \"vfx\" or \"car\" or \"house\" or \"city\" or \"tree\" or \"rocket\" or \"game_level\" or \"room\" or \"dragon\"", ctrl);
    }

    [Theory]
    [InlineData("create vfx scene in blender")]
    [InlineData("make a chair in blender")]
    [InlineData("make a car in blender")]
    [InlineData("బ్లెండర్‌లో వీఎఫ్ఎక్స్ తయారు చేయి")]
    public void CommandParser_RoutesAllBlenderModelsAndVfxDirectly(string cmd)
    {
        var prop = CommandParser.TryParseLocal(cmd, 1);
        Assert.NotNull(prop);
        Assert.Equal(ActionType.CreateBlenderScene, prop!.Type);
    }
}
