using System.Diagnostics;
using System.IO;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record BlenderRunResult(bool Ok, string Message, string? ScriptPath = null, string? OutputPath = null, string? ErrorLog = null);

/// <summary>
/// Safe local Blender automation runner.
/// Validates generated bpy scripts strictly against SafetyGuard before execution,
/// executes using the user's installed Blender binary, and verifies the generated output file.
/// </summary>
public static class BlenderAutomation
{
    public static string? FindBlenderExecutable()
    {
        var candidates = new List<string>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var root = Path.Combine(pf, "Blender Foundation");
        if (Directory.Exists(root))
        {
            foreach (var dir in Directory.GetDirectories(root, "Blender*").OrderByDescending(d => d))
            {
                var exe = Path.Combine(dir, "blender.exe");
                if (File.Exists(exe)) candidates.Add(exe);
            }
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var exe = Path.Combine(dir.Trim(), "blender.exe");
                if (File.Exists(exe)) candidates.Add(exe);
            }
            catch { }
        }
        return candidates.FirstOrDefault();
    }

    public static async Task<BlenderRunResult> ExecuteScriptAsync(
        string script,
        string? expectedOutputPath,
        bool background,
        CancellationToken ct)
    {
        var (safe, reason) = SafetyGuard.ValidateBlenderScript(script);
        if (!safe)
            return new BlenderRunResult(false, $"Refused unsafe Blender script: {reason}");

        var blenderExe = FindBlenderExecutable();
        if (blenderExe is null)
            return new BlenderRunResult(false, "Blender is not installed on this PC. Install Blender from blender.org or winget (`BlenderFoundation.Blender`).");

        var jobsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "blender_jobs");
        Directory.CreateDirectory(jobsDir);
        var scriptPath = Path.Combine(jobsDir, $"job-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.py");
        await File.WriteAllTextAsync(scriptPath, script, ct);

        var args = background
            ? $"--background --python \"{scriptPath}\""
            : $"--python \"{scriptPath}\"";

        try
        {
            var psi = new ProcessStartInfo(blenderExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = background,
                RedirectStandardOutput = background,
                RedirectStandardError = background
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return new BlenderRunResult(false, "Could not start Blender.", scriptPath);

            if (!background)
                return new BlenderRunResult(true, "Opened Blender with your generated scene script.", scriptPath, expectedOutputPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var errText = await errTask;
            _ = await outTask;

            if (proc.ExitCode != 0)
                return new BlenderRunResult(false, $"Blender exited with code {proc.ExitCode}.", scriptPath, expectedOutputPath, errText);

            if (!string.IsNullOrWhiteSpace(expectedOutputPath))
            {
                if (File.Exists(expectedOutputPath) && new FileInfo(expectedOutputPath).Length > 0)
                    return new BlenderRunResult(true, $"Rendered and verified {Path.GetFileName(expectedOutputPath)}.", scriptPath, expectedOutputPath);
                return new BlenderRunResult(false, "Blender finished, but the expected output file was not created.", scriptPath, expectedOutputPath, errText);
            }

            return new BlenderRunResult(true, "Blender script executed successfully.", scriptPath);
        }
        catch (Exception ex)
        {
            return new BlenderRunResult(false, $"Blender error: {ex.Message}", scriptPath, expectedOutputPath);
        }
    }

    public static async Task<(bool Ok, string Message)> InstallVerifiedPackageAsync(string packageId, CancellationToken ct)
    {
        if (!SafetyGuard.IsValidWingetPackageId(packageId))
            return (false, $"Refused invalid package ID '{packageId}'.");

        var psi = new ProcessStartInfo("winget", $"install --id {packageId.Trim()} --exact --accept-source-agreements --accept-package-agreements")
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return (false, "Could not launch Windows Package Manager (winget).");
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0
                ? (true, $"Installed {packageId} via winget.")
                : (false, $"winget exited with code {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Software install failed: {ex.Message}");
        }
    }
}
