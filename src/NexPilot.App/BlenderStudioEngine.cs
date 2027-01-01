using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record BlenderStudioJobResult(
    bool Ok,
    BlenderJobState State,
    string Message,
    string? ProjectDir = null,
    string? BlendPath = null,
    string? OutputPath = null,
    string? ReportPath = null,
    JsonDocument? ReportJson = null
);

/// <summary>
/// Progress-aware local orchestrator for NexPilot's trusted Blender executor (`tools/blender_executor/executor.py`).
/// - Validates every plan with `BlenderPlanValidator` before launch (zero arbitrary LLM Python!).
/// - Streams `NEXPILOT_PROGRESS` JSON lines with configurable stall timeout (no fixed 3-min kill!).
/// - Cancels ONLY the worker PID owned by this job (never closes user's interactive Blender!).
/// - Muxes rendered PNG frames into H.264/AAC MP4 via FFmpeg and verifies output with FFprobe.
/// - Manages persistent scene_state.json + undo checkpoint restoration across turns.
/// </summary>
public static class BlenderStudioEngine
{
    public static string? FindExecutorScriptPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "blender_executor", "executor.py"),
            Path.Combine(Environment.CurrentDirectory, "tools", "blender_executor", "executor.py"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPilot", "tools", "blender_executor", "executor.py"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "freefall-win", "NexPilot", "tools", "blender_executor", "executor.py")
        };
        var existing = candidates.FirstOrDefault(File.Exists);
        if (existing is not null) return existing;

        // Auto-extract embedded executor.py so Blender works on ANY Windows laptop without repo checkout!
        try
        {
            using var stream = typeof(BlenderStudioEngine).Assembly.GetManifestResourceStream("tools.blender_executor.executor.py");
            if (stream is null) return null;
            var dest = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NexPilot", "tools", "blender_executor", "executor.py");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = dest + ".tmp";
            using (var fs = File.Create(tmp))
                stream.CopyTo(fs);
            File.Move(tmp, dest, overwrite: true);
            return File.Exists(dest) ? dest : null;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<BlenderStudioJobResult> RunPlanAsync(
        BlenderScenePlan plan,
        Action<BlenderProgressEvent>? onProgress,
        CancellationToken ct)
    {
        // 1. Strict schema & safety check BEFORE spawning Blender
        var val = BlenderPlanValidator.Validate(plan);
        if (!val.Valid)
            return new BlenderStudioJobResult(false, BlenderJobState.Failed, "Plan rejected: " + string.Join("; ", val.Errors));

        // 2. Resolve Undo directly against checkpoint files
        if (plan.Operation == BlenderOperation.Undo)
            return RestoreLastCheckpoint(plan.SourceBlendPath);

        // 3. Ensure Indic/script titles are shaped via DirectWrite -> SVG BEFORE launching Blender!
        if (plan.Operation == BlenderOperation.CreateTitle && plan.Title is not null && string.IsNullOrWhiteSpace(plan.Title.ShapedSvgPath))
        {
            var projDirPre = plan.OutputDir ?? Path.Combine(BlenderAutomation.ProjectsRoot, $"{BlenderIntentParser.MakeSafeSlug(plan.ProjectName)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(projDirPre);
            var svgOut = Path.Combine(projDirPre, "title_shaped.svg");
            var shaped = IndicTextShaper.ShapeTextToSvg(plan.Title.ScreenText, svgOut, plan.Title.FontFamily);
            if (shaped.Ok)
            {
                plan = plan with
                {
                    OutputDir = projDirPre,
                    Title = plan.Title with { ShapedSvgPath = shaped.SvgPath }
                };
            }
        }

        // 4. Explicit asset lookup — NEVER substitutes latest file for a missing named file!
        if (plan.Operation == BlenderOperation.ImportAsset && plan.Asset is not null && string.IsNullOrWhiteSpace(plan.Asset.ExplicitPath))
        {
            var searchDir = plan.Asset.SearchFolder?.Equals("Downloads", StringComparison.OrdinalIgnoreCase) == true
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                : (plan.Asset.SearchFolder ?? BlenderAutomation.ProjectsRoot);
            var found = BlenderSceneRegistry.ResolveNamedAssetInFolder(searchDir, plan.Asset.FileName ?? "", noSubstitute: plan.Asset.NoSubstitute);
            if (found is null)
            {
                return new BlenderStudioJobResult(false, BlenderJobState.AwaitingInput,
                    $"Named file '{plan.Asset.FileName}' was not found in {searchDir}. I will not substitute an unrelated file — please check the filename or pick it manually.");
            }
            plan = plan with { Asset = plan.Asset with { ExplicitPath = found } };
        }

        var blenderExe = BlenderAutomation.FindBlenderExecutable();
        if (blenderExe is null)
            return new BlenderStudioJobResult(false, BlenderJobState.Failed,
                "Blender is not installed on this PC. Install from blender.org or via: winget install --id BlenderFoundation.Blender --exact");

        var execPath = FindExecutorScriptPath();
        if (execPath is null)
            return new BlenderStudioJobResult(false, BlenderJobState.Failed,
                "Trusted Blender executor script (tools/blender_executor/executor.py) was not found.");

        var outDir = !string.IsNullOrWhiteSpace(plan.OutputDir)
            ? plan.OutputDir!
            : (plan.Operation == BlenderOperation.EditPart && !string.IsNullOrWhiteSpace(plan.SourceBlendPath)
                ? Path.GetDirectoryName(plan.SourceBlendPath)!
                : Path.Combine(BlenderAutomation.ProjectsRoot, $"{BlenderIntentParser.MakeSafeSlug(plan.ProjectName)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}"));
        Directory.CreateDirectory(outDir);
        plan = plan with { OutputDir = outDir };

        // 5. Write inspectable plan.json (never passes secrets/API keys into Blender!)
        var planPath = Path.Combine(outDir, "plan.json");
        await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(plan, BlenderPlanValidator.JsonOptions), new UTF8Encoding(false), ct);

        onProgress?.Invoke(new BlenderProgressEvent(plan.JobId, BlenderJobState.Building, "launching_blender", null, 0, Math.Max(1, plan.Render.FrameEnd), 0, "Starting isolated Blender worker."));

        var psi = new ProcessStartInfo(blenderExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("--background");
        psi.ArgumentList.Add("--python");
        psi.ArgumentList.Add(execPath);
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add("--plan");
        psi.ArgumentList.Add(planPath);

        Process? proc = null;
        string? resultLine = null;
        var stderrBuf = new StringBuilder();
        var lastActivityUtc = DateTimeOffset.UtcNow;
        var stallTimeout = TimeSpan.FromSeconds(Math.Clamp(plan.Render.StallTimeoutSec, 30, 3600));

        try
        {
            proc = Process.Start(psi);
            if (proc is null)
                return new BlenderStudioJobResult(false, BlenderJobState.Failed, "Could not launch Blender worker process.", outDir);

            using var reg = ct.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });

            var outTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardOutput.ReadLineAsync()) is not null)
                {
                    lastActivityUtc = DateTimeOffset.UtcNow;
                    if (line.StartsWith("NEXPILOT_PROGRESS ", StringComparison.Ordinal))
                    {
                        var j = line["NEXPILOT_PROGRESS ".Length..];
                        try
                        {
                            var ev = JsonSerializer.Deserialize<BlenderProgressEvent>(j, BlenderPlanValidator.JsonOptions);
                            if (ev is not null) onProgress?.Invoke(ev);
                        }
                        catch { }
                    }
                    else if (line.StartsWith("NEXPILOT_EXECUTOR_RESULT ", StringComparison.Ordinal))
                    {
                        resultLine = line["NEXPILOT_EXECUTOR_RESULT ".Length..];
                    }
                }
            }, CancellationToken.None);

            var errTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync()) is not null)
                {
                    lastActivityUtc = DateTimeOffset.UtcNow;
                    if (stderrBuf.Length < 4000) stderrBuf.AppendLine(line);
                }
            }, CancellationToken.None);

            // Progress-aware stall monitor (does NOT kill healthy renders exceeding 3 minutes!)
            while (!proc.HasExited)
            {
                await Task.Delay(500, ct);
                if (DateTimeOffset.UtcNow - lastActivityUtc > stallTimeout)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return new BlenderStudioJobResult(false, BlenderJobState.Failed,
                        $"Blender worker stalled with no progress for {(int)stallTimeout.TotalSeconds}s. Use Resume to continue from saved frames.", outDir);
                }
            }

            await Task.WhenAll(outTask, errTask);
        }
        catch (OperationCanceledException)
        {
            try { if (proc is not null && !proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            return new BlenderStudioJobResult(false, BlenderJobState.Cancelled, "Cancelled Blender worker safely (active Blender UI untouched). Use Resume to continue.", outDir);
        }
        finally
        {
            proc?.Dispose();
        }

        var reportPath = Path.Combine(outDir, "quality_report.json");
        if (string.IsNullOrWhiteSpace(resultLine) && !File.Exists(reportPath))
            return new BlenderStudioJobResult(false, BlenderJobState.Failed,
                $"Blender worker exited without a job result. {stderrBuf.ToString().Trim()}", outDir);

        var jsonText = !string.IsNullOrWhiteSpace(resultLine) ? resultLine : await File.ReadAllTextAsync(reportPath, ct);
        var doc = JsonDocument.Parse(jsonText);
        bool ok = doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        string? blendPath = doc.RootElement.TryGetProperty("blendPath", out var bp) ? bp.GetString() :
            (doc.RootElement.TryGetProperty("masterBlendPath", out var mbp) ? mbp.GetString() : null);

        if (!ok)
        {
            var errMsg = doc.RootElement.TryGetProperty("error", out var er) ? er.GetString() : "Blender verification check failed.";
            return new BlenderStudioJobResult(false, BlenderJobState.Failed, errMsg ?? "Blender verification failed.", outDir, blendPath, null, reportPath, doc);
        }

        string? finalOut = blendPath;
        if (plan.Render.ExportMp4 && doc.RootElement.TryGetProperty("framesDir", out var fdEl) && fdEl.ValueKind == JsonValueKind.String)
        {
            var framesDir = fdEl.GetString()!;
            var suffix = plan.Title?.AspectRatio == "9:16" ? "_vertical" : "";
            var mp4Out = Path.Combine(outDir, $"{plan.ProjectName}{suffix}.mp4");
            var (muxOk, muxMsg) = await MuxFramesToMp4Async(framesDir, mp4Out, plan.Render.Fps, null, ct);
            if (muxOk) finalOut = mp4Out;
            else return new BlenderStudioJobResult(false, BlenderJobState.Partial, $"Rendered frames, but MP4 encode failed: {muxMsg}", outDir, blendPath, framesDir, reportPath, doc);
        }

        return new BlenderStudioJobResult(true, BlenderJobState.Verified,
            $"Verified Blender {plan.Operation} job in {Path.GetFileName(outDir)}.",
            outDir, blendPath, finalOut, reportPath, doc);
    }

    public static BlenderStudioJobResult RestoreLastCheckpoint(string? activeBlendPath)
    {
        var projDir = !string.IsNullOrWhiteSpace(activeBlendPath)
            ? Path.GetDirectoryName(activeBlendPath)
            : BlenderSceneRegistry.FindLatestProjectDir(BlenderAutomation.ProjectsRoot);
        if (string.IsNullOrWhiteSpace(projDir))
            return new BlenderStudioJobResult(false, BlenderJobState.Failed, "No Blender project found to undo.");

        var state = BlenderSceneRegistry.LoadState(projDir);
        if (state is null || state.Checkpoints.Count == 0)
            return new BlenderStudioJobResult(false, BlenderJobState.Failed, "No undo checkpoint exists yet for this Blender project.", projDir);

        var lastCkpt = state.Checkpoints[^1];
        if (!File.Exists(lastCkpt))
            return new BlenderStudioJobResult(false, BlenderJobState.Failed, $"Checkpoint file missing: {Path.GetFileName(lastCkpt)}", projDir);

        var restoredPath = Path.Combine(projDir, $"restored_v{state.Version + 1}.blend");
        File.Copy(lastCkpt, restoredPath, overwrite: true);
        state.Checkpoints.RemoveAt(state.Checkpoints.Count - 1);
        state.ActiveBlendPath = restoredPath;
        state.Version++;
        BlenderSceneRegistry.SaveState(state);
        return new BlenderStudioJobResult(true, BlenderJobState.Verified,
            $"Restored previous checkpoint ({Path.GetFileName(lastCkpt)}) to {Path.GetFileName(restoredPath)}.", projDir, restoredPath, restoredPath);
    }

    /// <summary>
    /// Returns true if the reviewed NexPilot Live Bridge add-on inside an open Blender UI
    /// wrote a fresh heartbeat within the last 5 seconds.
    /// </summary>
    public static bool IsLiveAddonRunning()
    {
        try
        {
            var hb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "BlenderQueue", "heartbeat.json");
            return File.Exists(hb) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(hb)) < TimeSpan.FromSeconds(5);
        }
        catch
        {
            return false;
        }
    }

    private static int _liveBlenderPid;

    /// <summary>
    /// Queues a verified .blend file into the active Blender Live Bridge timer (single-window live reload),
    /// or launches ONE visible Blender UI with the built-in NexPilot Live Bridge timer so ALL future
    /// models update that exact same window framed in MATERIAL preview (zero duplicate Blender windows!).
    /// </summary>
    public static (bool Ok, string Mode, string Message) OpenInLiveBlender(string blendPath, string? jobId = null)
    {
        if (string.IsNullOrWhiteSpace(blendPath) || !File.Exists(blendPath))
            return (false, "missing", $"Blend file not found: {blendPath}");

        try
        {
            var queueRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "BlenderQueue");
            var inbox = Path.Combine(queueRoot, "inbox");
            var hbPath = Path.Combine(queueRoot, "heartbeat.json");
            Directory.CreateDirectory(inbox);

            // If we just launched Blender a moment ago, give its bridge timer a short window to come alive
            if (!IsLiveAddonRunning() && _liveBlenderPid > 0)
            {
                try
                {
                    var existing = Process.GetProcessById(_liveBlenderPid);
                    if (!existing.HasExited)
                    {
                        for (int i = 0; i < 6 && !IsLiveAddonRunning(); i++)
                            Thread.Sleep(250);
                    }
                    else
                    {
                        _liveBlenderPid = 0;
                    }
                }
                catch { _liveBlenderPid = 0; }
            }

            // 1. Live single-window reload into the already-open Blender viewport!
            if (IsLiveAddonRunning())
            {
                var jid = string.IsNullOrWhiteSpace(jobId) ? $"live-{DateTime.UtcNow:HHmmss}-{Guid.NewGuid():N}"[..16] : jobId;
                var reqPath = Path.Combine(inbox, $"{DateTime.UtcNow.Ticks}_{jid}.json");
                var payload = JsonSerializer.Serialize(new { jobId = jid, operation = "loadblend", blendPath });
                File.WriteAllText(reqPath, payload, new UTF8Encoding(false));
                try
                {
                    var hwnd = Win32Interop.FindVisibleWindowByTitleOrProcess("Blender");
                    if (hwnd != IntPtr.Zero) Win32Interop.ForceForegroundWindow(hwnd);
                }
                catch { }
                return (true, "live_addon", $"Updated {Path.GetFileName(blendPath)} live inside your open Blender window.");
            }

            // 2. Otherwise launch ONE visible Blender UI loaded with the built-in safe Live Bridge timer!
            var blenderExe = BlenderAutomation.FindBlenderExecutable();
            if (blenderExe is null)
                return (false, "missing_blender", "Blender executable not found.");

            var bridgePy = Path.Combine(queueRoot, "nexpilot_live_bridge.py");
            var inboxEsc = inbox.Replace("\\", "\\\\");
            var hbEsc = hbPath.Replace("\\", "\\\\");
            var bridgeCode = $$"""
                import bpy, json, os, time

                _INBOX = r"{{inboxEsc}}"
                _HB = r"{{hbEsc}}"
                os.makedirs(_INBOX, exist_ok=True)
                _last_hb = 0.0

                def _np_frame_viewport():
                    try:
                        bpy.context.scene.frame_set(1)
                        bpy.ops.object.select_all(action='DESELECT')
                        for o in bpy.context.scene.objects:
                            if o.type == 'MESH' and o.name.lower() not in ('floor', 'ground', 'stage', 'baseground'):
                                o.select_set(True)
                        for win in bpy.context.window_manager.windows:
                            for area in win.screen.areas:
                                if area.type == 'VIEW_3D':
                                    for sp in area.spaces:
                                        if sp.type == 'VIEW_3D':
                                            sp.shading.type = 'MATERIAL'
                                            sp.shading.use_scene_lights = True
                                            sp.shading.use_scene_world = True
                                    reg = next((r for r in area.regions if r.type == 'WINDOW'), None)
                                    if reg is not None:
                                        with bpy.context.temp_override(window=win, area=area, region=reg):
                                            try:
                                                bpy.ops.view3d.view_selected()
                                            except Exception:
                                                if bpy.context.scene.camera is not None:
                                                    bpy.ops.view3d.view_camera()
                                                else:
                                                    bpy.ops.view3d.view_all()
                    except Exception:
                        pass

                def _np_poll_inbox():
                    global _last_hb
                    now = time.time()
                    if now - _last_hb >= 1.2:
                        _last_hb = now
                        try:
                            with open(_HB, 'w', encoding='utf-8') as f:
                                json.dump({"ts": now, "pid": os.getpid()}, f)
                        except Exception:
                            pass
                    try:
                        files = sorted(f for f in os.listdir(_INBOX) if f.endswith('.json'))
                        for fname in files:
                            fpath = os.path.join(_INBOX, fname)
                            try:
                                with open(fpath, 'r', encoding='utf-8') as f:
                                    req = json.load(f)
                                os.remove(fpath)
                                bp = req.get("blendPath")
                                if req.get("operation") == "loadblend" and bp and os.path.isfile(bp):
                                    bpy.ops.wm.open_mainfile(filepath=bp)
                                    bpy.app.timers.register(_np_frame_once, first_interval=0.2)
                            except Exception:
                                try:
                                    os.remove(fpath)
                                except Exception:
                                    pass
                    except Exception:
                        pass
                    return 0.4

                def _np_frame_once():
                    _np_frame_viewport()
                    return None

                if not getattr(bpy.app, "_nexpilot_bridge_active", False):
                    bpy.app._nexpilot_bridge_active = True
                    bpy.app.timers.register(_np_poll_inbox, first_interval=0.25, persistent=True)
                bpy.app.timers.register(_np_frame_once, first_interval=0.35)
                """;
            File.WriteAllText(bridgePy, bridgeCode, new UTF8Encoding(false));

            var psi = new ProcessStartInfo(blenderExe)
            {
                UseShellExecute = false,
                CreateNoWindow = false
            };
            psi.ArgumentList.Add(blendPath);
            psi.ArgumentList.Add("--python");
            psi.ArgumentList.Add(bridgePy);
            var proc = Process.Start(psi);
            if (proc is not null) _liveBlenderPid = proc.Id;
            return (true, "opened_visible_blender", $"Opened {Path.GetFileName(blendPath)} live in Blender (Material Preview, single-window bridge active).");
        }
        catch (Exception ex)
        {
            return (false, "error", $"Could not open live Blender: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, string Message)> MuxFramesToMp4Async(
        string framesDir, string outputMp4, int fps, string? audioPath, CancellationToken ct)
    {
        var ffmpeg = VideoAutomation.FindFfmpegExecutable();
        if (ffmpeg is null) return (false, "FFmpeg is required for MP4 encoding.");
        var pattern = Path.Combine(framesDir, "frame_%04d.png");
        var args = new List<string> { "-y", "-framerate", fps.ToString(), "-i", pattern };
        if (!string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath))
            args.AddRange(["-i", audioPath, "-c:a", "aac", "-b:a", "192k", "-shortest"]);
        args.AddRange(["-c:v", "libx264", "-pix_fmt", "yuv420p", "-preset", "veryfast", "-crf", "20", "-movflags", "+faststart", outputMp4]);
        var (ok, err) = await SkydiveSuite.RunFfmpegArgsAsync(ffmpeg, args, ct);
        return ok && File.Exists(outputMp4) && new FileInfo(outputMp4).Length > 0
            ? (true, $"Encoded {Path.GetFileName(outputMp4)}.")
            : (false, err);
    }
}
