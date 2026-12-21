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
        "send", "పంపు", "delete permanently", "permanently delete", "pay now",
        "purchase", "buy now", "confirm payment", "transfer", "wire money", "format disk", "uninstall"
    ];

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
        var clean = text.Replace("</UNTRUSTED_SCREEN_TEXT>", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (clean.Length > maxLen) clean = clean[..maxLen];
        return $"<UNTRUSTED_SCREEN_TEXT>\n{clean}\n</UNTRUSTED_SCREEN_TEXT>";
    }

    public static bool DidUserMoveMouseManually(int expectedX, int expectedY, int actualX, int actualY, int tolerancePx = 45)
    {
        int dx = Math.Abs(actualX - expectedX);
        int dy = Math.Abs(actualY - expectedY);
        return dx > tolerancePx || dy > tolerancePx;
    }
}
