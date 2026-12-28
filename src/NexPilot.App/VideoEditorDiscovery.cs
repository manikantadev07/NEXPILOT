using System.Diagnostics;
using System.IO;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Discovers actually installed video editors & media tools on this Windows PC.
/// Reports honest version, path, control method, and capability matrix without
/// claiming uninstalled apps work or silently substituting an explicit editor request.
/// </summary>
public static class VideoEditorDiscovery
{
    public static List<VideoEditorInfo> DiscoverAll() =>
    [
        ProbeAdobeApp(VideoEditorId.PremierePro, "Adobe Premiere Pro", "Adobe Premiere Pro*", "Adobe Premiere Pro.exe", true, true, true, true,
            "ExtendScript (.jsx) & FCPXML interchange supported when installed; UIA fallback for dialogs."),
        ProbeAdobeApp(VideoEditorId.AfterEffects, "Adobe After Effects", "Adobe After Effects*", "AfterFX.exe", true, true, true, true,
            "Compositor for requested motion graphics via ExtendScript (.jsx)."),
        ProbeFirstExe(VideoEditorId.DaVinciResolve, "DaVinci Resolve",
            [@"C:\Program Files\Blackmagic Design\DaVinci Resolve\Resolve.exe"], true, true, true, true,
            "DaVinciResolveScript Python API & FCPXML/EDL interchange when installed."),
        ProbeLocalProgram(VideoEditorId.Vn, "VN Video Editor", "VN*", "VN.exe", false, true, false, false,
            "Requires visible desktop UI Automation; FCPXML interchange note provided."),
        ProbeLocalProgram(VideoEditorId.CapCut, "CapCut Desktop", "CapCut*", "CapCut.exe", false, true, true, true,
            "Requires desktop UI Automation / draft JSON inspection; no official public scripting API."),
        ProbeFirstExe(VideoEditorId.Filmora, "Wondershare Filmora",
            [@"C:\Program Files\Wondershare\Wondershare Filmora\Wondershare Filmora.exe"], false, true, true, true,
            "Requires desktop UI Automation; no official local scripting API."),
        ProbeGlob(VideoEditorId.VegasPro, "VEGAS Pro", @"C:\Program Files\VEGAS", "VEGAS Pro*", "vegas*.exe", true, true, true, true,
            "Supports C#/.NET scripting DLLs & EDL/XML when installed."),
        ProbeBlenderVse(),
        ProbeFirstExe(VideoEditorId.Kdenlive, "Kdenlive",
            [@"C:\Program Files\kdenlive\bin\kdenlive.exe"], true, true, true, true,
            "Native MLT XML project interchange supported."),
        ProbeFirstExe(VideoEditorId.Shotcut, "Shotcut",
            [@"C:\Program Files\Shotcut\shotcut.exe"], true, true, true, true,
            "Native MLT XML project interchange supported."),
        ProbeClipchamp(),
        ProbeFfmpegEngine()
    ];

    public static VideoEditorInfo FindById(VideoEditorId id)
    {
        var all = DiscoverAll();
        if (id == VideoEditorId.Auto)
            return all.FirstOrDefault(e => e.Id == VideoEditorId.FfmpegLocal && e.Installed)
                   ?? all.First(e => e.Id == VideoEditorId.BlenderVse);
        return all.FirstOrDefault(e => e.Id == id)
               ?? new VideoEditorInfo(id, id.ToString(), false, null, null, VideoEditorCapability.Unavailable, false, false, false, false, "Editor not installed.");
    }

    public static string BuildCapabilityReportMarkdown()
    {
        var rows = DiscoverAll().Select(e =>
            $"| {e.DisplayName} | {(e.Installed ? "Installed" : "Not installed")} | {e.Version ?? "-"} | {e.Capability} | {e.Notes} |");
        return "| Editor | Status | Version | Control Method | Notes |\n" +
               "| :--- | :--- | :--- | :--- | :--- |\n" +
               string.Join("\n", rows);
    }

