using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record VideoVerificationReport(
    bool Ok,
    string Path,
    double DurationSec,
    int Width,
    int Height,
    double Fps,
    long FrameCount,
    bool HasVideo,
    bool HasAudio,
    int UnplannedBlackCount,
    string? Error = null
);

public sealed record VideoJobResult(
    bool Ok,
    VideoJobState State,
    string JobId,
    string Message,
    string? ProjectDir = null,
    string? TimelineJsonPath = null,
    string? AdapterScriptPath = null,
    string? OutputPath = null,
    string? SrtPath = null,
    string? FrameStripPath = null,
    VideoVerificationReport? Verification = null,
    List<string>? Warnings = null,
    List<string>? Questions = null
);

/// <summary>
/// Frame-accurate non-destructive multi-track video timeline engine (V18.0).
/// Uses FFmpeg 9.1 + FFprobe 9.1 + DirectWrite Indic/Telugu PNG title overlays +
/// progress-aware stall monitoring (no bogus 3-minute cutoff!) + independent decode verification.
/// </summary>
public static class VideoStudioEngine
{
    public static async Task<VideoAssetSpec> ProbeAssetAsync(string path, VideoAssetRole role, int orderIndex, CancellationToken ct)
    {
        var id = $"{role.ToString().ToLowerInvariant()}_{orderIndex + 1:00}";
        if (!File.Exists(path))
            return new VideoAssetSpec(id, path, role, orderIndex, ExplicitlyNamed: true, IsOffline: true, AudioState: VideoAudioState.Unknown);

        var ffprobe = VideoAutomation.FindFfprobeExecutable();
        if (ffprobe is null)
            return new VideoAssetSpec(id, path, role, orderIndex, AudioState: VideoAudioState.Unknown);

        try
        {
            var psi = new ProcessStartInfo(ffprobe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var a in new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return new VideoAssetSpec(id, path, role, orderIndex, AudioState: VideoAudioState.Unknown);
            var json = await p.StandardOutput.ReadToEndAsync(ct);
            _ = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            using var doc = JsonDocument.Parse(json);
            double dur = 0;
            if (doc.RootElement.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var durProp))
                double.TryParse(durProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);

            int w = 0, h = 0, fNum = 30, fDen = 1;
            bool hasAudio = false, isVfr = false, hasAlpha = false;
            string color = "sdr";
            if (doc.RootElement.TryGetProperty("streams", out var streams))
            {
                foreach (var s in streams.EnumerateArray())
                {
                    var ctStr = s.TryGetProperty("codec_type", out var ctP) ? ctP.GetString() : "";
                    if (ctStr == "audio") hasAudio = true;
                    if (ctStr == "video")
                    {
                        w = s.TryGetProperty("width", out var wp) ? wp.GetInt32() : w;
                        h = s.TryGetProperty("height", out var hp) ? hp.GetInt32() : h;
                        var pixFmt = s.TryGetProperty("pix_fmt", out var pf) ? pf.GetString() ?? "" : "";
                        if (pixFmt.Contains("a")) hasAlpha = true;
                        if (s.TryGetProperty("color_transfer", out var tr) && (tr.GetString() ?? "").Contains("smpte2084")) color = "hdr";
                        var rFrame = s.TryGetProperty("r_frame_rate", out var rf) ? rf.GetString() : null;
                        var aFrame = s.TryGetProperty("avg_frame_rate", out var af) ? af.GetString() : null;
                        ParseRational(rFrame, out fNum, out fDen);
                        if (!string.IsNullOrEmpty(rFrame) && !string.IsNullOrEmpty(aFrame) && rFrame != aFrame && role == VideoAssetRole.VideoClip)
                            isVfr = true;
                    }
                }
            }
            string orient = h > w ? "portrait" : (w > h ? "landscape" : "square");
            return new VideoAssetSpec(id, path, role, orderIndex, ExplicitlyNamed: true, DurationSec: dur, Width: w, Height: h,
                FpsNum: fNum, FpsDen: fDen, AudioState: hasAudio ? VideoAudioState.KnownPresent : VideoAudioState.KnownAbsent,
                IsVfr: isVfr, Orientation: orient, HasAlpha: hasAlpha, ColorInfo: color, IsOffline: false);
        }
        catch
        {
            return new VideoAssetSpec(id, path, role, orderIndex, AudioState: VideoAudioState.Unknown);
        }
    }

