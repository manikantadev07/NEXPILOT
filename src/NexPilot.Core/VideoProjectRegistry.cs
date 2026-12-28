using System.Text.Json;

namespace NexPilot.Core;

/// <summary>
/// Non-destructive versioned video project store & rational frame-accurate timeline editor.
/// Guarantees exact frame math (half-open [StartInclusive, EndExclusive) intervals),
/// preserves linked audio/captions on ripple edits, forbids black-frame padding for shortfalls,
/// and supports selective edits (e.g. remove zoom on photo 3 only, extend title with conflict check).
/// </summary>
public static class VideoProjectRegistry
{
    public const string StateFileName = "project_state.json";
    public const string TimelineFileName = "timeline.json";

    public static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "VideoProjects");

    public static string BriefsRoot => Path.Combine(ProjectsRoot, "_briefs");

    public static string SaveLongBrief(string jobId, string briefText, string? briefsRootOverride = null)
    {
        var root = briefsRootOverride ?? BriefsRoot;
        Directory.CreateDirectory(root);
        var safe = PhotoProjectRegistry.SanitizeSlug(jobId, "video-brief");
        var path = Path.Combine(root, $"{safe}.txt");
        File.WriteAllText(path, briefText ?? "");
        return path;
    }

    public static string? LoadLongBrief(string briefId, string? briefsRootOverride = null)
    {
        if (string.IsNullOrWhiteSpace(briefId)) return null;
        var safe = PhotoProjectRegistry.SanitizeSlug(briefId, "");
        if (string.IsNullOrWhiteSpace(safe)) return null;
        var path = Path.Combine(briefsRootOverride ?? BriefsRoot, $"{safe}.txt");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public static string CreateVersionedProjectDir(string slug, string? rootOverride = null)
    {
        var root = rootOverride ?? ProjectsRoot;
        Directory.CreateDirectory(root);
        var safe = PhotoProjectRegistry.SanitizeSlug(slug, "video-project");
        var dir = Path.Combine(root, $"{safe}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
        foreach (var sub in new[] { "sources", "revisions", "previews", "caches", "exports", "verification", "scripts" })
            Directory.CreateDirectory(Path.Combine(dir, sub));
        return dir;
    }

    public static VideoProjectState? LoadState(string projectDir)
    {
        var p = Path.Combine(projectDir, StateFileName);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<VideoProjectState>(File.ReadAllText(p), VideoPlanValidator.JsonOptions); }
        catch { return null; }
    }

    public static void SaveState(VideoProjectState state)
    {
        Directory.CreateDirectory(state.ProjectDir);
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        var statePath = Path.Combine(state.ProjectDir, StateFileName);
        var sTmp = statePath + ".tmp";
        File.WriteAllText(sTmp, JsonSerializer.Serialize(state, VideoPlanValidator.JsonOptions));
        File.Move(sTmp, statePath, overwrite: true);

        var tlPath = Path.Combine(state.ProjectDir, TimelineFileName);
        var tTmp = tlPath + ".tmp";
        File.WriteAllText(tTmp, JsonSerializer.Serialize(state.Timeline, VideoPlanValidator.JsonOptions));
        File.Move(tTmp, tlPath, overwrite: true);
    }

    public static string? FindLatestProjectDir(string? rootOverride = null)
    {
        var root = rootOverride ?? ProjectsRoot;
        if (!Directory.Exists(root)) return null;
        try
        {
            return Directory.EnumerateFiles(root, StateFileName, SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault()?.DirectoryName;
        }
        catch { return null; }
    }

    // ------------------- Exact Frame-Accurate Timeline Operations -------------------

    /// <summary>
    /// Keeps ONLY [keepStart, keepEnd) inside a single clip (e.g. 30fps [00:05, 00:12) => exactly 210 frames).
    /// </summary>
    public static VideoTimelineClip KeepInterval(VideoTimelineClip clip, long keepStartFrame, long keepEndFrame)
    {
        long s = Math.Clamp(keepStartFrame, clip.SourceInFrame, clip.SourceOutFrame);
        long e = Math.Clamp(keepEndFrame, s, clip.SourceOutFrame);
        long count = e - s;
        return clip with
        {
            SourceInFrame = s,
            SourceOutFrame = e,
            TimelineInFrame = 0,
            TimelineOutFrame = count
        };
    }

    /// <summary>
    /// Removes [removeStart, removeEnd) from a 20s (600f) clip with ripple edit => 390 frames (2 split clips joined tightly).
    /// Shifts subsequent clips & captions left cleanly!
    /// </summary>
    public static (List<VideoTimelineClip> Clips, List<VideoCaptionSpec> Captions, long RemovedFrames) RemoveIntervalWithRipple(
        VideoTimeline timeline, int targetClipIndex, long removeStartOffsetFrames, long removeEndOffsetFrames)
    {
        var ordered = timeline.Clips.OrderBy(c => c.TimelineInFrame).ToList();
        if (targetClipIndex < 0 || targetClipIndex >= ordered.Count)
            return (ordered, timeline.Captions, 0);

        var target = ordered[targetClipIndex];
        long s = Math.Clamp(removeStartOffsetFrames, 0, target.DurationFrames);
        long e = Math.Clamp(removeEndOffsetFrames, s, target.DurationFrames);
        long removed = e - s;
        if (removed == 0) return (ordered, timeline.Captions, 0);

        var absStart = target.TimelineInFrame + s;
        var absEnd = target.TimelineInFrame + e;
        var updated = new List<VideoTimelineClip>();

        for (int i = 0; i < ordered.Count; i++)
        {
            var c = ordered[i];
            if (i < targetClipIndex)
            {
                updated.Add(c);
            }
            else if (i == targetClipIndex)
            {
                // Left kept segment
                if (s > 0)
                {
                    updated.Add(c with
                    {
                        InstanceId = $"{c.InstanceId}_a",
                        SourceOutFrame = c.SourceInFrame + s,
                        TimelineOutFrame = c.TimelineInFrame + s
                    });
                }
                // Right kept segment (rippled left by removed frames!)
                long rightDur = c.DurationFrames - e;
                if (rightDur > 0)
                {
                    updated.Add(c with
                    {
                        InstanceId = s > 0 ? $"{c.InstanceId}_b" : c.InstanceId,
                        SourceInFrame = c.SourceInFrame + e,
                        TimelineInFrame = c.TimelineInFrame + s,
                        TimelineOutFrame = c.TimelineInFrame + s + rightDur
                    });
                }
            }
            else
            {
                updated.Add(c with
                {
                    TimelineInFrame = Math.Max(0, c.TimelineInFrame - removed),
                    TimelineOutFrame = Math.Max(0, c.TimelineOutFrame - removed)
                });
            }
        }

        // Resync captions cleanly across the ripple deletion!
        var caps = new List<VideoCaptionSpec>();
        foreach (var cap in timeline.Captions)
        {
            if (cap.EndFrame <= absStart)
                caps.Add(cap);
            else if (cap.StartFrame >= absEnd)
                caps.Add(cap with { StartFrame = cap.StartFrame - removed, EndFrame = cap.EndFrame - removed });
            else
            {
                // Clipped overlap: retain whichever portion survived outside [absStart, absEnd)
                long ns = cap.StartFrame < absStart ? cap.StartFrame : absStart;
                long ne = cap.EndFrame > absEnd ? cap.EndFrame - removed : absStart;
                if (ne > ns) caps.Add(cap with { StartFrame = ns, EndFrame = ne });
            }
        }

        return (updated, caps, removed);
    }

    /// <summary>
    /// Mutes the target clip or audio interval WITHOUT dropping a single video frame (600f stays 600f!).
    /// </summary>
    public static VideoTimeline MuteClipOnly(VideoTimeline timeline, int clipIndex)
    {
        var ordered = timeline.Clips.OrderBy(c => c.TimelineInFrame).ToList();
        if (clipIndex >= 0 && clipIndex < ordered.Count)
            ordered[clipIndex] = ordered[clipIndex] with { Muted = true };
        timeline.Clips = ordered;
        timeline.RecomputeTotalFrames();
        return timeline;
    }

    /// <summary>
    /// Selective follow-up: removes zoom ONLY on the Nth photo (1-based) keeping every other clip, cut, title & mix untouched!
    /// </summary>
    public static (bool Ok, string Message) RemoveZoomOnPhoto(VideoTimeline timeline, int photoNumber1Based)
    {
        var photos = timeline.Clips.Where(c => c.Kind == VideoClipKind.Photo).OrderBy(c => c.TimelineInFrame).ToList();
        if (photoNumber1Based < 1 || photoNumber1Based > photos.Count)
            return (false, $"Photo #{photoNumber1Based} was not found (timeline has {photos.Count} photo(s)).");

        var targetId = photos[photoNumber1Based - 1].InstanceId;
        int idx = timeline.Clips.FindIndex(c => c.InstanceId == targetId);
        timeline.Clips[idx] = timeline.Clips[idx] with { EnableZoom = false, ZoomFactor = 1.0 };
        return (true, $"Removed zoom ONLY on photo #{photoNumber1Based} ({targetId}); all other clips, cuts & audio unchanged.");
    }

    /// <summary>
    /// Extends the active title overlay by extraSeconds, refusing honestly if it would violate a protected exact sequence duration!
    /// </summary>
    public static (bool Ok, string Message) ExtendTitleOverlay(VideoTimeline timeline, double extraSeconds, bool exactSequenceDurationProtected, long protectedMaxFrames)
    {
        var title = timeline.Titles.LastOrDefault(t => t.Enabled);
        if (title is null) return (false, "No active title overlay exists on this timeline.");

        long addFrames = timeline.Fps.SecondsToFrames(extraSeconds);
        long proposedEnd = title.TimelineOutFrame + addFrames;
        if (exactSequenceDurationProtected && proposedEnd > protectedMaxFrames)
        {
            long room = Math.Max(0, protectedMaxFrames - title.TimelineOutFrame);
            return (false, $"Conflict: extending title '{title.Text}' by +{extraSeconds:0.##}s would push it to {timeline.Fps.FramesToSeconds(proposedEnd):0.##}s, exceeding the protected {timeline.Fps.FramesToSeconds(protectedMaxFrames):0.##}s runtime ({room} frames available before end). Shorten the earlier end or allow a longer sequence.");
        }

        int idx = timeline.Titles.FindIndex(t => t.OverlayId == title.OverlayId);
        timeline.Titles[idx] = title with { TimelineOutFrame = proposedEnd };
        return (true, $"Extended title '{title.Text}' by +{extraSeconds:0.##}s (now {timeline.Fps.FramesToSeconds(title.TimelineInFrame):0.##}s–{timeline.Fps.FramesToSeconds(proposedEnd):0.##}s).");
    }

    public static bool ShouldSkipDuplicateSpeech(VideoProjectState? state, string? dedupeKey, DateTimeOffset nowUtc, int windowSeconds = 3)
    {
        if (state is null || string.IsNullOrWhiteSpace(dedupeKey) || state.LastSpeechAtUtc is null)
            return false;
        return string.Equals(state.LastSpeechDedupeKey, dedupeKey, StringComparison.Ordinal) &&
               (nowUtc - state.LastSpeechAtUtc.Value).TotalSeconds < windowSeconds;
    }

    public static string FormatSrt(IReadOnlyList<VideoCaptionSpec> cues, RationalFps fps)
    {
        var lines = new List<string>();
        for (int i = 0; i < cues.Count; i++)
        {
            var c = cues[i];
            lines.Add((i + 1).ToString());
            lines.Add($"{FormatSrtTime(fps.FramesToSeconds(c.StartFrame))} --> {FormatSrtTime(fps.FramesToSeconds(c.EndFrame))}");
            lines.Add(c.Text);
            lines.Add("");
        }
        return string.Join("\n", lines);
    }

    private static string FormatSrtTime(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2},{ts.Milliseconds:D3}";
    }
}
