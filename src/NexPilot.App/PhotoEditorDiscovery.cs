using System.Diagnostics;
using System.IO;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Discovers actually installed photo editors on this Windows machine and records
/// exact integration mode & capabilities. Never claims an empty folder or missing
/// app is usable, and never silently replaces an explicitly requested editor.
/// </summary>
public static class PhotoEditorDiscovery
{
    public static List<PhotoEditorInfo> DiscoverAll()
    {
        var list = new List<PhotoEditorInfo>
        {
            ProbePhotoshop(),
            ProbeLightroom(),
            ProbeGimp(),
            ProbeAffinityPhoto(),
            ProbePaintDotNet(),
            ProbeKrita(),
            ProbeMsPaint(),
            ProbeLocalLayeredEngine()
        };
        return list;
    }

    public static PhotoEditorInfo? FindByPreference(string? preference)
    {
        var pref = (preference ?? "auto").Trim().ToLowerInvariant();
        var all = DiscoverAll();
        if (pref is "auto" or "")
        {
            var ps = all.FirstOrDefault(e => e.Id == "photoshop" && e.Installed);
            if (ps is not null) return ps;
            return all.FirstOrDefault(e => e.Id == "local");
        }
        return all.FirstOrDefault(e => e.Id.Equals(pref, StringComparison.OrdinalIgnoreCase))
               ?? new PhotoEditorInfo(pref, pref, false, null, null, false, false, false, PhotoEditorCapability.Unavailable, "Editor not recognized or not installed.");
    }

    public static string BuildCapabilityReportMarkdown()
    {
        var rows = DiscoverAll().Select(e =>
            $"| {e.DisplayName} | {(e.Installed ? "Installed" : "Not installed")} | {e.Version ?? "-"} | {e.IntegrationMode} | Layers:{YesNo(e.SupportsLayers)}, Masks:{YesNo(e.SupportsMasks)}, Script:{YesNo(e.SupportsScripting)} | {e.Notes} |");
        return "| Editor | Status | Version | Integration | Capabilities | Notes |\n" +
               "| :--- | :--- | :--- | :--- | :--- | :--- |\n" +
               string.Join("\n", rows);
    }

    private static string YesNo(bool b) => b ? "Yes" : "No";

    private static PhotoEditorInfo ProbePhotoshop()
    {
        var adobeDirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Adobe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Adobe")
        };

