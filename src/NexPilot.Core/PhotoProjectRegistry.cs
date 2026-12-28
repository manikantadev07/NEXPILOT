using System.Text.Json;

namespace NexPilot.Core;

/// <summary>
/// Non-destructive versioned photo project store under Documents\NexPilot\PhotoProjects.
/// Never overwrites user originals; never substitutes a recent photo for a missing named file;
/// returns numbered disambiguation candidates when multiple files match; supports selective
/// single-layer undo by rebuilding the replayable recipe without the undone layer.
/// </summary>
public static class PhotoProjectRegistry
{
    public const string StateFileName = "project_state.json";
    public const string RecipeFileName = "recipe.json";
    private static readonly string[] SupportedImageExts = [".png", ".jpg", ".jpeg", ".webp", ".tif", ".tiff", ".bmp", ".heic", ".psd", ".cr2", ".nef", ".arw"];

    public static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexPilot", "PhotoProjects");

    public static string BriefsRoot => Path.Combine(ProjectsRoot, "_briefs");

    public static string SaveLongBrief(string jobId, string briefText, string? briefsRootOverride = null)
    {
        var root = briefsRootOverride ?? BriefsRoot;
        Directory.CreateDirectory(root);
        var safe = SanitizeSlug(jobId, "brief");
        var path = Path.Combine(root, $"{safe}.txt");
        File.WriteAllText(path, briefText ?? "");
        return path;
    }

