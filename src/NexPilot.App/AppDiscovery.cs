using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Ultra-fast two-tier Windows app discovery:
/// - Tier 1 (synchronous, <50ms, ZERO PowerShell): Built-in apps, Registry App Paths, Start Menu .lnk,
///   direct Blender/Unity Editor executables, and persisted UWP cache from disk.
/// - Tier 2 (strictly background): refreshes UWP/Store apps via Get-StartApps and saves app_index.json.
/// </summary>
public sealed class AppDiscovery
{
    private readonly object _gate = new();
    private List<InstalledAppEntry>? _fastCache;
    private List<InstalledAppEntry>? _fullCache;
    private bool _uwpRefreshStarted;
    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NexPilot",
        "app_index.json");

    private static readonly (string Name, string Target)[] BuiltInApps =
    [
        ("Calculator", "calc.exe"),
        ("Notepad", "notepad.exe"),
        ("File Explorer", "explorer.exe"),
        ("Paint", "mspaint.exe"),
        ("Settings", "ms-settings:"),
        ("Microsoft Edge", "msedge.exe"),
        ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
        ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
        ("Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")),
        ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        ("Microsoft Store", "ms-windows-store:")
    ];

    /// <summary>
    /// Fast Tier-1 scan with zero PowerShell spawn (typically 10-40ms).
    /// </summary>
    public IReadOnlyList<InstalledAppEntry> GetInstalledAppsFast(bool forceRefresh = false)
    {
        lock (_gate)
        {
            if (!forceRefresh && _fullCache is not null) return _fullCache;
            if (!forceRefresh && _fastCache is not null) return _fastCache;
        }

        var list = new List<InstalledAppEntry>(128);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, string target, string source)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(target)) return;
            if (seen.Add(name.Trim()))
                list.Add(new InstalledAppEntry(name.Trim(), target.Trim(), source));
        }

        // 1. Built-in Windows apps & folders (instant)
        foreach (var (name, target) in BuiltInApps)
            Add(name, target, "BuiltIn");

        // 2. Direct Blender & Unity installs (instant)
        var blenderExe = BlenderAutomation.FindBlenderExecutable();
        if (!string.IsNullOrWhiteSpace(blenderExe))
            Add("Blender", blenderExe, "DirectInstall");

        var unityEditor = UnityAutomation.FindUnityEditorExecutable();
        if (!string.IsNullOrWhiteSpace(unityEditor))
            Add("Unity Editor", unityEditor, "DirectInstall");

        var unityHub = UnityAutomation.FindUnityHubExecutable();
        if (!string.IsNullOrWhiteSpace(unityHub))
            Add("Unity Hub", unityHub, "DirectInstall");

        // 3. Registry App Paths (64-bit AND 32-bit WOW6432Node views across HKLM & HKCU)
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                    if (key is null) continue;
                    foreach (var subName in key.GetSubKeyNames())
                    {
                        using var sub = key.OpenSubKey(subName);
                        var path = sub?.GetValue("") as string;
                        if (string.IsNullOrWhiteSpace(path)) continue;
                        var clean = path.Trim().Trim('"');
                        if (File.Exists(clean))
                            Add(Path.GetFileNameWithoutExtension(subName), clean, "AppPaths");
                    }
                }
                catch { }
            }
        }

        // 3b. Direct standard install paths (instant fallback on restricted/clean PCs without App Paths entries)
        foreach (var (name, candidatePath) in EnumerateKnownDirectInstallPaths())
        {
            try
            {
                if (File.Exists(candidatePath))
                    Add(name, candidatePath, "DirectInstall");
            }
            catch { }
        }

        // 4. Start Menu & Desktop shortcuts (.lnk)
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        ];
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            try
            {
                var opt = root.Contains("Desktop", StringComparison.OrdinalIgnoreCase)
                    ? SearchOption.TopDirectoryOnly
                    : SearchOption.AllDirectories;
                foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", opt))
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(name, lnk, "Shortcut");
                }
            }
            catch { }
        }

        // 5. Merge previously persisted UWP/Store entries from disk (instant, zero PowerShell!)
        foreach (var cached in LoadDiskCache())
            Add(cached.Name, cached.LaunchTarget, cached.Source);

        lock (_gate)
        {
            _fastCache = list;
        }
        return list;
    }

    public IReadOnlyList<InstalledAppEntry> GetInstalledApps(bool forceRefresh = false)
    {
        var fast = GetInstalledAppsFast(forceRefresh);
        if (!forceRefresh)
        {
            StartBackgroundUwpRefreshIfNeeded();
            return fast;
        }

        return RefreshWithPackagedApps(fast);
    }

    private IReadOnlyList<InstalledAppEntry> RefreshWithPackagedApps(IReadOnlyList<InstalledAppEntry> baseList)
    {
        var list = new List<InstalledAppEntry>(baseList);
        var seen = new HashSet<string>(list.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var packaged = new List<InstalledAppEntry>();

        try
        {
            var psi = new ProcessStartInfo("powershell",
                "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Get-StartApps | ForEach-Object { $_.Name + '|' + $_.AppID }\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is not null)
            {
                var readTask = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(3500))
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                }
                var output = readTask.Wait(1000) ? readTask.Result : "";
                foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    var sep = line.IndexOf('|');
                    if (sep <= 0) continue;
                    var name = line[..sep].Trim();
                    var appId = line[(sep + 1)..].Trim();
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(appId))
                    {
                        var entry = new InstalledAppEntry(name, $"shell:AppsFolder\\{appId}", "Packaged");
                        packaged.Add(entry);
                        if (seen.Add(name))
                            list.Add(entry);
                    }
                }
            }
        }
        catch { }

        if (packaged.Count > 0)
            SaveDiskCache(packaged);

        lock (_gate)
        {
            _fullCache = list;
        }
        return list;
    }

    private void StartBackgroundUwpRefreshIfNeeded()
    {
        lock (_gate)
        {
            if (_uwpRefreshStarted || _fullCache is not null) return;
            _uwpRefreshStarted = true;
        }
        _ = Task.Run(() =>
        {
            try
            {
                var fast = GetInstalledAppsFast();
                RefreshWithPackagedApps(fast);
            }
            catch { }
        });
    }

    public InstalledAppEntry? Resolve(string requested)
    {
        var canonical = CommandParser.NormalizeAppAlias(requested);
        var apps = GetInstalledAppsFast();
        var match = MatchApp(apps, canonical);
        if (match is not null)
        {
            StartBackgroundUwpRefreshIfNeeded();
            return match;
        }

        // Only if missing from Tier 1 + disk cache, check full UWP scan
        IReadOnlyList<InstalledAppEntry>? full;
        lock (_gate) full = _fullCache;
        if (full is null)
            full = RefreshWithPackagedApps(apps);

        return MatchApp(full, canonical);
    }

    private static InstalledAppEntry? MatchApp(IReadOnlyList<InstalledAppEntry> apps, string canonical)
    {
        var exact = apps.FirstOrDefault(a => a.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        if (canonical.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Equals("chrome", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Chrome", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Equals("msedge", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Edge", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Blender", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Contains("Blender", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Unity Hub", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Equals("Unity Editor", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Unity", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Unreal Engine", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Contains("Unreal", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Epic Games", StringComparison.OrdinalIgnoreCase));

        return apps.FirstOrDefault(a => a.Name.Contains(canonical, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<(string Name, string Path)> EnumerateKnownDirectInstallPaths()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var items = new (string Name, string Rel)[]
        {
            ("Google Chrome", @"Google\Chrome\Application\chrome.exe"),
            ("Microsoft Edge", @"Microsoft\Edge\Application\msedge.exe"),
            ("Brave", @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            ("Firefox", @"Mozilla Firefox\firefox.exe"),
            ("Visual Studio Code", @"Microsoft VS Code\Code.exe"),
            ("VLC", @"VideoLAN\VLC\vlc.exe"),
            ("OBS Studio", @"obs-studio\bin\64bit\obs64.exe"),
            ("DaVinci Resolve", @"Blackmagic Design\DaVinci Resolve\Resolve.exe"),
            ("CapCut", @"CapCut\Apps\CapCut.exe"),
            ("VN", @"VN\VN.exe"),
            ("Telegram", @"Telegram Desktop\Telegram.exe"),
            ("Discord", @"Discord\Update.exe"),
            ("Spotify", @"Spotify\Spotify.exe"),
            ("7-Zip", @"7-Zip\7zFM.exe"),
            ("WinRAR", @"WinRAR\WinRAR.exe")
        };

        foreach (var root in new[] { pf, pf86, local, Path.Combine(local, "Programs") })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            foreach (var (name, rel) in items)
                yield return (name, Path.Combine(root, rel));
        }

        // Handle versioned Adobe Photoshop / Premiere folders across standard roots
        foreach (var root in new[] { pf, pf86 })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var adobe = Path.Combine(root, "Adobe");
            if (!Directory.Exists(adobe)) continue;
            IEnumerable<string> dirs = [];
            try { dirs = Directory.GetDirectories(adobe); } catch { }
            foreach (var dir in dirs)
            {
                var leaf = Path.GetFileName(dir);
                if (leaf.Contains("Photoshop", StringComparison.OrdinalIgnoreCase))
                    yield return ("Adobe Photoshop", Path.Combine(dir, "Photoshop.exe"));
                else if (leaf.Contains("Premiere", StringComparison.OrdinalIgnoreCase))
                    yield return ("Adobe Premiere Pro", Path.Combine(dir, "Adobe Premiere Pro.exe"));
            }
        }
    }

    public static string? ResolveKnownShellExe(string appNameOrCanonical) =>
        CommandParser.NormalizeAppAlias(appNameOrCanonical).ToLowerInvariant() switch
        {
            "google chrome" or "chrome" => "chrome.exe",
            "microsoft edge" or "edge" => "msedge.exe",
            "firefox" => "firefox.exe",
            "brave" => "brave.exe",
            "notepad" => "notepad.exe",
            "calculator" or "calc" => "calc.exe",
            "paint" => "mspaint.exe",
            "file explorer" or "explorer" => "explorer.exe",
            "visual studio code" or "vs code" or "vscode" => "code.cmd",
            _ => null
        };

    public bool TryLaunchDirectShellFallback(string appName, out string? error)
    {
        error = null;
        var exe = ResolveKnownShellExe(appName);
        if (string.IsNullOrWhiteSpace(exe)) return false;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryLaunch(InstalledAppEntry entry, out string? error)
    {
        error = null;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = entry.LaunchTarget,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception firstEx)
        {
            // Fallback 1: Packaged AppsFolder URIs launch reliably through explorer.exe on restricted PCs
            if (entry.LaunchTarget.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", entry.LaunchTarget) { UseShellExecute = true });
                    return true;
                }
                catch { }
            }

            // Fallback 2: Known shell executable name (handles stale .lnk or moved browser shortcut)
            if (TryLaunchDirectShellFallback(entry.Name, out _))
                return true;

            error = firstEx.Message;
            return false;
        }
    }

    public bool TryFocusExistingWindow(string nameOrProcess)
    {
        var canonical = CommandParser.NormalizeAppAlias(nameOrProcess);
        try
        {
            var hwnd = Win32Interop.FindVisibleWindowByTitleOrProcess(canonical);
            if (hwnd != IntPtr.Zero)
                return Win32Interop.ForceForegroundWindow(hwnd);
        }
        catch { }
        return false;
    }

    public void WarmUpAsync() => _ = Task.Run(() =>
    {
        try
        {
            var fast = GetInstalledAppsFast();
            RefreshWithPackagedApps(fast);
        }
        catch { }
    });

    private static IReadOnlyList<InstalledAppEntry> LoadDiskCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return Array.Empty<InstalledAppEntry>();
            var json = File.ReadAllText(CachePath);
            if (json.Length > 2_000_000) return Array.Empty<InstalledAppEntry>();
            return JsonSerializer.Deserialize<List<InstalledAppEntry>>(json) ?? [];
        }
        catch
        {
            return Array.Empty<InstalledAppEntry>();
        }
    }

    private static void SaveDiskCache(List<InstalledAppEntry> entries)
    {
        try
        {
            var dir = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = CachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries));
            File.Move(tmp, CachePath, overwrite: true);
        }
        catch { }
    }
}
