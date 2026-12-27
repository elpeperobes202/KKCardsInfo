using KKCardsInfo.Core.Mods;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class ModCleanupServiceTests
{
    [Fact]
    public void MoveToUnusedMods_moves_selected_files_to_sibling_unusedMods_and_preserves_structure()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var source = Path.Combine(root, "nested", "unused.zipmod");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, "mod");
            var set = SetWith(root, Mod(source, "nested/unused.zipmod"));

            var result = ModCleanupService.MoveToUnusedMods(set, set.Mods);

            var item = Assert.Single(result.Items);
            Assert.True(item.Success, item.Error);
            Assert.False(File.Exists(source));
            var expected = Path.Combine(baseDir, "game", "unusedMods", "nested", "unused.zipmod");
            Assert.Equal(expected, item.TargetPath);
            Assert.True(File.Exists(expected));
            Assert.False(result.Cancelled);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void MoveToUnusedMods_creates_unique_name_on_collision()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var source = Path.Combine(root, "mod.zipmod");
            Directory.CreateDirectory(root);
            File.WriteAllText(source, "new");
            var quarantineDir = Path.Combine(baseDir, "game", "unusedMods");
            Directory.CreateDirectory(quarantineDir);
            File.WriteAllText(Path.Combine(quarantineDir, "mod.zipmod"), "existing");
            var set = SetWith(root, Mod(source, "mod.zipmod"));

            var result = ModCleanupService.MoveToUnusedMods(set, set.Mods);

            var item = Assert.Single(result.Items);
            Assert.True(item.Success, item.Error);
            Assert.Equal(Path.Combine(quarantineDir, "mod (1).zipmod"), item.TargetPath);
            Assert.True(File.Exists(Path.Combine(quarantineDir, "mod.zipmod")));
            Assert.Equal("new", File.ReadAllText(item.TargetPath!));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void MoveToUnusedMods_uses_one_unusedMods_folder_and_root_subfolders()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var rootA = Path.Combine(baseDir, "game", "mods");
            var rootB = Path.Combine(baseDir, "other", "mods2");
            var fileA = Path.Combine(rootA, "a.zipmod");
            var fileB = Path.Combine(rootB, "nested", "b.zipmod");
            Directory.CreateDirectory(Path.GetDirectoryName(fileA)!);
            Directory.CreateDirectory(Path.GetDirectoryName(fileB)!);
            File.WriteAllText(fileA, "a");
            File.WriteAllText(fileB, "b");
            var set = new ModSet
            {
                Roots = new[] { rootA, rootB },
                Mods = new[] { Mod(fileA, "a.zipmod"), Mod(fileB, "nested/b.zipmod") }
            };

            var expectedUnused = Path.Combine(baseDir, "game", "unusedMods");
            var result = ModCleanupService.MoveToUnusedMods(set, set.Mods);

            Assert.Equal(2, result.Succeeded);
            Assert.Equal(expectedUnused, result.UnusedModsFolder);
            Assert.All(result.Items, item => Assert.Equal(expectedUnused, item.TargetFolder));
            Assert.True(File.Exists(Path.Combine(expectedUnused, "a.zipmod")));
            Assert.True(File.Exists(Path.Combine(expectedUnused, "mods2", "nested", "b.zipmod")));
            Assert.False(Directory.Exists(Path.Combine(baseDir, "other", "unusedMods")));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void MoveToUnusedMods_rejects_disabled_or_foreign_mods()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var source = Path.Combine(root, "mod.zipmod");
            Directory.CreateDirectory(root);
            File.WriteAllText(source, "x");
            var disabled = Mod(source, "mod.zipmod");
            disabled = new ModInfo
            {
                Guid = disabled.Guid,
                FilePath = disabled.FilePath,
                RelativePath = disabled.RelativePath,
                IsDisabled = true
            };
            var set = SetWith(root, disabled);
            var foreign = Mod(Path.Combine(baseDir, "foreign.zipmod"), "foreign.zipmod");

            var result = ModCleanupService.MoveToUnusedMods(set, new[] { disabled, foreign });

            Assert.Equal(2, result.Failed);
            Assert.True(File.Exists(source));
            Assert.False(Directory.Exists(Path.Combine(baseDir, "game", "unusedMods")));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void DeleteMods_invokes_remover_and_reports_failures()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var fileA = Path.Combine(root, "a.zipmod");
            var fileB = Path.Combine(root, "b.zipmod");
            Directory.CreateDirectory(root);
            File.WriteAllText(fileA, "a");
            File.WriteAllText(fileB, "b");
            var set = SetWith(root, Mod(fileA, "a.zipmod"), Mod(fileB, "b.zipmod"));
            var remover = new RecordingRemover(fileB);

            var result = ModCleanupService.DeleteMods(set, set.Mods, remover);

            Assert.Equal(1, result.Succeeded);
            Assert.Equal(1, result.Failed);
            Assert.Equal(new[] { fileA, fileB }, remover.Attempted);
            Assert.Contains(result.Items, i => i.Success && i.Mod.FilePath == fileA);
            Assert.Contains(result.Items, i => !i.Success && i.Mod.FilePath == fileB && !string.IsNullOrWhiteSpace(i.Error));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void RecycleMods_classifies_outcomes_without_touching_unrecyclable_files()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var fileA = Path.Combine(root, "a.zipmod");
            var fileB = Path.Combine(root, "b.zipmod");
            var fileC = Path.Combine(root, "c.zipmod");
            Directory.CreateDirectory(root);
            File.WriteAllText(fileA, "a");
            File.WriteAllText(fileB, "b");
            File.WriteAllText(fileC, "c");
            var set = SetWith(root, Mod(fileA, "a.zipmod"), Mod(fileB, "b.zipmod"), Mod(fileC, "c.zipmod"));
            var service = new FakeRecycleBinService(path =>
                path == fileA ? new RecycleFileResult(RecycleFileOutcome.Recycled) :
                path == fileB ? new RecycleFileResult(RecycleFileOutcome.CannotRecycle, "Too large for Recycle Bin.") :
                new RecycleFileResult(RecycleFileOutcome.Failed, "File is locked."));

            var result = ModCleanupService.RecycleMods(set, set.Mods, service);

            Assert.Single(result.Recycled);
            Assert.Equal(fileA, result.Recycled[0].FilePath);
            var rejection = Assert.Single(result.CannotRecycle);
            Assert.Equal(fileB, rejection.Mod.FilePath);
            Assert.Equal("Too large for Recycle Bin.", rejection.Reason);
            var failure = Assert.Single(result.Failed);
            Assert.Equal(fileC, failure.Mod.FilePath);
            Assert.Equal("File is locked.", failure.Error);
            Assert.False(result.Cancelled);
            Assert.True(File.Exists(fileB));
            Assert.True(File.Exists(fileC));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void RecycleMods_reports_missing_files_and_respects_cancellation()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var missing = Path.Combine(root, "missing.zipmod");
            Directory.CreateDirectory(root);
            var set = SetWith(root, Mod(missing, "missing.zipmod"));
            var service = new FakeRecycleBinService(_ => new RecycleFileResult(RecycleFileOutcome.Recycled));

            var result = ModCleanupService.RecycleMods(set, set.Mods, service);
            Assert.Single(result.Failed);
            Assert.Contains("no longer exists", result.Failed[0].Error, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(service.Attempted);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var canceled = ModCleanupService.RecycleMods(set, set.Mods, service, cts.Token);
            Assert.True(canceled.Cancelled);
            Assert.Empty(canceled.Failed);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void Operations_stop_when_cancelled_and_keep_partial_result()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "game", "mods");
            var fileA = Path.Combine(root, "a.zipmod");
            Directory.CreateDirectory(root);
            File.WriteAllText(fileA, "a");
            var set = SetWith(root, Mod(fileA, "a.zipmod"));
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = ModCleanupService.MoveToUnusedMods(set, set.Mods, cts.Token);

            Assert.True(result.Cancelled);
            Assert.Empty(result.Items);
            Assert.True(File.Exists(fileA));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    private static ModSet SetWith(string root, params ModInfo[] mods) => new()
    {
        Roots = new[] { Path.GetFullPath(root) },
        Mods = mods
    };

    private static ModInfo Mod(string filePath, string relativePath) => new()
    {
        Guid = "com.example." + Path.GetFileNameWithoutExtension(filePath),
        FilePath = Path.GetFullPath(filePath),
        RelativePath = relativePath,
        IsActive = true
    };

    private sealed class FakeRecycleBinService : IRecycleBinService
    {
        private readonly Func<string, RecycleFileResult> _handler;
        public List<string> Attempted { get; } = new();

        public FakeRecycleBinService(Func<string, RecycleFileResult> handler)
        {
            _handler = handler;
        }

        public RecycleFileResult Recycle(string filePath)
        {
            Attempted.Add(filePath);
            return _handler(filePath);
        }
    }

    private sealed class RecordingRemover : IModFileRemover
    {
        private readonly string _throwFor;
        public List<string> Attempted { get; } = new();

        public RecordingRemover(string throwFor)
        {
            _throwFor = throwFor;
        }

        public void Remove(string filePath)
        {
            Attempted.Add(filePath);
            if (string.Equals(filePath, _throwFor, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Simulated recycle-bin failure.");
        }
    }
}