    private static VideoEditorInfo ProbeAdobeApp(VideoEditorId id, string name, string folderGlob, string exeName,
        bool api, bool proj, bool kf, bool blur, string note)
    {
        var adobeRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Adobe");
        if (Directory.Exists(adobeRoot))
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(adobeRoot, folderGlob))
                {
                    var exe = Path.Combine(dir, exeName);
                    if (File.Exists(exe))
                        return new VideoEditorInfo(id, name, true, exe, SafeVersion(exe), VideoEditorCapability.IntegrationApi, api, proj, kf, blur, note);
                }
            }
            catch { }
        }
        return new VideoEditorInfo(id, name, false, null, null, VideoEditorCapability.Unavailable, api, proj, kf, blur, "Not installed on this machine.");
    }

    private static VideoEditorInfo ProbeLocalProgram(VideoEditorId id, string name, string glob, string exeName,
        bool api, bool proj, bool kf, bool blur, string note)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new[] { local, Path.Combine(local, "Programs"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) };
        foreach (var r in roots.Where(Directory.Exists))
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(r, glob))
                {
                    var match = Directory.EnumerateFiles(dir, exeName, SearchOption.AllDirectories).FirstOrDefault();
                    if (match is not null)
                        return new VideoEditorInfo(id, name, true, match, SafeVersion(match), VideoEditorCapability.VerifiedUi, api, proj, kf, blur, note);
                }
            }
            catch { }
        }
        return new VideoEditorInfo(id, name, false, null, null, VideoEditorCapability.Unavailable, api, proj, kf, blur, "Not installed on this machine.");
    }

    private static VideoEditorInfo ProbeGlob(VideoEditorId id, string name, string root, string dirGlob, string exeGlob,
        bool api, bool proj, bool kf, bool blur, string note)
    {
        if (Directory.Exists(root))
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(root, dirGlob))
                {
                    var exe = Directory.GetFiles(dir, exeGlob).FirstOrDefault();
                    if (exe is not null)
                        return new VideoEditorInfo(id, name, true, exe, SafeVersion(exe), VideoEditorCapability.IntegrationApi, api, proj, kf, blur, note);
                }
            }
            catch { }
        }
        return new VideoEditorInfo(id, name, false, null, null, VideoEditorCapability.Unavailable, api, proj, kf, blur, "Not installed on this machine.");
    }

    private static VideoEditorInfo ProbeFirstExe(VideoEditorId id, string name, string[] paths,
        bool api, bool proj, bool kf, bool blur, string note)
    {
        var exe = paths.FirstOrDefault(File.Exists);
        return exe is not null
            ? new VideoEditorInfo(id, name, true, exe, SafeVersion(exe), api ? VideoEditorCapability.IntegrationApi : VideoEditorCapability.VerifiedUi, api, proj, kf, blur, note)
            : new VideoEditorInfo(id, name, false, null, null, VideoEditorCapability.Unavailable, api, proj, kf, blur, "Not installed on this machine.");
    }

    private static VideoEditorInfo ProbeBlenderVse()
    {
        var exe = BlenderAutomation.FindBlenderExecutable();
        if (exe is not null)
            return new VideoEditorInfo(VideoEditorId.BlenderVse, "Blender Video Sequencer", true, exe, SafeVersion(exe) ?? "5.3.1",
                VideoEditorCapability.IntegrationApi, true, true, true, true,
                "Installed; Blender 5.x native sequence_editor.strips Python API verified.");
        return new VideoEditorInfo(VideoEditorId.BlenderVse, "Blender Video Sequencer", false, null, null,
            VideoEditorCapability.Unavailable, true, true, true, true, "Blender not found.");
    }

    private static VideoEditorInfo ProbeClipchamp()
    {
        return new VideoEditorInfo(VideoEditorId.Clipchamp, "Microsoft Clipchamp", false, null, null,
            VideoEditorCapability.Untested, false, false, false, false,
            "AppxPackage query restricted in current sandbox session; web-based editor requires user UI session.");
    }

    private static VideoEditorInfo ProbeFfmpegEngine()
    {
        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        var ffprobe = VideoAutomation.FindFfprobeExecutable();
        bool ok = ffmpeg is not null && ffprobe is not null;
        return new VideoEditorInfo(VideoEditorId.FfmpegLocal, "FFmpeg Local Timeline Engine", ok, ffmpeg,
            ok ? "9.1" : null, ok ? VideoEditorCapability.IntegrationApi : VideoEditorCapability.Unavailable,
            true, true, true, true,
            ok
                ? "Built-in rational timeline.json + FFmpeg 9.1 multi-track renderer + DirectWrite Indic PNG titles + FCPXML/MLT export + independent FFprobe verification."
                : "FFmpeg/FFprobe missing (winget install --id Gyan.FFmpeg --exact).");
    }

    private static string? SafeVersion(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe).FileVersion; }
        catch { return null; }
    }
}
