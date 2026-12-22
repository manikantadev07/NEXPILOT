using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexPilot.Core;

namespace NexPilot.DesktopTest;

/// <summary>
/// Standalone Windows interactive desktop integration test executable (`NexPilot-DesktopTest.exe`).
/// Run on a normal logged-in Windows 10/11 desktop (no admin privileges required!) to verify:
///  - Real Win32 cursor movement (SendInput, SetCursorPos, GetCursorPos)
///  - Real left click, double click, right click on its own safe test target button
///  - Real mouse wheel scroll events
///  - Real drag-and-drop inside its own safe test canvas
///  - Windows Credential Manager (CredWriteW/CredReadW/CredDeleteW) round-trip + cleanup
///  - Windows DPAPI (CurrentUser CryptProtectData/CryptUnprotectData) round-trip + cleanup
/// Strictly distinguishes PASSED, FAILED, BLOCKED, and NOT TESTED.
/// </summary>
public sealed class TestApp : System.Windows.Application
{
    public sealed record CheckResult(string Name, string Status, long LatencyMs, string Detail);

    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int idx);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr h, uint acc, out IntPtr tok);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr tok, int cls, IntPtr info, int len, out int ret);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint idx);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private static (string Name, int Rid) GetIntegrity()
    {
        IntPtr tok = IntPtr.Zero, buf = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out tok)) return ("Unknown", -1);
            GetTokenInformation(tok, 25, IntPtr.Zero, 0, out int len);
            buf = Marshal.AllocHGlobal(len);
            if (!GetTokenInformation(tok, 25, buf, len, out _)) return ("Unknown", -1);
            IntPtr sid = Marshal.ReadIntPtr(buf);
            byte cnt = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            int rid = cnt > 0 ? Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(cnt - 1))) : -1;
            string nm = rid < 0x1000 ? "Untrusted" : rid < 0x2000 ? "Low" : rid < 0x2100 ? "Medium" : rid < 0x3000 ? "MediumPlus" : rid < 0x4000 ? "High" : "System";
            return (nm, rid);
        }
        catch { return ("Unknown", -1); }
        finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); if (tok != IntPtr.Zero) CloseHandle(tok); }
    }

    private static (uint Sent, bool PosOk, int Err) MoveAbs(int x, int y)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77);
        int vw = Math.Max(1, GetSystemMetrics(78)), vh = Math.Max(1, GetSystemMetrics(79));
        int dx = (int)Math.Clamp(Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1)), 0, 65535);
        int dy = (int)Math.Clamp(Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1)), 0, 65535);
        uint s = SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK } } }], Marshal.SizeOf<INPUT>());
        int e = s == 1 ? 0 : Marshal.GetLastWin32Error();
        bool p = SetCursorPos(x, y);
        return (s, p, e != 0 ? e : (p ? 0 : Marshal.GetLastWin32Error()));
    }

    private static uint SendMouseFlag(uint flag, uint data = 0) =>
        SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flag, mouseData = data } } }], Marshal.SizeOf<INPUT>());

    [STAThread]
    public static void Main(string[] args)
    {
        bool autoMode = args.Contains("--auto", StringComparer.OrdinalIgnoreCase);
        var outPath = args.FirstOrDefault(a => !a.StartsWith("--"))
                      ?? Path.Combine(AppContext.BaseDirectory, "nexpilot-desktop-test-report.json");
        new TestApp().Run(CreateWindow(autoMode, outPath));
    }

    private static Window CreateWindow(bool autoMode, string outPath)
    {
        int leftClicks = 0, rightClicks = 0, wheelEvents = 0;
        bool dragCompleted = false, dragDown = false;

        var statusBox = new System.Windows.Controls.TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12,
            Height = 260,
            Text = "Ready. Click 'Run All Real Desktop Tests' (do not touch mouse for ~3 seconds)."
        };

        var targetBtn = new System.Windows.Controls.Button
        {
            Content = "Safe Click/Scroll/Drag Target",
            Height = 56,
            Margin = new Thickness(0, 8, 0, 8),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 165, 233)),
            Foreground = System.Windows.Media.Brushes.White,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold
        };
        targetBtn.PreviewMouseLeftButtonDown += (_, _) => { leftClicks++; dragDown = true; };
        targetBtn.PreviewMouseMove += (_, _) => { if (dragDown) dragCompleted = true; };
        targetBtn.PreviewMouseLeftButtonUp += (_, _) => { dragDown = false; };
        targetBtn.PreviewMouseRightButtonDown += (_, _) => { rightClicks++; };
        targetBtn.PreviewMouseWheel += (_, _) => { wheelEvents++; };

        var runBtn = new System.Windows.Controls.Button
        {
            Content = "Run All Real Desktop Tests",
            Height = 38,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74)),
            Foreground = System.Windows.Media.Brushes.White,
            FontWeight = FontWeights.SemiBold
        };

        var win = new Window
        {
            Title = "NexPilot Standalone Desktop Integration Test",
            Width = 660,
            Height = 470,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Children =
                {
                    new TextBlock { Text = "NexPilot Standalone Real-Desktop Verification Tool", FontSize = 17, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = "Tests physical Win32 mouse/click/scroll/drag, Windows Credential Manager, and Windows DPAPI under your normal Windows user account (no admin required).", TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DimGray, Margin = new Thickness(0,4,0,6) },
                    targetBtn,
                    runBtn,
                    new Border { Height = 10 },
                    statusBox
                }
            }
        };

        async Task RunTestsAsync()
        {
            runBtn.IsEnabled = false;
            leftClicks = rightClicks = wheelEvents = 0;
            dragCompleted = dragDown = false;
            var results = new List<CheckResult>();
            var (intName, intRid) = GetIntegrity();
            int sessionId = Process.GetCurrentProcess().SessionId;
            bool isLow = intRid >= 0 && intRid < 0x2000;

            void Add(string name, string status, long ms, string detail) =>
                results.Add(new CheckResult(name, status, ms, detail));

            // 1. Physical Cursor Move
            var sw = Stopwatch.StartNew();
            if (GetCursorPos(out var orig))
            {
                var pCenter = targetBtn.PointToScreen(new System.Windows.Point(targetBtn.ActualWidth / 2, targetBtn.ActualHeight / 2));
                int tx = (int)Math.Round(pCenter.X), ty = (int)Math.Round(pCenter.Y);
                var (sent, posOk, err) = MoveAbs(tx, ty);
                await Task.Delay(80);
                GetCursorPos(out var after);
                bool landed = Math.Abs(after.X - tx) <= 6 && Math.Abs(after.Y - ty) <= 6;
                string st = landed ? "PASSED" : (isLow || err == 5 || sent == 0 ? "BLOCKED" : "FAILED");
                Add("Win32.PhysicalMouseMove", st, sw.ElapsedMilliseconds, $"target=({tx},{ty}) actual=({after.X},{after.Y}) sent={sent} setPos={posOk} err={err} integrity={intName}");

                // 2. Real Left Click
                sw.Restart();
                SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                await Task.Delay(25);
                SendMouseFlag(MOUSEEVENTF_LEFTUP);
                await Task.Delay(90);
                Add("Win32.RealLeftClick", leftClicks > 0 ? "PASSED" : (isLow ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, $"receivedLeftClicks={leftClicks}");

                // 3. Real Right Click
                sw.Restart();
                SendMouseFlag(MOUSEEVENTF_RIGHTDOWN);
                await Task.Delay(25);
                SendMouseFlag(MOUSEEVENTF_RIGHTUP);
                await Task.Delay(90);
                Add("Win32.RealRightClick", rightClicks > 0 ? "PASSED" : (isLow ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, $"receivedRightClicks={rightClicks}");

                // 4. Real Scroll Wheel
                sw.Restart();
                uint ws = SendMouseFlag(MOUSEEVENTF_WHEEL, unchecked((uint)(-120)));
                await Task.Delay(90);
                Add("Win32.RealScrollWheel", wheelEvents > 0 ? "PASSED" : (isLow || ws == 0 ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, $"sent={ws} receivedWheelEvents={wheelEvents}");

                // 5. Real Drag inside safe test button
                sw.Restart();
                MoveAbs(tx - 30, ty);
                SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                for (int i = 1; i <= 8; i++)
                {
                    MoveAbs(tx - 30 + i * 8, ty);
                    await Task.Delay(15);
                }
                SendMouseFlag(MOUSEEVENTF_LEFTUP);
                await Task.Delay(60);
                Add("Win32.RealDrag", dragCompleted ? "PASSED" : (isLow ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, $"dragEventsObserved={dragCompleted}");

                MoveAbs(orig.X, orig.Y);
            }
            else
            {
                Add("Win32.PhysicalMouseMove", "BLOCKED", sw.ElapsedMilliseconds, "GetCursorPos failed.");
                Add("Win32.RealLeftClick", "NOT TESTED", 0, "Skipped.");
                Add("Win32.RealRightClick", "NOT TESTED", 0, "Skipped.");
                Add("Win32.RealScrollWheel", "NOT TESTED", 0, "Skipped.");
                Add("Win32.RealDrag", "NOT TESTED", 0, "Skipped.");
            }

            // 6. Windows Credential Manager direct test
            var store = new WindowsCredentialStore();
            sw.Restart();
            var cm = store.TestCredentialManagerOnly("NexPilot/StandaloneTestCred", "test-secret-ok");
            Add("CredentialManager.RoundTrip", cm.Ok ? "PASSED" : (cm.Win32Error == 5 || isLow ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, cm.Detail);

            // 7. Windows DPAPI CurrentUser fallback test
            sw.Restart();
            var dp = store.TestDpapiOnly("NexPilot/StandaloneTestDpapi", "dpapi-secret-ok");
            Add("WindowsDPAPI.RoundTrip", dp.Ok ? "PASSED" : (dp.Win32Error == 5 || isLow ? "BLOCKED" : "FAILED"), sw.ElapsedMilliseconds, dp.Detail);

            var report = new
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                OsVersion = Environment.OSVersion.VersionString,
                DotNetVersion = Environment.Version.ToString(),
                ProcessIntegrity = $"{intName} (RID {intRid})",
                SessionId = sessionId,
                Passed = results.Count(r => r.Status == "PASSED"),
                Failed = results.Count(r => r.Status == "FAILED"),
                Blocked = results.Count(r => r.Status == "BLOCKED"),
                NotTested = results.Count(r => r.Status == "NOT TESTED"),
                Results = results
            };
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(outPath, json);
            statusBox.Text = $"Saved report to: {outPath}\r\nIntegrity: {intName} (RID {intRid}), Session: {sessionId}\r\n" +
                             $"PASSED={report.Passed}, FAILED={report.Failed}, BLOCKED={report.Blocked}, NOT TESTED={report.NotTested}\r\n\r\n" +
                             string.Join("\r\n", results.Select(r => $"[{r.Status,-10}] {r.Name} ({r.LatencyMs} ms) — {r.Detail}"));
            runBtn.IsEnabled = true;
            if (autoMode) win.Close();
        }

        runBtn.Click += async (_, _) => await RunTestsAsync();
        if (autoMode)
            win.Loaded += async (_, _) => { await Task.Delay(350); await RunTestsAsync(); };
        return win;
    }
}
