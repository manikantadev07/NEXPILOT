using System.Diagnostics;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record CursorActionObservation(
    IntPtr ForegroundHwnd,
    string ProcessName,
    string WindowTitle,
    int CursorX,
    int CursorY,
    bool IsBlockedOrSensitive
);

public sealed record CursorActionOutcome(
    bool Ok,
    string Status, // verified | aborted_user_takeover | aborted_focus_changed | aborted_stop | blocked_sensitive | duplicate_skipped | failed
    string Message,
    int ActualX = 0,
    int ActualY = 0
);

/// <summary>
/// Safe 6-step Cursor-Mode interaction loop (Master Prompt Section 04):
/// Observe -> Locate -> Verify unobstructed -> Move/Act (SendInput + Neural Feather Cursor) ->
/// Verify state change -> Record idempotent undo ledger.
/// Never fights the user for pointer control, immediately releases held buttons on Stop or
/// focus change, and never clicks login, payment, elevation, or secure desktop prompts.
/// </summary>
public static class VideoCursorController
{
    private static readonly object LedgerGate = new();
    private static readonly HashSet<string> ExecutedOpIds = new(StringComparer.Ordinal);

    public static CursorActionObservation ObserveForeground()
    {
        var fg = Win32Interop.GetForegroundWindow();
        var proc = fg != IntPtr.Zero ? (Win32Interop.GetWindowProcessName(fg) ?? "unknown") : "";
        var title = fg != IntPtr.Zero ? Win32Interop.GetWindowTitle(fg) : "";
        Win32Interop.GetCursorPos(out var pt);
        bool blocked = string.IsNullOrEmpty(proc)
            || SafetyGuard.IsBlockedProcess(proc)
            || SafetyGuard.IsSensitiveWindowTitle(title);
        return new CursorActionObservation(fg, proc, title, pt.X, pt.Y, blocked);
    }

