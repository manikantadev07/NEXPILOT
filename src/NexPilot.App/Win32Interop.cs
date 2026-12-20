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
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;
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
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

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
        SendInput(1, [inp], Marshal.SizeOf<INPUT>());
    }

    public static void ClickAtScreenPoint(int screenX, int screenY)
    {
        SetCursorPos(screenX, screenY);
        var inputs = new[]
        {
            new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN, dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = OurTag } } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void SendChord(ushort modVk, ushort keyVk)
    {
        var inputs = new[]
        {
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = modVk, wScan = (ushort)(MapVirtualKeyW(modVk, 0) & 0xFF), dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk, wScan = (ushort)(MapVirtualKeyW(keyVk, 0) & 0xFF), dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk, wScan = (ushort)(MapVirtualKeyW(keyVk, 0) & 0xFF), dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = modVk, wScan = (ushort)(MapVirtualKeyW(modVk, 0) & 0xFF), dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = OurTag } } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static bool SendKeyName(string keyName)
    {
        switch (keyName.Trim().ToLowerInvariant())
        {
            case "enter": SendVk(0x0D); return true;
            case "escape": SendVk(0x1B); return true;
            case "tab": SendVk(0x09); return true;
            case "backspace": SendVk(0x08); return true;
            case "delete": SendVk(0x2E, extended: true); return true;
            case "space": SendVk(0x20); return true;
            case "up": SendVk(0x26, extended: true); return true;
            case "down": SendVk(0x28, extended: true); return true;
            case "left": SendVk(0x25, extended: true); return true;
            case "right": SendVk(0x27, extended: true); return true;
            case "home": SendVk(0x24, extended: true); return true;
            case "end": SendVk(0x23, extended: true); return true;
            case "pageup": SendVk(0x21, extended: true); return true;
            case "pagedown": SendVk(0x22, extended: true); return true;
            case "ctrl+a": SendChord(0x11, 0x41); return true;
            case "ctrl+l": SendChord(0x11, 0x4C); return true;
            case "ctrl+f": SendChord(0x11, 0x46); return true;
            case "slash":
                // VK_OEM_2 triggers YouTube's '/' search shortcut reliably in Chromium
                SendVk(0xBF);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Types Unicode text visibly by grapheme cluster (preserving Telugu combining characters!),
    /// without clobbering the user's clipboard. Invokes onElement after each text element.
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
            await Task.Delay(50, ct);
            SendVk(0x08); // Backspace
            await Task.Delay(50, ct);
        }

        var normalized = text.Replace("\r\n", "\n");
        var en = StringInfo.GetTextElementEnumerator(normalized);
        var built = new System.Text.StringBuilder();
        while (en.MoveNext())
        {
            ct.ThrowIfCancellationRequested();
            var elem = en.GetTextElement();
            if (elem is "\n" or "\r")
            {
                SendVk(0x0D);
            }
            else if (elem == "\t")
            {
                SendVk(0x09);
            }
            else
            {
                var inputs = new List<INPUT>(elem.Length * 2);
                foreach (var ch in elem)
                {
                    inputs.Add(KeyUnicode(ch, false));
                    inputs.Add(KeyUnicode(ch, true));
                }
                SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());
            }
            built.Append(elem);
            onProgress?.Invoke(built.ToString());
            await Task.Delay(16, ct);
        }

        if (pressEnter)
        {
            await Task.Delay(80, ct);
            SendVk(0x0D);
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
}