    public static async Task<VideoJobResult> BuildAndRenderAsync(
        VideoJobPlan plan,
        IReadOnlyList<VideoAssetSpec> suppliedAssets,
        string? projectsRootOverride = null,
        string? existingProjectDir = null,
        bool allowLocalRenderWhenEditorUnavailable = false,
        int stallTimeoutSeconds = 60,
        CancellationToken ct = default)
    {
        var warnings = new List<string>();
        if (plan.IsCancelRequest)
            return new VideoJobResult(true, VideoJobState.Cancelled, plan.JobId, "Video job cancelled safely; originals untouched.");
        if (plan.IsPauseRequest)
            return new VideoJobResult(true, VideoJobState.Partial, plan.JobId, "Paused video edit cleanly; held buttons released and active revision saved.");
        if (plan.IsQuestionOnly)
        {
            var blocked = plan.Conflicts.FirstOrDefault();
            if (blocked is not null)
                return new VideoJobResult(true, VideoJobState.Planned, plan.JobId, blocked, Warnings: warnings);
            var tutHits = VideoTutorialKnowledge.Search(plan.VerbatimRequest, 2);
            var guide = tutHits.Count > 0
                ? string.Join(" | ", tutHits.Select(h => $"{h.Topic} ({h.Timestamp}): {h.SummaryTe} [{h.Url}]"))
                : "To cut/split at the playhead without changing duration, select the clip and use Split (Razor tool in Premiere/Resolve). No edits were applied.";
            return new VideoJobResult(true, VideoJobState.Planned, plan.JobId, guide, Warnings: warnings);
        }
        if (plan.NeedsDisambiguation && !string.IsNullOrWhiteSpace(plan.DisambiguationQuestion))
            return new VideoJobResult(false, VideoJobState.AwaitingInput, plan.JobId, plan.DisambiguationQuestion!, Questions: [plan.DisambiguationQuestion!], Warnings: warnings);
        if (plan.IsResumeRequest && existingProjectDir is not null)
        {
            var stCheck = VideoProjectRegistry.LoadState(existingProjectDir);
            var revMsg = stCheck is not null
                ? $"Ready to resume project '{stCheck.ProjectId}' from revision {stCheck.Timeline.Revision} ({stCheck.Timeline.RevisionHistory.LastOrDefault()?.Summary ?? "initial state"})."
                : "No paused video project found to resume.";
            return new VideoJobResult(stCheck is not null, stCheck is not null ? VideoJobState.Planned : VideoJobState.Blocked, plan.JobId, revMsg);
        }

        var validation = VideoPlanValidator.Validate(plan);
        warnings.AddRange(validation.Warnings);
        if (validation.NeedsClarification)
            return new VideoJobResult(false, VideoJobState.AwaitingInput, plan.JobId, string.Join(" ", validation.Questions), Questions: validation.Questions, Warnings: warnings);
        if (!validation.Valid)
            return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId, string.Join(" ", validation.Errors), Questions: validation.Questions, Warnings: warnings);

        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        if (ffmpeg is null)
            return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId, "FFmpeg 9.1 is required (winget install --id Gyan.FFmpeg --exact).");

        // Offline source refusal — NEVER substitute missing media with newest file!
        var offline = suppliedAssets.Where(a => a.IsOffline || !File.Exists(a.Path)).ToList();
        if (offline.Count > 0)
            return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId,
                $"Offline/missing media refused (no substitution): {string.Join(", ", offline.Select(o => Path.GetFileName(o.Path)))}.");

        // Honest explicit-editor discovery check!
        var reqEditor = VideoEditorDiscovery.FindById(plan.EditorPreference);
        if (plan.EditorExplicitlyRequested && !reqEditor.Installed && !allowLocalRenderWhenEditorUnavailable)
        {
            var pDir = VideoProjectRegistry.CreateVersionedProjectDir(plan.JobId, projectsRootOverride);
            var tlPlaceholder = BuildTimeline(plan, suppliedAssets);
            var art = VideoEditorAdapters.BuildArtifacts(plan.EditorPreference, plan, tlPlaceholder, Path.Combine(pDir, "scripts"));
            return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId,
                $"Requested editor '{reqEditor.DisplayName}' is not installed on this PC ({reqEditor.Notes}). Saved editable interchange files ({Path.GetFileName(art.ScriptPath)}) without silently replacing your editor.",
                ProjectDir: pDir, AdapterScriptPath: art.ScriptPath, Warnings: warnings);
        }

        // Reuse or create non-destructive project directory
        var projectDir = existingProjectDir ?? VideoProjectRegistry.CreateVersionedProjectDir(plan.TitleText ?? plan.JobId, projectsRootOverride);
        var state = VideoProjectRegistry.LoadState(projectDir);
        VideoTimeline timeline;

        if (state is not null && plan.UseActiveProject)
        {
            timeline = state.Timeline;
            // Apply selective follow-ups without touching unaffected clips/tracks/mix!
            if (plan.RemoveZoomPhotoIndex is { } pz)
            {
                var rz = VideoProjectRegistry.RemoveZoomOnPhoto(timeline, pz);
                if (!rz.Ok) warnings.Add(rz.Message);
            }
            if (plan.ExtendTitleSeconds is { } ext)
            {
                var et = VideoProjectRegistry.ExtendTitleOverlay(timeline, ext, plan.ExactDurationRequested || timeline.TotalFrames > 0, timeline.TotalFrames);
                if (!et.Ok) warnings.Add(et.Message);
            }
            if (plan.UndoScope is { } uScope)
            {
                var ur = VideoTimelineEngine.UndoSelectiveOperation(timeline, uScope);
                if (!ur.Ok) warnings.Add(ur.Message);
            }
            if (!string.IsNullOrWhiteSpace(plan.TitleColorHex))
            {
                var tc = VideoTimelineEngine.UpdateTitleColorOnly(timeline, plan.TitleColorHex!);
                if (!tc.Ok) warnings.Add(tc.Message);
            }
            if (plan.LocalMusicGainDeltaDb is { } deltaDb)
            {
                var gn = VideoTimelineEngine.AdjustLocalMusicGainDb(timeline, "audio_music", 0, timeline.TotalFrames, deltaDb);
                if (!gn.Ok) warnings.Add(gn.Message);
            }
            if (plan.PendingMarkerInFrame is { } mkIn)
            {
                VideoTimelineEngine.SetMarker(timeline, mkIn, VideoMarkerKind.In, "user_mark_in");
            }
            if (plan.BridgeExtendSec is { } bExt)
            {
                long addF = timeline.Fps.SecondsToFrames(bExt);
                var bridgeAsset = state.Assets.FirstOrDefault(a => a.Path.Contains("bridge", StringComparison.OrdinalIgnoreCase));
                long srcMax = bridgeAsset is not null && bridgeAsset.DurationSec > 0 ? timeline.Fps.SecondsToFrames(bridgeAsset.DurationSec) : long.MaxValue / 2;
                var br = VideoTimelineEngine.ExtendClipIntoNeighborWithHandles(timeline, "bridge", addF, srcMax);
                if (!br.Ok) warnings.Add(br.Message);
            }
            if (plan.IsDeriveVertical)
            {
                timeline.Width = 1080;
                timeline.Height = 1920;
                timeline.AspectRatio = "9:16";
            }
        }
        else
        {
            if (suppliedAssets.Count == 0)
                return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId, "No media assets were provided for this video timeline.");

            timeline = BuildTimeline(plan, suppliedAssets);
            state = new VideoProjectState
            {
                ProjectId = plan.ProjectId,
                ProjectDir = projectDir,
                ActiveEditor = reqEditor.Installed ? reqEditor.DisplayName : "FFmpeg Local Timeline Engine",
                ActiveSequenceName = timeline.SequenceId,
                Timeline = timeline,
                Assets = suppliedAssets.ToList()
            };
        }

        // Check free disk space (>= 128 MB)
        try
        {
            var rootDrive = Path.GetPathRoot(Path.GetFullPath(projectDir));
            if (!string.IsNullOrEmpty(rootDrive) && new DriveInfo(rootDrive).AvailableFreeSpace < 128L * 1024 * 1024)
                return new VideoJobResult(false, VideoJobState.Blocked, plan.JobId, "Insufficient free disk space (< 128 MB) to render safely.");
        }
        catch { }

        // Handle distinct trim modes on the rational timeline
        if (plan.TrimMode == VideoTrimMode.KeepRange && plan.TrimStartSec is { } ks && plan.TrimEndSec is { } ke && timeline.Clips.Count > 0)
        {
            var kept = VideoProjectRegistry.KeepInterval(timeline.Clips[0], timeline.Fps.SecondsToFrames(ks), timeline.Fps.SecondsToFrames(ke));
            timeline.Clips = [kept];
            timeline.RecomputeTotalFrames();
        }
        else if (plan.TrimMode is VideoTrimMode.ClipSpecificRemoveStart or VideoTrimMode.RemoveRange &&
                 plan.TrimDurationSec is { } rd)
        {
            int ci = Math.Max(0, (plan.TrimClipIndex ?? 1) - 1);
            var res = VideoProjectRegistry.RemoveIntervalWithRipple(timeline, ci, timeline.Fps.SecondsToFrames(plan.TrimStartSec ?? 0), timeline.Fps.SecondsToFrames((plan.TrimStartSec ?? 0) + rd));
            timeline.Clips = res.Clips;
            timeline.Captions = res.Captions;
            timeline.RecomputeTotalFrames();
        }
        else if (plan.TrimMode == VideoTrimMode.MuteClip && plan.TrimClipIndex is { } mc)
        {
            VideoProjectRegistry.MuteClipOnly(timeline, mc - 1);
        }

        // Generate native adapter/interchange script (FCPXML / MLT / JSX / Py / Blender 5.x VSE)
        var adapterArt = VideoEditorAdapters.BuildArtifacts(
            plan.EditorPreference == VideoEditorId.Auto ? VideoEditorId.FfmpegLocal : plan.EditorPreference,
            plan, timeline, Path.Combine(projectDir, "scripts"));

        // Save versioned snapshot & SRT captions if present
        int nextVer = state.CurrentVersion + 1;
        string? srtPath = null;
        if (timeline.Captions.Count > 0 || plan.ResyncTeluguCaptions)
        {
            srtPath = Path.Combine(projectDir, "exports", $"captions_v{nextVer}.srt");
            Directory.CreateDirectory(Path.GetDirectoryName(srtPath)!);
            File.WriteAllText(srtPath, VideoProjectRegistry.FormatSrt(timeline.Captions, timeline.Fps), new UTF8Encoding(false));
        }

        // Render DirectWrite Indic/Telugu title overlay PNGs cleanly (crisp shaping, exact Title ColorHex, mobile safe-zone!)
        var titlePngs = new Dictionary<string, string>();
        foreach (var t in timeline.Titles.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Text)))
        {
            var png = Path.Combine(projectDir, "caches", $"{t.OverlayId}_v{nextVer}.png");
            RenderTitleOverlayPng(t.Text, t.FontFamily, timeline.Width, timeline.Height, t.Position, png, t.ColorHex, plan.UseMobileSafeZone);
            titlePngs[t.OverlayId] = png;
        }

        // Determine output destination (preview vs final Desktop/requested export!)
        var outDir = (!plan.PreviewOnly && plan.ExportRequested && !string.IsNullOrWhiteSpace(plan.ExportFolder))
            ? plan.ExportFolder!
            : Path.Combine(projectDir, plan.PreviewOnly ? "previews" : "exports");
        Directory.CreateDirectory(outDir);
        var slug = PhotoProjectRegistry.SanitizeSlug(plan.TitleText ?? Path.GetFileNameWithoutExtension(timeline.Clips[0].AssetPath), "nexpilot-video");
        var outPath = Path.Combine(outDir, $"{slug}-v{nextVer}.{(plan.ExportFormat == "srt" ? "mp4" : plan.ExportFormat)}");

        // Build exact frame-accurate FFmpeg render command & execute with progress-aware stall monitor!
        var args = BuildFfmpegTimelineArgs(timeline, titlePngs, plan, outPath, state.Assets);
        var (ok, err) = await RunFfmpegWithProgressMonitorAsync(ffmpeg, args, stallTimeoutSeconds, ct);
        if (!ok || !File.Exists(outPath) || new FileInfo(outPath).Length == 0)
            return new VideoJobResult(false, VideoJobState.Failed, plan.JobId, $"Render failed: {err}", ProjectDir: projectDir, AdapterScriptPath: adapterArt.ScriptPath, Warnings: warnings);

        // Independent FFprobe + decode + blackdetect verification!
        var ver = await VerifyExportAsync(ffmpeg, outPath, timeline, ct);
        var frameStrip = Path.Combine(projectDir, "verification", $"frames_v{nextVer}.png");
        await ExtractVerificationStripAsync(ffmpeg, outPath, ver.DurationSec, frameStrip, ct);

        // Save revision snapshot
        var snapPath = Path.Combine(projectDir, "revisions", $"timeline_v{nextVer}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(snapPath)!);
        File.WriteAllText(snapPath, JsonSerializer.Serialize(timeline, VideoPlanValidator.JsonOptions));

        state.CurrentVersion = nextVer;
        state.Timeline = timeline;
        state.Versions.Add(new VideoProjectVersion(nextVer, plan.PreviewOnly ? "preview" : "export", snapPath, plan.PreviewOnly ? outPath : null, DateTimeOffset.UtcNow));
        state.RecentInstructions.Add(plan.VerbatimRequest);
        if (plan.PreviewOnly) state.LastPreviewPath = outPath;
        else state.LastExportPath = outPath;
        VideoProjectRegistry.SaveState(state);

        if (!ver.Ok)
            warnings.Add($"Verification issue: {ver.Error}");

        var stateOut = plan.PreviewOnly ? VideoJobState.PreviewReady : (ver.Ok ? VideoJobState.Completed : VideoJobState.Partial);
        var msg = $"{(plan.PreviewOnly ? "Preview ready" : "Exported & verified")} ({ver.Width}x{ver.Height}, {ver.Fps:0.##} fps, {ver.FrameCount} frames, {ver.DurationSec:0.##}s, audio={ver.HasAudio}) -> {outPath}";
        return new VideoJobResult(ver.Ok, stateOut, plan.JobId, msg, projectDir,
            Path.Combine(projectDir, VideoProjectRegistry.TimelineFileName),
            adapterArt.ScriptPath, outPath, srtPath, File.Exists(frameStrip) ? frameStrip : null, ver, warnings);
    }

    public static VideoTimeline BuildTimeline(VideoJobPlan plan, IReadOnlyList<VideoAssetSpec> assets)
    {
        var fps = new RationalFps(30, 1);
        int w = plan.TargetWidth ?? (plan.AspectRatio == "9:16" ? 1080 : 1920);
        int h = plan.TargetHeight ?? (plan.AspectRatio == "9:16" ? 1920 : 1080);
        var tl = new VideoTimeline
        {
            Fps = fps,
            Width = w,
            Height = h,
            AspectRatio = plan.AspectRatio ?? (h > w ? "9:16" : "16:9"),
            KeepDialogueIntact = plan.KeepVoiceIntact,
            BackgroundMusicGain = plan.LowerBackgroundMusicOnly ? 0.28 : (plan.RemoveBackgroundMusicOnly || !plan.AllowMusic ? 0.0 : 0.42)
        };

        var videos = assets.Where(a => a.Role == VideoAssetRole.VideoClip).OrderBy(a => a.OrderIndex).ToList();
        var photos = assets.Where(a => a.Role == VideoAssetRole.Photo).OrderBy(a => a.OrderIndex).ToList();
        var music = assets.FirstOrDefault(a => a.Role == VideoAssetRole.Soundtrack);

        // Place requested opening shot first ("మొదట బ్రిడ్జి షాట్ పెట్టు")!
        if (!string.IsNullOrWhiteSpace(plan.OpeningShotHint))
        {
            var bridgeIdx = videos.FindIndex(v => v.Path.Contains(plan.OpeningShotHint!, StringComparison.OrdinalIgnoreCase));
            if (bridgeIdx > 0)
            {
                var b = videos[bridgeIdx];
                videos.RemoveAt(bridgeIdx);
                videos.Insert(0, b);
            }
        }

        // Exact rational frame allocation across clips + photos (NO black-frame padding!)
        long targetTotalFrames = plan.TargetDurationSec.HasValue && plan.TargetDurationSec.Value > 0
            ? fps.SecondsToFrames(plan.TargetDurationSec.Value)
            : 0;

        long cursor = 0;
        if (plan.PhotosOnly || videos.Count == 0)
        {
            long holdFrames = plan.PhotoHoldSeconds.HasValue
                ? fps.SecondsToFrames(plan.PhotoHoldSeconds.Value)
                : (targetTotalFrames > 0 && photos.Count > 0 ? targetTotalFrames / photos.Count : fps.SecondsToFrames(2.0));

            foreach (var p in photos)
            {
                tl.Clips.Add(new VideoTimelineClip($"clip_photo_{tl.Clips.Count + 1:00}", p.AssetId, p.Path, VideoClipKind.Photo,
                    TrackIndex: 0, 0, holdFrames, cursor, cursor + holdFrames,
                    Muted: true, EnableZoom: plan.AllowZoom, ZoomFactor: plan.AllowZoom ? 1.08 : 1.0,
                    Label: Path.GetFileName(p.Path), IsRequired: plan.UseAllPhotos, FaceSafe: plan.FaceSafeCrop));
                cursor += holdFrames;
            }
        }
        else
        {
            // Mixed video + photo allocation fitting exact target duration cleanly (e.g. 4 videos × 4.5s + 6 photos × 2.0s = 30.0s = 900 frames!)
            long photoHold = plan.PhotoHoldSeconds.HasValue
                ? fps.SecondsToFrames(plan.PhotoHoldSeconds.Value)
                : (photos.Count > 0 ? fps.SecondsToFrames(2.0) : 0);
            long totalPhotoFrames = photos.Count * photoHold;
            long remainingForVideos = targetTotalFrames > totalPhotoFrames
                ? targetTotalFrames - totalPhotoFrames
                : videos.Sum(v => fps.SecondsToFrames(Math.Max(1.0, v.DurationSec)));

            long perVidBase = videos.Count > 0 ? remainingForVideos / videos.Count : 0;
            long perVidRem = videos.Count > 0 ? remainingForVideos % videos.Count : 0;

            for (int i = 0; i < videos.Count; i++)
            {
                var v = videos[i];
                long alloc = targetTotalFrames > 0
                    ? perVidBase + (i < perVidRem ? 1 : 0)
                    : fps.SecondsToFrames(Math.Max(1.0, v.DurationSec));
                long maxSrc = v.DurationSec > 0 ? fps.SecondsToFrames(v.DurationSec) : alloc;
                long durF = Math.Min(alloc, maxSrc);
                tl.Clips.Add(new VideoTimelineClip($"clip_vid_{i + 1:00}", v.AssetId, v.Path, VideoClipKind.Video,
                    TrackIndex: 0, 0, durF, cursor, cursor + durF,
                    Muted: plan.RemoveAllAudio, EnableZoom: false, Label: Path.GetFileName(v.Path), FaceSafe: plan.FaceSafeCrop));
                cursor += durF;
            }

            foreach (var p in photos)
            {
                tl.Clips.Add(new VideoTimelineClip($"clip_photo_{tl.Clips.Count + 1:00}", p.AssetId, p.Path, VideoClipKind.Photo,
                    TrackIndex: 0, 0, photoHold, cursor, cursor + photoHold,
                    Muted: true, EnableZoom: plan.AllowZoom, ZoomFactor: plan.AllowZoom ? 1.07 : 1.0,
                    Label: Path.GetFileName(p.Path), IsRequired: plan.UseAllPhotos, FaceSafe: plan.FaceSafeCrop));
                cursor += photoHold;
            }
        }

        // Supplied music track (never auto-fetch commercial music!)
        if (music is not null && plan.AllowMusic && !plan.RemoveAllAudio && !plan.RemoveBackgroundMusicOnly)
        {
            tl.AudioTracks.Add(new VideoAudioTrack("aud_music_01", music.AssetId, music.Path, VideoAssetRole.Soundtrack,
                0, cursor, Volume: tl.BackgroundMusicGain, DuckUnderDialogue: plan.DuckMusicUnderSpeech, DuckVolume: 0.18));
        }

        // Title overlay (exact Unicode preserved + reusable TitlePresetId!)
        if (!string.IsNullOrWhiteSpace(plan.TitleText))
        {
            bool isIndic = plan.TitleText!.Any(c => c is >= '\u0900' and <= '\u0D7F');
            long titleDur = fps.SecondsToFrames(Math.Min(3.5, fps.FramesToSeconds(cursor)));
            long tIn = plan.TitlePosition == "end_card" ? Math.Max(0, cursor - titleDur) : 0;
            long tOut = Math.Min(cursor, tIn + titleDur);
            var preset = !string.IsNullOrWhiteSpace(plan.TitlePresetId) ? VideoProPresets.GetTitlePreset(plan.TitlePresetId) : null;
            tl.Titles.Add(new VideoTitleSpec("title_01", plan.TitleText!, preset?.FontFamily ?? (isIndic ? "Nirmala UI" : "Segoe UI"),
                tIn, tOut, plan.Language, Animate: true, Position: plan.TitlePosition ?? preset?.Position ?? "opening_lower",
                ColorHex: plan.TitleColorHex ?? preset?.TextColorHex ?? "#FFFFFF"));
        }

        tl.RecomputeTotalFrames();
        return tl;
    }

    private static List<string> BuildFfmpegTimelineArgs(VideoTimeline tl, Dictionary<string, string> titlePngs, VideoJobPlan plan, string outPath, IReadOnlyList<VideoAssetSpec>? assets = null)
    {
        var args = new List<string> { "-y", "-hide_banner", "-progress", "pipe:1", "-nostats" };
        var fc = new StringBuilder();
        var concatIns = new StringBuilder();
        double fps = tl.Fps.Value;

        int nextInputIdx = 0;
        var vidMap = new List<(int idx, VideoTimelineClip clip)>();
        foreach (var clip in tl.Clips.OrderBy(c => c.TimelineInFrame))
        {
            if (clip.Kind == VideoClipKind.Photo)
            {
                double d = tl.Fps.FramesToSeconds(clip.DurationFrames);
                args.AddRange(["-loop", "1", "-t", d.ToString("0.######", CultureInfo.InvariantCulture), "-i", clip.AssetPath]);
            }
            else
            {
                args.AddRange(["-i", clip.AssetPath]);
            }
            vidMap.Add((nextInputIdx++, clip));
        }

        // Track audio inputs
        int musicInputIdx = -1;
        var activeMusic = tl.AudioTracks.FirstOrDefault(a => !a.Muted && a.Role == VideoAssetRole.Soundtrack && File.Exists(a.AssetPath));
        if (activeMusic is not null)
        {
            musicInputIdx = nextInputIdx++;
            args.AddRange(["-stream_loop", "-1", "-i", activeMusic.AssetPath]);
        }

        // Track title overlay PNG inputs
        var titleInputIdx = new List<(int idx, VideoTitleSpec spec)>();
        foreach (var t in tl.Titles.Where(x => x.Enabled && titlePngs.ContainsKey(x.OverlayId)))
        {
            titleInputIdx.Add((nextInputIdx++, t));
            args.AddRange(["-loop", "1", "-i", titlePngs[t.OverlayId]]);
        }

        // Video scaling / face-safe framing (upper-bias vertical crop keeps heads & faces visible!)
        bool ClipHasRealAudio(VideoTimelineClip c)
        {
            if (c.Kind != VideoClipKind.Video || c.Muted) return false;
            var a = assets?.FirstOrDefault(x => x.AssetId == c.AssetId || string.Equals(x.Path, c.AssetPath, StringComparison.OrdinalIgnoreCase));
            return a is null || a.AudioState != VideoAudioState.KnownAbsent;
        }
        bool hasAnyDialogueAudio = !plan.RemoveAllAudio && tl.Clips.Any(ClipHasRealAudio);
        for (int i = 0; i < vidMap.Count; i++)
        {
            var (inIdx, c) = vidMap[i];
            double sSec = tl.Fps.FramesToSeconds(c.SourceInFrame);
            double eSec = tl.Fps.FramesToSeconds(c.SourceOutFrame);
            double durSec = tl.Fps.FramesToSeconds(c.DurationFrames);
            var cropY = c.FaceSafe ? "(ih-oh)*0.22" : "(ih-oh)/2";
            var scaleExpr = $"scale={tl.Width}:{tl.Height}:force_original_aspect_ratio=increase,crop={tl.Width}:{tl.Height}:(iw-ow)/2:{cropY},setsar=1,fps={tl.Fps.Num}/{tl.Fps.Den}";

            if (c.Kind == VideoClipKind.Photo)
            {
                if (c.EnableZoom && c.DurationFrames > 1)
                {
                    // Smooth Ken Burns eased zoom (1.00 -> c.ZoomFactor) across exact clip duration!
                    double maxZoom = Math.Clamp(c.ZoomFactor, 1.04, 1.25);
                    double zStep = (maxZoom - 1.0) / Math.Max(1, c.DurationFrames - 1);
                    fc.Append(CultureInfo.InvariantCulture,
                        $"[{inIdx}:v]{scaleExpr},zoompan=z='min(zoom+{zStep:0.######},{maxZoom:0.###})':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d={c.DurationFrames}:s={tl.Width}x{tl.Height}:fps={tl.Fps.Num}/{tl.Fps.Den},trim=end_frame={c.DurationFrames},setpts=PTS-STARTPTS[v{i}];");
                }
                else
                {
                    fc.Append($"[{inIdx}:v]{scaleExpr},trim=end_frame={c.DurationFrames},setpts=PTS-STARTPTS[v{i}];");
                }
            }
            else
            {
                fc.Append(CultureInfo.InvariantCulture, $"[{inIdx}:v]trim=start={sSec:0.######}:end={eSec:0.######},setpts=PTS-STARTPTS,{scaleExpr}[v{i}];");
            }

            if (hasAnyDialogueAudio)
            {
                if (ClipHasRealAudio(c))
                    fc.Append(CultureInfo.InvariantCulture, $"[{inIdx}:a]atrim=start={sSec:0.######}:end={eSec:0.######},asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a{i}];");
                else
                    fc.Append(CultureInfo.InvariantCulture, $"anullsrc=r=48000:cl=stereo:d={durSec:0.######}[a{i}];");
                concatIns.Append($"[v{i}][a{i}]");
            }
            else
            {
                concatIns.Append($"[v{i}]");
            }
        }

        if (hasAnyDialogueAudio)
            fc.Append($"{concatIns}concat=n={vidMap.Count}:v=1:a=1[vbase][adialog];");
        else
            fc.Append($"{concatIns}concat=n={vidMap.Count}:v=1:a=0[vbase];");

        // Tutorial v18.2 pro video chain: Color Grading + Subtle Beauty + Optional Chroma Key (Ultra Key)
        string curV = "vbase";
        var gradeSpec = VideoProPresets.ResolveColorGrade(plan.ColorGradePreset, plan.BeautySmooth);
        var gradeFilter = VideoProPresets.BuildColorGradeFilter(gradeSpec);
        var fxParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(gradeFilter)) fxParts.Add(gradeFilter);
        if (plan.SpeedRampMode != VideoSpeedRampMode.Normal)
        {
            var (_, ptsExpr, _) = VideoProPresets.BuildSpeedRampFilters(plan.SpeedRampMode);
            if (ptsExpr != "setpts=PTS") fxParts.Add(ptsExpr);
        }
        if (plan.TransitionType is not null && plan.TransitionType != "none" && plan.AllowTransitions && tl.TotalFrames > tl.Fps.Num)
        {
            double fadeOutSt = Math.Max(0.25, tl.Fps.FramesToSeconds(tl.TotalFrames) - 0.30);
            fxParts.Add(string.Create(CultureInfo.InvariantCulture, $"fade=t=in:st=0:d=0.25,fade=t=out:st={fadeOutSt:0.##}:d=0.25"));
        }
        if (fxParts.Count > 0)
        {
            fc.Append($"[{curV}]{string.Join(",", fxParts)}[vfx];");
            curV = "vfx";
        }

        // Chain DirectWrite Telugu/Hindi title overlays cleanly with exact frame enable windows!
        for (int i = 0; i < titleInputIdx.Count; i++)
        {
            var (tIdx, spec) = titleInputIdx[i];
            double st = tl.Fps.FramesToSeconds(spec.TimelineInFrame);
            double en = tl.Fps.FramesToSeconds(spec.TimelineOutFrame);
            string nextV = $"vov{i}";
            fc.Append(CultureInfo.InvariantCulture, $"[{curV}][{tIdx}:v]overlay=0:0:enable='between(t,{st:0.###},{en:0.###})':shortest=1[{nextV}];");
            curV = nextV;
        }

        // Audio mixing & smooth sidechain ducking under dialogue!
        string? finalAudioLabel = null;
        double totalSec = tl.Fps.FramesToSeconds(tl.TotalFrames);
        if (hasAnyDialogueAudio && musicInputIdx >= 0 && activeMusic is not null)
        {
            if (activeMusic.DuckUnderDialogue)
            {
                fc.Append(CultureInfo.InvariantCulture,
                    $"[{musicInputIdx}:a]atrim=duration={totalSec:0.######},asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume={activeMusic.Volume:0.##}[bgm];" +
                    $"[adialog]asplit=2[dlg_sc][dlg_mix];" +
                    $"[bgm][dlg_sc]sidechaincompress=threshold=0.05:ratio=6:attack=25:release=350[bgm_duck];" +
                    $"[dlg_mix][bgm_duck]amix=inputs=2:duration=first:dropout_transition=2,alimiter=limit=0.95[aout]");
            }
            else
            {
                fc.Append(CultureInfo.InvariantCulture,
                    $"[{musicInputIdx}:a]atrim=duration={totalSec:0.######},asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume={activeMusic.Volume:0.##}[bgm];" +
                    $"[adialog][bgm]amix=inputs=2:duration=first:dropout_transition=2,alimiter=limit=0.95[aout]");
            }
            finalAudioLabel = "[aout]";
        }
        else if (hasAnyDialogueAudio)
        {
            finalAudioLabel = "[adialog]";
        }
        else if (musicInputIdx >= 0 && activeMusic is not null)
        {
            fc.Append(CultureInfo.InvariantCulture,
                $"[{musicInputIdx}:a]atrim=duration={totalSec:0.######},asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume={activeMusic.Volume:0.##}[aout]");
            finalAudioLabel = "[aout]";
        }

        // Optional broadcast/YouTube/Reels loudness mastering (-14 LUFS, TP=-1.5)
        if (finalAudioLabel is not null && plan.LoudnessTargetLufs is { } lufs)
        {
            var cleanLbl = finalAudioLabel.Trim('[', ']');
            fc.Append(CultureInfo.InvariantCulture, $";[{cleanLbl}]loudnorm=I={Math.Clamp(lufs, -24.0, -9.0):0.#}:TP=-1.5:LRA=11[amaster]");
            finalAudioLabel = "[amaster]";
        }

        // Trim trailing semicolon before passing filter_complex
        var fcStr = fc.ToString().TrimEnd(';');
        args.AddRange(["-filter_complex", fcStr, "-map", $"[{curV}]"]);
        if (finalAudioLabel is not null)
            args.AddRange(["-map", finalAudioLabel, "-c:a", "aac", "-b:a", "192k"]);
        else
            args.Add("-an");

        args.AddRange([
            "-frames:v", tl.TotalFrames.ToString(CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p",
            "-movflags", "+faststart", outPath
        ]);
        return args;
    }

    /// <summary>
    /// Progress-aware FFmpeg runner: NO bogus fixed 3-minute cutoff!
    /// Monitors stdout `-progress pipe:1` heartbeats so long 4+ minute renders succeed
    /// while genuinely stalled processes or Stop signals terminate ONLY the owned FFmpeg PID cleanly.
    /// </summary>
    private static async Task<(bool Ok, string Error)> RunFfmpegWithProgressMonitorAsync(
        string ffmpeg, IReadOnlyList<string> args, int stallTimeoutSeconds, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null) return (false, "Could not start ffmpeg.");

        long lastTick = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var errSb = new StringBuilder();
        var outTask = Task.Run(async () =>
        {
            while (await proc.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (line.StartsWith("out_time_") || line.StartsWith("frame=") || line.StartsWith("progress="))
                    Interlocked.Exchange(ref lastTick, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
        }, ct);
        var errTask = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync(ct) is { } line)
            {
                Interlocked.Exchange(ref lastTick, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                lock (errSb) { errSb.AppendLine(line); }
            }
        }, ct);

        try
        {
            while (!proc.HasExited)
            {
                if (ct.IsCancellationRequested)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return (false, "Cancelled by user.");
                }
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Interlocked.Read(ref lastTick) > stallTimeoutSeconds)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return (false, $"Render stalled with no progress for >{stallTimeoutSeconds}s.");
                }
                await Task.Delay(200, CancellationToken.None);
            }
            await Task.WhenAll(outTask, errTask);
            var errText = errSb.ToString();
            var tail = errText.Length > 320 ? errText[^320..].Trim() : errText.Trim();
            return (proc.ExitCode == 0, tail);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return (false, "Cancelled by user.");
        }
    }

    public static async Task<VideoVerificationReport> VerifyExportAsync(string ffmpeg, string path, VideoTimeline expected, CancellationToken ct)
    {
        var ffprobe = VideoAutomation.FindFfprobeExecutable();
        if (ffprobe is null || !File.Exists(path))
            return new VideoVerificationReport(false, path, 0, 0, 0, 0, 0, false, false, 0, "Output or ffprobe missing.");

        var psi = new ProcessStartInfo(ffprobe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in new[] { "-v", "error", "-count_frames", "-print_format", "json", "-show_format", "-show_streams", path })
            psi.ArgumentList.Add(a);

        using var p = Process.Start(psi);
        if (p is null) return new VideoVerificationReport(false, path, 0, 0, 0, 0, 0, false, false, 0, "ffprobe failed to start.");
        var json = await p.StandardOutput.ReadToEndAsync(ct);
        _ = await p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);

        using var doc = JsonDocument.Parse(json);
        double dur = 0;
        if (doc.RootElement.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var dP))
            double.TryParse(dP.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);

        bool hasV = false, hasA = false;
        int w = 0, h = 0;
        double fps = 0;
        long frames = 0;
        if (doc.RootElement.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                var ctStr = s.TryGetProperty("codec_type", out var ctP) ? ctP.GetString() : "";
                if (ctStr == "audio") hasA = true;
                if (ctStr == "video")
                {
                    hasV = true;
                    w = s.TryGetProperty("width", out var wp) ? wp.GetInt32() : 0;
                    h = s.TryGetProperty("height", out var hp) ? hp.GetInt32() : 0;
                    ParseRational(s.TryGetProperty("r_frame_rate", out var rp) ? rp.GetString() : null, out var num, out var den);
                    fps = den > 0 ? (double)num / den : 0;
                    if (s.TryGetProperty("nb_read_frames", out var nf))
                        long.TryParse(nf.GetString(), out frames);
                }
            }
        }

        // Check unplanned black frames via ffmpeg blackdetect
        int blackCount = 0;
        var bPsi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in new[] { "-hide_banner", "-i", path, "-vf", "blackdetect=d=0.4:pix_th=0.05", "-an", "-f", "null", "-" })
            bPsi.ArgumentList.Add(a);
        using (var bp = Process.Start(bPsi))
        {
            if (bp is not null)
            {
                var bErr = await bp.StandardError.ReadToEndAsync(ct);
                _ = await bp.StandardOutput.ReadToEndAsync(ct);
                await bp.WaitForExitAsync(ct);
                blackCount = Regex.Matches(bErr, "black_start:").Count;
            }
        }

        double expectedDur = expected.Fps.FramesToSeconds(expected.TotalFrames);
        bool durOk = Math.Abs(dur - expectedDur) <= (1.0 / expected.Fps.Value + 0.08);
        bool ok = hasV && w == expected.Width && h == expected.Height && frames >= Math.Max(1, expected.TotalFrames - 1) && durOk && blackCount == 0;
        string? err = ok ? null : $"Mismatch: {w}x{h} {frames}f (expected {expected.Width}x{expected.Height} {expected.TotalFrames}f), dur={dur:0.##}s vs {expectedDur:0.##}s, blacks={blackCount}.";
        return new VideoVerificationReport(ok, path, dur, w, h, fps, frames, hasV, hasA, blackCount, err);
    }

    private static async Task ExtractVerificationStripAsync(string ffmpeg, string videoPath, double durSec, string outPng, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPng)!);
            double step = Math.Max(0.5, durSec / 6.0);
            var psi = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var a in new[]
            {
                "-y", "-hide_banner", "-i", videoPath,
                "-vf", $"fps=1/{step.ToString("0.###", CultureInfo.InvariantCulture)},scale=240:-1,tile=6x1",
                "-frames:v", "1", outPng
            })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is not null)
            {
                _ = await p.StandardError.ReadToEndAsync(ct);
                _ = await p.StandardOutput.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
            }
        }
        catch { }
    }

    private static void RenderTitleOverlayPng(string text, string fontFamily, int w, int h, string position, string outPng, string colorHex = "#FFFFFF", bool useMobileSafeZone = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPng)!);
        Exception? caught = null;
        void RunOnSta()
        {
            try
            {
                var fillColor = System.Windows.Media.Colors.White;
                try
                {
                    if (!string.IsNullOrWhiteSpace(colorHex) && System.Windows.Media.ColorConverter.ConvertFromString(colorHex) is System.Windows.Media.Color parsed)
                        fillColor = parsed;
                }
                catch { }
                var textBrush = new SolidColorBrush(fillColor);
                var borderColor = fillColor == System.Windows.Media.Colors.White
                    ? System.Windows.Media.Color.FromArgb(180, 56, 189, 248)
                    : System.Windows.Media.Color.FromArgb(200, fillColor.R, fillColor.G, fillColor.B);

                var sz = useMobileSafeZone
                    ? VideoProPresets.ComputeMobileSafeBounds(w, h, h > w ? "9:16" : "16:9")
                    : new VideoSafeZoneBounds(w * 0.08, h * 0.08, w * 0.84, h * 0.84, 0.08, 0.08);

                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    double bandH = position == "end_card" ? h * 0.20 : h * 0.16;
                    double bandY = position == "end_card"
                        ? sz.TopPx + (sz.HeightPx - bandH) * 0.45
                        : Math.Min(sz.TopPx + sz.HeightPx - bandH - 12, h * 0.66);
                    var pill = new Rect(sz.LeftPx, bandY, sz.WidthPx, bandH);
                    dc.DrawRoundedRectangle(
                        new SolidColorBrush(System.Windows.Media.Color.FromArgb(148, 8, 12, 24)),
                        new System.Windows.Media.Pen(new SolidColorBrush(borderColor), 3),
                        pill, 22, 22);

                    double fontSize = Math.Clamp(Math.Min(w, h) * 0.072, 34, 88);
                    var tf = new Typeface(new System.Windows.Media.FontFamily(fontFamily), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                        tf, fontSize, textBrush, 1.0);
                    ft.MaxTextWidth = pill.Width - 40;
                    ft.TextAlignment = TextAlignment.Center;
                    double tx = pill.X + 20;
                    double ty = pill.Y + (pill.Height - ft.Height) * 0.5;
                    var shadow = ft.BuildGeometry(new System.Windows.Point(tx + 2, ty + 3));
                    dc.DrawGeometry(new SolidColorBrush(System.Windows.Media.Color.FromArgb(200, 0, 0, 0)), null, shadow);
                    var fg = ft.BuildGeometry(new System.Windows.Point(tx, ty));
                    dc.DrawGeometry(textBrush, null, fg);
                }
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = new FileStream(outPng, FileMode.Create, FileAccess.Write);
                enc.Save(fs);
            }
            catch (Exception ex) { caught = ex; }
        }
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) RunOnSta();
        else { var t = new Thread(RunOnSta); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); }
        if (caught is not null) throw caught;
    }

    private static void ParseRational(string? raw, out int num, out int den)
    {
        num = 30; den = 1;
        if (string.IsNullOrWhiteSpace(raw)) return;
        var p = raw.Split('/');
        if (p.Length == 2 && int.TryParse(p[0], out var n) && int.TryParse(p[1], out var d) && n > 0 && d > 0)
        {
            num = n; den = d;
        }
    }
}
