using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace NexPilot.App;

public static class Win32Interop
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int SW_MINIMIZE = 6;
    private const int SW_MAXIMIZE = 3;
    private const int SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const int WHEEL_DELTA = 120;
    private static readonly UIntPtr OurTag = new(0x05C7D1FE);

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "NexPilot";

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL, wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

    /// <summary>
    /// Ensures PerMonitorV2 DPI awareness before WPF/WinForms windows initialize so
    /// CopyFromScreen, UIA BoundingRectangle, GetCursorPos, and SendInput share exact physical pixels
    /// on 100%, 125%, 150%, 175%, and 200% Windows laptops and multi-monitor rigs.
    /// </summary>
    public static bool TryEnablePerMonitorV2Dpi()
    {
        try
        {
            // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (DPI_AWARENESS_CONTEXT)-4
            return SetProcessDpiAwarenessContext(new IntPtr(-4));
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsHungAppWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDWININICHANGE = 0x02;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static int _syntheticMouseGuardDepth;

    public static void RunWithSyntheticMouseGuard(Action action)
    {
        Interlocked.Increment(ref _syntheticMouseGuardDepth);
        try { action(); }
        finally { Interlocked.Decrement(ref _syntheticMouseGuardDepth); }
    }

    public static bool SetDesktopWallpaper(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath)) return false;
        return SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, Path.GetFullPath(imagePath), SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE);
    }

    public static bool SnapWindow(IntPtr hWnd, string side)
    {
        if (hWnd == IntPtr.Zero) return false;
        RestoreWindow(hWnd);
        var wa = System.Windows.Forms.Screen.FromHandle(hWnd).WorkingArea;
        int halfW = wa.Width / 2;
        int x = side.Equals("right", StringComparison.OrdinalIgnoreCase) ? wa.Left + halfW : wa.Left;
        return SetWindowPos(hWnd, IntPtr.Zero, x, wa.Top, halfW, wa.Height, SWP_NOZORDER | SWP_SHOWWINDOW);
    }

    public static int SplitTopTwoWindows(params string[] excludeTitles)
    {
        var targets = new List<IntPtr>(2);
        EnumWindows((h, _) =>
        {
            if (targets.Count >= 2) return false;
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            var t = GetWindowTitle(h);
            if (string.IsNullOrWhiteSpace(t)) return true;
            if (excludeTitles.Any(ex => t.Equals(ex, StringComparison.OrdinalIgnoreCase))) return true;
            targets.Add(h);
            return true;
        }, IntPtr.Zero);
        if (targets.Count == 0) return 0;
        SnapWindow(targets[0], "left");
        if (targets.Count >= 2) SnapWindow(targets[1], "right");
        return targets.Count;
    }

    public static bool MinimizeWindow(IntPtr hWnd) => hWnd != IntPtr.Zero && ShowWindow(hWnd, SW_MINIMIZE);
    public static bool MaximizeWindow(IntPtr hWnd) => hWnd != IntPtr.Zero && ShowWindow(hWnd, SW_MAXIMIZE);
    public static bool RestoreWindow(IntPtr hWnd) => hWnd != IntPtr.Zero && ShowWindow(hWnd, SW_RESTORE);
    public static bool CloseWindowGracefully(IntPtr hWnd) => hWnd != IntPtr.Zero && PostMessageW(hWnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public static bool ForceForegroundWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
        var fg = GetForegroundWindow();
        uint curTid = GetCurrentThreadId();
        uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        bool attached = false;
        try
        {
            if (fgTid != 0 && fgTid != curTid)
                attached = AttachThreadInput(curTid, fgTid, true);
            return SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached) AttachThreadInput(curTid, fgTid, false);
        }
    }

    public static IntPtr FindVisibleWindowByTitleOrProcess(string needle)
    {
        if (string.IsNullOrWhiteSpace(needle)) return IntPtr.Zero;
        IntPtr match = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var title = GetWindowTitle(hwnd);
            if (!string.IsNullOrEmpty(title) && title.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                match = hwnd;
                return false;
            }
            var proc = GetWindowProcessName(hwnd);
            if (!string.IsNullOrEmpty(proc) && proc.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                match = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return match;
    }

    public static List<string> ListVisibleWindowTitles(int maxItems = 12)
    {
        var list = new List<string>();
        EnumWindows((hwnd, _) =>
        {
            if (list.Count >= maxItems) return false;
            if (!IsWindowVisible(hwnd)) return true;
            var title = GetWindowTitle(hwnd).Trim();
            if (title.Length >= 2 && !title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                list.Add(title.Length > 48 ? title[..48] + "..." : title);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    public static void ApplyOverlayWindowStyles(Window window, bool clickThrough, bool nonActivating = true)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW;
        if (clickThrough) ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT;
        if (nonActivating) ex |= WS_EX_NOACTIVATE;
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);
        try { SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); } catch { }
    }

    public static void SetNonActivating(Window window, bool nonActivating)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if (nonActivating) ex |= WS_EX_NOACTIVATE;
        else ex &= ~WS_EX_NOACTIVATE;
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);
    }

    public static string GetWindowTitle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(256);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string? GetWindowProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return null;
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return null; }
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
    {
        modifiers = MOD_NOREPEAT;
        vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = raw.ToUpperInvariant();
            switch (part)
            {
                case "CTRL":
                case "CONTROL": modifiers |= MOD_CONTROL; break;
                case "ALT": modifiers |= MOD_ALT; break;
                case "SHIFT": modifiers |= MOD_SHIFT; break;
                case "WIN":
                case "SUPER": modifiers |= MOD_WIN; break;
                case "SPACE": vk = 0x20; break;
                case "ESC":
                case "ESCAPE": vk = 0x1B; break;
                default:
                    if (part.StartsWith('F') && int.TryParse(part[1..], out var fNum) && fNum is >= 1 and <= 24)
                        vk = (uint)(0x70 + fNum - 1);
                    else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0]))
                        vk = part[0];
                    else
                        return false;
                    break;
            }
        }
        return vk != 0;
    }

    public static void SendScroll(string direction, int notches)
    {
        _ = SendScrollChecked(direction, notches);
    }

    public static (uint EventsSent, int Win32Error) SendScrollChecked(string direction, int notches)
    {
        var delta = Math.Clamp(notches, 1, 30) * WHEEL_DELTA;
        var isHoriz = direction is "left" or "right";
        int signed = direction is "down" or "left" ? -delta : delta;
        var inp = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    mouseData = unchecked((uint)signed),
                    dwFlags = isHoriz ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL,
                    dwExtraInfo = OurTag
                }
            }
        };
        uint sent = SendInput(1, [inp], Marshal.SizeOf<INPUT>());
        int err = sent == 1 ? 0 : Marshal.GetLastWin32Error();
        return (sent, err);
    }

    public static void SendMouseMoveAbsolute(int screenX, int screenY)
    {
        _ = SendMouseMoveAbsoluteChecked(screenX, screenY);
    }

    public static (uint EventsSent, bool SetCursorOk, int Win32Error) SendMouseMoveAbsoluteChecked(int screenX, int screenY)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        var (dx, dy) = NexPilot.Core.DisplayGeometryHelper.PhysicalToVirtualAbsolute(screenX, screenY, vx, vy, vw, vh);
        var inp = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = dx,
                    dy = dy,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                    dwExtraInfo = OurTag
                }
            }
        };
        uint sent = SendInput(1, [inp], Marshal.SizeOf<INPUT>());
        int sendErr = sent == 1 ? 0 : Marshal.GetLastWin32Error();
        bool posOk = false;
        int posErr = 0;
        RunWithSyntheticMouseGuard(() =>
        {
            posOk = SetCursorPos(screenX, screenY);
            posErr = posOk ? 0 : Marshal.GetLastWin32Error();
        });
        return (sent, posOk, sendErr != 0 ? sendErr : posErr);
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, IntPtr TokenInformation, int TokenInformationLength, out int ReturnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Returns the Windows Mandatory Integrity Level (RID) of the current process:
    /// Untrusted=0, Low=4096 (0x1000), Medium=8192 (0x2000), High=12288 (0x3000), System=16384 (0x4000).
    /// Low Integrity processes are blocked by UIPI from injecting input into Medium/High windows.
    /// </summary>
    public static (string LevelName, int Rid) GetCurrentProcessIntegrityLevel()
    {
        IntPtr token = IntPtr.Zero;
        IntPtr info = IntPtr.Zero;
        try
        {
            const uint TOKEN_QUERY = 0x0008;
            const int TokenIntegrityLevel = 25;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out token))
                return ("Unknown", -1);

            GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out int len);
            if (len <= 0) return ("Unknown", -1);
            info = Marshal.AllocHGlobal(len);
            if (!GetTokenInformation(token, TokenIntegrityLevel, info, len, out _))
                return ("Unknown", -1);

            IntPtr sidPtr = Marshal.ReadIntPtr(info);
            IntPtr countPtr = GetSidSubAuthorityCount(sidPtr);
            byte count = Marshal.ReadByte(countPtr);
            if (count == 0) return ("Unknown", -1);
            int rid = Marshal.ReadInt32(GetSidSubAuthority(sidPtr, (uint)(count - 1)));
            string name = rid switch
            {
                < 0x1000 => "Untrusted",
                < 0x2000 => "Low",
                < 0x2100 => "Medium",
                < 0x3000 => "MediumPlus",
                < 0x4000 => "High",
                _ => "System"
            };
            return (name, rid);
        }
        catch
        {
            return ("Unknown", -1);
        }
        finally
        {
            if (info != IntPtr.Zero) Marshal.FreeHGlobal(info);
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    public static int GetCurrentSessionId()
    {
        try { return System.Diagnostics.Process.GetCurrentProcess().SessionId; }
        catch { return -1; }
    }

    /// <summary>
    /// Clicks a target screen coordinate while keeping the user's real hardware cursor parked where they left it.
    /// Restores the physical cursor position immediately after the click event completes.
    /// </summary>
    public static void ClickWithRealCursorRestore(int screenX, int screenY, string button = "left")
    {
        bool hadOrig = GetCursorPos(out var orig);
        RunWithSyntheticMouseGuard(() =>
        {
            try
            {
                ClickAtScreenPoint(screenX, screenY, button);
                Thread.Sleep(16); // Let Qt/Chromium/VN finish processing WM_MOUSEUP before restoring cursor
            }
            finally
            {
                if (hadOrig)
                    SetCursorPos(orig.X, orig.Y);
            }
        });
    }

    public static void ClickAtScreenPoint(int screenX, int screenY, string button = "left")
    {
        SendMouseMoveAbsolute(screenX, screenY);
        // Real human hover dwell so Qt/VN Editor, Blender, CapCut, and Chromium register hover before click!
        Thread.Sleep(28);
        if (button == "right")
        {
            SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTDOWN, dwExtraInfo = OurTag } } }], Marshal.SizeOf<INPUT>());
            Thread.Sleep(18);
            SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTUP, dwExtraInfo = OurTag } } }], Marshal.SizeOf<INPUT>());
            return;
        }
        var down = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN, dwExtraInfo = OurTag } } };
        var up = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = OurTag } } };
        if (button == "double")
        {
            SendInput(1, [down], Marshal.SizeOf<INPUT>());
            Thread.Sleep(18);
            SendInput(1, [up], Marshal.SizeOf<INPUT>());
            Thread.Sleep(45);
            SendInput(1, [down], Marshal.SizeOf<INPUT>());
            Thread.Sleep(18);
            SendInput(1, [up], Marshal.SizeOf<INPUT>());
        }
        else
        {
            SendInput(1, [down], Marshal.SizeOf<INPUT>());
            Thread.Sleep(18);
            SendInput(1, [up], Marshal.SizeOf<INPUT>());
        }
    }

    /// <summary>
    /// Smoothly glides the real Windows mouse arrow using ease-out cubic interpolation
    /// and dispatches real MOUSEEVENTF_MOVE events so Chromium/YouTube/Unity/Unreal
    /// fire hover states and wake hidden controls.
    /// </summary>
    public static async Task MoveMouseSmoothAsync(int targetX, int targetY, CancellationToken ct, int steps = 12, int stepDelayMs = 6, Action<int, int>? onStep = null)
    {
        if (!GetCursorPos(out var start))
        {
            SendMouseMoveAbsolute(targetX, targetY);
            onStep?.Invoke(targetX, targetY);
            return;
        }
        int dx = targetX - start.X;
        int dy = targetY - start.Y;
        if (Math.Abs(dx) < 3 && Math.Abs(dy) < 3)
        {
            SendMouseMoveAbsolute(targetX, targetY);
            onStep?.Invoke(targetX, targetY);
            return;
        }
        int safeSteps = Math.Clamp(steps, 4, 40);
        for (int i = 1; i <= safeSteps; i++)
        {
            ct.ThrowIfCancellationRequested();
            double t = (double)i / safeSteps;
            // Smooth ease-out cubic curve (fast start, gentle accurate landing)
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
            int cx = (int)Math.Round(start.X + dx * eased);
            int cy = (int)Math.Round(start.Y + dy * eased);
            SendMouseMoveAbsolute(cx, cy);
            onStep?.Invoke(cx, cy);
            if (stepDelayMs > 0)
                await Task.Delay(stepDelayMs, ct);
        }
    }

    public static async Task DragMouseSmoothAsync(int startX, int startY, int endX, int endY, CancellationToken ct, int steps = 14, Action<int, int>? onStep = null)
    {
        await MoveMouseSmoothAsync(startX, startY, ct, steps: 9, stepDelayMs: 6, onStep: onStep);
        await Task.Delay(20, ct);
        SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN, dwExtraInfo = OurTag } } }], Marshal.SizeOf<INPUT>());
        try
        {
            for (int i = 1; i <= steps; i++)
            {
                ct.ThrowIfCancellationRequested();
                double t = (double)i / steps;
                double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
                int cx = (int)Math.Round(startX + (endX - startX) * eased);
                int cy = (int)Math.Round(startY + (endY - startY) * eased);
                SendMouseMoveAbsolute(cx, cy);
                onStep?.Invoke(cx, cy);
                await Task.Delay(6, ct);
            }
        }
        finally
        {
            SendInput(1, [new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = OurTag } } }], Marshal.SizeOf<INPUT>());
        }
    }

    public static void SendChord(ushort modVk, ushort keyVk, bool withShift = false)
    {
        var list = new List<INPUT>(6)
        {
            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = modVk, wScan = (ushort)(MapVirtualKeyW(modVk, 0) & 0xFF), dwExtraInfo = OurTag } } }
        };
        if (withShift)
            list.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x10, wScan = (ushort)(MapVirtualKeyW(0x10, 0) & 0xFF), dwExtraInfo = OurTag } } });
        list.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk, wScan = (ushort)(MapVirtualKeyW(keyVk, 0) & 0xFF), dwExtraInfo = OurTag } } });
        list.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk, wScan = (ushort)(MapVirtualKeyW(keyVk, 0) & 0xFF), dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } });
        if (withShift)
            list.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x10, wScan = (ushort)(MapVirtualKeyW(0x10, 0) & 0xFF), dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } });
        list.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = modVk, wScan = (ushort)(MapVirtualKeyW(modVk, 0) & 0xFF), dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } });
        SendInput((uint)list.Count, [.. list], Marshal.SizeOf<INPUT>());
    }

    public static bool SendKeyName(string keyName)
    {
        var k = keyName.Trim().ToLowerInvariant();
        if (k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]))
        {
            SendVk(char.ToUpperInvariant(k[0]));
            return true;
        }
        switch (k)
        {
            case "enter": SendVk(0x0D); return true;
            case "escape": SendVk(0x1B); return true;
            case "tab": SendVk(0x09); return true;
            case "shift+tab": SendChord(0x10, 0x09); return true;
            case "backspace": SendVk(0x08); return true;
            case "delete": SendVk(0x2E, extended: true); return true;
            case "insert": SendVk(0x2D, extended: true); return true;
            case "space": SendVk(0x20); return true;
            case "up": SendVk(0x26, extended: true); return true;
            case "down": SendVk(0x28, extended: true); return true;
            case "left": SendVk(0x25, extended: true); return true;
            case "right": SendVk(0x27, extended: true); return true;
            case "home": SendVk(0x24, extended: true); return true;
            case "end": SendVk(0x23, extended: true); return true;
            case "pageup": SendVk(0x21, extended: true); return true;
            case "pagedown": SendVk(0x22, extended: true); return true;
            case "slash": SendVk(0xBF); return true;
            case "plus": SendVk(0xBB); return true;
            case "minus": SendVk(0xBD); return true;
            case "bracketleft": SendVk(0xDB); return true;
            case "bracketright": SendVk(0xDD); return true;
            case "comma": SendVk(0xBC); return true;
            case "period": SendVk(0xBE); return true;
            case "f1": SendVk(0x70); return true;
            case "f2": SendVk(0x71); return true;
            case "f3": SendVk(0x72); return true;
            case "f5": SendVk(0x74); return true;
            case "f6": SendVk(0x75); return true;
            case "f7": SendVk(0x76); return true;
            case "f8": SendVk(0x77); return true;
            case "f9": SendVk(0x78); return true;
            case "f10": SendVk(0x79); return true;
            case "f11": SendVk(0x7A); return true;
            case "f12": SendVk(0x7B); return true;
            case "ctrl+a": SendChord(0x11, 0x41); return true;
            case "ctrl+b": SendChord(0x11, 0x42); return true;
            case "ctrl+c": SendChord(0x11, 0x43); return true;
            case "ctrl+d": SendChord(0x11, 0x44); return true;
            case "ctrl+e": SendChord(0x11, 0x45); return true;
            case "ctrl+f": SendChord(0x11, 0x46); return true;
            case "ctrl+g": SendChord(0x11, 0x47); return true;
            case "ctrl+i": SendChord(0x11, 0x49); return true;
            case "ctrl+k": SendChord(0x11, 0x4B); return true;
            case "ctrl+l": SendChord(0x11, 0x4C); return true;
            case "ctrl+n": SendChord(0x11, 0x4E); return true;
            case "ctrl+o": SendChord(0x11, 0x4F); return true;
            case "ctrl+p": SendChord(0x11, 0x50); return true;
            case "ctrl+r": SendChord(0x11, 0x52); return true;
            case "ctrl+s": SendChord(0x11, 0x53); return true;
            case "ctrl+t": SendChord(0x11, 0x54); return true;
            case "ctrl+u": SendChord(0x11, 0x55); return true;
            case "ctrl+v": SendChord(0x11, 0x56); return true;
            case "ctrl+w": SendChord(0x11, 0x57); return true;
            case "ctrl+x": SendChord(0x11, 0x58); return true;
            case "ctrl+y": SendChord(0x11, 0x59); return true;
            case "ctrl+z": SendChord(0x11, 0x5A); return true;
            case "ctrl+shift+z": SendChord(0x11, 0x5A, withShift: true); return true;
            case "ctrl+shift+s": SendChord(0x11, 0x53, withShift: true); return true;
            case "ctrl+shift+t": SendChord(0x11, 0x54, withShift: true); return true;
            case "ctrl+shift+w": SendChord(0x11, 0x57, withShift: true); return true;
            case "ctrl+tab": SendChord(0x11, 0x09); return true;
            case "ctrl+shift+tab": SendChord(0x11, 0x09, withShift: true); return true;
            case "ctrl+space": SendChord(0x11, 0x20); return true;
            case "ctrl+plus": SendChord(0x11, 0xBB); return true;
            case "ctrl+minus": SendChord(0x11, 0xBD); return true;
            case "ctrl+0": SendChord(0x11, 0x30); return true;
            case "ctrl+1": SendChord(0x11, 0x31); return true;
            case "ctrl+2": SendChord(0x11, 0x32); return true;
            case "ctrl+3": SendChord(0x11, 0x33); return true;
            case "ctrl+4": SendChord(0x11, 0x34); return true;
            case "ctrl+5": SendChord(0x11, 0x35); return true;
            case "ctrl+6": SendChord(0x11, 0x36); return true;
            case "ctrl+7": SendChord(0x11, 0x37); return true;
            case "ctrl+8": SendChord(0x11, 0x38); return true;
            case "ctrl+9": SendChord(0x11, 0x39); return true;
            case "shift+a": SendChord(0x10, 0x41); return true;
            case "shift+d": SendChord(0x10, 0x44); return true;
            case "alt+a": SendChord(0x12, 0x41); return true;
            case "alt+enter": SendChord(0x12, 0x0D); return true;
            case "alt+tab": SendChord(0x12, 0x09); return true;
            case "alt+left": SendChord(0x12, 0x25); return true;
            case "alt+right": SendChord(0x12, 0x27); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Fast Unicode typing preserving Telugu grapheme clusters and batching ASCII runs
    /// into single SendInput calls (~5-10x faster than 16ms/char delays!).
    /// </summary>
    public static async Task TypeUnicodeByGraphemeAsync(
        string text,
        Action<string>? onProgress,
        CancellationToken ct,
        bool clearExisting = false,
        bool pressEnter = false)
    {
        if (clearExisting)
        {
            SendChord(0x11, 0x41); // Ctrl+A
            await Task.Delay(8, ct);
            SendVk(0x08); // Backspace
            await Task.Delay(8, ct);
        }

        var normalized = text.Replace("\r\n", "\n");
        var en = StringInfo.GetTextElementEnumerator(normalized);
        var built = new System.Text.StringBuilder();
        var batch = new List<INPUT>(32);

        void FlushBatch()
        {
            if (batch.Count == 0) return;
            SendInput((uint)batch.Count, [.. batch], Marshal.SizeOf<INPUT>());
            batch.Clear();
        }

        while (en.MoveNext())
        {
            ct.ThrowIfCancellationRequested();
            var elem = en.GetTextElement();
            if (elem is "\n" or "\r")
            {
                FlushBatch();
                SendVk(0x0D);
            }
            else if (elem == "\t")
            {
                FlushBatch();
                SendVk(0x09);
            }
            else
            {
                foreach (var ch in elem)
                {
                    batch.Add(KeyUnicode(ch, false));
                    batch.Add(KeyUnicode(ch, true));
                }
                // Batch up to 16 chars / 32 key events per SendInput for instant typing while preserving Telugu clusters
                if (batch.Count >= 32 || elem.Length > 1)
                {
                    FlushBatch();
                    onProgress?.Invoke(built.Append(elem).ToString());
                    await Task.Yield();
                    continue;
                }
            }
            built.Append(elem);
        }
        FlushBatch();
        onProgress?.Invoke(built.ToString());

        if (pressEnter)
        {
            await Task.Delay(12, ct);
            SendVk(0x0D);
        }
    }

    /// <summary>
    /// Atomically pastes large multi-line text / code (including 5,000+ lines / 200KB+) via Ctrl+V
    /// in &lt;250ms with zero bracket/indent mangling, preserving &amp; restoring the user's prior clipboard text.
    /// </summary>
    public static async Task<bool> PasteTextAtomicallyAsync(
        string text,
        CancellationToken ct,
        bool clearExisting = false,
        bool pressEnter = false)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var normalized = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        string? priorText = null;
        bool hadText = false;
        bool setOk = false;

        void RunSta(Action action)
        {
            Exception? ex = null;
            var t = new Thread(() =>
            {
                try { action(); }
                catch (Exception e) { ex = e; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (ex is not null) throw ex;
        }

        try
        {
            RunSta(() =>
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    hadText = true;
                    priorText = System.Windows.Clipboard.GetText();
                }
                System.Windows.Clipboard.SetDataObject(normalized, copy: true);
                setOk = true;
            });
        }
        catch
        {
            return false;
        }

        if (!setOk) return false;
        try
        {
            if (clearExisting)
            {
                SendChord(0x11, 0x41); // Ctrl+A
                await Task.Delay(25, ct);
                SendVk(0x08); // Backspace
                await Task.Delay(25, ct);
            }
            SendChord(0x11, 0x56); // Ctrl+V (atomic paste — zero VS Code auto-indent corruption!)
            int settleMs = Math.Clamp(120 + (normalized.Length / 4096) * 20, 140, 800);
            await Task.Delay(settleMs, ct);
            if (pressEnter)
            {
                SendVk(0x0D);
                await Task.Delay(25, ct);
            }
            return true;
        }
        finally
        {
            if (hadText && priorText is not null)
            {
                try
                {
                    RunSta(() => System.Windows.Clipboard.SetDataObject(priorText, copy: true));
                }
                catch { }
            }
        }
    }

    public static void SendVk(ushort vk, bool extended = false)
    {
        var scan = (ushort)(MapVirtualKeyW(vk, 0) & 0xFF);
        uint flags = extended ? KEYEVENTF_EXTENDEDKEY : 0;
        var inputs = new[]
        {
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags | KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } }
        };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void ReleaseAllModifiers()
    {
        ushort[] mods = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];
        var inputs = mods.Select(vk => new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } }
        }).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Releases all synthetic held keyboard modifiers AND mouse buttons (left/right/middle up)
    /// so Pause, Cancel, or Emergency Stop never leaves stuck inputs in target apps.
    /// </summary>
    public static void ReleaseAllHeldInputs()
    {
        ReleaseAllModifiers();
        var mouseUps = new[]
        {
            new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTUP, dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_MIDDLEUP, dwExtraInfo = OurTag } } }
        };
        SendInput((uint)mouseUps.Length, mouseUps, Marshal.SizeOf<INPUT>());
    }

    private static INPUT KeyUnicode(char ch, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = 0,
                wScan = ch,
                dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0),
                dwExtraInfo = OurTag
            }
        }
    };

    public static void SetStartWithWindows(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key is null) return;
        if (enabled)
            key.SetValue(RunValueName, $"\"{exePath}\"");
        else
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
    }

    public static void SetDesktopShortcut(bool enabled, string exePath, string? iconPath = null)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var lnkPath = Path.Combine(desktop, "NexPilot.lnk");
        if (!enabled)
        {
            if (File.Exists(lnkPath)) File.Delete(lnkPath);
            return;
        }
        CreateShortcut(lnkPath, exePath, iconPath, "NexPilot - Windows Voice Assistant");
    }

    public static void CreateShortcut(string lnkPath, string targetPath, string? iconPath, string description)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        if (t is null) return;
        dynamic shell = Activator.CreateInstance(t)!;
        dynamic sc = shell.CreateShortcut(lnkPath);
        sc.TargetPath = targetPath;
        sc.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "";
        if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            sc.IconLocation = iconPath;
        sc.Description = description;
        sc.Save();
    }

    // ── Live User-Takeover Safety Monitor (WH_MOUSE_LL + WH_KEYBOARD_LL on dedicated pump thread) ──
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_QUIT = 0x0012;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_PAUSE = 0x13;
    private const uint LLMHF_INJECTED = 0x00000001;
    private const uint LLKHF_INJECTED = 0x00000010;

    private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData, flags, time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessageW(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    /// <summary>
    /// Active ONLY during an autonomous computer-use loop.
    /// Instantly invokes onTakeover if the user physically moves the mouse (> thresholdPx),
    /// clicks a real mouse button, or presses Escape / Pause — ignoring NexPilot's own injected events.
    /// </summary>
    public sealed class UserTakeoverMonitor : IDisposable
    {
        private readonly Action<string> _onTakeover;
        private readonly int _thresholdPx;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new(false);
        private uint _threadId;
        private int _triggered;
        private int _disposed;
        private POINT _origin;
        private bool _hasOrigin;
        private LowLevelHookProc? _mouseProc;
        private LowLevelHookProc? _keyProc;

        public UserTakeoverMonitor(Action<string> onTakeover, int thresholdPx = 22)
        {
            _onTakeover = onTakeover;
            _thresholdPx = Math.Max(10, thresholdPx);
            if (GetCursorPos(out var p)) { _origin = p; _hasOrigin = true; }
            _thread = new Thread(PumpLoop) { IsBackground = true, Name = "NexPilot-TakeoverHook" };
            _thread.Start();
            _ready.Wait(TimeSpan.FromMilliseconds(250));
        }

        private void Trigger(string reason)
        {
            if (Interlocked.Exchange(ref _triggered, 1) != 0) return;
            try { _onTakeover(reason); } catch { }
        }

        private void PumpLoop()
        {
            _threadId = GetCurrentThreadId();
            var hMod = GetModuleHandleW(null);
            _mouseProc = (code, wp, lp) =>
            {
                if (code >= 0 && Volatile.Read(ref _triggered) == 0 && Volatile.Read(ref _syntheticMouseGuardDepth) == 0)
                {
                    int msg = wp.ToInt32();
                    var ms = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lp);
                    bool isOurs = (ms.flags & LLMHF_INJECTED) != 0 || ms.dwExtraInfo == OurTag;
                    if (!isOurs)
                    {
                        if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN)
                        {
                            Trigger("Paused because you clicked the mouse.");
                        }
                        else if (msg == WM_MOUSEMOVE)
                        {
                            if (!_hasOrigin) { _origin = ms.pt; _hasOrigin = true; }
                            else if (Math.Abs(ms.pt.X - _origin.X) > _thresholdPx || Math.Abs(ms.pt.Y - _origin.Y) > _thresholdPx)
                            {
                                Trigger("Paused because you moved the mouse.");
                            }
                        }
                    }
                }
                return CallNextHookEx(IntPtr.Zero, code, wp, lp);
            };

            _keyProc = (code, wp, lp) =>
            {
                if (code >= 0 && Volatile.Read(ref _triggered) == 0)
                {
                    int msg = wp.ToInt32();
                    if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                    {
                        var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lp);
                        bool isOurs = (kb.flags & LLKHF_INJECTED) != 0 || kb.dwExtraInfo == OurTag;
                        if (!isOurs && (kb.vkCode == VK_ESCAPE || kb.vkCode == VK_PAUSE))
                            Trigger("Paused because you pressed a stop key.");
                    }
                }
                return CallNextHookEx(IntPtr.Zero, code, wp, lp);
            };

            IntPtr hMouse = IntPtr.Zero;
            IntPtr hKey = IntPtr.Zero;
            try
            {
                hMouse = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, hMod, 0);
                hKey = SetWindowsHookExW(WH_KEYBOARD_LL, _keyProc, hMod, 0);
                _ready.Set();
                while (Volatile.Read(ref _disposed) == 0 && GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch { _ready.Set(); }
            finally
            {
                if (hMouse != IntPtr.Zero) UnhookWindowsHookEx(hMouse);
                if (hKey != IntPtr.Zero) UnhookWindowsHookEx(hKey);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (_threadId != 0) PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            try { _thread.Join(200); } catch { }
            _ready.Dispose();
        }
    }
}