        string? emptyFolderFound = null;
        foreach (var root in adobeDirs.Where(Directory.Exists))
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(root, "Adobe Photoshop*"))
                {
                    var exe = Path.Combine(dir, "Photoshop.exe");
                    if (File.Exists(exe))
                    {
                        var ver = SafeFileVersion(exe);
                        bool hasCom = CheckProgIdExists("Photoshop.Application");
                        return new PhotoEditorInfo(
                            "photoshop", "Adobe Photoshop", true, exe, ver,
                            SupportsLayers: true, SupportsMasks: true, SupportsScripting: true,
                            IntegrationMode: hasCom ? PhotoEditorCapability.DirectApiScript : PhotoEditorCapability.UiAutomation,
                            Notes: hasCom
                                ? "Photoshop.exe found and COM ProgID registered; supports reviewed JSX ExtendScript (.psd layers/masks/text)."
                                : "Photoshop.exe found; JSX launch via -r/CLI or UI Automation supported (COM ProgID not visible in current session).");
                    }
                    if (Directory.EnumerateFileSystemEntries(dir).Any() == false)
                        emptyFolderFound = dir;
                }
            }
            catch { }
        }

        var note = emptyFolderFound is not null
            ? $"Directory '{emptyFolderFound}' exists but is EMPTY (0 files — no Photoshop.exe installed)."
            : "Adobe Photoshop executable was not found on this machine.";
        return new PhotoEditorInfo("photoshop", "Adobe Photoshop", false, null, null, true, true, true,
            PhotoEditorCapability.Unavailable, note);
    }

    private static PhotoEditorInfo ProbeLightroom()
    {
        var path = FindFirstExe(
            [@"C:\Program Files\Adobe\Adobe Lightroom Classic\Lightroom.exe", @"C:\Program Files\Adobe\Adobe Lightroom CC\lightroom.exe"]);
        return path is not null
            ? new PhotoEditorInfo("lightroom", "Adobe Lightroom", true, path, SafeFileVersion(path), false, true, false,
                PhotoEditorCapability.UiAutomation, "Installed; non-destructive catalog edits require UI Automation/presets (no layer masks).")
            : new PhotoEditorInfo("lightroom", "Adobe Lightroom", false, null, null, false, true, false,
                PhotoEditorCapability.Unavailable, "Not installed on this machine.");
    }

    private static PhotoEditorInfo ProbeGimp()
    {
        var candidates = new List<string>();
        foreach (var root in new[] { @"C:\Program Files", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs" })
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var d in Directory.GetDirectories(root, "GIMP*"))
                {
                    var bin = Path.Combine(d, "bin");
                    if (!Directory.Exists(bin)) continue;
                    candidates.AddRange(Directory.GetFiles(bin, "gimp-*.exe").Where(f => !f.Contains("console", StringComparison.OrdinalIgnoreCase)));
                }
            }
            catch { }
        }
        var exe = candidates.FirstOrDefault() ?? FindOnPath("gimp-2.10.exe") ?? FindOnPath("gimp-3.0.exe");
        return exe is not null
            ? new PhotoEditorInfo("gimp", "GIMP", true, exe, SafeFileVersion(exe), true, true, true,
                PhotoEditorCapability.DirectApiScript, "Installed; supports Script-Fu/Python-Fu batch & .xcf layered projects.")
            : new PhotoEditorInfo("gimp", "GIMP", false, null, null, true, true, true,
                PhotoEditorCapability.Unavailable, "Not installed on this machine (installable via winget install GIMP.GIMP).");
    }

    private static PhotoEditorInfo ProbeAffinityPhoto()
    {
        var exe = FindFirstExe([@"C:\Program Files\Affinity\Photo 2\Photo.exe", @"C:\Program Files\Affinity\Photo\Photo.exe"]);
        return exe is not null
            ? new PhotoEditorInfo("affinity", "Affinity Photo", true, exe, SafeFileVersion(exe), true, true, false,
                PhotoEditorCapability.UiAutomation, "Installed; UI Automation required (limited external scripting API).")
            : new PhotoEditorInfo("affinity", "Affinity Photo", false, null, null, true, true, false,
                PhotoEditorCapability.Unavailable, "Not installed on this machine.");
    }

    private static PhotoEditorInfo ProbePaintDotNet()
    {
        var exe = FindFirstExe([@"C:\Program Files\paint.net\paintdotnet.exe"]);
        return exe is not null
            ? new PhotoEditorInfo("paint.net", "Paint.NET", true, exe, SafeFileVersion(exe), true, false, false,
                PhotoEditorCapability.UiAutomation, "Installed; supports layers via UI Automation, no native layer masks or scripting API.")
            : new PhotoEditorInfo("paint.net", "Paint.NET", false, null, null, true, false, false,
                PhotoEditorCapability.Unavailable, "Not installed on this machine.");
    }

    private static PhotoEditorInfo ProbeKrita()
    {
        var exe = FindFirstExe([@"C:\Program Files\Krita (x64)\bin\krita.exe"]);
        return exe is not null
            ? new PhotoEditorInfo("krita", "Krita", true, exe, SafeFileVersion(exe), true, true, true,
                PhotoEditorCapability.DirectApiScript, "Installed; supports Python scripting and .kra layered files.")
            : new PhotoEditorInfo("krita", "Krita", false, null, null, true, true, true,
                PhotoEditorCapability.Unavailable, "Not installed on this machine.");
    }

    private static PhotoEditorInfo ProbeMsPaint()
    {
        var exe = FindOnPath("mspaint.exe");
        return exe is not null
            ? new PhotoEditorInfo("mspaint", "Microsoft Paint", true, exe, SafeFileVersion(exe), false, false, false,
                PhotoEditorCapability.UiAutomation, "Installed (Windows Paint); basic viewing/cropping only — no programmatic layer/mask scripting.")
            : new PhotoEditorInfo("mspaint", "Microsoft Paint", false, null, null, false, false, false,
                PhotoEditorCapability.Unavailable, "mspaint.exe not found.");
    }

    private static PhotoEditorInfo ProbeLocalLayeredEngine()
    {
        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        var note = ffmpeg is not null
            ? "Built-in .NET 10 WPF + DirectWrite Telugu/Hindi shaper + PNG/JPEG WIC verifier + FFmpeg 9.1. Saves non-destructive layered folder projects (layers/, masks/, recipe.json, checkpoints/). Note: uses algorithmic masks (no neural rembg/SAM installed)."
            : "Built-in .NET 10 WPF + DirectWrite Telugu/Hindi shaper + PNG/JPEG WIC verifier. Saves non-destructive layered folder projects.";
        return new PhotoEditorInfo("local", "NexPilot Local Layered Engine", true, "built-in", "18.0.0",
            SupportsLayers: true, SupportsMasks: true, SupportsScripting: true,
            IntegrationMode: PhotoEditorCapability.DirectApiScript, Notes: note);
    }

    private static bool CheckProgIdExists(string progId)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(progId, writable: false);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindFirstExe(IEnumerable<string> paths) =>
        paths.FirstOrDefault(File.Exists);

    private static string? FindOnPath(string exe)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    private static string? SafeFileVersion(string exe)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(exe).FileVersion;
        }
        catch
        {
            return null;
        }
    }
}
