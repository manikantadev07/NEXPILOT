using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using NexPilot.Core;

namespace NexPilot.App;

public sealed class AppDiscovery
{
    private List<InstalledAppEntry>? _cache;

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
        ("Downloads", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")),
        ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        ("Microsoft Store", "ms-windows-store:")
    ];

    public IReadOnlyList<InstalledAppEntry> GetInstalledApps(bool forceRefresh = false)
    {
        if (_cache is not null && !forceRefresh) return _cache;
        var list = new List<InstalledAppEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, string target, string source)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(target)) return;
            if (seen.Add(name.Trim()))
                list.Add(new InstalledAppEntry(name.Trim(), target.Trim(), source));
        }

        // 1. Start Menu shortcuts (.lnk)
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        ];
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(name, lnk, "StartMenu");
                }
            }
            catch { }
        }

        // 2. Registry App Paths (Chrome, Edge, Office, etc.)
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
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

        // 3. Built-in Windows apps fallback
        foreach (var (name, target) in BuiltInApps)
            Add(name, target, "BuiltIn");

        // 4. UWP / Microsoft Store packaged apps via Get-StartApps (Word, WhatsApp, etc.)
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
                        Add(name, $"shell:AppsFolder\\{appId}", "Packaged");
                }
            }
        }
        catch { }

        _cache = list;
        return _cache;
    }

    public InstalledAppEntry? Resolve(string requested)
    {
        var canonical = CommandParser.NormalizeAppAlias(requested);
        var apps = GetInstalledApps();

        // Exact match first
        var exact = apps.FirstOrDefault(a => a.Name.Equals(canonical, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        // Friendly name mappings for Chrome/Edge
        if (canonical.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Equals("chrome", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Chrome", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Equals("msedge", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Edge", StringComparison.OrdinalIgnoreCase));
        if (canonical.Equals("Unreal Engine", StringComparison.OrdinalIgnoreCase))
            return apps.FirstOrDefault(a => a.Name.Contains("Unreal", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("Epic Games", StringComparison.OrdinalIgnoreCase));

        return apps.FirstOrDefault(a => a.Name.Contains(canonical, StringComparison.OrdinalIgnoreCase));
    }

    public bool TryLaunch(InstalledAppEntry entry, out string? error)
    {
        error = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = entry.LaunchTarget,
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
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

    public void WarmUpAsync() => _ = Task.Run(() => { try { GetInstalledApps(); } catch { } });
}
