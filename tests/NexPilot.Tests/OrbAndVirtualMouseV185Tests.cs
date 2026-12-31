using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class OrbAndVirtualMouseV185Tests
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
    public void OverlayXaml_HasNoSideBlueArcs_SmallerOrbAndBar_AndHiddenChatBarByDefault()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "OverlayWindow.xaml"));

        // Calm medium-blue Orb (60x60) with no side arcs, hover-only × close, and glass chat bar
        Assert.Contains("x:Name=\"OrbButton\" Width=\"60\" Height=\"60\"", xaml);
        Assert.DoesNotContain("M 14,34 A 41,41", xaml);
        Assert.Contains("x:Name=\"OrbScale\"", xaml);
        Assert.Contains("x:Name=\"ReadyBar\" Width=\"236\" Height=\"40\"", xaml);
        Assert.Contains("PreviewMouseLeftButtonDown=\"ReadyBar_PreviewMouseLeftButtonDown\"", xaml);
        Assert.Contains("Visibility=\"Collapsed\"", xaml);
        Assert.Contains("x:Name=\"MicButton\" Grid.Column=\"2\" Width=\"30\" Height=\"30\"", xaml);
    }

    [Fact]
    public void OverlayCodeBehind_HidesBarDuringVoice_ShowsOnFallback_AndRestoresOrbOnMicClick()
    {
        var root = FindRepoRoot();
        var cs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "OverlayWindow.xaml.cs"));

        Assert.Contains("public void ShowVoiceFallbackBar(", cs);
        Assert.Contains("public void RestoreOrbOnlyMode()", cs);
        Assert.Contains("ReadyBar.Width = Math.Min(236, maxW - 32);", cs);
        Assert.Contains("AssistantState.Listening or AssistantState.Speaking", cs);
        Assert.Contains("RestoreOrbOnlyMode();\n        MicClicked?.Invoke();", cs.Replace("\r\n", "\n"));
    }

    [Fact]
    public void VirtualMouse_IsEnabledByDefault_AndGmailSendUsesVisibleCursorMove()
    {
        var s = new NexPilotSettings();
        Assert.True(s.AlwaysShowVirtualCursor);

        var root = FindRepoRoot();
        var defaults = File.ReadAllText(Path.Combine(root, "runtime.defaults.json"));
        Assert.Contains("\"version\": \"18.9.0\"", defaults);
        Assert.Contains("\"alwaysShowVirtualCursor\": true", defaults);

        var controller = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "AssistantController.cs"));
        Assert.Contains("_overlay.ShowVoiceFallbackBar(", controller);
        Assert.Contains("FindNamedControlBounds(ctx.ActiveWindowHandle, \"Send\")", controller);
    }
}
