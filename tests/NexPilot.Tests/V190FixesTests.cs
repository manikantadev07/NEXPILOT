using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class V190FixesTests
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

    [Theory]
    [InlineData("open new tab", "ctrl+t")]
    [InlineData("new tab open chey", "ctrl+t")]
    [InlineData("కొత్త ట్యాబ్ తెరవండి", "ctrl+t")]
    [InlineData("కొత్త ట్యాబ్ ఓపెన్ చెయ్యి", "ctrl+t")]
    [InlineData("ట్యాబ్ ఓపెన్ చెయ్", "ctrl+t")]
    [InlineData("close this tab", "ctrl+w")]
    [InlineData("tab close chey", "ctrl+w")]
    [InlineData("ఈ ట్యాబ్ క్లోజ్ చేయి", "ctrl+w")]
    [InlineData("ట్యాబ్ మూసివేయండి", "ctrl+w")]
    [InlineData("ట్యాబ్ మూసేయి", "ctrl+w")]
    public void BrowserTabOpenAndClose_NeverMisrouteToWrongTabSwitch(string command, string expectedKey)
    {
        var prop = CommandParser.TryParseLocal(command, 1);
        Assert.NotNull(prop);
        Assert.Equal(ActionType.PressKey, prop!.Type);
        Assert.Equal(expectedKey, prop.Target);
    }

    [Fact]
    public void Version_IsBumpedTo19_0_0_Everywhere()
    {
        var root = FindRepoRoot();
        Assert.Contains("<Version>19.1.0</Version>", File.ReadAllText(Path.Combine(root, "src", "NexPilot.Core", "NexPilot.Core.csproj")));
        Assert.Contains("<Version>19.1.0</Version>", File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "NexPilot.App.csproj")));
        Assert.Contains("<Version>19.1.0</Version>", File.ReadAllText(Path.Combine(root, "src", "NexPilot.Installer", "NexPilot.Installer.csproj")));
        Assert.Contains("Version=\"19.1.0.0\"", File.ReadAllText(Path.Combine(root, "packaging", "msix", "AppxManifest.xml")));
        Assert.Contains("\"version\": \"19.1.0\"", File.ReadAllText(Path.Combine(root, "proxy", "package.json")));
        Assert.Contains("version: \"19.1.0\"", File.ReadAllText(Path.Combine(root, "proxy", "api", "health.js")));
        Assert.Contains("private const string Version = \"19.1.0\";", File.ReadAllText(Path.Combine(root, "src", "NexPilot.Installer", "Program.cs")));
    }

    [Fact]
    public void Blender_BuildsChairTemplate_AndReusesSingleLiveWindow()
    {
        var root = FindRepoRoot();
        var ba = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "BlenderAutomation.cs"));
        Assert.Contains("case \"chair\":", ba);
        Assert.Contains("return \"chair\";", ba);
        Assert.Contains("Chair_SeatFrame", ba);
        Assert.Contains("Chair_BackTopRail", ba);
        Assert.Contains("BuildViewportFramingSnippet()", ba);
        Assert.Contains("BlenderStudioEngine.OpenInLiveBlender(", ba);
        // Never blindly report success before background build finishes
        Assert.DoesNotContain("if (!background)\n                return new BlenderRunResult(true, \"Opened Blender", ba);

        var bs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "BlenderStudioEngine.cs"));
        Assert.Contains("_liveBlenderPid", bs);
        Assert.Contains("nexpilot_live_bridge.py", bs);
        Assert.Contains("_np_poll_inbox", bs);
        Assert.Contains("view_selected()", bs);
    }

    [Fact]
    public void LaunchFlow_HasMoreDropdownDownloads_AndOrbHasNoSettingsContextMenu()
    {
        var root = FindRepoRoot();
        var lwXaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "LaunchWindow.xaml"));
        Assert.Contains("MoreDropdownMenu", lwXaml);
        Assert.Contains("Header=\"Downloads\"", lwXaml);
        Assert.Contains("Header=\"Settings\"", lwXaml);
        Assert.Contains("MenuOpenDownloads_Click", lwXaml);

        var lwCs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "LaunchWindow.xaml.cs"));
        Assert.Contains("HasCompletedResourceSetup()", lwCs);
        Assert.Contains("ShowScreen(HasCompletedResourceSetup() ? \"start\" : \"downloads\")", lwCs);

        var ovXaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "OverlayWindow.xaml"));
        Assert.DoesNotContain("Header=\"Settings\"", ovXaml);
        Assert.DoesNotContain("CtxSettings_Click", ovXaml);
    }

    [Fact]
    public void CursorIsSleekSkydiveSize_AndClickMatchingIsStrict()
    {
        var root = FindRepoRoot();
        var cueXaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "CueWindow.xaml"));
        Assert.Contains("Width=\"30\" Height=\"30\"", cueXaml);
        Assert.Contains("CenterX=\"6\" CenterY=\"6\"", cueXaml);

        var cueCs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "CueWindow.xaml.cs"));
        Assert.Contains("pressedScale = button == \"double\" ? 0.72 : 0.76", cueCs);
        Assert.Contains("1.05", cueCs);

        var uia = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "UiAutomationHelper.cs"));
        Assert.Contains("bestScore < 115", uia);
        Assert.Contains("depth < 2", uia);
    }
}
