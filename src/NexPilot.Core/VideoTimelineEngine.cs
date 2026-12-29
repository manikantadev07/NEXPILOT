using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoMarkerKind
{
    In,
    Out,
    Beat,
    Note,
    SyncCheck
}

public sealed record VideoMarker(
    string MarkerId,
    long Frame,
    VideoMarkerKind Kind,
    string Label = ""
);

public sealed record VideoLocalGainPoint(
    string TrackId,
    long StartFrame,
    long EndFrame,
    double DeltaDb
);

/// <summary>
/// Per-operation revision entry enabling selective undo ("ఆ gold change ఒక్కటే undo చెయ్యి",
/// "చివరి cut undo చెయ్యి, color అలాగే ఉంచు") and idempotent retry protection.
/// </summary>
public sealed record VideoRevisionEntry(
    string OperationId,
    int RevisionNumber,
    string Action,
    string Target,
    string Summary,
    string UndoPayloadJson,
    DateTimeOffset AppliedAtUtc
);

/// <summary>
/// Explicit per-scope cloud processing consent (Master Prompt Section 01).
/// A cloud text planner must NEVER receive screen frames, videos, transcripts, or project files automatically.
/// </summary>
public sealed record VideoProcessingConsent(
    bool AllowCloudSpeech = false,
    bool AllowCloudPlanning = false,
    bool AllowCloudVision = false,
    bool AllowCloudMediaUpload = false
)
{
    public bool CanSend(string scope) => scope.ToLowerInvariant() switch
    {
        "speech" => AllowCloudSpeech,
        "planning" => AllowCloudPlanning,
        "vision" or "screen_frame" => AllowCloudVision,
        "media" or "video" or "transcript" or "project_file" => AllowCloudMediaUpload,
        _ => false
    };
}

/// <summary>
/// Reference resolution priority order (Master Prompt Section 02):
/// 1) Explicit file/shot/track/timecode
/// 2) Prior marked range or uniquely selected clip
/// 3) Unique clip under playhead on intended track
/// 4) Most recent verified change
/// Otherwise ask one short question with both plausible candidates.
/// </summary>
public sealed record VideoReferenceResolution(
    bool Resolved,
    bool Ambiguous,
    string ResolutionSource, // explicit | marked_selection | playhead | last_change | none
    string? ClipInstanceId = null,
    string? TrackId = null,
    string? Question = null,
    List<string>? Candidates = null
);

public sealed record VideoTimelineOpResult(
    bool Ok,
    string Message,
    bool SkippedDuplicate = false,
    bool AudioChanged = false,
    long DurationDeltaFrames = 0,
    string? OperationId = null
);

/// <summary>
/// Rational &amp; SMPTE drop-frame timecode conversion with ZERO drift across multi-hour sources.
/// Handles 25 fps, 30 fps, 24 fps, and 30000/1001 NTSC (29.97 DF with ';' separator) + nonzero start offsets.
/// </summary>
public static class DropFrameTimecode
{
    public static bool IsNtsc2997(RationalFps fps) =>
        (fps.Num == 30000 && fps.Den == 1001) || Math.Abs(fps.Value - (30000.0 / 1001.0)) < 0.005;

    public static string FrameToTimecode(long frame, RationalFps fps, bool dropFrame = false, long startOffsetFrames = 0)
    {
        long totalFrames = Math.Max(0, frame + startOffsetFrames);
        if (dropFrame && IsNtsc2997(fps))
        {
            // SMPTE 12M exact integer math for 29.97 DF (drop 2 frames every minute except every 10th minute)
            const long d = 2;
            const long fpm = 1798; // 30*60 - 2 (frames per non-10th minute)
            const long fp10m = 17982; // 30*60*10 - 18 (frames per 10-minute block)
            long tenMinBlocks = totalFrames / fp10m;
            long rem = totalFrames % fp10m;
            long adjusted = totalFrames + (d * 9 * tenMinBlocks);
            if (rem >= d)
            {
                adjusted += d * ((rem - d) / fpm);
            }
            long ff = adjusted % 30;
            long ss = (adjusted / 30) % 60;
            long mm = (adjusted / 1800) % 60;
            long hh = adjusted / 108000;
            return $"{hh:D2}:{mm:D2}:{ss:D2};{ff:D2}";
        }

        int nominal = Math.Max(1, (int)Math.Round(fps.Value));
        long f = totalFrames % nominal;
        long sec = (totalFrames / nominal) % 60;
        long min = (totalFrames / (nominal * 60L)) % 60;
        long hr = totalFrames / (nominal * 3600L);
        return $"{hr:D2}:{min:D2}:{sec:D2}:{f:D2}";
    }