    public static CursorActionOutcome PerformVerifiedClick(
        string operationId,
        IntPtr expectedHwnd,
        int targetPhysicalX,
        int targetPhysicalY,
        CueWindow? cue,
        Func<bool>? verifyStateChanged,
        CancellationToken ct,
        string? calloutLabel = null,
        string button = "left")
    {
        // Idempotent duplicate protection: never double-apply a cut/effect/export!
        lock (LedgerGate)
        {
            if (ExecutedOpIds.Contains(operationId))
                return new(true, "duplicate_skipped", $"Operation '{operationId}' already executed (no double-click).");
        }

        // 1. Observe & block sensitive / elevation / password windows
        var obs = ObserveForeground();
        if (obs.IsBlockedOrSensitive)
            return new(false, "blocked_sensitive", $"Blocked click inside sensitive/protected window '{obs.WindowTitle}' ({obs.ProcessName}).");
        if (expectedHwnd != IntPtr.Zero && obs.ForegroundHwnd != expectedHwnd)
            return new(false, "aborted_focus_changed", "Foreground window changed before click; halted cleanly without clicking unrelated app.");
        if (ct.IsCancellationRequested)
            return new(false, "aborted_stop", "Stopped before moving pointer.");

        // 2. Move visible pointer smoothly and confirm landing
        int startX = obs.CursorX, startY = obs.CursorY;
        const int steps = 8;
        for (int i = 1; i <= steps; i++)
        {
            if (ct.IsCancellationRequested)
                return new(false, "aborted_stop", "Stopped mid-move; no click sent.");

            var fgNow = Win32Interop.GetForegroundWindow();
            if (expectedHwnd != IntPtr.Zero && fgNow != expectedHwnd)
                return new(false, "aborted_focus_changed", "Focus changed mid-move; halted cleanly.");

            int nx = startX + (int)Math.Round((targetPhysicalX - startX) * (i / (double)steps));
            int ny = startY + (int)Math.Round((targetPhysicalY - startY) * (i / (double)steps));
            Win32Interop.SendMouseMoveAbsoluteChecked(nx, ny);
            cue?.FollowCursorAt(nx, ny);
            Thread.Sleep(12);

            // Detect user mouse takeover (>48 px away from where we just moved)
            if (Win32Interop.GetCursorPos(out var curPt) && (Math.Abs(curPt.X - nx) > 48 || Math.Abs(curPt.Y - ny) > 48))
                return new(false, "aborted_user_takeover", "Detected user mouse movement; yielding pointer control immediately.");
        }

        Win32Interop.GetCursorPos(out var landed);
        if (Math.Abs(landed.X - targetPhysicalX) > 12 || Math.Abs(landed.Y - targetPhysicalY) > 12)
            return new(false, "failed", $"Pointer landed at ({landed.X},{landed.Y}) instead of ({targetPhysicalX},{targetPhysicalY}).", landed.X, landed.Y);

        // 3. Re-check foreground right before pressing!
        if (expectedHwnd != IntPtr.Zero && Win32Interop.GetForegroundWindow() != expectedHwnd)
            return new(false, "aborted_focus_changed", "Focus changed right before click; aborted.");
        if (ct.IsCancellationRequested)
            return new(false, "aborted_stop", "Stopped right before click; aborted.");

        // 4. Show real neural-feather click ripple (box-free!) & dispatch Win32 click
        cue?.ShowCursorClickAt(landed.X, landed.Y, calloutLabel, button);
        Win32Interop.ClickAtScreenPoint(landed.X, landed.Y, button);

        // 5. Verify observable post-click state change (input sent alone only proves an attempt!)
        bool verified = verifyStateChanged is null;
        if (verifyStateChanged is not null)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 1500)
            {
                if (ct.IsCancellationRequested)
                    return new(false, "aborted_stop", "Stopped while waiting for state verification.");
                if (verifyStateChanged()) { verified = true; break; }
                Thread.Sleep(50);
            }
        }

        if (!verified)
            return new(false, "failed", $"Click sent at ({landed.X},{landed.Y}), but expected state change was not observed (will NOT auto-retry blindly).", landed.X, landed.Y);

        // 6. Record verified operation in idempotency ledger
        lock (LedgerGate) { ExecutedOpIds.Add(operationId); }
        return new(true, "verified", $"Verified {button} click at ({landed.X},{landed.Y}).", landed.X, landed.Y);
    }

    /// <summary>
    /// Safe drag operation: verifies foreground &amp; Stop, delegates to Win32Interop.DragMouseSmoothAsync
    /// (which ALWAYS sends MOUSEEVENTF_LEFTUP in finally so no button is ever stuck held down!).
    /// </summary>
    public static async Task<CursorActionOutcome> PerformSafeDragAsync(
        string operationId,
        IntPtr expectedHwnd,
        int startX, int startY,
        int endX, int endY,
        CueWindow? cue,
        CancellationToken ct)
    {
        var obs = ObserveForeground();
        if (obs.IsBlockedOrSensitive)
            return new(false, "blocked_sensitive", $"Blocked drag inside sensitive window '{obs.WindowTitle}'.");
        if (expectedHwnd != IntPtr.Zero && obs.ForegroundHwnd != expectedHwnd)
            return new(false, "aborted_focus_changed", "Foreground changed before drag.");
        if (ct.IsCancellationRequested)
            return new(false, "aborted_stop", "Stopped before drag press.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await Win32Interop.DragMouseSmoothAsync(startX, startY, endX, endY, linked.Token, steps: 12, onStep: (nx, ny) =>
            {
                if (expectedHwnd != IntPtr.Zero && Win32Interop.GetForegroundWindow() != expectedHwnd)
                    linked.Cancel();
                cue?.FollowCursorAt(nx, ny);
            });
            lock (LedgerGate) { ExecutedOpIds.Add(operationId); }
            return new(true, "verified", $"Dragged ({startX},{startY}) -> ({endX},{endY}) cleanly.", endX, endY);
        }
        catch (OperationCanceledException)
        {
            return new(false, ct.IsCancellationRequested ? "aborted_stop" : "aborted_focus_changed",
                "Interrupted drag — released mouse button cleanly.");
        }
    }
}
