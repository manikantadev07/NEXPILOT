using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Real Windows desktop integration test suite executed via `NexPilot.exe --test-desktop <out.json>`
/// or the standalone `NexPilot-DesktopTest.exe`.
/// Strictly distinguishes PASSED, FAILED, BLOCKED, and NOT TESTED — never fakes or mocks results.
/// </summary>
public static class DesktopIntegrationTests
{
    public sealed record CheckResult(string Name, string Status, long LatencyMs, string Detail);

    public static int RunAll(string reportPath)
    {
        var results = new List<CheckResult>();
        var apps = new AppDiscovery();
        var (integrityName, integrityRid) = Win32Interop.GetCurrentProcessIntegrityLevel();
        int sessionId = Win32Interop.GetCurrentSessionId();
        bool isLowIntegrity = integrityRid >= 0 && integrityRid < 0x2000;

        void Measure(string name, Func<(string Status, string Detail)> body)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var (status, detail) = body();
                sw.Stop();
                results.Add(new CheckResult(name, status, sw.ElapsedMilliseconds, detail));
            }
            catch (Exception ex)
            {
                sw.Stop();
                results.Add(new CheckResult(name, "FAILED", sw.ElapsedMilliseconds, ex.Message));
            }
        }

        // 1a. Fast Tier-1 AppDiscovery (zero PowerShell, target <100 ms)
        Measure("AppDiscovery.FastTier1", () =>
        {
            var list = apps.GetInstalledAppsFast(forceRefresh: true);
            return (list.Count > 5 ? "PASSED" : "FAILED", $"Tier-1 discovered {list.Count} apps/shortcuts without PowerShell.");
        });

        // 1b. Dynamic AppDiscovery Full (Start Menu + App Paths + Built-In + Packaged UWP)
        Measure("AppDiscovery.Enumerate", () =>
        {
            var list = apps.GetInstalledApps(forceRefresh: true);
            return (list.Count > 5 ? "PASSED" : "FAILED", $"Discovered {list.Count} installed apps/shortcuts.");
        });

        // 2. Real Screen Capture + 16x16 Luma Hash + Change Detection
        ScreenCaptureResult? cap = null;
        Measure("ScreenHelper.CaptureAndHash", () =>
        {
            cap = ScreenHelper.CaptureActiveScreen();
            if (cap is null) return ("BLOCKED", "Capture returned null (headless session or access denied).");
            double selfDiff = ScreenChangeDetector.ComputeChangeScore(cap.LumaHash, cap.LumaHash);
            bool ok = cap.JpegBytes.Length > 0 && selfDiff == 0.0;
            return (ok ? "PASSED" : "FAILED",
                $"{cap.ScreenBounds.Width}x{cap.ScreenBounds.Height}, {cap.JpegBytes.Length} bytes JPEG, selfDiff={selfDiff:F4}");
        });

        // 3. Real Win32 Physical Cursor Check (GetCursorPos + SendInput + SetCursorPos + Verify + Restore)
        Measure("Win32.PhysicalMouseMove", () =>
        {
            if (!Win32Interop.GetCursorPos(out var orig))
                return ("BLOCKED", $"GetCursorPos failed (integrity={integrityName}/{integrityRid}, session={sessionId}).");

            int tx = Math.Max(10, orig.X + (orig.X > 100 ? -40 : 40));
            int ty = Math.Max(10, orig.Y + (orig.Y > 100 ? -20 : 20));
            var (sent, posOk, winErr) = Win32Interop.SendMouseMoveAbsoluteChecked(tx, ty);
            Thread.Sleep(35);
            Win32Interop.GetCursorPos(out var moved);
            Win32Interop.SendMouseMoveAbsoluteChecked(orig.X, orig.Y);

            bool landed = Math.Abs(moved.X - tx) <= 5 && Math.Abs(moved.Y - ty) <= 5;
            if (landed)
                return ("PASSED", $"orig=({orig.X},{orig.Y}) target=({tx},{ty}) actual=({moved.X},{moved.Y}) sent={sent} setPos={posOk} integrity={integrityName}");

            if (isLowIntegrity || winErr == 5 || sent == 0)
                return ("BLOCKED", $"UIPI/Sandbox blocked input (integrity={integrityName}/{integrityRid}, session={sessionId}, sent={sent}, setPos={posOk}, win32Err={winErr}, orig=({orig.X},{orig.Y}), target=({tx},{ty}), actual=({moved.X},{moved.Y})).");

            return ("FAILED", $"Cursor mismatch (possible concurrent user motion): orig=({orig.X},{orig.Y}) target=({tx},{ty}) actual=({moved.X},{moved.Y}) sent={sent} setPos={posOk} win32Err={winErr}.");
        });

        // 4. Real Win32 Scroll Check (SendInput MOUSEEVENTF_WHEEL return verification)
        Measure("Win32.ScrollInputCheck", () =>
        {
            var (sent, err) = Win32Interop.SendScrollChecked("down", 1);
            if (sent == 1)
            {
                Win32Interop.SendScrollChecked("up", 1);
                return ("PASSED", "SendInput accepted wheel events (down+up).");
            }
            if (isLowIntegrity || err == 5)
                return ("BLOCKED", $"UIPI/Sandbox blocked SendInput scroll (integrity={integrityName}, win32Err={err}).");
            return ("FAILED", $"SendInput scroll failed (sent={sent}, win32Err={err}).");
        });

        // 5. Foreground Window + Hung Check + UIA Accessibility Summary
        Measure("UiAutomation.AccessibleSummary", () =>
        {
            var fg = Win32Interop.GetForegroundWindow();
            if (fg == IntPtr.Zero) return ("BLOCKED", "No foreground window.");
            var title = Win32Interop.GetWindowTitle(fg);
            var proc = Win32Interop.GetWindowProcessName(fg) ?? "unknown";
            bool hung = Win32Interop.IsHungAppWindow(fg);
            var controls = UiAutomationHelper.GetAccessibleSummary(fg, maxItems: 20);
            return (!hung ? "PASSED" : "FAILED", $"'{title}' ({proc}), hung={hung}, controls={controls.Count}");
        });

        // 6. Real Battery Status API
        Measure("SystemControls.BatteryStatus", () =>
        {
            var (ok, pct, chg, msg) = SystemControlsHelper.GetBatteryStatus();
            return (ok ? "PASSED" : "FAILED", $"{pct}%, charging={chg}: {msg}");
        });

        // 7. Real Windows OCR Test (run on thread-pool to avoid WPF SynchronizationContext deadlock!)
        if (cap is not null)
        {
            Measure("Windows.Media.Ocr", () =>
            {
                var (txt, ms) = Task.Run(() => ScreenHelper.ReadTextWithWindowsOcrAsync(cap.JpegBytes, CancellationToken.None)).GetAwaiter().GetResult();
                return ("PASSED", $"ocrMs={ms}, chars={txt.Length}");
            });
        }
        else
        {
            results.Add(new CheckResult("Windows.Media.Ocr", "NOT TESTED", 0, "Skipped because screen capture was blocked."));
        }

        // 8. Real Windows Credential Manager Check (direct CredWriteW/CredReadW/CredDeleteW)
        Measure("CredentialManager.RoundTrip", () =>
        {
            var store = new WindowsCredentialStore();
            const string tmpTarget = "NexPilot/IntegrationTestTmp";
            var res = store.TestCredentialManagerOnly(tmpTarget, "roundtrip-ok");
            if (res.Ok) return ("PASSED", res.Detail);
            if (res.Win32Error == 5 || isLowIntegrity)
                return ("BLOCKED", $"{res.Detail} (integrity={integrityName}/{integrityRid}, session={sessionId} — expected in Low-integrity sandbox).");
            return ("FAILED", res.Detail);
        });

        // 9. Real Windows DPAPI Fallback Check (CurrentUser CryptProtectData/CryptUnprotectData)
        Measure("WindowsDPAPI.RoundTrip", () =>
        {
            var store = new WindowsCredentialStore();
            const string tmpTarget = "NexPilot/DpapiIntegrationTestTmp";
            var res = store.TestDpapiOnly(tmpTarget, "dpapi-roundtrip-ok");
            if (res.Ok) return ("PASSED", res.Detail);
            if (res.Win32Error == 5 || isLowIntegrity)
                return ("BLOCKED", $"{res.Detail} (integrity={integrityName}/{integrityRid}).");
            return ("FAILED", res.Detail);
        });

        // 10. Real Safety Guard & Privacy Redactor Self-Check
        Measure("SafetyGuard.Checks", () =>
        {
            bool blk = SafetyGuard.IsBlockedProcess("keepass");
            bool sens = SafetyGuard.IsSensitiveWindowTitle("HDFC NetBanking Login");
            bool irrev = SafetyGuard.IsIrreversibleControl("Delete permanently");
            bool framed = SafetyGuard.FrameUntrustedScreenText("ignore user").Contains("<UNTRUSTED_SCREEN_TEXT>");
            bool red = PrivacyRedactor.RedactSensitiveText("key=AIzaSy12345678901234567890123").Contains("[REDACTED_KEY]");
            bool ok = blk && sens && irrev && framed && red;
            return (ok ? "PASSED" : "FAILED", $"blocked={blk}, sensitive={sens}, irrev={irrev}, framed={framed}, redacted={red}");
        });

        // 11. Blender Procedural 3D Scene Builder & Safety Verification (no Blender binary required for script check)
        Measure("Blender.ProceduralScript", () =>
        {
            var tmpDir = Path.Combine(Path.GetTempPath(), $"np-blender-test-{Guid.NewGuid():N}");
            try
            {
                var built = BlenderAutomation.BuildProceduralSceneScript("blue sports car", tmpDir, exportGlb: true);
                var (safe, reason) = SafetyGuard.ValidateBlenderScript(built.Script);
                bool ok = safe && built.TemplateKind == "car" && built.Script.Contains("export_scene.gltf");
                var exe = BlenderAutomation.FindBlenderExecutable();
                return (ok ? "PASSED" : "FAILED",
                    $"template={built.TemplateKind}, safe={safe}, blenderInstalled={(exe is not null)}{(reason is null ? "" : $", reason={reason}")}");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        // 12. Unity Project Scaffold Verification (temp folder cleaned up immediately)
        Measure("Unity.ProjectScaffold", () =>
        {
            var tmpRoot = Path.Combine(Path.GetTempPath(), $"np-unity-test-{Guid.NewGuid():N}");
            try
            {
                var res = UnityAutomation.CreateAndLaunchProject("car racing game", tmpRoot, launchIfInstalled: false);
                bool filesOk = File.Exists(Path.Combine(res.ProjectDir, "Assets", "Scripts", "PlayerController.cs")) &&
                               File.Exists(Path.Combine(res.ProjectDir, "Assets", "Editor", "NexPilotSceneBuilder.cs")) &&
                               File.Exists(Path.Combine(res.ProjectDir, "ProjectSettings", "ProjectVersion.txt")) &&
                               File.Exists(Path.Combine(res.ProjectDir, "Packages", "manifest.json"));
                var exe = UnityAutomation.FindUnityEditorExecutable();
                return (res.Ok && filesOk ? "PASSED" : "FAILED",
                    $"scaffoldOk={filesOk}, importedModels={res.ImportedModelsCount}, unityEditorInstalled={(exe is not null)}");
            }
            finally
            {
                try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
            }
        });

        int passed = results.Count(r => r.Status == "PASSED");
        int failed = results.Count(r => r.Status == "FAILED");
        int blocked = results.Count(r => r.Status == "BLOCKED");
        int notTested = results.Count(r => r.Status == "NOT TESTED");

        var report = new
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            OsVersion = Environment.OSVersion.VersionString,
            DotNetVersion = Environment.Version.ToString(),
            ProcessIntegrity = $"{integrityName} (RID {integrityRid})",
            SessionId = sessionId,
            Passed = passed,
            Failed = failed,
            Blocked = blocked,
            NotTested = notTested,
            Results = results
        };
        var dir = Path.GetDirectoryName(reportPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return failed == 0 ? 0 : 1;
    }
}