    public static bool TryParseTimecodeToFrame(string? tc, RationalFps fps, bool dropFrame, out long frame, long startOffsetFrames = 0)
    {
        frame = 0;
        if (string.IsNullOrWhiteSpace(tc)) return false;
        var m = Regex.Match(tc.Trim(), @"^(\d{2}):(\d{2}):(\d{2})([:;])(\d{2})$");
        if (!m.Success) return false;

        long hh = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        long mm = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        long ss = long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        string sep = m.Groups[4].Value;
        long ff = long.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
        bool isDf = dropFrame || sep == ";";

        if (isDf && IsNtsc2997(fps))
        {
            if (ss >= 60 || mm >= 60 || ff >= 30) return false;
            if (mm % 10 != 0 && ss == 0 && ff < 2) return false; // Non-existent dropped label
            long totalMinutes = hh * 60 + mm;
            long dropped = 2 * (totalMinutes - (totalMinutes / 10));
            long raw = (hh * 108000) + (mm * 1800) + (ss * 30) + ff - dropped;
            frame = raw - startOffsetFrames;
            return frame >= 0;
        }

        int nominal = Math.Max(1, (int)Math.Round(fps.Value));
        if (ss >= 60 || mm >= 60 || ff >= nominal) return false;
        long ndf = ((hh * 3600) + (mm * 60) + ss) * nominal + ff;
        frame = ndf - startOffsetFrames;
        return frame >= 0;
    }
}

/// <summary>
/// Two-mark timeline ruler calibrator (Master Prompt Section 04).
/// Avoids pixel guessing by calibrating visible ruler pixels against two readable timecode marks.
/// </summary>
public sealed class VideoRulerCalibrator
{
    public double X1 { get; }
    public long Frame1 { get; }
    public double X2 { get; }
    public long Frame2 { get; }
    public double PixelsPerFrame { get; }

    public VideoRulerCalibrator(double x1, long frame1, double x2, long frame2)
    {
        if (Math.Abs(x2 - x1) < 1.0 || frame2 == frame1)
            throw new ArgumentException("Ruler calibration requires two distinct marks.");
        X1 = x1;
        Frame1 = frame1;
        X2 = x2;
        Frame2 = frame2;
        PixelsPerFrame = (x2 - x1) / (frame2 - frame1);
    }

