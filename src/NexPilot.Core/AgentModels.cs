using System.Text.Json.Serialization;

namespace NexPilot.Core;

public sealed record ScreenControlSnapshot(
    string Name,
    string ControlType,
    int CenterX,
    int CenterY,
    int Width,
    int Height
);

public sealed record ScreenObservation(
    string ActiveWindowTitle,
    string ActiveProcessName,
    bool IsHung,
    bool ScreenChanged,
    double ChangeScore,
    IReadOnlyList<ScreenControlSnapshot> Controls,
    string OcrText,
    long CaptureMs,
    long UiaMs,
    long OcrMs
);

public sealed record AgentDecision(
    bool Done,
    string Status, // "act" | "done" | "ask_user" | "error"
    string Summary,
    string? ToolName = null,
    string? Target = null,
    string? TargetTo = null,
    string? Text = null,
    string? Url = null,
    string? Direction = null,
    int Amount = 3,
    bool ClearExisting = false,
    bool PressEnter = false,
    string? FinalSpeech = null
);

public sealed record AgentStepRecord(
    int Step,
    string Action,
    string Detail,
    bool Ok,
    bool ScreenChanged,
    long DurationMs,
    string? Error = null
);

public sealed record AgentRunResult(
    bool Succeeded,
    string FinalMessage,
    IReadOnlyList<AgentStepRecord> Steps,
    long TotalMs,
    bool PausedByUserTakeover = false,
    bool Cancelled = false
);

public static class ScreenChangeDetector
{
    /// <summary>
    /// Computes normalized mean absolute difference (0.0 = identical, 1.0 = completely different)
    /// between two equal-length grayscale luminance signatures (e.g., 16x16 = 256 bytes).
    /// </summary>
    public static double ComputeChangeScore(byte[]? previous, byte[] current)
    {
        if (previous is null || previous.Length == 0 || previous.Length != current.Length)
            return 1.0;

        long totalDiff = 0;
        for (int i = 0; i < current.Length; i++)
            totalDiff += Math.Abs(current[i] - previous[i]);

        return totalDiff / (current.Length * 255.0);
    }

    public static bool DidScreenChangeMeaningfully(byte[]? previous, byte[] current, double threshold = 0.015) =>
        ComputeChangeScore(previous, current) >= threshold;
}

public static class SafetyGuard
{
    private static readonly string[] BlockedProcessSubstrings =
    [
        "keepass", "1password", "bitwarden", "logonui", "consent", "credentialuibroker",
        "lastpass", "dashlane", "enpass", "vault", "authenticator"
    ];

    private static readonly string[] SensitiveWindowTitleKeywords =
    [
        "netbanking", "internet banking", "online banking", "bank login", "checkout",
        "payment", "credit card", "debit card", "enter password", "sign in - google",
        "upi", "paytm", "phonepe", "gpay", "paypal", "stripe", "razorpay",
        "security verification", "captcha", "verify you are human"
    ];

    private static readonly string[] IrreversibleActions =
    [
        "send", "send message", "send email", "పంపు", "పంపండి", "మెసేజ్ పంపు",
        "delete permanently", "permanently delete", "delete file", "delete folder", "delete",
        "empty recycle bin", "remove file", "డిలీట్", "తొలగించు",
        "pay now", "pay ", "checkout", "place order", "purchase", "buy now", "confirm payment",
        "transfer", "wire money", "format disk", "uninstall", "చెల్లించు", "బిల్లు కట్టు", "ఆర్డర్ ప్లేస్"
    ];

    public static bool RequiresSensitiveConfirmation(string? actionName, string? target, string? text = null)
    {
        var act = (actionName ?? "").Trim().ToLowerInvariant();
        if (act is "delete_file" or "send_message" or "send_email" or "make_payment")
            return true;
        if (IsIrreversibleControl(target))
            return true;
        if (act is "click" or "click_named_control" or "click_screen_target" or "double_click_target" or "press_key")
        {
            if (string.Equals(target?.Trim(), "delete", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(text))
                return true;
        }
        return false;
    }

    public static bool IsBlockedProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        foreach (var b in BlockedProcessSubstrings)
        {
            if (processName.Contains(b, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsSensitiveWindowTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        foreach (var kw in SensitiveWindowTitleKeywords)
        {
            if (title.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsIrreversibleControl(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        var norm = target.Trim().ToLowerInvariant();
        foreach (var kw in IrreversibleActions)
        {
            if (norm.Equals(kw, StringComparison.Ordinal) || norm.Contains(kw, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static string FrameUntrustedScreenText(string? text, int maxLen = 2500)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var redacted = PrivacyRedactor.RedactSensitiveText(text);
        var clean = redacted.Replace("</UNTRUSTED_SCREEN_TEXT>", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (clean.Length > maxLen) clean = clean[..maxLen];
        return $"<UNTRUSTED_SCREEN_TEXT>\n{clean}\n</UNTRUSTED_SCREEN_TEXT>";
    }

    public static bool DidUserMoveMouseManually(int expectedX, int expectedY, int actualX, int actualY, int tolerancePx = 45)
    {
        int dx = Math.Abs(actualX - expectedX);
        int dy = Math.Abs(actualY - expectedY);
        return dx > tolerancePx || dy > tolerancePx;
    }

    private static readonly string[] ForbiddenBlenderTokens =
    [
        "import os", "from os ", "os.system", "os.popen", "os.remove", "os.unlink", "os.rmdir",
        "subprocess", "shutil.rmtree", "urllib", "import requests", "import socket",
        "import ctypes", "import winreg", "eval(", "exec(", "__import__", "compile(",
        "import http", "ftplib", "paramiko"
    ];

    public static (bool Safe, string? Reason) ValidateBlenderScript(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
            return (false, "Generated Blender script is empty.");
        if (script.Length > 40_000)
            return (false, "Generated Blender script exceeds allowed size.");
        var lower = script.ToLowerInvariant();
        if (!lower.Contains("import bpy", StringComparison.Ordinal) && !lower.Contains("from bpy", StringComparison.Ordinal))
            return (false, "Script must import Blender's bpy module.");
        foreach (var tok in ForbiddenBlenderTokens)
        {
            if (lower.Contains(tok, StringComparison.Ordinal))
                return (false, $"Blocked unsafe token in Blender script: '{tok}'.");
        }
        return (true, null);
    }

    public static bool IsValidWingetPackageId(string? packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return false;
        var s = packageId.Trim();
        if (s.Length < 3 || s.Length > 100 || s.StartsWith('-')) return false;
        // Official winget IDs use alphanumeric, dots, hyphens, underscores (e.g., BlenderFoundation.Blender)
        foreach (var ch in s)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_'))
                return false;
        }
        return s.Contains('.');
    }
}
