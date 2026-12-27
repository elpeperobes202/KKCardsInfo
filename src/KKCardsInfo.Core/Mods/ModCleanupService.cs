namespace KKCardsInfo.Core.Mods;

public interface IModFileRemover
{
    void Remove(string filePath);
}

public sealed class PermanentFileRemover : IModFileRemover
{
    public void Remove(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The mod file no longer exists.", filePath);
        File.Delete(filePath);
    }
}

public enum RecycleFileOutcome
{
    Failed = 0,
    Recycled = 1,
    CannotRecycle = 2
}

public readonly record struct RecycleFileResult(RecycleFileOutcome Outcome, string? Error = null);

public interface IRecycleBinService
{
    RecycleFileResult Recycle(string filePath);
}

public sealed record ModRecycleRejection(ModInfo Mod, string? Reason);

public sealed class ModRecycleResult
{
    public IReadOnlyList<ModInfo> Recycled { get; init; } = Array.Empty<ModInfo>();
    public IReadOnlyList<ModRecycleRejection> CannotRecycle { get; init; } = Array.Empty<ModRecycleRejection>();
    public IReadOnlyList<ModCleanupItemResult> Failed { get; init; } = Array.Empty<ModCleanupItemResult>();
    public bool Cancelled { get; init; }
}

public sealed class ModCleanupItemResult
{
    public required ModInfo Mod { get; init; }
    public bool Success { get; init; }
    public string? TargetPath { get; init; }
    public string? TargetFolder { get; init; }
    public string? Error { get; init; }
}

public sealed class ModCleanupResult
{
    public IReadOnlyList<ModCleanupItemResult> Items { get; init; } = Array.Empty<ModCleanupItemResult>();
    public string? UnusedModsFolder { get; init; }
    public bool Cancelled { get; init; }

    public int Succeeded => Items.Count(i => i.Success);
    public int Failed => Items.Count(i => !i.Success);
}

public static class ModCleanupService
{
    public const string UnusedFolderName = "unusedMods";

    public static string? GetUnusedModsDirectory(ModSet modSet)
    {
        if (modSet.Roots.Count == 0)
            return null;

        try
        {
            var firstRoot = NormalizeDirectory(modSet.Roots[0]);
            var parent = Path.GetDirectoryName(firstRoot);
            return string.IsNullOrEmpty(parent) ? null : Path.Combine(parent, UnusedFolderName);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static ModCleanupResult MoveToUnusedMods(
        ModSet modSet,
        IEnumerable<ModInfo> mods,
        CancellationToken cancellationToken = default)
    {
        var items = new List<ModCleanupItemResult>();
        var cancelled = false;
        var unusedRoot = GetUnusedModsDirectory(modSet);
        var rootSubfolders = BuildRootSubfolderMap(modSet);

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

            if (unusedRoot == null)
            {
                items.Add(Failure(mod, "Could not determine the unusedMods destination folder."));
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
                var relative = Path.GetRelativePath(rootPath, mod.FilePath);
                if (Path.IsPathRooted(relative) ||
                    relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                    relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
                {
                    items.Add(Failure(mod, "The mod file is outside its mods folder."));
                    continue;
                }

                var relativeTarget = rootSubfolders.TryGetValue(rootPath, out var subfolder) && !string.IsNullOrEmpty(subfolder)
                    ? Path.Combine(subfolder, relative)
                    : relative;
                targetPath = GetUniquePath(Path.Combine(unusedRoot, relativeTarget));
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

                MoveFileAcrossVolumes(mod.FilePath, targetPath);
                items.Add(new ModCleanupItemResult
                {
                    Mod = mod,
                    Success = true,
                    TargetPath = targetPath,
                    TargetFolder = unusedRoot
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                items.Add(Failure(mod, ex.Message));
            }
        }

        return new ModCleanupResult
        {
            Items = items,
            UnusedModsFolder = unusedRoot,
            Cancelled = cancelled
        };
    }

    public static ModRecycleResult RecycleMods(
        ModSet modSet,
        IEnumerable<ModInfo> mods,
        IRecycleBinService recycleBin,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recycleBin);
        var recycled = new List<ModInfo>();
        var cannotRecycle = new List<ModRecycleRejection>();
        var failed = new List<ModCleanupItemResult>();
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
                failed.Add(Failure(requested, "Mod is not part of the currently loaded mod set."));
                continue;
            }

            var root = FindRoot(modSet, mod.FilePath);
            if (root == null)
            {
                failed.Add(Failure(mod, "Could not determine the mods folder for this file."));
                continue;
            }

            try
            {
                if (!File.Exists(mod.FilePath))
                {
                    failed.Add(Failure(mod, "The mod file no longer exists."));
                    continue;
                }

                var result = recycleBin.Recycle(mod.FilePath);
                switch (result.Outcome)
                {
                    case RecycleFileOutcome.Recycled:
                        recycled.Add(mod);
                        break;
                    case RecycleFileOutcome.CannotRecycle:
                        cannotRecycle.Add(new ModRecycleRejection(mod, result.Error));
                        break;
                    default:
                        failed.Add(Failure(mod, result.Error ?? "Could not move the mod to the Recycle Bin."));
                        break;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                failed.Add(Failure(mod, ex.Message));
            }
        }

        return new ModRecycleResult
        {
            Recycled = recycled,
            CannotRecycle = cannotRecycle,
            Failed = failed,
            Cancelled = cancelled
        };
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

    private static Dictionary<string, string> BuildRootSubfolderMap(ModSet modSet)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalizedRoots = new List<string>();
        foreach (var root in modSet.Roots)
        {
            try
            {
                var normalized = NormalizeDirectory(root);
                if (!normalizedRoots.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    normalizedRoots.Add(normalized);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        if (normalizedRoots.Count == 0)
            return map;

        map[normalizedRoots[0]] = string.Empty;
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < normalizedRoots.Count; i++)
        {
            var root = normalizedRoots[i];
            var baseName = Path.GetFileName(root);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = $"root{i}";
            baseName = SanitizeFolderName(baseName);
            var candidate = baseName;
            var suffix = 2;
            while (!usedNames.Add(candidate))
            {
                candidate = $"{baseName} ({suffix})";
                suffix++;
            }
            map[root] = candidate;
        }

        return map;
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (var ch in name)
            builder.Append(invalid.Contains(ch) ? '_' : ch);
        var result = builder.ToString().Trim();
        return string.IsNullOrEmpty(result) ? "root" : result;
    }

    private static void MoveFileAcrossVolumes(string sourcePath, string targetPath)
    {
        var sourceRoot = Path.GetPathRoot(Path.GetFullPath(sourcePath));
        var targetRoot = Path.GetPathRoot(Path.GetFullPath(targetPath));
        if (string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(sourcePath, targetPath);
            return;
        }

        File.Copy(sourcePath, targetPath, overwrite: false);
        try
        {
            File.Delete(sourcePath);
        }
        catch
        {
            try
            {
                File.Delete(targetPath);
            }
            catch
            {
            }
            throw;
        }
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