    public static string? LoadLongBrief(string briefId, string? briefsRootOverride = null)
    {
        if (string.IsNullOrWhiteSpace(briefId)) return null;
        var safe = SanitizeSlug(briefId, "");
        if (string.IsNullOrWhiteSpace(safe)) return null;
        var path = Path.Combine(briefsRootOverride ?? BriefsRoot, $"{safe}.txt");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public static PhotoProjectState? LoadState(string projectDir)
    {
        var path = Path.Combine(projectDir, StateFileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<PhotoProjectState>(File.ReadAllText(path), PhotoPlanValidator.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveState(PhotoProjectState state)
    {
        Directory.CreateDirectory(state.ProjectDir);
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        var path = Path.Combine(state.ProjectDir, StateFileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, PhotoPlanValidator.JsonOptions));
        File.Move(tmp, path, overwrite: true);

        var recipePath = Path.Combine(state.ProjectDir, RecipeFileName);
        var rTmp = recipePath + ".tmp";
        File.WriteAllText(rTmp, JsonSerializer.Serialize(state.RecipeSteps, PhotoPlanValidator.JsonOptions));
        File.Move(rTmp, recipePath, overwrite: true);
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
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves a photo by path or spoken name strictly inside permitted folders.
    /// NEVER substitutes a recent photo when a named file is missing!
    /// Returns numbered candidates when more than one file matches.
    /// </summary>
    public static PhotoResolutionResult ResolveNamedPhoto(string? queryOrPath, IEnumerable<string> permittedDirs, bool explicitlyNamed)
    {
        var q = (queryOrPath ?? "").Trim().Trim('"', '\'', '“', '”');
        if (string.IsNullOrWhiteSpace(q))
            return new PhotoResolutionResult(false, false, false, [], Error: "No photo path or name provided.");

        // 1. Direct existing path
        if (Path.IsPathRooted(q) && File.Exists(q))
        {
            var fi = new FileInfo(q);
            return new PhotoResolutionResult(true, false, false,
                [new PhotoCandidateFile(1, fi.FullName, fi.Name, fi.DirectoryName ?? "", fi.Length, fi.LastWriteTimeUtc)]);
        }

        // If user supplied a rooted path that does not exist — refuse cleanly, NEVER substitute!
        if (Path.IsPathRooted(q))
        {
            return new PhotoResolutionResult(false, false, true, [],
                Error: $"Requested photo not found at '{q}'. Refusing to substitute a different recent photo.");
        }

        var token = Path.GetFileNameWithoutExtension(q).ToLowerInvariant();
        var fullNameLower = Path.GetFileName(q).ToLowerInvariant();
        var exactMatches = new List<FileInfo>();
        var partialMatches = new List<FileInfo>();

        foreach (var dir in permittedDirs.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    var ext = Path.GetExtension(file);
                    if (!SupportedImageExts.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
                    var fi = new FileInfo(file);
                    if (fi.Name.Equals(fullNameLower, StringComparison.OrdinalIgnoreCase) ||
                        Path.GetFileNameWithoutExtension(fi.Name).Equals(token, StringComparison.OrdinalIgnoreCase))
                    {
                        exactMatches.Add(fi);
                    }
                    else if (token.Length >= 2 && MatchesKeywords(fi.Name.ToLowerInvariant(), token))
                    {
                        partialMatches.Add(fi);
                    }
                }
            }
            catch { }
        }

        var chosen = exactMatches.Count > 0 ? exactMatches : partialMatches;
        if (chosen.Count == 0)
        {
            return new PhotoResolutionResult(false, false, explicitlyNamed, [],
                Error: explicitlyNamed
                    ? $"Named file '{q}' was not found in permitted folders. Refusing to substitute a recent photo."
                    : $"No matching photo found for '{q}'.");
        }

        var ordered = chosen.OrderByDescending(f => f.LastWriteTimeUtc).Take(8)
            .Select((fi, i) => new PhotoCandidateFile(i + 1, fi.FullName, fi.Name, fi.DirectoryName ?? "", fi.Length, fi.LastWriteTimeUtc))
            .ToList();

        if (ordered.Count == 1)
            return new PhotoResolutionResult(true, false, false, ordered);

        var question = ordered.Count == 2
            ? $"Multiple files match '{q}': 1) {ordered[0].FileName} ({ordered[0].DirectoryName}), 2) {ordered[1].FileName} ({ordered[1].DirectoryName}). మొదటిదా, రెండోదా?"
            : $"Found {ordered.Count} matching files for '{q}': {string.Join(", ", ordered.Select(c => $"{c.Number}) {c.FileName}"))}. ఏ నంబర్ ఫైల్ వాడాలి?";
        return new PhotoResolutionResult(true, true, false, ordered, Question: question);
    }

    /// <summary>
    /// Removes only the targeted layer step (e.g. background replacement) from the replayable recipe
    /// while preserving all independent later steps (e.g. left shirt recolor).
    /// </summary>
    public static List<PhotoPlanStep> DisableLayerOnly(IReadOnlyList<PhotoPlanStep> steps, string undoTargetLayer)
    {
        var t = (undoTargetLayer ?? "").Trim().ToLowerInvariant();
        var updated = new List<PhotoPlanStep>(steps.Count);
        foreach (var s in steps)
        {
            bool match = t switch
            {
                "background" => s.Operation == PhotoOperation.Place && s.Target.Contains("background", StringComparison.OrdinalIgnoreCase)
                                || (s.LayerId?.Contains("background", StringComparison.OrdinalIgnoreCase) ?? false),
                _ => s.Target.Contains(t, StringComparison.OrdinalIgnoreCase) || (s.LayerId?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
            };
            updated.Add(match ? s with { Enabled = false } : s);
        }
        return updated;
    }

    public static bool ShouldSkipDuplicateSpeech(PhotoProjectState? state, string? dedupeKey, DateTimeOffset nowUtc, int windowSeconds = 3)
    {
        if (state is null || string.IsNullOrWhiteSpace(dedupeKey) || state.LastSpeechAtUtc is null)
            return false;
        return string.Equals(state.LastSpeechDedupeKey, dedupeKey, StringComparison.Ordinal) &&
               (nowUtc - state.LastSpeechAtUtc.Value).TotalSeconds < windowSeconds;
    }

    public static string CreateVersionedProjectDir(string baseSlug, string? rootOverride = null)
    {
        var root = rootOverride ?? ProjectsRoot;
        Directory.CreateDirectory(root);
        var slug = SanitizeSlug(baseSlug, "photo-project");
        var dir = Path.Combine(root, $"{slug}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "layers"));
        Directory.CreateDirectory(Path.Combine(dir, "masks"));
        Directory.CreateDirectory(Path.Combine(dir, "previews"));
        Directory.CreateDirectory(Path.Combine(dir, "exports"));
        Directory.CreateDirectory(Path.Combine(dir, "checkpoints"));
        Directory.CreateDirectory(Path.Combine(dir, "scripts"));
        return dir;
    }

    public static string SanitizeSlug(string? raw, string fallback)
    {
        var s = new string((raw ?? "").Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-')
            .ToArray());
        s = string.Join("-", s.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (s.Length > 40) s = s[..40].Trim('-');
        return string.IsNullOrWhiteSpace(s) ? fallback : s;
    }

    private static bool MatchesKeywords(string fileNameLower, string queryLower)
    {
        var parts = queryLower.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Length >= 2)
            .ToList();
        if (parts.Count == 0) return false;
        return parts.All(p => fileNameLower.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}
