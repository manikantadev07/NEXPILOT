using System.Diagnostics;
using System.IO;
using System.Text;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record WebsiteSaveResult(bool Ok, string Message, string? ProjectDir = null, string? IndexPath = null);

/// <summary>
/// Writes generated responsive HTML/CSS/JS websites to Documents\NexPilot\WebProjects\ and opens them in the browser.
/// </summary>
public static class WebsiteAutomation
{
    public static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "NexPilot",
        "WebProjects");

    public static string? FindVsCodeExecutable()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "Code.exe");
        if (File.Exists(local)) return local;
        var pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "Code.exe");
        if (File.Exists(pf)) return pf;
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var cmd = Path.Combine(dir.Trim(), "code.cmd");
                if (File.Exists(cmd)) return cmd;
                var exe = Path.Combine(dir.Trim(), "Code.exe");
                if (File.Exists(exe)) return exe;
            }
            catch { }
        }
        return null;
    }

    public static async Task<WebsiteSaveResult> SaveAndOpenAsync(GeneratedWebsiteFiles site, CancellationToken ct)
    {
        try
        {
            var dir = Path.Combine(ProjectsRoot, $"{site.Slug}-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(dir);
            var utf8NoBom = new UTF8Encoding(false);
            var indexPath = Path.Combine(dir, "index.html");
            await File.WriteAllTextAsync(indexPath, site.IndexHtml, utf8NoBom, ct);
            await File.WriteAllTextAsync(Path.Combine(dir, "styles.css"), site.StylesCss, utf8NoBom, ct);
            await File.WriteAllTextAsync(Path.Combine(dir, "app.js"), site.AppJs, utf8NoBom, ct);
            await File.WriteAllTextAsync(Path.Combine(dir, "README.md"), site.ReadmeMd, utf8NoBom, ct);

            AppLogger.Info("WebStudio", $"Saved website '{site.BusinessName}' ({site.Category}) -> {dir}");

            var vsCode = FindVsCodeExecutable();
            if (vsCode is not null)
            {
                try
                {
                    var psi = new ProcessStartInfo(vsCode) { UseShellExecute = false, CreateNoWindow = true };
                    psi.ArgumentList.Add(dir);
                    Process.Start(psi);
                }
                catch { }
            }

            try
            {
                Process.Start(new ProcessStartInfo(indexPath) { UseShellExecute = true });
            }
            catch { }

            var extra = vsCode is not null ? " Opened in VS Code and your browser." : " Opened in your browser.";
            return new WebsiteSaveResult(true, site.Summary + extra, dir, indexPath);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("WebStudio", $"Website save failed: {ex.Message}");
            return new WebsiteSaveResult(false, $"Could not save website: {ex.Message}");
        }
    }
}
