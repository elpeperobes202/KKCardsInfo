namespace KKCardsInfo.Core.Mods;

public interface IModFileRemover
{
    void Remove(string filePath);
}

public sealed class ModCleanupItemResult
{
    public required ModInfo Mod { get; init; }
    public bool Success { get; init; }
    public string? TargetPath { get; init; }
    public string? Error { get; init; }
}

public sealed class ModCleanupResult
{
    public IReadOnlyList<ModCleanupItemResult> Items { get; init; } = Array.Empty<ModCleanupItemResult>();
    public bool Cancelled { get; init; }

    public int Succeeded => Items.Count(i => i.Success);
    public int Failed => Items.Count(i => !i.Success);
}

public static class ModCleanupService
{
    public const string UnusedFolderName = "unusedMods";

    public static ModCleanupResult MoveToUnusedMods(
        ModSet modSet,
        IEnumerable<ModInfo> mods,
        CancellationToken cancellationToken = default)
    {
        var items = new List<ModCleanupItemResult>();
        var cancelled = false;

        foreach (var requested in mods)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var mod = ValidateRequestedMod(modSet, requested);
            if (mod == null)
            {
                items.Add(Failure(requested, "Mod is not part of the currently loaded mod set."));
                continue;
            }

            var root = FindRoot(modSet, mod.FilePath);
            if (root == null)
            {
                items.Add(Failure(mod, "Could not determine the mods folder for this file."));
                continue;
            }

            string targetPath;
            try
            {
                var rootPath = NormalizeDirectory(root);
                var parent = Path.GetDirectoryName(rootPath);
                if (string.IsNullOrEmpty(parent))
                {
                    items.Add(Failure(mod, "The mods folder has no parent directory for unusedMods."));
                    continue;
                }

                var quarantineRoot = Path.Combine(parent, UnusedFolderName);
                var relative = Path.GetRelativePath(rootPath, mod.FilePath);
                if (Path.IsPathRooted(relative) ||
                    relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                    relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
                {
                    items.Add(Failure(mod, "The mod file is outside its mods folder."));
                    continue;
                }

                targetPath = GetUniquePath(Path.Combine(quarantineRoot, relative));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                items.Add(Failure(mod, ex.Message));
                continue;
            }

            try
            {
                if (!File.Exists(mod.FilePath))
                {
                    items.Add(Failure(mod, "The mod file no longer exists."));
                    continue;
                }

                var targetDirectory = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDirectory))
                    Directory.CreateDirectory(targetDirectory);

                File.Move(mod.FilePath, targetPath);
                items.Add(new ModCleanupItemResult { Mod = mod, Success = true, TargetPath = targetPath });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                items.Add(Failure(mod, ex.Message));
            }
        }

        return new ModCleanupResult { Items = items, Cancelled = cancelled };
    }

    public static ModCleanupResult DeleteMods(
        ModSet modSet,
        IEnumerable<ModInfo> mods,
        IModFileRemover remover,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(remover);
        var items = new List<ModCleanupItemResult>();
        var cancelled = false;

        foreach (var requested in mods)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var mod = ValidateRequestedMod(modSet, requested);
            if (mod == null)
            {
                items.Add(Failure(requested, "Mod is not part of the currently loaded mod set."));
                continue;
            }

            var root = FindRoot(modSet, mod.FilePath);
            if (root == null)
            {
                items.Add(Failure(mod, "Could not determine the mods folder for this file."));
                continue;
            }

            try
            {
                if (!File.Exists(mod.FilePath))
                {
                    items.Add(Failure(mod, "The mod file no longer exists."));
                    continue;
                }

                remover.Remove(mod.FilePath);
                items.Add(new ModCleanupItemResult { Mod = mod, Success = true });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                items.Add(Failure(mod, ex.Message));
            }
        }

        return new ModCleanupResult { Items = items, Cancelled = cancelled };
    }

    private static ModInfo? ValidateRequestedMod(ModSet modSet, ModInfo requested)
    {
        var actual = modSet.Mods.FirstOrDefault(m =>
            string.Equals(m.FilePath, requested.FilePath, StringComparison.OrdinalIgnoreCase));
        if (actual == null || actual.IsDisabled)
            return null;
        return actual;
    }

    private static string? FindRoot(ModSet modSet, string filePath)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        string? best = null;
        var bestLength = -1;
        foreach (var root in modSet.Roots)
        {
            try
            {
                var normalized = NormalizeDirectory(root);
                if (!fullPath.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(fullPath, normalized, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (normalized.Length > bestLength)
                {
                    best = normalized;
                    bestLength = normalized.Length;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        return best;
    }

    private static string NormalizeDirectory(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string GetUniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            return path;

        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
    }

    private static ModCleanupItemResult Failure(ModInfo mod, string error) =>
        new() { Mod = mod, Success = false, Error = error };
}
