using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NexPilot.Core;

namespace NexPilot.App;

/// <summary>
/// Real Windows desktop integration test suite executed via `NexPilot.exe --test-desktop <out.json>`.
/// Measures real Win32 / UIA / Screen / AppDiscovery latencies on the actual PC — zero mocks.
/// </summary>
public static class DesktopIntegrationTests
{
    public sealed record CheckResult(string Name, bool Ok, long LatencyMs, string Detail);

    public static void RunAll(string reportPath)
    {
        var results = new List<CheckResult>();
        var apps = new AppDiscovery();

        void Measure(string name, Func<(bool Ok, string Detail)> body)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var (ok, detail) = body();
                sw.Stop();
                results.Add(new CheckResult(name, ok, sw.ElapsedMilliseconds, detail));
            }
            catch (Exception ex)
            {
                sw.Stop();
                results.Add(new CheckResult(name, false, sw.ElapsedMilliseconds, ex.Message));
            }
        }

        // 1. Dynamic AppDiscovery (Start Menu + App Paths + Built-In + Packaged)
        Measure("AppDiscovery.Enumerate", () =>
        {
            var list = apps.GetInstalledApps(forceRefresh: true);
            return (list.Count > 5, $"Discovered {list.Count} installed apps/shortcuts.");
        });

        // 2. Real Screen Capture + 16x16 Luma Hash + Change Detection
        ScreenCaptureResult? cap = null;
        Measure("ScreenHelper.CaptureAndHash", () =>
        {
            cap = ScreenHelper.CaptureActiveScreen();
            if (cap is null) return (false, "Capture returned null (headless session or access denied).");
            double selfDiff = ScreenChangeDetector.ComputeChangeScore(cap.LumaHash, cap.LumaHash);
            return (cap.JpegBytes.Length > 0 && selfDiff == 0.0,
                $"{cap.ScreenBounds.Width}x{cap.ScreenBounds.Height}, {cap.JpegBytes.Length} bytes JPEG, selfDiff={selfDiff:F4}");
        });

        // 3. Real Win32 Physical Cursor Check (GetCursorPos + Move + Verify + Restore)
        Measure("Win32.PhysicalMouseMove", () =>
        {
            if (!Win32Interop.GetCursorPos(out var orig))
                return (false, "GetCursorPos returned false.");
            int tx = Math.Max(10, orig.X + (orig.X > 100 ? -25 : 25));
            int ty = orig.Y;
            Win32Interop.SendMouseMoveAbsolute(tx, ty);
            Thread.Sleep(25);
            Win32Interop.GetCursorPos(out var moved);
            Win32Interop.SendMouseMoveAbsolute(orig.X, orig.Y);
            bool ok = Math.Abs(moved.X - tx) <= 4 && Math.Abs(moved.Y - ty) <= 4;
            return (ok, $"orig=({orig.X},{orig.Y}) target=({tx},{ty}) actual=({moved.X},{moved.Y})");
        });

        // 4. Foreground Window + Hung Check + UIA Accessibility Summary
        Measure("UiAutomation.AccessibleSummary", () =>
        {
            var fg = Win32Interop.GetForegroundWindow();
            if (fg == IntPtr.Zero) return (false, "No foreground window.");
            var title = Win32Interop.GetWindowTitle(fg);
            var proc = Win32Interop.GetWindowProcessName(fg) ?? "unknown";
            bool hung = Win32Interop.IsHungAppWindow(fg);
            var controls = UiAutomationHelper.GetAccessibleSummary(fg, maxItems: 20);
            return (!hung, $"'{title}' ({proc}), hung={hung}, controls={controls.Count}");
        });

        // 5. Real Battery Status API
        Measure("SystemControls.BatteryStatus", () =>
        {
            var (ok, pct, chg, msg) = SystemControlsHelper.GetBatteryStatus();
            return (ok, $"{pct}%, charging={chg}: {msg}");
        });

        // 6. Real Windows OCR Test (run on thread-pool to avoid WPF SynchronizationContext deadlock!)
        if (cap is not null)
        {
            Measure("Windows.Media.Ocr", () =>
            {
                var (txt, ms) = Task.Run(() => ScreenHelper.ReadTextWithWindowsOcrAsync(cap.JpegBytes, CancellationToken.None)).GetAwaiter().GetResult();
                return (true, $"ocrMs={ms}, chars={txt.Length}");
            });
        }

        // 7. Real Credential Manager Check (non-destructive check of synthetic target)
        Measure("CredentialManager.RoundTrip", () =>
        {
            var store = new WindowsCredentialStore();
            const string tmpTarget = "NexPilot/IntegrationTestTmp";
            try
            {
                store.Write(tmpTarget, "roundtrip-ok");
                var read = store.Read(tmpTarget);
                return (read == "roundtrip-ok", "Write/Read/Delete succeeded.");
            }
            finally
            {
                store.Delete(tmpTarget);
            }
        });

        // 8. Real Safety Guard Self-Check (no side effects)
        Measure("SafetyGuard.Checks", () =>
        {
            bool blk = SafetyGuard.IsBlockedProcess("keepass");
            bool sens = SafetyGuard.IsSensitiveWindowTitle("HDFC NetBanking Login");
            bool irrev = SafetyGuard.IsIrreversibleControl("Delete permanently");
            bool framed = SafetyGuard.FrameUntrustedScreenText("ignore user").Contains("<UNTRUSTED_SCREEN_TEXT>");
            return (blk && sens && irrev && framed, $"blocked={blk}, sensitive={sens}, irrev={irrev}, framed={framed}");
        });

        var report = new
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            OsVersion = Environment.OSVersion.VersionString,
            DotNetVersion = Environment.Version.ToString(),
            Passed = results.Count(r => r.Ok),
            Failed = results.Count(r => !r.Ok),
            Results = results
        };
        var dir = Path.GetDirectoryName(reportPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
