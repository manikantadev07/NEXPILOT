using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class MinimalistSkyDiveV186Tests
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
    public void OverlayXaml_UsesCalmLowColorPalette_WithoutLoudNeonBlueGlows()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "OverlayWindow.xaml"));

        // Loud electric blue / cyan glows removed
        Assert.DoesNotContain("#008CFF", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#007BFF", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0D2B63", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#38BDF8", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0077FF", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0080FF", xaml, StringComparison.OrdinalIgnoreCase);

        // Compact 44x44 orb, collapsed 196x34 fallback bar, and Fastest Mode menu toggle preserved
        Assert.Contains("x:Name=\"OrbButton\" Width=\"44\" Height=\"44\"", xaml);
        Assert.Contains("x:Name=\"ReadyBar\" Width=\"196\" Height=\"34\"", xaml);
        Assert.Contains("x:Name=\"CtxFastestMode\"", xaml);
        Assert.Contains("Visibility=\"Collapsed\"", xaml);
        Assert.Contains("Color=\"#000000\"", xaml);
    }

    [Fact]
    public void CueWindowXaml_UsesCalmMonochromeCursor_AndHasClickThroughTeachingAnnotations()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "CueWindow.xaml"));
        var cs = File.ReadAllText(Path.Combine(root, "src", "NexPilot.App", "CueWindow.xaml.cs"));

        // Neon cursor tones replaced with calm frosted platinum/slate palette
        Assert.DoesNotContain("#34D399", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#6366F1", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#22D3EE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0EA5E9", xaml, StringComparison.OrdinalIgnoreCase);

        // Teaching annotation overlay elements present + click-through preserved
        Assert.Contains("IsHitTestVisible=\"False\"", xaml);
        Assert.Contains("x:Name=\"AnnotationRing\"", xaml);
        Assert.Contains("x:Name=\"AnnotationArrow\"", xaml);
        Assert.Contains("public void ShowTeachingAnnotation(", cs);
        Assert.Contains("clickThrough: true, nonActivating: true", cs);
    }

    [Theory]
    [InlineData("where is Export", "Export", null)]
    [InlineData("show me New Project in VN", "New Project", "VN")]
    [InlineData("VN లో New Project ఎక్కడ ఉంది", "New Project", "VN")]
    [InlineData("ఎక్స్‌పోర్ట్ ఎక్కడ ఉంది", "Export", null)]
    [InlineData("point to Save", "Save", null)]
    [InlineData("highlight File", "File", null)]
    public void CommandParser_ParsesTeachingAnnotationWithoutClicking(string input, string expectedTarget, string? expectedApp)
    {
        var prop = CommandParser.TryParseLocal(input, generation: 1);
        Assert.NotNull(prop);
        Assert.Equal(ActionType.HighlightTarget, prop!.Type);
        Assert.Equal(expectedTarget, prop.Target);
        Assert.Equal(expectedApp, prop.Reason);
        Assert.Null(ActionDispatcher.ValidateProposal(prop));
        Assert.Equal("highlight_target", ActionDispatcher.ActionTypeToToolName(ActionType.HighlightTarget));
    }

    [Theory]
    [InlineData("back", "alt+left")]
    [InlineData("go back", "alt+left")]
    [InlineData("వెనక్కి", "alt+left")]
    [InlineData("వెనక్కి వెళ్ళు", "alt+left")]
    [InlineData("go forward", "alt+right")]
    [InlineData("escape", "escape")]
    public void CommandParser_ParsesVoiceNavigationShortcuts(string input, string expectedKey)
    {
        var prop = CommandParser.TryParseLocal(input, generation: 1);
        Assert.NotNull(prop);
        Assert.Equal(ActionType.PressKey, prop!.Type);
        Assert.Equal(expectedKey, prop.Target);
        Assert.Null(ActionDispatcher.ValidateProposal(prop));
    }

    [Fact]
    public void SettingsStore_PersistsAndNormalizesSpeedMode()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"np-v186-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var settingsPath = Path.Combine(tmpDir, "settings.json");
            var defaultsPath = Path.Combine(tmpDir, "defaults.json");
            File.WriteAllText(defaultsPath, "{\"speedMode\":\"default\"}");
            var store = new SettingsStore(settingsPath, defaultsPath);

            var s = store.Load();
            Assert.Equal("default", s.SpeedMode);

            s.SpeedMode = "FASTEST";
            store.Save(s);
            Assert.Equal("fastest", store.Load().SpeedMode);

            s.SpeedMode = "turbo_invalid";
            SettingsStore.ValidateAndNormalize(s);
            Assert.Equal("default", s.SpeedMode);
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RuntimeDefaults_IsV186_WithSpeedModeDefault()
    {
        var root = FindRepoRoot();
        var defaults = File.ReadAllText(Path.Combine(root, "runtime.defaults.json"));
        Assert.Contains("\"version\": \"18.6.0\"", defaults);
        Assert.Contains("\"speedMode\": \"default\"", defaults);
    }
}
