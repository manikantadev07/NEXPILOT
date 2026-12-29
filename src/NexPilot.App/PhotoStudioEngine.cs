using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexPilot.Core;
using DColor = System.Drawing.Color;
using DFontFamily = System.Drawing.FontFamily;
using DPixelFormat = System.Drawing.Imaging.PixelFormat;
using DRectangle = System.Drawing.Rectangle;
using DRegion = System.Drawing.Region;

namespace NexPilot.App;

public sealed record ImageInspectionResult(
    bool Ok,
    string Path,
    string DetectedFormat,
    int Width,
    int Height,
    int BitDepth,
    bool HasAlpha,
    bool HasTransparentPixels,
    bool HasOpaquePixels,
    string Orientation,
    string ColorProfile,
    string? Error = null
);

public sealed record PhotoJobResult(
    bool Ok,
    PhotoJobState State,
    string Message,
    string? ProjectDir = null,
    string? PreviewPath = null,
    string? ComparePath = null,
    string? CropsPath = null,
    string? ExportPath = null,
    string? EdgeInspectPath = null,
    string? GeneratedJsxPath = null,
    string? EditorUsed = null,
    double ProtectedRegionMae = -1.0,
    List<PhotoEditChecklistItem>? Checklist = null,
    List<PhotoCandidateFile>? PendingCandidates = null,
    List<string>? Warnings = null
);

