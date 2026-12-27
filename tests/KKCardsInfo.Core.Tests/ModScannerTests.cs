using System.IO.Compression;
using System.Text;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class ModScannerTests
{
    [Fact]
    public void Discovers_only_supported_archives_recursively_and_marks_disabled_files()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var nested = Path.Combine(root, "nested", "deep");
            Directory.CreateDirectory(nested);
            WriteMod(Path.Combine(root, "active.zipmod"), Manifest("com.example.active"));
            WriteMod(Path.Combine(root, "nested", "active2.zip"), Manifest("com.example.active2"));
            WriteMod(Path.Combine(nested, "disabled.zi_mod"), Manifest("com.example.disabled1"));
            WriteMod(Path.Combine(nested, "disabled.zi_"), Manifest("com.example.disabled2"));
            WriteMod(Path.Combine(nested, "disabled.zipmod.disabled"), Manifest("com.example.disabled3"));
            WriteMod(Path.Combine(nested, "disabled.zip.disabled"), Manifest("com.example.disabled4"));
            File.WriteAllText(Path.Combine(root, "readme.txt"), "ignore me");
            File.WriteAllText(Path.Combine(root, "manifest.xml"), Manifest("com.example.unpacked"));
            var unpackedDir = Path.Combine(root, "unpacked");
            Directory.CreateDirectory(unpackedDir);
            File.WriteAllText(Path.Combine(unpackedDir, "manifest.xml"), Manifest("com.example.unpacked2"));

            var result = ModScanner.ScanFolder(root);

            Assert.Equal(6, result.Mods.Count);
            Assert.Equal(new[] { "com.example.active", "com.example.active2" },
                result.Mods.Where(m => m.IsActive).Select(m => m.Guid).OrderBy(g => g).ToArray());
            Assert.Equal(4, result.Mods.Count(m => m.IsDisabled));
            Assert.All(result.Mods.Where(m => m.IsDisabled), m => Assert.False(m.IsActive));
            Assert.Equal(4, result.Diagnostics.Count(d => d.Kind == ModDiagnosticKind.Disabled && d.Severity == ModDiagnosticSeverity.Info));
            Assert.DoesNotContain(result.Diagnostics, d => d.Severity == ModDiagnosticSeverity.Error);
            Assert.Equal(Path.GetFullPath(root), Assert.Single(result.Roots));
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Does_not_inspect_archives_nested_inside_another_archive()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var innerBytes = BuildZipBytes(new[]
            {
                ("manifest.xml", Encoding.UTF8.GetBytes(Manifest("com.example.inner")))
            });
            var outer = Path.Combine(root, "outer.zip");
            using (var stream = File.Create(outer))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "manifest.xml", Encoding.UTF8.GetBytes(Manifest("com.example.outer")));
                WriteEntry(archive, "inner.zipmod", innerBytes);
                WriteEntry(archive, "folder/another.zipmod", innerBytes);
            }

            var result = ModScanner.ScanFolder(root);

            var mod = Assert.Single(result.Mods);
            Assert.Equal("com.example.outer", mod.Guid);
            Assert.True(mod.IsActive);
            Assert.Empty(result.Diagnostics);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Reports_manifest_and_archive_problems_without_dropping_diagnostics()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteRawZip(Path.Combine(root, "nested.zip"), ("folder/manifest.xml", Manifest("com.example.nested")));
            WriteRawZip(Path.Combine(root, "case.zip"), ("Manifest.xml", Manifest("com.example.case")));
            WriteRawZip(Path.Combine(root, "missing.zip"), ("data.txt", "no manifest"));
            WriteRawZip(Path.Combine(root, "badxml.zipmod"), ("manifest.xml", "<manifest><guid>x</manifest>"));
            WriteRawZip(Path.Combine(root, "noguid.zipmod"), ("manifest.xml", Manifest(null)));
            File.WriteAllBytes(Path.Combine(root, "invalid.zipmod"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

            var result = ModScanner.ScanFolder(root);

            Assert.Empty(result.Mods);
            var kinds = result.Diagnostics.Select(d => d.Kind).ToList();
            Assert.Contains(ModDiagnosticKind.NestedManifest, kinds);
            Assert.Contains(ModDiagnosticKind.ManifestCaseMismatch, kinds);
            Assert.Contains(ModDiagnosticKind.MissingManifest, kinds);
            Assert.Contains(ModDiagnosticKind.InvalidManifest, kinds);
            Assert.Contains(ModDiagnosticKind.MissingGuid, kinds);
            Assert.Contains(ModDiagnosticKind.InvalidArchive, kinds);
            Assert.All(result.Diagnostics, d => Assert.False(string.IsNullOrWhiteSpace(d.FilePath)));
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Theory]
    [InlineData("1", null)]
    [InlineData("2", "schema-ver")]
    [InlineData(null, "schema-ver")]
    public void Schema_version_mismatch_keeps_mod_but_adds_warning_and_diagnostic(string? schema, string? expectedWarning)
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteMod(Path.Combine(root, "mod.zipmod"), Manifest("com.example.mod", schema: schema));

            var mod = Assert.Single(ModScanner.ScanFolder(root).Mods);

            if (expectedWarning == null)
            {
                Assert.Empty(mod.Warnings);
                Assert.Empty(ModScanner.ScanFolder(root).Diagnostics);
            }
            else
            {
                Assert.Contains(mod.Warnings, w => w.Contains(expectedWarning, StringComparison.OrdinalIgnoreCase));
                Assert.Contains(ModScanner.ScanFolder(root).Diagnostics, d => d.Kind == ModDiagnosticKind.SchemaVersion);
            }
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Duplicate_guids_pick_highest_version_and_mark_shadowed_copies()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteMod(Path.Combine(root, "mod-v1.zipmod"), Manifest("com.example.dup", version: "1.0"));
            WriteMod(Path.Combine(root, "mod-v15.zipmod"), Manifest("com.example.dup", version: "1.5"));
            WriteMod(Path.Combine(root, "mod-v2.zipmod"), Manifest("com.example.dup", version: "2.0"));

            var result = ModScanner.ScanFolder(root);

            Assert.Equal(3, result.Mods.Count);
            var active = Assert.Single(result.Mods, m => m.IsActive);
            Assert.Equal("2.0", active.Version);
            Assert.Equal("mod-v2.zipmod", active.RelativePath);
            Assert.Equal(2, result.Mods.Count(m => !m.IsActive));
            Assert.All(result.Mods.Where(m => !m.IsActive), m => Assert.Equal(active.FilePath, m.ShadowedBy));
            Assert.Equal(2, result.Diagnostics.Count(d => d.Kind == ModDiagnosticKind.Duplicate));
            var lookup = result.BuildLookup();
            Assert.Same(active, lookup.ActiveByGuid["com.example.dup"]);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Equal_version_duplicates_pick_longer_relative_filename()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteMod(Path.Combine(root, "a.zipmod"), Manifest("com.example.dup", version: "1.0"));
            WriteMod(Path.Combine(root, "folder", "much-longer-name.zipmod"), Manifest("com.example.dup", version: "1.0"));

            var active = Assert.Single(ModScanner.ScanFolder(root).Mods, m => m.IsActive);

            Assert.EndsWith("much-longer-name.zipmod", active.FilePath);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Versionless_duplicates_pick_newest_file()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var oldPath = Path.Combine(root, "old.zipmod");
            var newPath = Path.Combine(root, "new.zipmod");
            WriteMod(oldPath, Manifest("com.example.dup", version: null));
            WriteMod(newPath, Manifest("com.example.dup", version: null));
            File.SetLastWriteTimeUtc(oldPath, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(newPath, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var active = Assert.Single(ModScanner.ScanFolder(root).Mods, m => m.IsActive);

            Assert.Equal("new.zipmod", active.RelativePath);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Disabled_copy_does_not_compete_with_active_copy()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteMod(Path.Combine(root, "enabled.zipmod"), Manifest("com.example.same", version: "1.0"));
            WriteMod(Path.Combine(root, "disabled.zi_mod"), Manifest("com.example.same", version: "9.0"));

            var result = ModScanner.ScanFolder(root);
            var lookup = result.BuildLookup();

            var enabled = Assert.Single(result.Mods, m => m.IsActive);
            Assert.Equal("enabled.zipmod", enabled.RelativePath);
            Assert.Same(enabled, lookup.ActiveByGuid["com.example.same"]);
            Assert.True(lookup.DisabledByGuid.ContainsKey("com.example.same"));
            Assert.DoesNotContain(result.Diagnostics, d => d.Kind == ModDiagnosticKind.Duplicate);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Parses_migrations_and_reports_invalid_entries()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var migrations =
                "<migrationInfo>" +
                "<info migrationType=\"MigrateAll\" guidOld=\"com.example.old1\" guidNew=\"com.example.old2\" />" +
                "<info migrationType=\"StripAll\" guidOld=\"com.example.old2\" />" +
                "<info migrationType=\"Migrate\" guidOld=\"com.example.old3\" category=\"Outfit\" idOld=\"10\" idNew=\"20\" />" +
                "<info guidOld=\"com.example.old4\" category=\"Hair\" idOld=\"1\" idNew=\"2\" />" +
                "<info migrationType=\"Migrate\" guidOld=\"com.example.bad1\" category=\"Hair\" />" +
                "<info migrationType=\"Bogus\" guidOld=\"com.example.bad2\" />" +
                "</migrationInfo>";
            WriteMod(Path.Combine(root, "new.zipmod"), Manifest("com.example.new", version: "1.0", migrations: migrations));

            var result = ModScanner.ScanFolder(root);
            var mod = Assert.Single(result.Mods);

            Assert.Equal(4, mod.Migrations.Count);
            var migrateAll = Assert.Single(mod.Migrations, m => m.Type == MigrationType.MigrateAll);
            Assert.Equal("com.example.old1", migrateAll.GuidOld);
            Assert.Equal("com.example.old2", migrateAll.GuidNew);
            Assert.Null(migrateAll.Category);
            Assert.Null(migrateAll.IdOld);
            Assert.Equal("com.example.new", migrateAll.SourceModGuid);

            var stripAll = Assert.Single(mod.Migrations, m => m.Type == MigrationType.StripAll);
            Assert.Equal("com.example.old2", stripAll.GuidOld);
            Assert.Equal("com.example.new", stripAll.GuidNew);

            var migrate = Assert.Single(mod.Migrations, m => m.GuidOld == "com.example.old3");
            Assert.Equal(MigrationType.Migrate, migrate.Type);
            Assert.Equal("com.example.new", migrate.GuidNew);
            Assert.Equal("Outfit", migrate.Category);
            Assert.Equal(10, migrate.IdOld);
            Assert.Equal(20, migrate.IdNew);

            var defaultType = Assert.Single(mod.Migrations, m => m.GuidOld == "com.example.old4");
            Assert.Equal(MigrationType.Migrate, defaultType.Type);
            Assert.Equal("Hair", defaultType.Category);
            Assert.Equal(2, mod.Warnings.Count);
            Assert.Contains(mod.Warnings, w => w.Contains("idOld/idNew", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(mod.Warnings, w => w.Contains("unknown migrationType", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, result.Diagnostics.Count(d => d.Kind == ModDiagnosticKind.InvalidMigration && d.ModGuid == "com.example.new"));
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Parses_games_and_detects_disabled_and_missing_roots()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            WriteMod(Path.Combine(root, "sun.zipmod"),
                Manifest("com.example.sun", games: new[] { "koikatsu sunshine", "Koikatu" }, author: "A", website: "https://w", description: "D"));
            var missingRoot = Path.Combine(root, "does-not-exist");

            var result = ModScanner.ScanFolders(new[] { root, missingRoot });
            var mod = Assert.Single(result.Mods);

            Assert.Equal(new[] { "koikatsu sunshine", "Koikatu" }, mod.Games);
            Assert.Equal("A", mod.Author);
            Assert.Equal("https://w", mod.Website);
            Assert.Equal("D", mod.Description);
            Assert.Contains(result.Diagnostics, d => d.FilePath == Path.GetFullPath(missingRoot) && d.Kind == ModDiagnosticKind.Other);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void MergeAddition_skips_same_guid_and_version_and_reports_skipped_mods()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var rootA = Path.Combine(baseDir, "modsA");
            var rootB = Path.Combine(baseDir, "modsB");
            WriteMod(Path.Combine(rootA, "a.zipmod"), Manifest("com.example.same", name: "Existing", version: "1.0"));
            var skippedPath = Path.Combine(rootB, "b.zipmod");
            WriteMod(skippedPath, Manifest("com.example.same", name: "Duplicate", version: "1.0.0"));
            WriteMod(Path.Combine(rootB, "newer.zipmod"), Manifest("com.example.same", name: "Newer", version: "2.0"));
            WriteMod(Path.Combine(rootB, "unique.zipmod"), Manifest("com.example.unique", name: "Unique", version: "1.0"));

            var existing = ModScanner.ScanFolder(rootA);
            var incoming = ModScanner.ScanFolder(rootB);
            var merge = ModScanner.MergeAddition(existing, incoming);

            Assert.Single(merge.Skipped);
            var skipped = merge.Skipped[0];
            Assert.Equal(skippedPath, skipped.FilePath);
            Assert.EndsWith("a.zipmod", skipped.ExistingFilePath, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("com.example.same", skipped.Guid);

            Assert.Equal(3, merge.Set.Mods.Count);
            Assert.DoesNotContain(merge.Set.Mods, m => string.Equals(m.FilePath, skippedPath, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(new[] { Path.GetFullPath(rootA), Path.GetFullPath(rootB) }, merge.Set.Roots);
            Assert.Single(merge.Set.SkippedMods);

            var active = Assert.Single(merge.Set.Mods, m => m.IsActive && m.Guid == "com.example.same");
            Assert.Equal("2.0", active.Version);
            var shadowed = Assert.Single(merge.Set.Mods, m => !m.IsActive && m.Guid == "com.example.same");
            Assert.Equal("1.0", shadowed.Version);
            Assert.Equal(active.FilePath, shadowed.ShadowedBy);
            Assert.Contains(merge.Set.Mods, m => m.Guid == "com.example.unique" && m.IsActive);
            Assert.Single(merge.Set.Diagnostics, d => d.Kind == ModDiagnosticKind.Duplicate);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void MergeAddition_skips_same_folder_reload_and_reports_every_mod()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "mods");
            WriteMod(Path.Combine(root, "one.zipmod"), Manifest("com.example.one", version: "1.0"));
            WriteMod(Path.Combine(root, "two.zipmod"), Manifest("com.example.two", version: null));

            var first = ModScanner.ScanFolder(root);
            var second = ModScanner.ScanFolder(root);
            var merge = ModScanner.MergeAddition(first, second);

            Assert.Equal(2, merge.Skipped.Count);
            Assert.Equal(2, merge.Set.Mods.Count);
            Assert.Single(merge.Set.Roots);
            Assert.Equal(2, merge.Set.SkippedMods.Count);
            Assert.All(merge.Set.Mods, m => Assert.True(m.IsActive));
            Assert.Empty(merge.Set.Diagnostics);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void MergeAddition_does_not_skip_active_mod_matching_a_disabled_copy()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var rootA = Path.Combine(baseDir, "modsA");
            var rootB = Path.Combine(baseDir, "modsB");
            WriteMod(Path.Combine(rootA, "disabled.zi_mod"), Manifest("com.example.same", version: "1.0"));
            WriteMod(Path.Combine(rootB, "enabled.zipmod"), Manifest("com.example.same", version: "1.0"));

            var existing = ModScanner.ScanFolder(rootA);
            var incoming = ModScanner.ScanFolder(rootB);
            var merge = ModScanner.MergeAddition(existing, incoming);

            Assert.Empty(merge.Skipped);
            Assert.Equal(2, merge.Set.Mods.Count);
            Assert.Single(merge.Set.Mods, m => m.IsDisabled);
            var active = Assert.Single(merge.Set.Mods, m => m.IsActive);
            Assert.False(active.IsDisabled);
            Assert.EndsWith("enabled.zipmod", active.FilePath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void RemoveMods_recomputes_duplicate_resolution_without_rescanning()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "mods");
            WriteMod(Path.Combine(root, "v1.zipmod"), Manifest("com.example.dup", version: "1.0"));
            var v2Path = Path.Combine(root, "v2.zipmod");
            WriteMod(v2Path, Manifest("com.example.dup", version: "2.0"));
            WriteMod(Path.Combine(root, "other.zipmod"), Manifest("com.example.other", version: "1.0"));

            var set = ModScanner.ScanFolder(root);
            Assert.True(set.Mods.Single(m => m.FilePath == v2Path).IsActive);

            var after = ModScanner.RemoveMods(set, new[] { v2Path });

            Assert.Equal(2, after.Mods.Count);
            var active = Assert.Single(after.Mods, m => m.Guid == "com.example.dup" && m.IsActive);
            Assert.Equal("1.0", active.Version);
            Assert.DoesNotContain(after.Diagnostics, d => d.Kind == ModDiagnosticKind.Duplicate);
            Assert.DoesNotContain(after.Mods, m => string.Equals(m.FilePath, v2Path, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void Parallel_scan_matches_sequential_scan_results_deterministically()
    {
        var baseDir = Synthetic.CreateTempFolder();
        try
        {
            var root = Path.Combine(baseDir, "mods");
            for (var i = 0; i < 10; i++)
            {
                WriteMod(Path.Combine(root, "a", $"mod{i:00}.zipmod"), Manifest($"com.example.parallel{i}", name: $"Mod {i}", version: "1.0"));
            }
            WriteMod(Path.Combine(root, "dup1.zipmod"), Manifest("com.example.dup", name: "Dup Old", version: "1.0"));
            WriteMod(Path.Combine(root, "dup2.zipmod"), Manifest("com.example.dup", name: "Dup New", version: "2.0"));
            WriteMod(Path.Combine(root, "disabled.zi_mod"), Manifest("com.example.disabled", version: "1.0"));
            File.WriteAllBytes(Path.Combine(root, "invalid.zipmod"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });

            var sequential = ModScanner.ScanFolder(root, maxDegreeOfParallelism: 1);
            var parallel = ModScanner.ScanFolder(root, maxDegreeOfParallelism: 4);

            Assert.Equal(sequential.Roots, parallel.Roots);
            Assert.Equal(
                sequential.Mods.Select(m => (m.FilePath, m.RelativePath, m.Guid, m.Version, m.IsActive, m.IsDisabled, m.ShadowedBy)),
                parallel.Mods.Select(m => (m.FilePath, m.RelativePath, m.Guid, m.Version, m.IsActive, m.IsDisabled, m.ShadowedBy)));
            Assert.Equal(
                sequential.Diagnostics.Select(d => (d.FilePath, d.RelativePath, d.Kind, d.Severity, d.Message, d.ModGuid)),
                parallel.Diagnostics.Select(d => (d.FilePath, d.RelativePath, d.Kind, d.Severity, d.Message, d.ModGuid)));
            Assert.Equal(13, parallel.Mods.Count);
            Assert.Single(parallel.Mods, m => m.IsActive && m.Guid == "com.example.dup");
            Assert.Single(parallel.Mods, m => m.IsDisabled);
            Assert.Contains(parallel.Diagnostics, d => d.Kind == ModDiagnosticKind.InvalidArchive);
            Assert.Contains(parallel.Diagnostics, d => d.Kind == ModDiagnosticKind.Duplicate);
        }
        finally
        {
            Synthetic.CleanupTempFolder(baseDir);
        }
    }

    [Fact]
    public void Parses_material_editor_shaders_and_uncensor_selector_definitions()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var extra =
                "<MaterialEditor>" +
                "<Shader Name=\"Az/Fur\" />" +
                "<Shader Name=\"Az/Other\" />" +
                "<Shader Name=\"az/fur\" />" +
                "</MaterialEditor>" +
                "<KK_UncensorSelector>" +
                "<body><guid>SAC.innie</guid><displayName>Innie</displayName></body>" +
                "<penis><guid>SoS</guid><displayName>SoS</displayName></penis>" +
                "<balls><guid>balls.color_match</guid></balls>" +
                "<migration><guidUncensor>Old.Guid</guidUncensor><guidBody>SAC.innie</guidBody><guidPenis>SoS</guidPenis></migration>" +
                "</KK_UncensorSelector>";
            WriteMod(Path.Combine(root, "special.zipmod"), Manifest("com.example.special", version: "1.0", extraXml: extra));

            var mod = Assert.Single(ModScanner.ScanFolder(root).Mods);

            Assert.Equal(new[] { "Az/Fur", "Az/Other" }, mod.MaterialEditorShaderNames);
            Assert.Equal(3, mod.UncensorSelectorIds.Count);
            Assert.Contains(mod.UncensorSelectorIds, i => i.Category == UncensorSelectorCategory.Body && i.Id == "SAC.innie");
            Assert.Contains(mod.UncensorSelectorIds, i => i.Category == UncensorSelectorCategory.Penis && i.Id == "SoS");
            Assert.Contains(mod.UncensorSelectorIds, i => i.Category == UncensorSelectorCategory.Balls && i.Id == "balls.color_match");
            var migration = Assert.Single(mod.UncensorSelectorMigrations);
            Assert.Equal("Old.Guid", migration.GuidUncensor);
            Assert.Equal("SAC.innie", migration.GuidBody);
            Assert.Equal("SoS", migration.GuidPenis);
            Assert.Null(migration.GuidBalls);
            Assert.False(mod.IsUncensorSelectorBase);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Fact]
    public void Detects_uncensor_selector_base_mod()
    {
        var root = Synthetic.CreateTempFolder();
        try
        {
            var extra =
                "<KK_UncensorSelector>" +
                "<migration><guidUncensor>Old.Guid</guidUncensor><guidBody>Default.Body.Male</guidBody></migration>" +
                "</KK_UncensorSelector>";
            WriteMod(Path.Combine(root, "base.zipmod"), Manifest("KK_UncensorSelector.Base", version: "1.1", extraXml: extra));

            var mod = Assert.Single(ModScanner.ScanFolder(root).Mods);

            Assert.True(mod.IsUncensorSelectorBase);
            Assert.Empty(mod.UncensorSelectorIds);
            Assert.Single(mod.UncensorSelectorMigrations);
        }
        finally
        {
            Synthetic.CleanupTempFolder(root);
        }
    }

    [Theory]
    [InlineData("a.zipmod", true, false)]
    [InlineData("a.ZIP", true, false)]
    [InlineData("a.zi_mod", true, true)]
    [InlineData("a.ZI_", true, true)]
    [InlineData("a.zipmod.disabled", true, true)]
    [InlineData("a.zip.disabled", true, true)]
    [InlineData("a.rar", false, false)]
    [InlineData("a.zip.bak", false, false)]
    [InlineData("a", false, false)]
    public void IsModArchive_matches_sideloader_extensions_and_disabled_variants(string name, bool expectedMod, bool expectedDisabled)
    {
        Assert.Equal(expectedMod, ModScanner.IsModArchive(name, out var disabled));
        Assert.Equal(expectedDisabled, disabled);
    }

    private static string Manifest(
        string? guid,
        string? name = "Test Mod",
        string? version = "1.0",
        IEnumerable<string>? games = null,
        string? migrations = null,
        string? schema = "1",
        string? author = null,
        string? website = null,
        string? description = null,
        string? extraXml = null)
    {
        var builder = new StringBuilder();
        builder.Append("<manifest");
        if (schema != null)
            builder.Append($" schema-ver=\"{schema}\"");
        builder.Append('>');
        if (guid != null)
            builder.Append($"<guid>{guid}</guid>");
        if (name != null) builder.Append($"<name>{name}</name>");
        if (version != null) builder.Append($"<version>{version}</version>");
        if (author != null) builder.Append($"<author>{author}</author>");
        if (website != null) builder.Append($"<website>{website}</website>");
        if (description != null) builder.Append($"<description>{description}</description>");
        if (games != null)
        {
            foreach (var game in games)
                builder.Append($"<game>{game}</game>");
        }
        if (migrations != null)
            builder.Append(migrations);
        if (extraXml != null)
            builder.Append(extraXml);
        builder.Append("</manifest>");
        return builder.ToString();
    }

    private static void WriteMod(string path, string manifestXml)
    {
        WriteRawZip(path, ("manifest.xml", manifestXml));
    }

    private static void WriteRawZip(string path, params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var entry in entries)
            WriteEntry(archive, entry.Name, Encoding.UTF8.GetBytes(entry.Content));
    }

    private static byte[] BuildZipBytes(IEnumerable<(string Name, byte[] Bytes)> entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in entries)
                WriteEntry(archive, entry.Name, entry.Bytes);
        }
        return stream.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }
}
