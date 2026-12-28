using System.Text.Json;

namespace NexPilot.Core;

public sealed record BlenderReferenceResolution(
    bool Found,
    bool Ambiguous,
    List<BlenderSceneObjectRecord> Matches,
    string? Question = null
);

/// <summary>
/// Tracks stable object IDs, aliases, creation order, checkpoints, undo history,
/// approved versions and active shot/frame range across turns.
/// Resolves "that one", "the second boat", "its front wheel", "రెండో పడవ", "ముందు చేసిన మోడల్".
/// </summary>
public static class BlenderSceneRegistry
{
    public static string StateFileName => "scene_state.json";

    public static BlenderProjectState? LoadState(string projectDir)
    {
        var path = Path.Combine(projectDir, StateFileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<BlenderProjectState>(File.ReadAllText(path), BlenderPlanValidator.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveState(BlenderProjectState state)
    {
        Directory.CreateDirectory(state.ProjectDir);
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        var path = Path.Combine(state.ProjectDir, StateFileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, BlenderPlanValidator.JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public static string? FindLatestProjectDir(string projectsRoot)
    {
        if (!Directory.Exists(projectsRoot)) return null;
        try
        {
            return Directory.EnumerateFiles(projectsRoot, StateFileName, SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault()?.DirectoryName;
        }
        catch
        {
            return null;
        }
    }

    public static BlenderReferenceResolution ResolveReference(BlenderProjectState state, string spokenRef)
    {
        if (state.Objects.Count == 0)
            return new BlenderReferenceResolution(false, false, [], "No objects exist in the active Blender scene yet.");

        var raw = (spokenRef ?? "").Trim();
        var lower = raw.ToLowerInvariant();

        // "that one" / "ముందు చేసిన మోడల్" / last targeted object
        if ((lower.Contains("that one") || lower.Contains("ముందు చేసిన") || lower.Contains("previous model")) &&
            !string.IsNullOrWhiteSpace(state.LastTargetId))
        {
            var last = state.Objects.FirstOrDefault(o => o.ObjectId.Equals(state.LastTargetId, StringComparison.OrdinalIgnoreCase));
            if (last is not null)
                return new BlenderReferenceResolution(true, false, [last]);
        }

        // Match by object kind/alias first
        var candidates = state.Objects.Where(o =>
            o.Aliases.Any(a => !string.IsNullOrWhiteSpace(a) && lower.Contains(a, StringComparison.OrdinalIgnoreCase)) ||
            lower.Contains(o.Kind, StringComparison.OrdinalIgnoreCase) ||
            lower.Contains(o.BlenderName, StringComparison.OrdinalIgnoreCase) ||
            lower.Contains(o.ObjectId, StringComparison.OrdinalIgnoreCase)).ToList();

        // Specific sub-part match (e.g. "front wheel")
        if (lower.Contains("front wheel") || lower.Contains("ముందు చక్ర"))
        {
            var fw = state.Objects.Where(o => o.Aliases.Any(a => a.Contains("front_wheel", StringComparison.OrdinalIgnoreCase) || a.Contains("wheel", StringComparison.OrdinalIgnoreCase)) ||
                                              o.BlenderName.Contains("Wheel", StringComparison.OrdinalIgnoreCase)).ToList();
            if (fw.Count > 0) candidates = fw;
        }

        if (candidates.Count == 0)
            return new BlenderReferenceResolution(false, false, [], $"Could not find a matching object for '{raw}' in the active scene.");

        int ordinal = BlenderIntentParser.ExtractOrdinalIndex(raw);
        if (ordinal > 0 && ordinal <= candidates.Count)
        {
            var ordered = candidates.OrderBy(c => c.CreationOrder).ToList();
            return new BlenderReferenceResolution(true, false, [ordered[ordinal - 1]]);
        }

        if (candidates.Count == 1)
            return new BlenderReferenceResolution(true, false, candidates);

        // Multiple matches still remain — ask ONE short clarifying question instead of guessing!
        var names = string.Join(", ", candidates.Take(4).Select(c => $"{c.BlenderName} ({c.ObjectId})"));
        return new BlenderReferenceResolution(true, true, candidates,
            $"Multiple objects match: {names}. Which one should I change?");
    }

    public static string? ResolveNamedAssetInFolder(string folder, string fileName, bool noSubstitute = true)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) || string.IsNullOrWhiteSpace(fileName))
            return null;
        try
        {
            var exact = Directory.EnumerateFiles(folder, fileName, SearchOption.AllDirectories).FirstOrDefault();
            if (exact is not null) return exact;
            var ci = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                .FirstOrDefault(p => Path.GetFileName(p).Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (ci is not null) return ci;
            return noSubstitute ? null : Directory.EnumerateFiles(folder, "*.*", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }
}