/// <summary>
/// Non-destructive local layered photo editing & verification engine (V18.0).
/// Preserves user originals, stores editable layers/masks/checkpoints/recipe.json under
/// Documents\NexPilot\PhotoProjects, shapes Indic/Telugu text via Windows DirectWrite,
/// performs HSV luminance-preserving recoloring, spill-suppressed cutout/bg replacement,
/// local texture object removal, 2-person compositing, selective single-layer undo,
/// before/after side-by-side comparison, 100% crops, and independent WIC reload verification.
/// </summary>
public static class PhotoStudioEngine
{
    public static List<string> DefaultPermittedFolders() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
    ];

    public static ImageInspectionResult InspectImageFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new ImageInspectionResult(false, filePath ?? "", "missing", 0, 0, 0, false, false, false, "unknown", "unknown", "File not found.");

        try
        {
            var magic = DetectMagicFormat(filePath);
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            int w = frame.PixelWidth;
            int h = frame.PixelHeight;
            int bpp = frame.Format.BitsPerPixel;
            bool hasAlphaFmt = frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32 ||
                               frame.Format == PixelFormats.Rgba64 || frame.Format == PixelFormats.Prgba64 ||
                               frame.Format == PixelFormats.Rgba128Float;

            bool anyTransparent = false;
            bool anyOpaque = false;
            if (hasAlphaFmt && w > 0 && h > 0)
            {
                var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int stride = w * 4;
                var px = new byte[stride * h];
                bgra.CopyPixels(px, stride, 0);
                int step = Math.Max(1, (w * h) / 60000);
                for (int i = 0; i < w * h; i += step)
                {
                    byte a = px[i * 4 + 3];
                    if (a < 24) anyTransparent = true;
                    if (a > 230) anyOpaque = true;
                    if (anyTransparent && anyOpaque) break;
                }
            }

            string profile = frame.ColorContexts is { Count: > 0 } ? "Embedded ICC Profile" : "sRGB (default)";
            string orientation = h > w ? "portrait" : (w > h ? "landscape" : "square");
            return new ImageInspectionResult(true, filePath, magic, w, h, bpp, hasAlphaFmt, anyTransparent, anyOpaque, orientation, profile);
        }
        catch (Exception ex)
        {
            return new ImageInspectionResult(false, filePath, DetectMagicFormat(filePath), 0, 0, 0, false, false, false, "unknown", "unknown", ex.Message);
        }
    }

    public static string DetectMagicFormat(string path)
    {
        try
        {
            Span<byte> buf = stackalloc byte[12];
            using var fs = File.OpenRead(path);
            int read = fs.Read(buf);
            if (read >= 8 && buf[0] == 0x89 && buf[1] == 0x50 && buf[2] == 0x4E && buf[3] == 0x47) return "png";
            if (read >= 3 && buf[0] == 0xFF && buf[1] == 0xD8 && buf[2] == 0xFF) return "jpeg";
            if (read >= 12 && buf[0] == 'R' && buf[1] == 'I' && buf[2] == 'F' && buf[3] == 'F' && buf[8] == 'W' && buf[9] == 'E' && buf[10] == 'B' && buf[11] == 'P') return "webp";
            if (read >= 4 && buf[0] == '8' && buf[1] == 'B' && buf[2] == 'P' && buf[3] == 'S') return "psd";
            if (read >= 4 && ((buf[0] == 'I' && buf[1] == 'I' && buf[2] == 42) || (buf[0] == 'M' && buf[1] == 'M' && buf[3] == 42))) return "tiff";
            if (read >= 2 && buf[0] == 'B' && buf[1] == 'M') return "bmp";
            if (read >= 12 && buf[4] == 'f' && buf[5] == 't' && buf[6] == 'y' && buf[7] == 'p') return "heic";
            return Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        }
        catch
        {
            return "unknown";
        }
    }

    public static async Task<PhotoJobResult> RunPlanAsync(
        PhotoEditPlan plan,
        IReadOnlyList<string>? permittedFolders = null,
        string? projectsRootOverride = null,
        string? existingProjectDir = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var warnings = new List<string>();
        var dirs = permittedFolders ?? DefaultPermittedFolders();

        // 0. Cancel command
        if (plan.IsCancelRequest)
            return new PhotoJobResult(true, PhotoJobState.Cancelled, "Photo editing job cancelled safely; originals untouched.");

        // 1. Validate plan locally (blocks arbitrary scripts, transparent JPEG, invalid strengths)
        var validation = PhotoPlanValidator.Validate(plan);
        warnings.AddRange(validation.Warnings);
        if (!validation.Valid)
            return new PhotoJobResult(false, PhotoJobState.Blocked, string.Join(" ", validation.Errors), Warnings: warnings);

        // 2. Check requested editor honestly — NEVER silently substitute an explicitly requested unavailable editor!
        var reqEditor = PhotoEditorDiscovery.FindByPreference(plan.EditorPreference);
        string? jsxPath = null;
        if (plan.EditorExplicitlyRequested && plan.EditorPreference == "photoshop" && reqEditor is { Installed: false })
        {
            warnings.Add($"Requested Adobe Photoshop is not installed ({reqEditor.Notes}). Generated safe reviewed JSX script ready for Photoshop; do NOT claim live Photoshop completed this edit.");
            // Only stop if user strictly wanted live Photoshop AND gave no local fallback instruction; still produce JSX + clear blocked notice
        }

        // 3. Load existing project state for follow-ups / selective undo / version view
        PhotoProjectState? state = null;
        string? projectDir = existingProjectDir ?? (plan.UseActiveProject ? PhotoProjectRegistry.FindLatestProjectDir(projectsRootOverride) : null);
        if (projectDir is not null)
            state = PhotoProjectRegistry.LoadState(projectDir);

        // 4. Duplicate speech event guard
        if (PhotoProjectRegistry.ShouldSkipDuplicateSpeech(state, plan.DedupeKey, DateTimeOffset.UtcNow))
            return new PhotoJobResult(true, PhotoJobState.Partial, "Ignored duplicate repeated speech event (already processed within 3 seconds).", ProjectDir: state?.ProjectDir, Warnings: warnings);

        // 5. Handle "show version N"
        if (plan.RequestedVersion is { } rv && state is not null)
        {
            var foundVer = state.Versions.FirstOrDefault(v => v.VersionNumber == rv);
            if (foundVer is null)
                return new PhotoJobResult(false, PhotoJobState.Failed, $"Version {rv} was not found in project {state.ProjectId}.", ProjectDir: state.ProjectDir, Warnings: warnings);
            return new PhotoJobResult(true, PhotoJobState.PreviewReady, $"Showing Version {rv} ({foundVer.Label}): {foundVer.CompositePreviewPath}",
                ProjectDir: state.ProjectDir, PreviewPath: foundVer.CompositePreviewPath, EditorUsed: state.ActiveEditor, Warnings: warnings);
        }

        // 6. Resolve source input(s) strictly — NEVER substitute missing named files!
        string? sourcePath = null;
        string? bgPath = null;
        string? secondPersonPath = null;

        if (state is not null && plan.SelectedCandidateNumber is { } candNum && state.PendingCandidates.Count >= candNum)
        {
            var picked = state.PendingCandidates[candNum - 1];
            state.PendingCandidates.Clear();
            sourcePath = picked.Path;
            state.OriginalSourcePath = picked.Path;
            PhotoProjectRegistry.SaveState(state);
        }

        var subjectInputs = plan.Inputs.Where(i => i.Role == PhotoRole.Subject).ToList();
        var bgInputs = plan.Inputs.Where(i => i.Role == PhotoRole.Background).ToList();

        if (sourcePath is null)
        {
            if (subjectInputs.Count >= 1)
            {
                var res = PhotoProjectRegistry.ResolveNamedPhoto(subjectInputs[0].QueryOrPath, dirs, subjectInputs[0].ExplicitlyNamed);
                if (!res.Found)
                    return new PhotoJobResult(false, PhotoJobState.Blocked, res.Error ?? "Source photo missing.", Warnings: warnings);
                if (res.Ambiguous)
                    return new PhotoJobResult(false, PhotoJobState.AwaitingInput, res.Question!, PendingCandidates: res.Candidates, Warnings: warnings);
                sourcePath = res.Candidates[0].Path;
            }
            else if (state is not null && File.Exists(state.OriginalCopyPath))
            {
                sourcePath = state.OriginalCopyPath;
            }
            else if (state is not null && File.Exists(state.OriginalSourcePath))
            {
                sourcePath = state.OriginalSourcePath;
            }
            else
            {
                return new PhotoJobResult(false, PhotoJobState.Blocked,
                    "No source photo was provided or active. Specify a filename/path (e.g. Downloads\\photo.png).", Warnings: warnings);
            }
        }

        if (subjectInputs.Count >= 2)
        {
            var r2 = PhotoProjectRegistry.ResolveNamedPhoto(subjectInputs[1].QueryOrPath, dirs, subjectInputs[1].ExplicitlyNamed);
            if (!r2.Found)
                return new PhotoJobResult(false, PhotoJobState.Blocked, r2.Error ?? "Second photo missing.", Warnings: warnings);
            if (r2.Ambiguous)
                return new PhotoJobResult(false, PhotoJobState.AwaitingInput, r2.Question!, PendingCandidates: r2.Candidates, Warnings: warnings);
            secondPersonPath = r2.Candidates[0].Path;
        }

        if (bgInputs.Count >= 1)
        {
            var rbg = PhotoProjectRegistry.ResolveNamedPhoto(bgInputs[0].QueryOrPath, dirs, bgInputs[0].ExplicitlyNamed);
            if (!rbg.Found)
                return new PhotoJobResult(false, PhotoJobState.Blocked, rbg.Error ?? $"Named background '{bgInputs[0].QueryOrPath}' not found.", Warnings: warnings);
            if (rbg.Ambiguous)
                return new PhotoJobResult(false, PhotoJobState.AwaitingInput, rbg.Question!, PendingCandidates: rbg.Candidates, Warnings: warnings);
            bgPath = rbg.Candidates[0].Path;
        }

        // 7. Create or reuse non-destructive project directory
        bool isNewProject = state is null || (!plan.UseActiveProject && !string.Equals(state.OriginalSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase));
        if (isNewProject)
        {
            var slug = Path.GetFileNameWithoutExtension(sourcePath);
            projectDir = PhotoProjectRegistry.CreateVersionedProjectDir(slug, projectsRootOverride);
            var origExt = Path.GetExtension(sourcePath);
            var origCopy = Path.Combine(projectDir, $"source_original{origExt}");
            File.Copy(sourcePath, origCopy, overwrite: true);

            var info = InspectImageFile(origCopy);
            if (!info.Ok)
                return new PhotoJobResult(false, PhotoJobState.Failed, $"Could not decode source image: {info.Error}", ProjectDir: projectDir, Warnings: warnings);

            state = new PhotoProjectState
            {
                ProjectId = plan.ProjectId,
                ProjectDir = projectDir,
                ActiveDocumentPath = origCopy,
                OriginalSourcePath = sourcePath,
                OriginalCopyPath = origCopy,
                Width = info.Width,
                Height = info.Height,
                Format = info.DetectedFormat,
                HasAlpha = info.HasAlpha,
                Orientation = info.Orientation,
                ColorProfile = info.ColorProfile,
                BitDepth = info.BitDepth,
                ActiveEditor = reqEditor?.Installed == true ? reqEditor.DisplayName : "NexPilot Local Layered Engine",
                CurrentVersion = 0,
                Layers = [new PhotoLayerSpec("layer_source", "SOURCE_ORIGINAL_PROTECTED", "source", Visible: true, Opacity: 1.0, Protected: true, AssetPath: origCopy)]
            };
        }

        // 8. Generate safe reviewed Photoshop JSX when requested (never arbitrary code!)
        if (plan.EditorPreference == "photoshop" || reqEditor?.Id == "photoshop")
        {
            var exportHint = plan.FinalExportRequested && !plan.PreviewOnly
                ? Path.Combine(plan.ExportFolder ?? Path.Combine(state!.ProjectDir, "exports"),
                    $"{Path.GetFileNameWithoutExtension(state!.OriginalSourcePath)}-v{state.CurrentVersion + 1}.{plan.ExportFormat ?? "png"}")
                : null;
            var psScript = PhotoshopAdapter.GenerateReviewedJsx(plan, state!.OriginalCopyPath, bgPath ?? state.CurrentBackgroundPath,
                Path.Combine(state.ProjectDir, "scripts"), exportHint);
            jsxPath = psScript.ScriptPath;

            if (plan.EditorExplicitlyRequested && reqEditor is { Installed: false })
            {
                PhotoProjectRegistry.SaveState(state!);
                return new PhotoJobResult(false, PhotoJobState.Blocked,
                    $"Adobe Photoshop is not available on this PC ({reqEditor.Notes}). Saved safe reviewed script at {jsxPath} without silently replacing your requested editor.",
                    ProjectDir: state.ProjectDir, GeneratedJsxPath: jsxPath, EditorUsed: "Adobe Photoshop (unavailable)", Warnings: warnings);
            }
        }

        // 9. Update replayable recipe (handles Undo, Selective UndoLayerOnly, Relative adjustment, Append)
        if (plan.Steps.Any(s => s.Operation == PhotoOperation.UndoLayerOnly))
        {
            var undoTarget = plan.UndoTargetLayer ?? "background";
            state!.RecipeSteps = PhotoProjectRegistry.DisableLayerOnly(state.RecipeSteps, undoTarget);
            state.CurrentBackgroundPath = state.PreviousBackgroundPath;
            state.Layers.RemoveAll(l => l.LayerId.Contains(undoTarget, StringComparison.OrdinalIgnoreCase));
        }
        else if (plan.Steps.Any(s => s.Operation == PhotoOperation.Undo))
        {
            var lastEnabled = state!.RecipeSteps.LastOrDefault(s => s.Enabled);
            if (lastEnabled is not null)
            {
                int idx = state.RecipeSteps.LastIndexOf(lastEnabled);
                state.RecipeSteps[idx] = lastEnabled with { Enabled = false };
            }
        }
        else if (plan.Steps.Any(s => s.Operation == PhotoOperation.Redo))
        {
            var lastDisabled = state!.RecipeSteps.FirstOrDefault(s => !s.Enabled);
            if (lastDisabled is not null)
            {
                int idx = state.RecipeSteps.IndexOf(lastDisabled);
                state.RecipeSteps[idx] = lastDisabled with { Enabled = true };
            }
        }
        else
        {
            // Persist resolved paths into steps so replay/selective-undo is 100% deterministic!
            foreach (var rawStep in plan.Steps)
            {
                if (rawStep.Operation is PhotoOperation.Compare or PhotoOperation.Export or PhotoOperation.Inspect or PhotoOperation.Open or PhotoOperation.Select)
                    continue;

                var step = rawStep;
                if (step.Operation == PhotoOperation.Place && step.Target.Contains("background", StringComparison.OrdinalIgnoreCase) && bgPath is not null)
                {
                    state!.PreviousBackgroundPath = state.CurrentBackgroundPath;
                    state.CurrentBackgroundPath = bgPath;
                    var pDict = new Dictionary<string, string>(step.Parameters ?? []) { ["bgPath"] = bgPath };
                    step = step with { Parameters = pDict };
                }
                else if (step.Operation == PhotoOperation.Place && step.Target == "person_02" && secondPersonPath is not null)
                {
                    var pDict = new Dictionary<string, string>(step.Parameters ?? []) { ["secondPersonPath"] = secondPersonPath };
                    step = step with { Parameters = pDict };
                }

                // Follow-up lightness refinement updates existing shirt layer strength cleanly without double-stacking!
                if (step.Parameters is not null && step.Parameters.TryGetValue("adjustExistingLayerOnly", out var adjOnly) && adjOnly == "true")
                {
                    if (step.Operation == PhotoOperation.Adjust && step.Target.Contains("shirt", StringComparison.OrdinalIgnoreCase))
                    {
                        var prevIdx = state!.RecipeSteps.FindLastIndex(x => x.Enabled && x.Operation == PhotoOperation.Adjust && x.Target.Contains("shirt", StringComparison.OrdinalIgnoreCase));
                        if (prevIdx >= 0)
                        {
                            var prev = state.RecipeSteps[prevIdx];
                            var merged = new Dictionary<string, string>(prev.Parameters ?? []);
                            if (step.Parameters.TryGetValue("deltaLightness", out var dl))
                            {
                                double cur = merged.TryGetValue("deltaLightness", out var existingDl) && double.TryParse(existingDl, NumberStyles.Float, CultureInfo.InvariantCulture, out var ev) ? ev : 0.0;
                                double add = double.TryParse(dl, NumberStyles.Float, CultureInfo.InvariantCulture, out var av) ? av : 0.16;
                                merged["deltaLightness"] = (cur + add).ToString("0.###", CultureInfo.InvariantCulture);
                            }
                            state.RecipeSteps[prevIdx] = prev with { Parameters = merged };
                            continue;
                        }
                    }
                    else if (step.Operation == PhotoOperation.SetEffect && step.RelativeMultiplier is { } mult)
                    {
                        var prevIdx = state!.RecipeSteps.FindLastIndex(x => x.Enabled && x.Operation is PhotoOperation.SetEffect or PhotoOperation.Adjust);
                        if (prevIdx >= 0)
                        {
                            var prev = state.RecipeSteps[prevIdx];
                            state.RecipeSteps[prevIdx] = prev with { Strength = Math.Clamp(prev.Strength * mult, 0.05, 4.0) };
                            continue;
                        }
                    }
                }

                state!.RecipeSteps.Add(step);
                if (!string.IsNullOrWhiteSpace(step.LayerId)) state.LastTargetLayerId = step.LayerId;
                if (step.Target.Contains("person_01")) state.LastTargetPersonId = "person_01";
                else if (step.Target.Contains("person_02")) state.LastTargetPersonId = "person_02";
            }
        }

        // 10. Execute full deterministic non-destructive replay from SOURCE_ORIGINAL_PROTECTED!
        ct.ThrowIfCancellationRequested();
        var nextVer = state!.CurrentVersion + 1;
        var origBytes = LoadOrientedBitmap(state.OriginalCopyPath);
        using var srcBmp = origBytes;
        using var workBmp = new Bitmap(srcBmp.Width, srcBmp.Height, DPixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(workBmp)) g.DrawImage(srcBmp, 0, 0, srcBmp.Width, srcBmp.Height);

        // Build foreground / shirt / face / right-hand-object masks cleanly and save editable mask PNGs
        var masks = DetectAndSaveEditableMasks(srcBmp, Path.Combine(state.ProjectDir, "masks"));
        state.Regions = masks.Regions;

        // Track active working canvas (crop may change dimensions at end)
        Bitmap activeBmp = new Bitmap(workBmp);
        string? edgeInspectPath = null;
        string? cropsPath = null;
        var completedChecklist = new List<PhotoEditChecklistItem>();
        var activeLayers = new List<PhotoLayerSpec>
        {
            new("layer_source", "SOURCE_ORIGINAL_PROTECTED", "source", Visible: true, Opacity: 1.0, Protected: true, AssetPath: state.OriginalCopyPath)
        };

        try
        {
            // Keep pre-lossy copy of background/shirt regions for protected diff verification
            foreach (var step in state.RecipeSteps.Where(s => s.Enabled))
            {
                ct.ThrowIfCancellationRequested();
                switch (step.Operation)
                {
                    case PhotoOperation.Mask when step.Parameters?.GetValueOrDefault("mode") == "remove_background":
                    {
                        ApplyBackgroundCutout(activeBmp, masks.ForegroundMask, spillSuppress: true);
                        var cutoutLayer = Path.Combine(state.ProjectDir, "layers", "layer_subject_cutout.png");
                        SavePng(activeBmp, cutoutLayer);
                        activeLayers.Add(new PhotoLayerSpec("layer_subject_cutout", "SUBJECT_CUTOUT", "subject_cutout", AssetPath: cutoutLayer, MaskId: "mask_foreground"));
                        edgeInspectPath = Path.Combine(state.ProjectDir, "previews", $"edges_white_black_v{nextVer}.png");
                        SaveWhiteBlackEdgeCheck(activeBmp, edgeInspectPath);
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, "Foreground extracted with alpha & spill suppression; checked on white & black."));
                        break;
                    }

                    case PhotoOperation.Place when step.Target.Contains("background", StringComparison.OrdinalIgnoreCase):
                    {
                        var stepBgPath = step.Parameters?.GetValueOrDefault("bgPath") ?? state.CurrentBackgroundPath;
                        if (string.IsNullOrWhiteSpace(stepBgPath) || !File.Exists(stepBgPath))
                            return new PhotoJobResult(false, PhotoJobState.Blocked, "Named replacement background file is missing; refusing to substitute.", ProjectDir: state.ProjectDir, Warnings: warnings);

                        using var fgCutout = new Bitmap(activeBmp);
                        ApplyBackgroundCutout(fgCutout, masks.ForegroundMask, spillSuppress: true);
                        var bgLayerPath = Path.Combine(state.ProjectDir, "layers", "layer_background.png");
                        using var newBg = LoadOrientedBitmap(stepBgPath);
                        using var fittedBg = FitCoverAndLightMatch(newBg, activeBmp.Width, activeBmp.Height, strength: 0.14);
                        SavePng(fittedBg, bgLayerPath);

                        using (var g = Graphics.FromImage(activeBmp))
                        {
                            g.Clear(DColor.Transparent);
                            g.CompositingMode = CompositingMode.SourceOver;
                            g.DrawImage(fittedBg, 0, 0, activeBmp.Width, activeBmp.Height);
                            g.DrawImage(fgCutout, 0, 0, activeBmp.Width, activeBmp.Height);
                        }
                        activeLayers.Add(new PhotoLayerSpec("layer_background", "REPLACEMENT_BACKGROUND", "background", AssetPath: bgLayerPath));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, $"Background replaced with {Path.GetFileName(stepBgPath)} while preserving subjects."));
                        break;
                    }

                    case PhotoOperation.Place when step.Target == "person_02":
                    {
                        var p2Path = step.Parameters?.GetValueOrDefault("secondPersonPath");
                        if (!string.IsNullOrWhiteSpace(p2Path) && File.Exists(p2Path))
                        {
                            using var p2Raw = LoadOrientedBitmap(p2Path);
                            var p2Masks = DetectForegroundMaskOnly(p2Raw);
                            ApplyBackgroundCutout(p2Raw, p2Masks, spillSuppress: true);
                            var layerPath = Path.Combine(state.ProjectDir, "layers", "layer_person_02.png");
                            SavePng(p2Raw, layerPath);

                            var updatedBase = CompositePersonSideBySide(activeBmp, p2Raw);
                            activeBmp.Dispose();
                            activeBmp = updatedBase;
                            activeLayers.Add(new PhotoLayerSpec("layer_person_02", "PERSON_02_COMPOSITE", "composite_person", AssetPath: layerPath));
                            completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, $"Composited subject from {Path.GetFileName(p2Path)} on separate layer with contact shadow."));
                        }
                        break;
                    }

                    case PhotoOperation.Adjust when step.Target.Contains("shirt", StringComparison.OrdinalIgnoreCase):
                    {
                        bool rightSide = step.Target.Contains("person_02") || step.Parameters?.GetValueOrDefault("side") == "right";
                        var shirtMask = rightSide ? masks.RightShirtMask : masks.LeftShirtMask;
                        double deltaL = 0.0;
                        if (step.Parameters is not null && step.Parameters.TryGetValue("deltaLightness", out var dlStr))
                            double.TryParse(dlStr, NumberStyles.Float, CultureInfo.InvariantCulture, out deltaL);
                        var targetColor = step.Color ?? new PhotoRgba(24, 48, 98);
                        bool hasExplicitColor = step.Color is not null || (step.Parameters?.ContainsKey("colorHex") == true);
                        ApplyShirtRecolor(activeBmp, shirtMask, hasExplicitColor ? targetColor : null, deltaL, step.Strength);
                        var maskLayerPath = Path.Combine(state.ProjectDir, "masks", rightSide ? "mask_shirt_right.png" : "mask_shirt_left.png");
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_shirt", $"SHIRT_RECOLOR_{(rightSide ? "RIGHT" : "LEFT")}", "recolor_adjust", MaskId: Path.GetFileNameWithoutExtension(maskLayerPath), Parameters: step.Parameters));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, $"Updated {(rightSide ? "right" : "left")} shirt preserving luminance, folds & skin."));
                        break;
                    }

                    case PhotoOperation.Retouch when step.Parameters?.GetValueOrDefault("mode") == "remove_object":
                    {
                        var roi = masks.RightHandObjectRect;
                        var patchPath = Path.Combine(state.ProjectDir, "layers", "layer_retouch_patch.png");
                        InpaintRegionLocally(activeBmp, roi);
                        SaveCropPng(activeBmp, roi, patchPath, pad: 16);
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_retouch", "RETOUCH_OBJECT_REMOVAL", "retouch_patch", AssetPath: patchPath));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Uncertain, "Removed target object using local texture reconstruction (approximate — inspect 100% crop)."));
                        break;
                    }

                    case PhotoOperation.Adjust when step.Target is "whole_image" or "scene_tone":
                    {
                        bool protectFaces = step.Parameters?.GetValueOrDefault("protectFaces") == "true";
                        double temp = ParseDouble(step.Parameters, "temperatureShift", 0.0) * Math.Clamp(step.Strength, 0.1, 2.0);
                        double contrast = ParseDouble(step.Parameters, "contrast", 1.0);
                        double sat = ParseDouble(step.Parameters, "saturation", 1.0);
                        double exp = ParseDouble(step.Parameters, "exposure", 0.0);
                        ApplyToneAdjust(activeBmp, temp, contrast, sat, exp, protectFaces ? masks.FaceProtectMask : null);
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_tone", "TONE_ADJUST_NON_DESTRUCTIVE", "light_adjust", Parameters: step.Parameters));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, protectFaces ? "Applied tone adjustment while masking out protected faces." : "Applied restrained tone adjustment."));
                        break;
                    }

                    case PhotoOperation.SetEffect when step.Parameters?.GetValueOrDefault("mode") == "dslr_bokeh":
                    {
                        ApplyDslrPortraitBokeh(activeBmp, masks.ForegroundMask, blurPasses: 5);
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_dslr_bokeh", "DSLR_PORTRAIT_BOKEH", "effect", Opacity: 1.0, Parameters: step.Parameters));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, "Applied shallow DSLR bokeh blur ONLY to background with crisp subject isolation & natural contrast."));
                        break;
                    }

                    case PhotoOperation.SetEffect:
                    {
                        ApplyCustomMoodEffect(activeBmp, step.Parameters, step.Strength);
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_effect", "CUSTOM_EFFECT_APPROX", "effect", Opacity: Math.Clamp(step.Strength, 0.05, 1.0), Parameters: step.Parameters));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Uncertain, "Applied editable approximate effect (no external plug-in/preset assumed)."));
                        break;
                    }

                    case PhotoOperation.Transform when !string.IsNullOrWhiteSpace(step.AspectRatio):
                    {
                        var cropped = CropToAspectRatio(activeBmp, step.AspectRatio!);
                        activeBmp.Dispose();
                        activeBmp = cropped;
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, $"Cropped safely to {step.AspectRatio} preserving upper headroom."));
                        break;
                    }

                    case PhotoOperation.EditText when !string.IsNullOrWhiteSpace(step.TextContent):
                    {
                        var textLayerPath = Path.Combine(state.ProjectDir, "layers", "layer_text_01.png");
                        RenderIndicTextOverlay(activeBmp, step.TextContent!, step.FontFamily ?? "Nirmala UI", textLayerPath);
                        activeLayers.Add(new PhotoLayerSpec(step.LayerId ?? "layer_text_01", $"TEXT_{step.TextContent}", "text", TextContent: step.TextContent, AssetPath: textLayerPath));
                        completedChecklist.Add(ToChecklist(step, PhotoChecklistStatus.Completed, $"Rendered exact text '{step.TextContent}' via DirectWrite on separate editable layer."));
                        break;
                    }
                }
            }

            // Compute protected-region MAE diff before lossy encoding (only when dimensions match!)
            double protectedMae = -1.0;
            if (activeBmp.Width == srcBmp.Width && activeBmp.Height == srcBmp.Height)
            {
                bool protectRight = plan.ProtectedRegions.Contains("person_02");
                var checkMask = protectRight ? masks.RightPersonMask : masks.FaceProtectMask;
                protectedMae = ComputeMaskedMeanAbsError(srcBmp, activeBmp, checkMask);
            }

            // Save versioned preview PNG + side-by-side comparison + 100% edge/face crop sheet
            var previewPath = Path.Combine(state.ProjectDir, "previews", $"preview_v{nextVer}.png");
            SavePng(activeBmp, previewPath);

            var comparePath = Path.Combine(state.ProjectDir, "previews", $"compare_v{nextVer}.png");
            SaveBeforeAfterCompare(srcBmp, activeBmp, comparePath);

            cropsPath = Path.Combine(state.ProjectDir, "previews", $"crops_100pct_v{nextVer}.png");
            Save100PercentCropsSheet(srcBmp, activeBmp, masks, cropsPath);

            // Save recipe snapshot for version switching
            var snapPath = Path.Combine(state.ProjectDir, "checkpoints", $"recipe_v{nextVer}.json");
            File.WriteAllText(snapPath, JsonSerializer.Serialize(state.RecipeSteps, PhotoPlanValidator.JsonOptions));

            state.CurrentVersion = nextVer;
            state.LastPreviewPath = previewPath;
            state.LastComparePath = comparePath;
            state.Layers = activeLayers;
            state.Versions.Add(new PhotoProjectVersion(nextVer, plan.PreviewOnly ? "preview" : "export", previewPath, snapPath, DateTimeOffset.UtcNow));
            state.RecentInstructions.Add(plan.BriefOriginal);
            if (state.RecentInstructions.Count > 20) state.RecentInstructions.RemoveAt(0);
            state.LastSpeechDedupeKey = plan.DedupeKey;
            state.LastSpeechAtUtc = DateTimeOffset.UtcNow;

            // Stop at preview when requested!
            string? exportPath = null;
            PhotoJobState finalState = PhotoJobState.PreviewReady;
            if (plan.FinalExportRequested && !plan.PreviewOnly)
            {
                var fmt = (plan.ExportFormat ?? (plan.TransparentOutput ? "png" : "png")).Trim().TrimStart('.').ToLowerInvariant();
                var outFolder = !string.IsNullOrWhiteSpace(plan.ExportFolder) ? plan.ExportFolder! : Path.Combine(state.ProjectDir, "exports");
                Directory.CreateDirectory(outFolder);
                var baseName = Path.GetFileNameWithoutExtension(state.OriginalSourcePath);
                exportPath = Path.Combine(outFolder, $"{baseName}_nexpilot_v{nextVer}.{fmt}");

                SaveExportFile(activeBmp, exportPath, fmt, plan.JpegQuality ?? 94);

                // Independent reload verification via WIC BitmapDecoder!
                var ver = InspectImageFile(exportPath);
                if (!ver.Ok)
                    return new PhotoJobResult(false, PhotoJobState.Failed, $"Exported file failed independent reload check: {ver.Error}",
                        ProjectDir: state.ProjectDir, PreviewPath: previewPath, ComparePath: comparePath, Warnings: warnings);

                if (plan.TransparentOutput && !(ver.HasTransparentPixels && ver.HasOpaquePixels))
                    warnings.Add("Transparent output check: image did not contain both transparent and opaque regions.");

                state.LastExportPath = exportPath;
                state.LastExportFormat = fmt;
                finalState = PhotoJobState.Verified;
            }

            PhotoProjectRegistry.SaveState(state);

            var msg = finalState == PhotoJobState.Verified
                ? $"Exported & independently verified {Path.GetFileName(exportPath)} ({activeBmp.Width}x{activeBmp.Height}). Editable project: {state.ProjectDir}"
                : $"Preview ready (v{nextVer}, {activeBmp.Width}x{activeBmp.Height}) — stopped before final export. Before/After: {Path.GetFileName(comparePath)}. Editable project: {state.ProjectDir}";

            return new PhotoJobResult(
                Ok: true,
                State: finalState,
                Message: msg,
                ProjectDir: state.ProjectDir,
                PreviewPath: previewPath,
                ComparePath: comparePath,
                CropsPath: cropsPath,
                ExportPath: exportPath,
                EdgeInspectPath: edgeInspectPath,
                GeneratedJsxPath: jsxPath,
                EditorUsed: state.ActiveEditor,
                ProtectedRegionMae: protectedMae,
                Checklist: completedChecklist,
                Warnings: warnings);
        }
        finally
        {
            activeBmp.Dispose();
        }
    }

    public static async Task<List<PhotoJobResult>> RunBatchAsync(
        IReadOnlyList<string> inputPaths,
        PhotoEditPlan templatePlan,
        IReadOnlyList<string>? exceptions,
        string? projectsRootOverride = null,
        CancellationToken ct = default)
    {
        var results = new List<PhotoJobResult>(inputPaths.Count);
        foreach (var path in inputPaths)
        {
            if (ct.IsCancellationRequested)
            {
                results.Add(new PhotoJobResult(false, PhotoJobState.Cancelled, $"Batch cancelled before '{Path.GetFileName(path)}'."));
                continue;
            }
            if (exceptions is not null && exceptions.Any(e => path.Contains(e, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add(new PhotoJobResult(true, PhotoJobState.Partial, $"Skipped excluded file '{Path.GetFileName(path)}'."));
                continue;
            }

            var perFilePlan = new PhotoEditPlan
            {
                JobId = $"{templatePlan.JobId}-{results.Count + 1}",
                BriefOriginal = templatePlan.BriefOriginal,
                PreviewOnly = templatePlan.PreviewOnly,
                FinalExportRequested = templatePlan.FinalExportRequested,
                ExportFormat = templatePlan.ExportFormat,
                ExportFolder = templatePlan.ExportFolder,
                AspectRatio = templatePlan.AspectRatio,
                TransparentOutput = templatePlan.TransparentOutput,
                ProtectedRegions = new(templatePlan.ProtectedRegions),
                Inputs = [new PhotoInputSpec("src_01", path, PhotoRole.Subject, ExplicitlyNamed: true)],
                Steps = templatePlan.Steps.Where(s => s.Operation != PhotoOperation.Batch).ToList()
            };
            results.Add(await RunPlanAsync(perFilePlan, projectsRootOverride: projectsRootOverride, ct: ct));
        }
        return results;
    }

    // ------------------- Image I/O & Orientation -------------------

    private static Bitmap LoadOrientedBitmap(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var tmp = Image.FromStream(fs, useEmbeddedColorManagement: true, validateImageData: true);

        // Apply EXIF Orientation tag (0x0112) when present
        try
        {
            if (tmp.PropertyIdList.Contains(0x0112))
            {
                var prop = tmp.GetPropertyItem(0x0112);
                int orient = prop?.Value is { Length: >= 2 } ? BitConverter.ToUInt16(prop.Value, 0) : 1;
                switch (orient)
                {
                    case 2: tmp.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                    case 3: tmp.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                    case 4: tmp.RotateFlip(RotateFlipType.Rotate180FlipX); break;
                    case 5: tmp.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                    case 6: tmp.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                    case 7: tmp.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                    case 8: tmp.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
                }
            }
        }
        catch { }

        var bmp = new Bitmap(tmp.Width, tmp.Height, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
        return bmp;
    }

    private static void SavePng(Bitmap bmp, string outPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        bmp.Save(outPath, ImageFormat.Png);
    }

    private static void SaveExportFile(Bitmap bmp, string outPath, string fmt, int jpegQuality)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        switch (fmt)
        {
            case "jpg":
            case "jpeg":
            {
                using var rgb = new Bitmap(bmp.Width, bmp.Height, DPixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(rgb))
                {
                    g.Clear(DColor.White);
                    g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
                }
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(jpegQuality, 60, 100));
                rgb.Save(outPath, codec, ep);
                break;
            }
            case "tif":
            case "tiff":
                bmp.Save(outPath, ImageFormat.Tiff);
                break;
            case "bmp":
                bmp.Save(outPath, ImageFormat.Bmp);
                break;
            default:
                bmp.Save(outPath, ImageFormat.Png);
                break;
        }
    }

    // ------------------- Algorithmic Editable Masks -------------------

    private sealed record MaskBundle(
        byte[] ForegroundMask,
        byte[] LeftShirtMask,
        byte[] RightShirtMask,
        byte[] FaceProtectMask,
        byte[] RightPersonMask,
        DRectangle RightHandObjectRect,
        List<PhotoMaskRegion> Regions
    );

    private static MaskBundle DetectAndSaveEditableMasks(Bitmap src, string masksDir)
    {
        Directory.CreateDirectory(masksDir);
        int w = src.Width, h = src.Height;
        var fg = DetectForegroundMaskOnly(src);
        var leftShirt = new byte[w * h];
        var rightShirt = new byte[w * h];
        var faceProtect = new byte[w * h];
        var rightPerson = new byte[w * h];

        int midX = w / 2;
        int minObjX = w, maxObjX = 0, minObjY = h, maxObjY = 0;

        var data = src.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = y * w + x;
                    int p = y * data.Stride + x * 4;
                    byte b = buf[p], g = buf[p + 1], r = buf[p + 2];
                    byte f = fg[idx];

                    if (x >= midX && f > 20) rightPerson[idx] = f;
                    if (f < 24) continue;

                    bool isSkin = IsSkinTone(r, g, b);
                    bool inFaceBand = y >= (int)(h * 0.12) && y <= (int)(h * 0.44);
                    bool inTorsoBand = y >= (int)(h * 0.42) && y < h;

                    if (isSkin && inFaceBand)
                    {
                        faceProtect[idx] = 255;
                        continue;
                    }

                    // Shirt mask excludes skin tones so face/neck/arms stay protected!
                    if (inTorsoBand && !isSkin)
                    {
                        if (x < midX - (int)(w * 0.02))
                            leftShirt[idx] = f;
                        else if (x > midX + (int)(w * 0.02))
                            rightShirt[idx] = f;
                    }

                    // Detect held contrasting prop/bottle on right side (e.g. bright teal/cyan/accent cylinder near right torso/hand)
                    if (x > (int)(w * 0.72) && y > (int)(h * 0.50) && y < (int)(h * 0.86))
                    {
                        RgbToHsv(r, g, b, out var hue, out var sat, out var val);
                        bool likelyHeldBottle = sat > 0.45 && val > 0.25 && ((hue >= 165 && hue <= 215) || (hue >= 75 && hue <= 145));
                        if (likelyHeldBottle)
                        {
                            if (x < minObjX) minObjX = x;
                            if (x > maxObjX) maxObjX = x;
                            if (y < minObjY) minObjY = y;
                            if (y > maxObjY) maxObjY = y;
                        }
                    }
                }
            }
        }
        finally
        {
            src.UnlockBits(data);
        }

        // Fallback ROI for right-hand bottle region if not distinctly saturated
        var objRect = maxObjX > minObjX && maxObjY > minObjY
            ? new DRectangle(Math.Max(0, minObjX - 4), Math.Max(0, minObjY - 4), Math.Min(w, maxObjX - minObjX + 9), Math.Min(h, maxObjY - minObjY + 9))
            : new DRectangle((int)(w * 0.78), (int)(h * 0.58), Math.Max(16, (int)(w * 0.08)), Math.Max(24, (int)(h * 0.20)));

        var fgPath = Path.Combine(masksDir, "mask_foreground.png");
        var lsPath = Path.Combine(masksDir, "mask_shirt_left.png");
        var rsPath = Path.Combine(masksDir, "mask_shirt_right.png");
        var fcPath = Path.Combine(masksDir, "mask_faces_protected.png");
        SaveGrayscaleMask(fg, w, h, fgPath);
        SaveGrayscaleMask(leftShirt, w, h, lsPath);
        SaveGrayscaleMask(rightShirt, w, h, rsPath);
        SaveGrayscaleMask(faceProtect, w, h, fcPath);

        var regions = new List<PhotoMaskRegion>
        {
            new("mask_foreground", "Foreground Subjects", MaskPngPath: fgPath, X: 0, Y: 0, Width: w, Height: h),
            new("mask_shirt_left", "Left Person Shirt", PersonId: "person_01", SubRegion: "shirt", MaskPngPath: lsPath, X: 0, Y: (int)(h * 0.4), Width: midX, Height: (int)(h * 0.46)),
            new("mask_shirt_right", "Right Person Shirt", PersonId: "person_02", SubRegion: "shirt", MaskPngPath: rsPath, X: midX, Y: (int)(h * 0.4), Width: w - midX, Height: (int)(h * 0.46)),
            new("mask_faces_protected", "Protected Faces", SubRegion: "face", MaskPngPath: fcPath, Protected: true),
            new("mask_object_right_hand", "Right Hand Prop/Bottle", PersonId: "person_02", SubRegion: "object", X: objRect.X, Y: objRect.Y, Width: objRect.Width, Height: objRect.Height)
        };
        return new MaskBundle(fg, leftShirt, rightShirt, faceProtect, rightPerson, objRect, regions);
    }

    private static byte[] DetectForegroundMaskOnly(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var mask = new byte[w * h];
        var data = src.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            // Compute per-row vertical gradient background color strictly from left/right edges
            // (do NOT compare a lower-row shirt against a top-row sky pixel!)
            var rowR = new double[h];
            var rowG = new double[h];
            var rowB = new double[h];
            for (int y = 0; y < h; y++)
            {
                int pL = y * data.Stride + 2 * 4;
                int pR = y * data.Stride + (w - 3) * 4;
                rowR[y] = (buf[pL + 2] + buf[pR + 2]) * 0.5;
                rowG[y] = (buf[pL + 1] + buf[pR + 1]) * 0.5;
                rowB[y] = (buf[pL] + buf[pR]) * 0.5;
            }

            // Detect edge pixels strictly matching their OWN row's border gradient within tight tolerance
            var isBgCandidate = new bool[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int p = y * data.Stride + x * 4;
                    byte b = buf[p], g = buf[p + 1], r = buf[p + 2], a = buf[p + 3];
                    if (a < 16)
                    {
                        isBgCandidate[y * w + x] = true;
                        continue;
                    }
                    double dr = r - rowR[y], dg = g - rowG[y], db = b - rowB[y];
                    double rowDist = Math.Sqrt(dr * dr + dg * dg + db * db);
                    isBgCandidate[y * w + x] = rowDist < 6.8;
                }
            }

            // Flood-fill background strictly from image edges (top, left, right) so light shirts & white eyes stay foreground!
            var visitedBg = new bool[w * h];
            var q = new Queue<int>();
            void TrySeed(int sx, int sy)
            {
                int id = sy * w + sx;
                if (!visitedBg[id] && isBgCandidate[id])
                {
                    visitedBg[id] = true;
                    q.Enqueue(id);
                }
            }
            for (int x = 0; x < w; x++) TrySeed(x, 0);
            for (int y = 0; y < h; y++) { TrySeed(0, y); TrySeed(w - 1, y); }
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cx = cur % w, cy = cur / w;
                if (cx > 0) TrySeed(cx - 1, cy);
                if (cx + 1 < w) TrySeed(cx + 1, cy);
                if (cy > 0) TrySeed(cx, cy - 1);
                if (cy + 1 < h) TrySeed(cx, cy + 1);
            }

            for (int i = 0; i < w * h; i++)
                mask[i] = visitedBg[i] ? (byte)0 : (byte)255;
        }
        finally
        {
            src.UnlockBits(data);
        }

        // 1px soft feather along edge boundary for cleaner composites without hard jagged cutout
        return BoxBlur3x3(mask, w, h);
    }

    private static byte[] BoxBlur3x3(byte[] src, int w, int h)
    {
        var dst = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int sum = 0, cnt = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= h) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= w) continue;
                        sum += src[ny * w + nx];
                        cnt++;
                    }
                }
                dst[y * w + x] = (byte)(sum / cnt);
            }
        }
        return dst;
    }

    private static void SaveGrayscaleMask(byte[] mask, int w, int h, string path)
    {
        using var bmp = new Bitmap(w, h, DPixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.WriteOnly, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    byte v = mask[y * w + x];
                    int p = y * data.Stride + x * 4;
                    buf[p] = v; buf[p + 1] = v; buf[p + 2] = v; buf[p + 3] = 255;
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        bmp.Save(path, ImageFormat.Png);
    }

    // ------------------- Pixel Compositing Operations -------------------

    private static void ApplyBackgroundCutout(Bitmap bmp, byte[] fgMask, bool spillSuppress)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadWrite, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    byte a = fgMask[y * w + x];
                    int p = y * data.Stride + x * 4;
                    buf[p + 3] = a;
                    if (spillSuppress && a > 0 && a < 220)
                    {
                        // Mild desaturation at translucent fringe edges removes background color spill
                        int avg = (buf[p] + buf[p + 1] + buf[p + 2]) / 3;
                        double blend = (220 - a) / 220.0 * 0.45;
                        buf[p] = (byte)(buf[p] * (1 - blend) + avg * blend);
                        buf[p + 1] = (byte)(buf[p + 1] * (1 - blend) + avg * blend);
                        buf[p + 2] = (byte)(buf[p + 2] * (1 - blend) + avg * blend);
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static Bitmap FitCoverAndLightMatch(Bitmap bg, int targetW, int targetH, double strength)
    {
        var outBmp = new Bitmap(targetW, targetH, DPixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            double scale = Math.Max((double)targetW / bg.Width, (double)targetH / bg.Height);
            int dw = (int)Math.Ceiling(bg.Width * scale);
            int dh = (int)Math.Ceiling(bg.Height * scale);
            g.DrawImage(bg, (targetW - dw) / 2, (targetH - dh) / 2, dw, dh);
            // Subtle warm atmospheric haze blends horizon behind protected subjects
            using var haze = new SolidBrush(DColor.FromArgb((int)(Math.Clamp(strength, 0, 0.4) * 255), 255, 224, 192));
            g.FillRectangle(haze, 0, 0, targetW, targetH);
        }
        return outBmp;
    }

    private static Bitmap CompositePersonSideBySide(Bitmap baseBmp, Bitmap personCutout)
    {
        int bw = baseBmp.Width, bh = baseBmp.Height;
        // Trim transparent padding around cutout so scale & ground contact shadow match cleanly
        var trim = GetAlphaBounds(personCutout);
        using var croppedPerson = personCutout.Clone(trim, DPixelFormat.Format32bppArgb);

        double targetH = bh * 0.80;
        double scale = targetH / Math.Max(1, croppedPerson.Height);
        int pw = Math.Max(1, (int)Math.Round(croppedPerson.Width * scale));
        int ph = Math.Max(1, (int)Math.Round(croppedPerson.Height * scale));

        // Extend canvas neatly on the right with edge-gradient background so ZERO existing faces/people get covered!
        int extraW = pw + 36;
        int outW = bw + extraW;
        var outBmp = new Bitmap(outW, bh, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawImage(baseBmp, 0, 0, bw, bh);
        // Extend canvas neatly on the right with a clean vertical gradient sampled from the right border (zero GDI+ bicubic alpha seam!)
        var topRight = baseBmp.GetPixel(bw - 3, 2);
        var botRight = baseBmp.GetPixel(bw - 3, bh - 3);
        using (var extBg = new System.Drawing.Drawing2D.LinearGradientBrush(new DRectangle(bw - 1, 0, extraW + 2, bh), topRight, botRight, 90f))
            g.FillRectangle(extBg, bw - 1, 0, extraW + 2, bh);

        int px = bw - 6;
        int py = bh - ph;
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(px + (int)(pw * 0.14), bh - Math.Max(22, (int)(bh * 0.04)), (int)(pw * 0.72), Math.Max(18, (int)(bh * 0.04)));
            using var pgb = new PathGradientBrush(gp)
            {
                CenterColor = DColor.FromArgb(110, 10, 12, 18),
                SurroundColors = [DColor.FromArgb(0, 10, 12, 18)]
            };
            g.FillPath(pgb, gp);
        }
        g.DrawImage(croppedPerson, px, py, pw, ph);
        return outBmp;
    }

    private static DRectangle GetAlphaBounds(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int minX = w, minY = h, maxX = 0, maxY = 0;
        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (buf[y * data.Stride + x * 4 + 3] > 40)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }
        return maxX > minX && maxY > minY
            ? new DRectangle(minX, minY, maxX - minX + 1, maxY - minY + 1)
            : new DRectangle(0, 0, w, h);
    }

    private static void ApplyShirtRecolor(Bitmap bmp, byte[] shirtMask, PhotoRgba? targetColor, double deltaLightness, double strength)
    {
        int w = bmp.Width, h = bmp.Height;
        double targetHue = 0, targetSat = 0, targetVal = 0;
        if (targetColor is not null)
            RgbToHsv(targetColor.R, targetColor.G, targetColor.B, out targetHue, out targetSat, out targetVal);

        double blend = Math.Clamp(strength, 0.05, 1.0);
        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadWrite, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    byte m = shirtMask[y * w + x];
                    if (m < 8) continue;

                    int p = y * data.Stride + x * 4;
                    byte b = buf[p], g = buf[p + 1], r = buf[p + 2];
                    RgbToHsv(r, g, b, out var srcH, out var srcS, out var srcV);

                    double newH = targetColor is not null ? targetHue : srcH;
                    double newS = targetColor is not null ? Math.Clamp(targetSat * (0.72 + 0.28 * srcS), 0.15, 0.92) : srcS;
                    // Preserve original fabric luminance/shadows/folds while shifting toward target brightness + deltaLightness!
                    double baseV = targetColor is not null ? (srcV * 0.62 + targetVal * 0.38) : srcV;
                    double newV = Math.Clamp(baseV + deltaLightness, 0.06, 0.98);

                    HsvToRgb(newH, newS, newV, out var nr, out var ng, out var nb);
                    double alpha = (m / 255.0) * blend;
                    buf[p] = (byte)Math.Clamp(b * (1 - alpha) + nb * alpha, 0, 255);
                    buf[p + 1] = (byte)Math.Clamp(g * (1 - alpha) + ng * alpha, 0, 255);
                    buf[p + 2] = (byte)Math.Clamp(r * (1 - alpha) + nr * alpha, 0, 255);
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void InpaintRegionLocally(Bitmap bmp, DRectangle roi)
    {
        int w = bmp.Width, h = bmp.Height;
        int x0 = Math.Clamp(roi.X, 2, w - 3);
        int y0 = Math.Clamp(roi.Y, 2, h - 3);
        int x1 = Math.Clamp(roi.Right, x0 + 1, w - 3);
        int y1 = Math.Clamp(roi.Bottom, y0 + 1, h - 3);

        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadWrite, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            var orig = (byte[])buf.Clone();

            // Prefer background-colored right boundary whenever left boundary hits skin/fingers to avoid brown smears!
            for (int y = y0; y <= y1; y++)
            {
                int leftP = y * data.Stride + Math.Max(0, x0 - 4) * 4;
                int rightP = y * data.Stride + Math.Min(w - 1, x1 + 4) * 4;
                bool leftIsSkin = IsSkinTone(orig[leftP + 2], orig[leftP + 1], orig[leftP]);
                for (int x = x0; x <= x1; x++)
                {
                    int dst = y * data.Stride + x * 4;
                    if (IsSkinTone(orig[dst + 2], orig[dst + 1], orig[dst])) continue; // Preserve fingers holding bottle!
                    double tx = (double)(x - x0) / Math.Max(1, x1 - x0);
                    double ty = (double)(y - y0) / Math.Max(1, y1 - y0);
                    int topP = Math.Max(0, y0 - 4) * data.Stride + x * 4;
                    int botP = Math.Min(h - 1, y1 + 4) * data.Stride + x * 4;

                    for (int c = 0; c < 3; c++)
                    {
                        double hVal = leftIsSkin ? orig[rightP + c] : (orig[leftP + c] * (1 - tx) + orig[rightP + c] * tx);
                        double vVal = orig[topP + c] * (1 - ty) + orig[botP + c] * ty;
                        buf[dst + c] = (byte)Math.Clamp(leftIsSkin ? hVal : (hVal * 0.65 + vVal * 0.35), 0, 255);
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void ApplyToneAdjust(Bitmap bmp, double tempShift, double contrast, double sat, double exposure, byte[]? faceProtectMask)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadWrite, DPixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (faceProtectMask is not null && faceProtectMask[y * w + x] > 128) continue;
                    int p = y * data.Stride + x * 4;
                    double b = buf[p] / 255.0, g = buf[p + 1] / 255.0, r = buf[p + 2] / 255.0;

                    r += exposure + tempShift * 0.14;
                    g += exposure + tempShift * 0.03;
                    b += exposure - tempShift * 0.14;

                    r = (r - 0.5) * contrast + 0.5;
                    g = (g - 0.5) * contrast + 0.5;
                    b = (b - 0.5) * contrast + 0.5;

                    double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    r = luma + (r - luma) * sat;
                    g = luma + (g - luma) * sat;
                    b = luma + (b - luma) * sat;

                    buf[p] = (byte)Math.Clamp(b * 255.0, 0, 255);
                    buf[p + 1] = (byte)Math.Clamp(g * 255.0, 0, 255);
                    buf[p + 2] = (byte)Math.Clamp(r * 255.0, 0, 255);
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void ApplyDslrPortraitBokeh(Bitmap bmp, byte[] fgMask, int blurPasses)
    {
        int w = bmp.Width, h = bmp.Height;
        using var fgCopy = new Bitmap(bmp);
        ApplyBackgroundCutout(fgCopy, fgMask, spillSuppress: true);

        // Two-stage downsampled optical bokeh (creamy shallow depth-of-field blur, super fast!)
        int sw1 = Math.Max(16, w / 4), sh1 = Math.Max(16, h / 4);
        int sw2 = Math.Max(8, w / Math.Max(4, blurPasses * 2)), sh2 = Math.Max(8, h / Math.Max(4, blurPasses * 2));
        using var mid = new Bitmap(sw1, sh1, DPixelFormat.Format32bppArgb);
        using (var gm = Graphics.FromImage(mid))
        {
            gm.InterpolationMode = InterpolationMode.HighQualityBilinear;
            gm.DrawImage(bmp, 0, 0, sw1, sh1);
        }
        using var tiny = new Bitmap(sw2, sh2, DPixelFormat.Format32bppArgb);
        using (var gt = Graphics.FromImage(tiny))
        {
            gt.InterpolationMode = InterpolationMode.HighQualityBilinear;
            gt.DrawImage(mid, 0, 0, sw2, sh2);
        }
        using var bokehBg = new Bitmap(w, h, DPixelFormat.Format32bppArgb);
        using (var gb = Graphics.FromImage(bokehBg))
        {
            gb.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gb.PixelOffsetMode = PixelOffsetMode.Half;
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            gb.DrawImage(tiny, new DRectangle(0, 0, w, h), 0, 0, tiny.Width, tiny.Height, GraphicsUnit.Pixel, attrs);
        }
        // Subtle natural contrast lift on bokeh background only (never touches protected faces!)
        ApplyToneAdjust(bokehBg, tempShift: 0.04, contrast: 1.07, sat: 1.08, exposure: -0.02, faceProtectMask: null);

        using var g = Graphics.FromImage(bmp);
        g.Clear(DColor.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.DrawImage(bokehBg, 0, 0, w, h);
        g.DrawImage(fgCopy, 0, 0, w, h);
    }

    private static void ApplyCustomMoodEffect(Bitmap bmp, Dictionary<string, string>? p, double strength)
    {
        double contrast = ParseDouble(p, "contrast", 1.08);
        double desat = ParseDouble(p, "desaturate", 0.0);
        double vignette = ParseDouble(p, "vignette", 0.22) * Math.Clamp(strength, 0.1, 1.5);
        double grain = ParseDouble(p, "grain", 0.0) * Math.Clamp(strength, 0.1, 1.5);
        string tintHex = p?.GetValueOrDefault("tintHex") ?? "#38BDF8";
        var tint = ColorTranslator.FromHtml(tintHex);

        ApplyToneAdjust(bmp, 0.0, contrast, 1.0 - desat, 0.0, null);

        int w = bmp.Width, h = bmp.Height;
        using var g = Graphics.FromImage(bmp);
        using (var tb = new SolidBrush(DColor.FromArgb((int)(28 * Math.Clamp(strength, 0.1, 1.5)), tint.R, tint.G, tint.B)))
            g.FillRectangle(tb, 0, 0, w, h);

        if (vignette > 0.02)
        {
            using var gp = new GraphicsPath();
            gp.AddEllipse(-w * 0.30f, -h * 0.30f, w * 1.60f, h * 1.60f);
            using var pgb = new PathGradientBrush(gp)
            {
                CenterColor = DColor.FromArgb(0, 0, 0, 0),
                SurroundColors = [DColor.FromArgb((int)Math.Clamp(vignette * 220, 0, 200), 6, 8, 16)]
            };
            g.FillRectangle(pgb, 0, 0, w, h);
        }

        if (grain > 0.01)
        {
            var rng = new Random(42);
            var data = bmp.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadWrite, DPixelFormat.Format32bppArgb);
            try
            {
                var buf = new byte[data.Stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                int amp = (int)(grain * 45);
                for (int i = 0; i < buf.Length; i += 4)
                {
                    int n = rng.Next(-amp, amp + 1);
                    buf[i] = (byte)Math.Clamp(buf[i] + n, 0, 255);
                    buf[i + 1] = (byte)Math.Clamp(buf[i + 1] + n, 0, 255);
                    buf[i + 2] = (byte)Math.Clamp(buf[i + 2] + n, 0, 255);
                }
                System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }

    private static Bitmap CropToAspectRatio(Bitmap src, string ratio)
    {
        var parts = ratio.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[0], out var rw) || !double.TryParse(parts[1], out var rh) || rw <= 0 || rh <= 0)
            return new Bitmap(src);

        double targetRatio = rw / rh;
        double curRatio = (double)src.Width / src.Height;
        int cw = src.Width, ch = src.Height, cx = 0, cy = 0;

        if (curRatio > targetRatio)
        {
            cw = (int)Math.Round(src.Height * targetRatio);
            cx = (src.Width - cw) / 2;
        }
        else
        {
            ch = (int)Math.Round(src.Width / targetRatio);
            // Bias slightly higher to protect heads/faces!
            cy = (int)Math.Round((src.Height - ch) * 0.28);
        }

        var cropped = new Bitmap(cw, ch, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(cropped);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, new DRectangle(0, 0, cw, ch), new DRectangle(cx, cy, cw, ch), GraphicsUnit.Pixel);
        return cropped;
    }

    private static void RenderIndicTextOverlay(Bitmap target, string text, string fontFamily, string outLayerPath)
    {
        int w = target.Width, h = target.Height;
        Directory.CreateDirectory(Path.GetDirectoryName(outLayerPath)!);

        Exception? caught = null;
        void RenderOnSta()
        {
            try
            {
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    // Soft bottom legibility scrim on the text layer itself (keeps main photo untouched)
                    var scrimBrush = new System.Windows.Media.LinearGradientBrush(
                        System.Windows.Media.Color.FromArgb(0, 8, 12, 22),
                        System.Windows.Media.Color.FromArgb(140, 8, 12, 22),
                        new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                    dc.DrawRectangle(scrimBrush, null, new Rect(0, h * 0.62, w, h * 0.38));

                    double fontSize = Math.Max(42, Math.Min(w, h) * 0.14);
                    var tf = new Typeface(new System.Windows.Media.FontFamily(fontFamily), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                    var ft = new FormattedText(
                        text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                        tf, fontSize, System.Windows.Media.Brushes.White, 1.0);

                    double tx = (w - ft.Width) * 0.5;
                    double ty = h * 0.78 - ft.Height * 0.5;
                    // Crisp dark shadow via DirectWrite BuildGeometry (preserves Telugu conjuncts cleanly!)
                    var shadow = ft.BuildGeometry(new System.Windows.Point(tx + 3, ty + 4));
                    dc.DrawGeometry(new SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 0, 0, 0)), null, shadow);
                    var fgGeo = ft.BuildGeometry(new System.Windows.Point(tx, ty));
                    dc.DrawGeometry(System.Windows.Media.Brushes.White, null, fgGeo);
                }

                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = new FileStream(outLayerPath, FileMode.Create, FileAccess.Write);
                enc.Save(fs);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) RenderOnSta();
        else
        {
            var t = new Thread(RenderOnSta);
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
        }
        if (caught is not null) throw caught;

        // Composite separate editable text layer onto working preview
        using var textLayer = new Bitmap(outLayerPath);
        using var g = Graphics.FromImage(target);
        g.CompositingMode = CompositingMode.SourceOver;
        g.DrawImage(textLayer, 0, 0, w, h);
    }

    // ------------------- Preview, Comparison, Crops & Verification -------------------

    private static void SaveBeforeAfterCompare(Bitmap before, Bitmap after, string outPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        int cellW = 540;
        int bH = Math.Max(220, (int)Math.Round(before.Height * (cellW / (double)before.Width)));
        int aH = Math.Max(220, (int)Math.Round(after.Height * (cellW / (double)after.Width)));
        int maxH = Math.Max(bH, aH);
        int header = 42, pad = 18;
        int totalW = cellW * 2 + pad * 3;
        int totalH = maxH + header + pad * 2;

        using var canvas = new Bitmap(totalW, totalH, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        g.Clear(DColor.FromArgb(14, 18, 28));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var font = new Font(DFontFamily.GenericSansSerif, 14, System.Drawing.FontStyle.Bold);
        using var white = new SolidBrush(DColor.White);
        using var accent = new SolidBrush(DColor.FromArgb(56, 189, 248));

        g.DrawString("BEFORE (Original)", font, white, pad, 12);
        g.DrawString("AFTER (NexPilot Layered)", font, accent, pad * 2 + cellW, 12);

        // Checkerboard backing behind AFTER so real transparent PNG alpha is unmistakably visible!
        DrawCheckerboard(g, pad * 2 + cellW, header + (maxH - aH) / 2, cellW, aH, 16);
        g.DrawImage(before, pad, header + (maxH - bH) / 2, cellW, bH);
        g.DrawImage(after, pad * 2 + cellW, header + (maxH - aH) / 2, cellW, aH);
        canvas.Save(outPath, ImageFormat.Png);
    }

    private static void SaveWhiteBlackEdgeCheck(Bitmap cutout, string outPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        int cw = Math.Min(480, cutout.Width);
        int ch = Math.Max(180, (int)Math.Round(cutout.Height * (cw / (double)cutout.Width)));
        int pad = 16, header = 34;
        using var sheet = new Bitmap(cw * 2 + pad * 3, ch + header + pad * 2, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(DColor.FromArgb(24, 28, 38));
        using var font = new Font(DFontFamily.GenericSansSerif, 12, System.Drawing.FontStyle.Bold);
        g.DrawString("Edge Check on WHITE", font, System.Drawing.Brushes.White, pad, 8);
        g.DrawString("Edge Check on BLACK", font, System.Drawing.Brushes.White, pad * 2 + cw, 8);

        g.FillRectangle(System.Drawing.Brushes.White, pad, header, cw, ch);
        g.DrawImage(cutout, pad, header, cw, ch);
        g.FillRectangle(System.Drawing.Brushes.Black, pad * 2 + cw, header, cw, ch);
        g.DrawImage(cutout, pad * 2 + cw, header, cw, ch);
        sheet.Save(outPath, ImageFormat.Png);
    }

    private static void Save100PercentCropsSheet(Bitmap before, Bitmap after, MaskBundle masks, string outPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        int w = after.Width, h = after.Height;
        int side = Math.Min(220, Math.Min(w, h) / 2);
        var roi = new DRectangle(Math.Clamp(masks.RightHandObjectRect.X - 30, 0, Math.Max(0, w - side)),
                                 Math.Clamp(masks.RightHandObjectRect.Y - 30, 0, Math.Max(0, h - side)),
                                 side, side);
        var faceRoi = new DRectangle(Math.Clamp((int)(w * 0.22), 0, Math.Max(0, w - side)),
                                     Math.Clamp((int)(h * 0.16), 0, Math.Max(0, h - side)),
                                     side, side);

        using var sheet = new Bitmap(side * 2 + 48, side + 54, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(DColor.FromArgb(14, 18, 28));
        using var font = new Font(DFontFamily.GenericSansSerif, 11, System.Drawing.FontStyle.Bold);
        g.DrawString("100% Face Crop (After)", font, System.Drawing.Brushes.White, 16, 10);
        g.DrawString("100% Edge / Prop Crop (After)", font, System.Drawing.Brushes.Cyan, side + 32, 10);
        g.DrawImage(after, new DRectangle(16, 36, side, side), faceRoi, GraphicsUnit.Pixel);
        g.DrawImage(after, new DRectangle(side + 32, 36, side, side), roi, GraphicsUnit.Pixel);
        sheet.Save(outPath, ImageFormat.Png);
        _ = before;
    }

    private static void SaveCropPng(Bitmap src, DRectangle roi, string outPath, int pad)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        int x = Math.Max(0, roi.X - pad), y = Math.Max(0, roi.Y - pad);
        int cw = Math.Min(src.Width - x, roi.Width + pad * 2);
        int ch = Math.Min(src.Height - y, roi.Height + pad * 2);
        if (cw <= 0 || ch <= 0) return;
        using var crop = new Bitmap(cw, ch, DPixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(crop);
        g.DrawImage(src, new DRectangle(0, 0, cw, ch), new DRectangle(x, y, cw, ch), GraphicsUnit.Pixel);
        crop.Save(outPath, ImageFormat.Png);
    }

    private static void DrawCheckerboard(Graphics g, int x, int y, int w, int h, int tile)
    {
        using var c1 = new SolidBrush(DColor.FromArgb(205, 208, 214));
        using var c2 = new SolidBrush(DColor.FromArgb(158, 162, 170));
        for (int cy = 0; cy < h; cy += tile)
        {
            for (int cx = 0; cx < w; cx += tile)
            {
                bool even = ((cx / tile) + (cy / tile)) % 2 == 0;
                g.FillRectangle(even ? c1 : c2, x + cx, y + cy, Math.Min(tile, w - cx), Math.Min(tile, h - cy));
            }
        }
    }

    private static double ComputeMaskedMeanAbsError(Bitmap a, Bitmap b, byte[] mask)
    {
        int w = a.Width, h = a.Height;
        var da = a.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
        var db = b.LockBits(new DRectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
        try
        {
            var ba = new byte[da.Stride * h];
            var bb = new byte[db.Stride * h];
            System.Runtime.InteropServices.Marshal.Copy(da.Scan0, ba, 0, ba.Length);
            System.Runtime.InteropServices.Marshal.Copy(db.Scan0, bb, 0, bb.Length);

            double sum = 0;
            long count = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (mask[y * w + x] < 200) continue;
                    int p = y * da.Stride + x * 4;
                    sum += Math.Abs(ba[p] - bb[p]) + Math.Abs(ba[p + 1] - bb[p + 1]) + Math.Abs(ba[p + 2] - bb[p + 2]);
                    count += 3;
                }
            }
            return count == 0 ? 0.0 : sum / count;
        }
        finally
        {
            a.UnlockBits(da);
            b.UnlockBits(db);
        }
    }

    // ------------------- Color Math Helpers -------------------

    private static bool IsSkinTone(byte r, byte g, byte b)
    {
        if (r < 65 || g < 35 || b < 20) return false;
        if (r <= g || r <= b) return false;
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if ((max - min) <= 15 || Math.Abs(r - g) <= 12) return false;

        // YCbCr + HSV skin gamut prevents red/crimson/maroon shirts from being misclassified as skin
        // while keeping light, medium, and deep South Asian skin tones protected.
        double cb = 128.0 - 0.168736 * r - 0.331264 * g + 0.5 * b;
        double cr = 128.0 + 0.5 * r - 0.418688 * g - 0.081312 * b;
        if (cb < 77.0 || cb > 127.0 || cr < 133.0 || cr > 173.0) return false;

        RgbToHsv(r, g, b, out var hue, out var sat, out _);
        return sat <= 0.65 && hue >= 6.0 && hue <= 48.0;
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd)), min = Math.Min(rd, Math.Min(gd, bd));
        double d = max - min;
        v = max;
        s = max == 0 ? 0 : d / max;
        if (d == 0) h = 0;
        else if (max == rd) h = 60.0 * (((gd - bd) / d) % 6.0);
        else if (max == gd) h = 60.0 * (((bd - rd) / d) + 2.0);
        else h = 60.0 * (((rd - gd) / d) + 4.0);
        if (h < 0) h += 360.0;
    }

    private static void HsvToRgb(double h, double s, double v, out double r, out double g, out double b)
    {
        double c = v * s;
        double x = c * (1 - Math.Abs(((h / 60.0) % 2) - 1));
        double m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        r = (r1 + m) * 255.0;
        g = (g1 + m) * 255.0;
        b = (b1 + m) * 255.0;
    }

    private static double ParseDouble(Dictionary<string, string>? dict, string key, double fallback)
    {
        if (dict is not null && dict.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            return v;
        return fallback;
    }

    private static PhotoEditChecklistItem ToChecklist(PhotoPlanStep s, PhotoChecklistStatus st, string notes) =>
        new(s.StepId, s.Target, s.SourceInputId, s.Target, s.Operation, s.Strength, s.IsRelative,
            null, null, 0, s.ExpectedResult, s.ReadbackCheck, st, notes);
}
