using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NexPilot.Installer;

internal static class Program
{
    private const string AppName = "NexPilot";
    private const string Version = "15.0.0";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NexPilot";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        bool silent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        bool uninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));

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
            foreach (var p in Process.GetProcessesByName("NexPilot"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }

            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(Path.Combine(installDir, "Assets"));

            ExtractResource("NexPilot.exe", exePath);
            ExtractResource("nexpilot.ico", iconPath);
            ExtractResource("runtime.defaults.json", Path.Combine(installDir, "runtime.defaults.json"));

            // Copy installer itself as uninstaller helper
            var selfSrc = Environment.ProcessPath;
            var uninstPath = Path.Combine(installDir, "Uninstall-NexPilot.exe");
            if (!string.IsNullOrEmpty(selfSrc) && File.Exists(selfSrc) && !selfSrc.Equals(uninstPath, StringComparison.OrdinalIgnoreCase))
                File.Copy(selfSrc, uninstPath, overwrite: true);

            CreateShortcut(startLnk, exePath, iconPath);
            CreateShortcut(desktopLnk, exePath, iconPath);

            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", AppName);
                key.SetValue("InstallLocation", installDir);
                key.SetValue("DisplayIcon", iconPath);
                key.SetValue("UninstallString", $"\"{uninstPath}\" --uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            if (!silent)
            {
                MessageBox.Show("NexPilot installed successfully!\nLaunch from Start Menu or Desktop shortcut.", "NexPilot Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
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
