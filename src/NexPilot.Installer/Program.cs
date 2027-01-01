using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NexPilot.Installer;

internal static class Program
{
    private const string AppName = "NexPilot";
    private const string Version = "19.1.0";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NexPilot";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        bool silent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        bool uninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        bool skipTools = args.Any(a => a.Equals("--skip-tools", StringComparison.OrdinalIgnoreCase));

        var installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        var exePath = Path.Combine(installDir, "NexPilot.exe");
        var iconPath = Path.Combine(installDir, "Assets", "nexpilot.ico");
        var startLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NexPilot.lnk");
        var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NexPilot.lnk");

        if (uninstall)
        {
            return DoUninstall(installDir, startLnk, desktopLnk, silent);
        }

        if (!silent)
        {
            var confirm = MessageBox.Show(
                "Install NexPilot v" + Version + " for the current user?\n\n" +
                "Location: " + installDir + "\n" +
                "Note: This build is unsigned (personal build). Windows SmartScreen may show a warning.",
                "NexPilot Setup",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information);
            if (confirm != DialogResult.OK) return 1;
        }

        try
        {
            bool bundledFfmpegOk = false;
            bool bundledBlenderOk = false;
            var toolsDir = Path.Combine(installDir, "tools");
            var selfSrc = Environment.ProcessPath;
            var uninstPath = Path.Combine(installDir, "Uninstall-NexPilot.exe");

            void RunInstallCore(Action<string>? report)
            {
                foreach (var p in Process.GetProcessesByName("NexPilot"))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }

                Directory.CreateDirectory(installDir);
                Directory.CreateDirectory(Path.Combine(installDir, "Assets"));

                report?.Invoke("Extracting NexPilot v" + Version + "...");
                ExtractResource("NexPilot.exe", exePath);
                ExtractResource("nexpilot.ico", iconPath);
                ExtractResource("runtime.defaults.json", Path.Combine(installDir, "runtime.defaults.json"));

                Directory.CreateDirectory(toolsDir);
                report?.Invoke("Extracting FFmpeg & ffprobe...");
                bundledFfmpegOk = TryExtractBundledZip("ffmpeg.zip", toolsDir);
                report?.Invoke("Extracting Blender 5.3 (please wait)...");
                bundledBlenderOk = TryExtractBundledZip("blender.zip", Path.Combine(toolsDir, "Blender 5.3"));

                report?.Invoke("Finishing setup & creating shortcuts...");
                if (!string.IsNullOrEmpty(selfSrc) && File.Exists(selfSrc) && !selfSrc.Equals(uninstPath, StringComparison.OrdinalIgnoreCase))
                    File.Copy(selfSrc, uninstPath, overwrite: true);

                CreateShortcut(startLnk, exePath, iconPath);
                CreateShortcut(desktopLnk, exePath, iconPath);

                using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", AppName);
                key.SetValue("InstallLocation", installDir);
                key.SetValue("DisplayIcon", iconPath);
                key.SetValue("UninstallString", $"\"{uninstPath}\" --uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            if (silent)
            {
                RunInstallCore(null);
            }
            else
            {
                Exception? installErr = null;
                using var progressForm = new Form
                {
                    Text = "NexPilot v" + Version + " Setup",
                    Width = 440,
                    Height = 148,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false,
                    MinimizeBox = false,
                    ControlBox = false,
                    StartPosition = FormStartPosition.CenterScreen,
                    BackColor = System.Drawing.Color.FromArgb(245, 248, 252)
                };
                var statusLabel = new Label
                {
                    Text = "Preparing installation...",
                    Left = 20,
                    Top = 22,
                    Width = 385,
                    Height = 26,
                    Font = new System.Drawing.Font("Segoe UI", 9.5f),
                    ForeColor = System.Drawing.Color.FromArgb(20, 32, 54)
                };
                var bar = new ProgressBar
                {
                    Left = 20,
                    Top = 58,
                    Width = 385,
                    Height = 20,
                    Style = ProgressBarStyle.Marquee,
                    MarqueeAnimationSpeed = 24
                };
                progressForm.Controls.Add(statusLabel);
                progressForm.Controls.Add(bar);
                progressForm.Shown += async (_, _) =>
                {
                    try
                    {
                        await Task.Run(() => RunInstallCore(msg =>
                        {
                            try { progressForm.BeginInvoke(() => statusLabel.Text = msg); } catch { }
                        }));
                    }
                    catch (Exception ex)
                    {
                        installErr = ex;
                    }
                    finally
                    {
                        progressForm.Close();
                    }
                };
                Application.Run(progressForm);
                if (installErr is not null) throw installErr;
            }

            if (!silent)
            {
                bool autoInstallTools = !skipTools;
                var statusLines = new List<string>();
                if (bundledFfmpegOk) statusLines.Add("FFmpeg & ffprobe: Bundled & installed.");
                if (bundledBlenderOk) statusLines.Add("Blender 5.3: Bundled & installed.");
                if (autoInstallTools)
                {
                    bool hasFfmpeg = IsFfmpegInstalled();
                    bool hasBlender = IsBlenderInstalled();
                    if (!hasFfmpeg || !hasBlender)
                    {
                        var missingList = new List<string>();
                        if (!hasFfmpeg) missingList.Add("FFmpeg (video & photo export)");
                        if (!hasBlender) missingList.Add("Blender (3D modeling & rendering)");

                        var answer = MessageBox.Show(
                            "NexPilot core app is installed!\n\n" +
                            "The following official creative tools are not installed on this PC yet:\n  • " +
                            string.Join("\n  • ", missingList) + "\n\n" +
                            "Install them automatically now using Windows Package Manager (winget)?\n" +
                            "(Internet required; official packages from Gyan.FFmpeg and BlenderFoundation.Blender.)",
                            "NexPilot Setup — Optional Creative Tools",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button1);

                        if (answer == DialogResult.Yes)
                        {
                            if (!hasFfmpeg)
                            {
                                var (ok, msg) = InstallViaWinget("Gyan.FFmpeg");
                                statusLines.Add(ok ? "FFmpeg: Installed" : $"FFmpeg: {msg}");
                            }
                            if (!hasBlender)
                            {
                                var (ok, msg) = InstallViaWinget("BlenderFoundation.Blender");
                                statusLines.Add(ok ? "Blender: Installed" : $"Blender: {msg}");
                            }
                        }
                        else
                        {
                            statusLines.Add("Skipped optional creative tools (you can install later anytime).");
                        }
                    }
                    else if (!bundledFfmpegOk && !bundledBlenderOk)
                    {
                        statusLines.Add("FFmpeg & Blender: Already installed.");
                    }
                }

                var summary = "NexPilot v" + Version + " installed successfully!\nLaunch from Start Menu or Desktop shortcut." +
                              (statusLines.Count > 0 ? "\n\n" + string.Join("\n", statusLines) : "");
                MessageBox.Show(summary, "NexPilot Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            }
            else if (!skipTools)
            {
                if (!IsFfmpegInstalled()) _ = InstallViaWinget("Gyan.FFmpeg");
                if (!IsBlenderInstalled()) _ = InstallViaWinget("BlenderFoundation.Blender");
            }
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show($"Installation failed: {ex.Message}", "NexPilot Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    private static int DoUninstall(string installDir, string startLnk, string desktopLnk, bool silent)
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("NexPilot"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            if (File.Exists(startLnk)) File.Delete(startLnk);
            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true))
                runKey?.DeleteValue("NexPilot", throwOnMissingValue: false);

            var targetExe = Path.Combine(installDir, "NexPilot.exe");
            if (File.Exists(targetExe)) File.Delete(targetExe);
            if (!silent) MessageBox.Show("NexPilot uninstalled. User settings in %APPDATA%\\NexPilot were preserved.", "NexPilot Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show($"Uninstall error: {ex.Message}", "NexPilot Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    private static bool IsFfmpegInstalled()
    {
        var dirs = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NexPilot", "tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "FFmpeg", "bin"),
            @"C:\ffmpeg\bin"
        };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        foreach (var d in dirs)
        {
            try
            {
                if (File.Exists(Path.Combine(d, "ffmpeg.exe")) && File.Exists(Path.Combine(d, "ffprobe.exe")))
                    return true;
            }
            catch { }
        }
        var wingetRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetRoot))
        {
            try
            {
                foreach (var pkg in Directory.GetDirectories(wingetRoot, "*FFmpeg*"))
                {
                    if (Directory.EnumerateFiles(pkg, "ffmpeg.exe", SearchOption.AllDirectories).Any())
                        return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static bool IsBlenderInstalled()
    {
        // Check bundled tools inside installDir\tools\
        foreach (var bundledRoot in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NexPilot", "tools"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "tools")
                 })
        {
            if (string.IsNullOrWhiteSpace(bundledRoot) || !Directory.Exists(bundledRoot)) continue;
            try
            {
                if (Directory.GetDirectories(bundledRoot, "Blender*").Any(d => File.Exists(Path.Combine(d, "blender.exe"))))
                    return true;
            }
            catch { }
        }
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                     @"D:\Program Files",
                     @"E:\Program Files"
                 })
        {
            if (string.IsNullOrWhiteSpace(pf)) continue;
            var root = Path.Combine(pf, "Blender Foundation");
            if (!Directory.Exists(root)) continue;
            try
            {
                if (Directory.GetDirectories(root, "Blender*").Any(d => File.Exists(Path.Combine(d, "blender.exe"))))
                    return true;
            }
            catch { }
        }
        foreach (var extra in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Steam\steamapps\common\Blender\blender.exe"),
                     @"D:\SteamLibrary\steamapps\common\Blender\blender.exe",
                     @"E:\SteamLibrary\steamapps\common\Blender\blender.exe",
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"scoop\apps\blender\current\blender.exe")
                 })
        {
            try { if (File.Exists(extra)) return true; } catch { }
        }
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try { if (File.Exists(Path.Combine(d, "blender.exe"))) return true; } catch { }
        }
        return false;
    }

    private static (bool Ok, string Message) InstallViaWinget(string packageId)
    {
        try
        {
            var psi = new ProcessStartInfo("winget")
            {
                UseShellExecute = false,
                CreateNoWindow = false
            };
            psi.ArgumentList.Add("install");
            psi.ArgumentList.Add("--id");
            psi.ArgumentList.Add(packageId);
            psi.ArgumentList.Add("--exact");
            psi.ArgumentList.Add("--silent");
            psi.ArgumentList.Add("--accept-source-agreements");
            psi.ArgumentList.Add("--accept-package-agreements");
            using var p = Process.Start(psi);
            if (p is null) return (false, "Could not start winget. Install manually.");
            if (!p.WaitForExit(10 * 60 * 1000))
                return (false, "Timed out waiting for winget.");
            return p.ExitCode == 0
                ? (true, "Installed")
                : (false, $"winget exit {p.ExitCode} (install manually: winget install --id {packageId} --exact)");
        }
        catch
        {
            return (false, $"winget unavailable (download {packageId} from its official site).");
        }
    }

    private static bool TryExtractBundledZip(string resourceName, string targetDir)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null) return false;
            Directory.CreateDirectory(targetDir);
            var fullTargetRoot = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                var destPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destPath.StartsWith(fullTargetRoot, StringComparison.OrdinalIgnoreCase))
                    continue; // block zip-slip paths
                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                entry.ExtractToFile(destPath, overwrite: true);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ExtractResource(string name, string dest)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded payload: {name}");
        using var fs = File.Create(dest);
        stream.CopyTo(fs);
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string iconPath)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        if (t is null) return;
        dynamic shell = Activator.CreateInstance(t)!;
        dynamic sc = shell.CreateShortcut(lnkPath);
        sc.TargetPath = targetPath;
        sc.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "";
        sc.IconLocation = iconPath;
        sc.Description = "NexPilot - Windows Voice Assistant";
        sc.Save();
    }
}