    public double FrameToPixel(long frame) => X1 + (frame - Frame1) * PixelsPerFrame;
    public long PixelToFrame(double x) => Frame1 + (long)Math.Round((x - X1) / PixelsPerFrame, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Pure composable rational timeline operations (Master Prompt Sections 02, 05, 09, 10):
/// Split, Lift, Extract, Insert, Overwrite, RippleTrim, Roll, Slip, Slide, TransitionHandles,
/// Markers, Local Gain dB, Bridge Extend, Selective Title Color, Revision-Diff Selective Undo,
/// and Master Prompt JSON Test Fixture Executor.
/// </summary>
public static class VideoTimelineEngine
{
    public static bool IsLocked(VideoTimeline tl, string trackId) =>
        tl.LockedTracks.Any(t => t.Equals(trackId, StringComparison.OrdinalIgnoreCase));

    public static VideoReferenceResolution ResolveTarget(
        VideoTimeline tl,
        string? explicitClipOrTrack,
        string? selectedClipId,
        long? playheadFrame,
        string? preferredTrack = null)
    {
        // 1. Explicit file, shot name, track, or label
        if (!string.IsNullOrWhiteSpace(explicitClipOrTrack))
        {
            var matches = tl.Clips.Where(c =>
                c.InstanceId.Equals(explicitClipOrTrack, StringComparison.OrdinalIgnoreCase) ||
                (c.Label?.Contains(explicitClipOrTrack, StringComparison.OrdinalIgnoreCase) ?? false) ||
                c.AssetPath.Contains(explicitClipOrTrack, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1)
                return new(true, false, "explicit", matches[0].InstanceId, matches[0].TrackId);
            if (matches.Count > 1)
                return new(false, true, "explicit", Question: $"Which clip did you mean: {matches[0].InstanceId} ({matches[0].TrackId}) or {matches[1].InstanceId} ({matches[1].TrackId})?",
                    Candidates: matches.Select(m => m.InstanceId).ToList());
        }

        // 2. Prior uniquely selected clip
        if (!string.IsNullOrWhiteSpace(selectedClipId))
        {
            var sel = tl.Clips.FirstOrDefault(c => c.InstanceId.Equals(selectedClipId, StringComparison.OrdinalIgnoreCase));
            if (sel is not null)
                return new(true, false, "marked_selection", sel.InstanceId, sel.TrackId);
        }

        // 3. Unique clip under playhead on intended track
        if (playheadFrame is { } ph)
        {
            var under = tl.Clips.Where(c => ph >= c.TimelineInFrame && ph < c.TimelineOutFrame &&
                (string.IsNullOrWhiteSpace(preferredTrack) || c.TrackId.Equals(preferredTrack, StringComparison.OrdinalIgnoreCase))).ToList();
            if (under.Count == 1)
                return new(true, false, "playhead", under[0].InstanceId, under[0].TrackId);
            if (under.Count > 1)
                return new(false, true, "playhead", Question: $"Two clips overlap at frame {ph}: {under[0].InstanceId} ({under[0].TrackId}) or {under[1].InstanceId} ({under[1].TrackId})?",
                    Candidates: under.Select(u => u.InstanceId).ToList());
        }

        // 4. Most recent verified change
        var last = tl.RevisionHistory.LastOrDefault();
        if (last is not null)
            return new(true, false, "last_change", last.Target);

        return new(false, false, "none", Question: "No target clip is selected. Specify the clip name, track, or timecode.");
    }

    public static VideoTimelineOpResult SplitAtFrame(
        VideoTimeline tl,
        string clipInstanceId,
        long atTimelineFrame,
        IReadOnlyCollection<string>? protectedTracks = null,
        string? operationId = null)
    {
        if (!string.IsNullOrWhiteSpace(operationId) && tl.AppliedOperationIds.Contains(operationId))
            return new(true, $"Operation '{operationId}' already applied (idempotent skip).", SkippedDuplicate: true, OperationId: operationId);

        int idx = tl.Clips.FindIndex(c => c.InstanceId.Equals(clipInstanceId, StringComparison.OrdinalIgnoreCase) ||
            (c.Label?.Equals(clipInstanceId, StringComparison.OrdinalIgnoreCase) ?? false));
        if (idx < 0) return new(false, $"Clip '{clipInstanceId}' not found.");

        var c = tl.Clips[idx];
        if (c.Locked || IsLocked(tl, c.TrackId))
            return new(false, $"Track '{c.TrackId}' is locked — refusing to split '{c.InstanceId}'.");
        if (protectedTracks is not null && protectedTracks.Any(p => p.Equals(c.TrackId, StringComparison.OrdinalIgnoreCase)))
            return new(false, $"Track '{c.TrackId}' is protected — refusing to split.");
        if (atTimelineFrame <= c.TimelineInFrame || atTimelineFrame >= c.TimelineOutFrame)
            return new(false, $"Split frame {atTimelineFrame} is outside clip [{c.TimelineInFrame}, {c.TimelineOutFrame}).");

        long prevTotal = tl.TotalFrames;
        long leftLen = atTimelineFrame - c.TimelineInFrame;
        long sourceMid = c.SourceInFrame + (long)Math.Round(leftLen * c.Speed, MidpointRounding.AwayFromZero);

        var undoJson = JsonSerializer.Serialize(new { kind = "split", original = c, leftId = $"{c.InstanceId}_a", rightId = $"{c.InstanceId}_b" });
        var left = c with { InstanceId = $"{c.InstanceId}_a", TimelineOutFrame = atTimelineFrame, SourceOutFrame = sourceMid };
        var right = c with { InstanceId = $"{c.InstanceId}_b", TimelineInFrame = atTimelineFrame, SourceInFrame = sourceMid };

        tl.Clips.RemoveAt(idx);
        tl.Clips.Insert(idx, right);
        tl.Clips.Insert(idx, left);
        tl.RecomputeTotalFrames();

        var opId = operationId ?? $"split-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "split", c.InstanceId, $"Split {c.InstanceId} on {c.TrackId} at frame {atTimelineFrame} (audio untouched).", undoJson);
        return new(true, $"Split '{c.InstanceId}' at frame {atTimelineFrame} -> [{left.TimelineInFrame},{left.TimelineOutFrame}) & [{right.TimelineInFrame},{right.TimelineOutFrame}).",
            AudioChanged: false, DurationDeltaFrames: tl.TotalFrames - prevTotal, OperationId: opId);
    }

    public static VideoTimelineOpResult LiftInterval(VideoTimeline tl, string trackId, long startFrame, long endFrame, string? operationId = null)
    {
        if (endFrame <= startFrame) return new(false, "Lift range end must be greater than start.");
        if (IsLocked(tl, trackId)) return new(false, $"Track '{trackId}' is locked — cannot Lift.");
        if (!string.IsNullOrWhiteSpace(operationId) && tl.AppliedOperationIds.Contains(operationId))
            return new(true, "Already applied.", SkippedDuplicate: true, OperationId: operationId);

        var snapshot = JsonSerializer.Serialize(tl.Clips.Where(c => c.TrackId.Equals(trackId, StringComparison.OrdinalIgnoreCase)).ToList());
        var updated = new List<VideoTimelineClip>();
        bool touched = false;
        foreach (var c in tl.Clips)
        {
            if (!c.TrackId.Equals(trackId, StringComparison.OrdinalIgnoreCase) || c.TimelineOutFrame <= startFrame || c.TimelineInFrame >= endFrame)
            {
                updated.Add(c);
                continue;
            }
            touched = true;
            if (c.TimelineInFrame < startFrame)
                updated.Add(c with { InstanceId = $"{c.InstanceId}_L", TimelineOutFrame = startFrame, SourceOutFrame = c.SourceInFrame + (startFrame - c.TimelineInFrame) });
            if (c.TimelineOutFrame > endFrame)
                updated.Add(c with { InstanceId = $"{c.InstanceId}_R", TimelineInFrame = endFrame, SourceInFrame = c.SourceInFrame + (endFrame - c.TimelineInFrame) });
        }
        if (!touched) return new(false, $"No clips overlapped [{startFrame}, {endFrame}) on track '{trackId}'.");

        long prev = tl.TotalFrames;
        tl.Clips = updated;
        tl.RecomputeTotalFrames();
        var opId = operationId ?? $"lift-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "lift", trackId, $"Lifted [{startFrame}, {endFrame}) on {trackId} leaving gap.", snapshot);
        return new(true, $"Lifted [{startFrame}, {endFrame}) on {trackId} (gap preserved; downstream clips unshifted).",
            DurationDeltaFrames: tl.TotalFrames - prev, OperationId: opId);
    }

    public static VideoTimelineOpResult ExtractInterval(VideoTimeline tl, long startFrame, long endFrame, IReadOnlyCollection<string> syncTracks, string? operationId = null)
    {
        if (endFrame <= startFrame) return new(false, "Extract range end must be greater than start.");
        foreach (var tr in syncTracks)
            if (IsLocked(tl, tr)) return new(false, $"Track '{tr}' is locked — refusing Extract.");
        if (!string.IsNullOrWhiteSpace(operationId) && tl.AppliedOperationIds.Contains(operationId))
            return new(true, "Already applied.", SkippedDuplicate: true, OperationId: operationId);

        long removed = endFrame - startFrame;
        long prev = tl.TotalFrames;
        var updated = new List<VideoTimelineClip>();
        var trackSet = new HashSet<string>(syncTracks, StringComparer.OrdinalIgnoreCase);
        foreach (var c in tl.Clips)
        {
            if (!trackSet.Contains(c.TrackId)) { updated.Add(c); continue; }
            if (c.TimelineOutFrame <= startFrame) updated.Add(c);
            else if (c.TimelineInFrame >= endFrame)
                updated.Add(c with { TimelineInFrame = c.TimelineInFrame - removed, TimelineOutFrame = c.TimelineOutFrame - removed });
            else
            {
                if (c.TimelineInFrame < startFrame)
                    updated.Add(c with { InstanceId = $"{c.InstanceId}_L", TimelineOutFrame = startFrame, SourceOutFrame = c.SourceInFrame + (startFrame - c.TimelineInFrame) });
                if (c.TimelineOutFrame > endFrame)
                    updated.Add(c with { InstanceId = $"{c.InstanceId}_R", TimelineInFrame = startFrame, TimelineOutFrame = c.TimelineOutFrame - removed, SourceInFrame = c.SourceInFrame + (endFrame - c.TimelineInFrame) });
            }
        }
        tl.Clips = updated;
        tl.RecomputeTotalFrames();
        var opId = operationId ?? $"extract-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "extract", string.Join(",", syncTracks), $"Extracted [{startFrame}, {endFrame}) closing gap (-{removed}f).", "[]");
        return new(true, $"Extracted [{startFrame}, {endFrame}) across {string.Join(", ", syncTracks)} (-{removed} frames).",
            DurationDeltaFrames: tl.TotalFrames - prev, OperationId: opId);
    }

    public static VideoTimelineOpResult InsertClip(VideoTimeline tl, VideoTimelineClip clip, string? operationId = null)
    {
        if (IsLocked(tl, clip.TrackId)) return new(false, $"Track '{clip.TrackId}' is locked — cannot Insert.");
        long shift = clip.DurationFrames;
        long prev = tl.TotalFrames;
        for (int i = 0; i < tl.Clips.Count; i++)
        {
            var c = tl.Clips[i];
            if (c.TrackId.Equals(clip.TrackId, StringComparison.OrdinalIgnoreCase) && c.TimelineInFrame >= clip.TimelineInFrame)
                tl.Clips[i] = c with { TimelineInFrame = c.TimelineInFrame + shift, TimelineOutFrame = c.TimelineOutFrame + shift };
        }
        tl.Clips.Add(clip);
        tl.RecomputeTotalFrames();
        var opId = operationId ?? $"insert-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "insert", clip.InstanceId, $"Inserted {clip.InstanceId} at {clip.TimelineInFrame} (+{shift}f).", "{}");
        return new(true, $"Inserted '{clip.InstanceId}' at frame {clip.TimelineInFrame} (+{shift}f).", DurationDeltaFrames: tl.TotalFrames - prev, OperationId: opId);
    }

    public static VideoTimelineOpResult OverwriteClip(VideoTimeline tl, VideoTimelineClip incoming, string? operationId = null)
    {
        if (IsLocked(tl, incoming.TrackId)) return new(false, $"Track '{incoming.TrackId}' is locked — cannot Overwrite.");
        long prev = tl.TotalFrames;
        long s = incoming.TimelineInFrame, e = incoming.TimelineOutFrame;
        var updated = new List<VideoTimelineClip>();
        foreach (var c in tl.Clips)
        {
            if (!c.TrackId.Equals(incoming.TrackId, StringComparison.OrdinalIgnoreCase) || c.TimelineOutFrame <= s || c.TimelineInFrame >= e)
            {
                updated.Add(c);
                continue;
            }
            if (c.TimelineInFrame < s)
                updated.Add(c with { InstanceId = $"{c.InstanceId}_L", TimelineOutFrame = s, SourceOutFrame = c.SourceInFrame + (s - c.TimelineInFrame) });
            if (c.TimelineOutFrame > e)
                updated.Add(c with { InstanceId = $"{c.InstanceId}_R", TimelineInFrame = e, SourceInFrame = c.SourceInFrame + (e - c.TimelineInFrame) });
        }
        updated.Add(incoming);
        tl.Clips = updated;
        tl.RecomputeTotalFrames();
        var opId = operationId ?? $"overwrite-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "overwrite", incoming.InstanceId, $"Overwrote [{s}, {e}) on {incoming.TrackId}.", "{}");
        return new(true, $"Overwrote [{s}, {e}) with '{incoming.InstanceId}' without shifting downstream clips.", DurationDeltaFrames: tl.TotalFrames - prev, OperationId: opId);
    }

    public static VideoTimelineOpResult RippleTrimTail(VideoTimeline tl, string clipId, long deltaFrames, long sourceMaxFrames, string? operationId = null)
    {
        int idx = tl.Clips.FindIndex(c => c.InstanceId.Equals(clipId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return new(false, $"Clip '{clipId}' not found.");
        var c = tl.Clips[idx];
        if (c.Locked || IsLocked(tl, c.TrackId)) return new(false, $"Track '{c.TrackId}' is locked.");
        long newSourceOut = c.SourceOutFrame + deltaFrames;
        if (newSourceOut <= c.SourceInFrame) return new(false, "Cannot trim clip below 1 frame.");
        if (newSourceOut > sourceMaxFrames) return new(false, $"Insufficient source tail handle: need {deltaFrames}f, only {sourceMaxFrames - c.SourceOutFrame}f available.");

        long prev = tl.TotalFrames;
        long oldEnd = c.TimelineOutFrame;
        tl.Clips[idx] = c with { SourceOutFrame = newSourceOut, TimelineOutFrame = oldEnd + deltaFrames };
        for (int i = 0; i < tl.Clips.Count; i++)
        {
            if (i == idx) continue;
            var other = tl.Clips[i];
            if (other.TrackId.Equals(c.TrackId, StringComparison.OrdinalIgnoreCase) && other.TimelineInFrame >= oldEnd)
                tl.Clips[i] = other with { TimelineInFrame = other.TimelineInFrame + deltaFrames, TimelineOutFrame = other.TimelineOutFrame + deltaFrames };
        }
        tl.RecomputeTotalFrames();
        var opId = operationId ?? $"ripple-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "ripple_trim", clipId, $"Ripple trimmed {clipId} tail by {deltaFrames:+#;-#;0}f.", "{}");
        return new(true, $"Ripple trimmed '{clipId}' tail by {deltaFrames:+#;-#;0}f.", DurationDeltaFrames: tl.TotalFrames - prev, OperationId: opId);
    }

    public static VideoTimelineOpResult RollEdit(VideoTimeline tl, string leftClipId, string rightClipId, long deltaFrames, long leftSourceMax, long rightSourceMin = 0)
    {
        int li = tl.Clips.FindIndex(c => c.InstanceId.Equals(leftClipId, StringComparison.OrdinalIgnoreCase));
        int ri = tl.Clips.FindIndex(c => c.InstanceId.Equals(rightClipId, StringComparison.OrdinalIgnoreCase));
        if (li < 0 || ri < 0) return new(false, "Both adjoining clips are required for Roll edit.");
        var l = tl.Clips[li]; var r = tl.Clips[ri];
        if (l.Locked || r.Locked || IsLocked(tl, l.TrackId) || IsLocked(tl, r.TrackId)) return new(false, "Locked track prevents Roll edit.");
        if (l.TimelineOutFrame != r.TimelineInFrame) return new(false, "Clips are not adjoining.");

        long newCut = l.TimelineOutFrame + deltaFrames;
        long newLOut = l.SourceOutFrame + deltaFrames;
        long newRIn = r.SourceInFrame + deltaFrames;
        if (newCut <= l.TimelineInFrame || newCut >= r.TimelineOutFrame || newLOut > leftSourceMax || newRIn < rightSourceMin)
            return new(false, "Insufficient handle frames for requested Roll edit.");

        tl.Clips[li] = l with { TimelineOutFrame = newCut, SourceOutFrame = newLOut };
        tl.Clips[ri] = r with { TimelineInFrame = newCut, SourceInFrame = newRIn };
        tl.RecomputeTotalFrames();
        RecordRevision(tl, $"roll-{Guid.NewGuid().ToString("N")[..8]}", "roll_edit", $"{leftClipId}|{rightClipId}", $"Rolled cut by {deltaFrames:+#;-#;0}f.", "{}");
        return new(true, $"Rolled shared cut to frame {newCut} (combined duration unchanged).", DurationDeltaFrames: 0);
    }

    public static VideoTimelineOpResult SlipEdit(VideoTimeline tl, string clipId, long deltaSourceFrames, long sourceMin, long sourceMax)
    {
        int idx = tl.Clips.FindIndex(c => c.InstanceId.Equals(clipId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return new(false, $"Clip '{clipId}' not found.");
        var c = tl.Clips[idx];
        if (c.Locked || IsLocked(tl, c.TrackId)) return new(false, "Locked track prevents Slip edit.");
        long ns = c.SourceInFrame + deltaSourceFrames;
        long ne = c.SourceOutFrame + deltaSourceFrames;
        if (ns < sourceMin || ne > sourceMax) return new(false, "Insufficient source handles for requested Slip edit.");
        tl.Clips[idx] = c with { SourceInFrame = ns, SourceOutFrame = ne };
        RecordRevision(tl, $"slip-{Guid.NewGuid().ToString("N")[..8]}", "slip_edit", clipId, $"Slipped {clipId} source by {deltaSourceFrames:+#;-#;0}f.", "{}");
        return new(true, $"Slipped '{clipId}' to source [{ns}, {ne}) inside fixed timeline [{c.TimelineInFrame}, {c.TimelineOutFrame}).", DurationDeltaFrames: 0);
    }

    public static VideoTimelineOpResult SlideEdit(VideoTimeline tl, string leftId, string targetId, string rightId, long deltaFrames)
    {
        int li = tl.Clips.FindIndex(c => c.InstanceId.Equals(leftId, StringComparison.OrdinalIgnoreCase));
        int ti = tl.Clips.FindIndex(c => c.InstanceId.Equals(targetId, StringComparison.OrdinalIgnoreCase));
        int ri = tl.Clips.FindIndex(c => c.InstanceId.Equals(rightId, StringComparison.OrdinalIgnoreCase));
        if (li < 0 || ti < 0 || ri < 0) return new(false, "Left, target, and right clips required for Slide edit.");
        var l = tl.Clips[li]; var t = tl.Clips[ti]; var r = tl.Clips[ri];
        if (l.TimelineOutFrame + deltaFrames <= l.TimelineInFrame || r.TimelineInFrame + deltaFrames >= r.TimelineOutFrame)
            return new(false, "Slide would collapse a neighbor clip.");

        tl.Clips[li] = l with { TimelineOutFrame = l.TimelineOutFrame + deltaFrames, SourceOutFrame = l.SourceOutFrame + deltaFrames };
        tl.Clips[ti] = t with { TimelineInFrame = t.TimelineInFrame + deltaFrames, TimelineOutFrame = t.TimelineOutFrame + deltaFrames };
        tl.Clips[ri] = r with { TimelineInFrame = r.TimelineInFrame + deltaFrames, SourceInFrame = r.SourceInFrame + deltaFrames };
        RecordRevision(tl, $"slide-{Guid.NewGuid().ToString("N")[..8]}", "slide_edit", targetId, $"Slid {targetId} by {deltaFrames:+#;-#;0}f.", "{}");
        return new(true, $"Slid '{targetId}' to [{tl.Clips[ti].TimelineInFrame}, {tl.Clips[ti].TimelineOutFrame}) preserving source frames.", DurationDeltaFrames: 0);
    }

    public static (bool Ok, long AllowedFrames, string Reason) CheckTransitionHandles(
        long leftAvailableTailHandles, long rightAvailableHeadHandles, long requestedFrames)
    {
        long half = Math.Max(1, requestedFrames / 2);
        long usableHalf = Math.Min(half, Math.Min(Math.Max(0, leftAvailableTailHandles), Math.Max(0, rightAvailableHeadHandles)));
        if (usableHalf == 0)
            return (false, 0, "Missing handles for dissolve — keeping clean hard cut (no hidden freeze frame).");
        long allowed = usableHalf * 2;
        return allowed < requestedFrames
            ? (true, allowed, $"Shortened dissolve from {requestedFrames}f to {allowed}f to stay strictly within real source handles.")
            : (true, requestedFrames, $"Verified {requestedFrames}f handles for smooth dissolve.");
    }

    /// <summary>
    /// Godavari 30s follow-up: extends bridge [450,600) -> [450,650) ONLY if >=50 unused source tail frames exist,
    /// shortening adjacent reflection to [650,750), keeping absolute title track [600,750) and music unshifted!
    /// </summary>
    public static VideoTimelineOpResult ExtendClipIntoNeighborWithHandles(
        VideoTimeline tl, string clipId, long extraFrames, long sourceTotalFrames, string? nextClipId = null)
    {
        int ci = tl.Clips.FindIndex(c => c.InstanceId.Equals(clipId, StringComparison.OrdinalIgnoreCase) || (c.Label?.Contains(clipId, StringComparison.OrdinalIgnoreCase) ?? false));
        if (ci < 0) return new(false, $"Clip '{clipId}' not found.");
        var c = tl.Clips[ci];
        long unusedTail = Math.Max(0, sourceTotalFrames - c.SourceOutFrame);
        if (unusedTail < extraFrames)
            return new(false, $"Insufficient handles on '{clipId}': need {extraFrames}f, only {unusedTail}f unused tail frames available. Choose another angle or allow a shorter hold.");

        int ni = nextClipId is not null
            ? tl.Clips.FindIndex(x => x.InstanceId.Equals(nextClipId, StringComparison.OrdinalIgnoreCase) || (x.Label?.Contains(nextClipId, StringComparison.OrdinalIgnoreCase) ?? false))
            : tl.Clips.FindIndex(x => x.TrackId.Equals(c.TrackId, StringComparison.OrdinalIgnoreCase) && x.TimelineInFrame == c.TimelineOutFrame);
        if (ni < 0) return new(false, "Adjacent neighbor clip not found to absorb extension.");
        var n = tl.Clips[ni];
        if (n.DurationFrames <= extraFrames) return new(false, $"Neighbor '{n.InstanceId}' is too short to absorb +{extraFrames}f.");

        var prevTitles = tl.Titles.ToList();
        var prevAudio = tl.AudioTracks.ToList();
        tl.Clips[ci] = c with { TimelineOutFrame = c.TimelineOutFrame + extraFrames, SourceOutFrame = c.SourceOutFrame + extraFrames };
        tl.Clips[ni] = n with { TimelineInFrame = n.TimelineInFrame + extraFrames, SourceInFrame = n.SourceInFrame + extraFrames };
        tl.RecomputeTotalFrames();

        // Keep titles & music untouched at their exact absolute frame positions!
        tl.Titles = prevTitles;
        tl.AudioTracks = prevAudio;
        RecordRevision(tl, $"ext-{Guid.NewGuid().ToString("N")[..8]}", "extend_with_handles", clipId,
            $"Extended {clipId} by +{extraFrames}f into {n.InstanceId} (title & music untouched).", "{}");
        return new(true, $"Extended '{clipId}' to [{tl.Clips[ci].TimelineInFrame}, {tl.Clips[ci].TimelineOutFrame}) and shortened '{n.InstanceId}' to [{tl.Clips[ni].TimelineInFrame}, {tl.Clips[ni].TimelineOutFrame}); title & song unshifted.",
            DurationDeltaFrames: 0);
    }

    public static VideoTimelineOpResult SetMarker(VideoTimeline tl, long frame, VideoMarkerKind kind, string label = "")
    {
        var m = new VideoMarker($"mk-{Guid.NewGuid().ToString("N")[..6]}", Math.Max(0, frame), kind, label);
        tl.Markers.Add(m);
        return new(true, $"Marked {kind} at frame {frame} (non-destructive; nothing deleted).", DurationDeltaFrames: 0);
    }

    public static VideoTimelineOpResult AdjustLocalMusicGainDb(VideoTimeline tl, string trackId, long startFrame, long endFrame, double deltaDb)
    {
        tl.LocalGainEnvelopes.Add(new VideoLocalGainPoint(trackId, startFrame, endFrame, deltaDb));
        double factor = Math.Pow(10.0, deltaDb / 20.0);
        var idx = tl.AudioTracks.FindIndex(a => a.TrackId.Equals(trackId, StringComparison.OrdinalIgnoreCase) || a.Role == VideoAssetRole.Soundtrack);
        if (idx >= 0)
        {
            var t = tl.AudioTracks[idx];
            tl.AudioTracks[idx] = t with { Volume = Math.Clamp(t.Volume * factor, 0.0, 2.0) };
        }
        var opId = $"gain-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "local_gain_db", trackId, $"Adjusted local {trackId} gain by {deltaDb:0.#} dB (factor {factor:0.###}).", "{}");
        return new(true, $"Adjusted '{trackId}' local envelope by {deltaDb:0.#} dB (dialogue/master untouched).", AudioChanged: true, OperationId: opId);
    }

    public static VideoTimelineOpResult UpdateTitleColorOnly(VideoTimeline tl, string hexColor, string? operationId = null)
    {
        int idx = tl.Titles.FindLastIndex(t => t.Enabled);
        if (idx < 0) return new(false, "No active title layer to recolor.");
        var prevTitle = tl.Titles[idx];
        var undoJson = JsonSerializer.Serialize(new { kind = "title_color", overlayId = prevTitle.OverlayId, previousColorHex = prevTitle.ColorHex });
        tl.Titles[idx] = prevTitle with { ColorHex = hexColor };
        var opId = operationId ?? $"tcol-{Guid.NewGuid().ToString("N")[..8]}";
        RecordRevision(tl, opId, "title_color", prevTitle.OverlayId, $"Changed title '{prevTitle.Text}' fill {prevTitle.ColorHex} -> {hexColor}.", undoJson);
        return new(true, $"Changed ONLY title '{prevTitle.Text}' color to {hexColor} (cuts, voice, music untouched).", DurationDeltaFrames: 0, OperationId: opId);
    }

    /// <summary>
    /// Revision-diff selective undo: reverts ONLY the named change (e.g. gold title color)
    /// while preserving independent later or earlier edits (e.g. bridge extension)!
    /// </summary>
    public static VideoTimelineOpResult UndoSelectiveOperation(VideoTimeline tl, string actionOrTargetHint)
    {
        var hint = (actionOrTargetHint ?? "").Trim().ToLowerInvariant();
        int revIdx = tl.RevisionHistory.FindLastIndex(r =>
            hint == "last" ||
            r.Action.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
            r.Summary.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
            r.Target.Contains(hint, StringComparison.OrdinalIgnoreCase));
        if (revIdx < 0) return new(false, $"No revision matching '{actionOrTargetHint}' found to undo.");

        var entry = tl.RevisionHistory[revIdx];
        if (!string.IsNullOrWhiteSpace(entry.UndoPayloadJson) && entry.UndoPayloadJson.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(entry.UndoPayloadJson);
            var root = doc.RootElement;
            var kind = root.TryGetProperty("kind", out var kEl) ? kEl.GetString() : "";
            if (kind == "title_color" && root.TryGetProperty("overlayId", out var oidEl) && root.TryGetProperty("previousColorHex", out var colEl))
            {
                var oid = oidEl.GetString();
                var prevHex = colEl.GetString() ?? "#FFFFFF";
                int ti = tl.Titles.FindIndex(t => t.OverlayId == oid);
                if (ti >= 0) tl.Titles[ti] = tl.Titles[ti] with { ColorHex = prevHex };
                tl.RevisionHistory.RemoveAt(revIdx);
                tl.Revision++;
                return new(true, $"Undid ONLY '{entry.Summary}' (reverted title color to {prevHex}); all other edits preserved.");
            }
            if (kind == "split" && root.TryGetProperty("original", out var origEl))
            {
                var orig = origEl.Deserialize<VideoTimelineClip>();
                var leftId = root.GetProperty("leftId").GetString();
                var rightId = root.GetProperty("rightId").GetString();
                if (orig is not null)
                {
                    int li = tl.Clips.FindIndex(c => c.InstanceId == leftId);
                    tl.Clips.RemoveAll(c => c.InstanceId == leftId || c.InstanceId == rightId);
                    tl.Clips.Insert(li >= 0 ? li : tl.Clips.Count, orig);
                    tl.RecomputeTotalFrames();
                    tl.RevisionHistory.RemoveAt(revIdx);
                    tl.Revision++;
                    return new(true, $"Undid ONLY split on '{orig.InstanceId}'; color & independent edits preserved.");
                }
            }
        }
        return new(false, $"Revision '{entry.OperationId}' ({entry.Action}) cannot be selectively undone without reverting dependent edits.");
    }

    /// <summary>
    /// Executes the Master Prompt Section 05 JSON test fixture cleanly against a live VideoTimeline.
    /// </summary>
    public static (bool Ok, string Message, List<VideoTimelineOpResult> Results) ExecuteOperationSpecJson(VideoTimeline tl, string specJson)
    {
        var results = new List<VideoTimelineOpResult>();
        using var doc = JsonDocument.Parse(specJson);
        var root = doc.RootElement;
        if (root.TryGetProperty("expectedRevision", out var er) && er.GetInt32() != tl.Revision)
            return (false, $"Revision mismatch: expected {er.GetInt32()}, active timeline is {tl.Revision}.", results);

        if (!root.TryGetProperty("operations", out var ops))
            return (false, "Missing 'operations' array.", results);

        foreach (var op in ops.EnumerateArray())
        {
            var id = op.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var action = op.GetProperty("action").GetString()?.ToLowerInvariant() ?? "";
            var protectedList = op.TryGetProperty("protect", out var prEl)
                ? prEl.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToList()
                : [];

            if (action == "split")
            {
                var target = op.GetProperty("target");
                var clipName = target.GetProperty("clip").GetString() ?? "";
                long atFrame = op.GetProperty("atTimelineFrame").GetInt64();
                var r = SplitAtFrame(tl, clipName, atFrame, protectedList, id);
                results.Add(r);
                if (!r.Ok) return (false, r.Message, results);
            }
            else
            {
                return (false, $"Unsupported fixture operation '{action}'.", results);
            }
        }
        return (true, $"Executed {results.Count} verified timeline operation(s).", results);
    }

    private static void RecordRevision(VideoTimeline tl, string opId, string action, string target, string summary, string undoJson)
    {
        tl.Revision++;
        tl.AppliedOperationIds.Add(opId);
        tl.RevisionHistory.Add(new VideoRevisionEntry(opId, tl.Revision, action, target, summary, undoJson, DateTimeOffset.UtcNow));
    }
}
