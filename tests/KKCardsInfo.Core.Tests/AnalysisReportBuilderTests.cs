using KKCardsInfo.Core.Analysis;
using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class AnalysisReportBuilderTests
{
    [Fact]
    public void Without_mods_all_references_are_unchecked_and_no_aggregates_exist()
    {
        var card = Card("A", CardGame.Koikatsu,
            Ref("com.example.a", "A"),
            Ref("com.example.a", "A"),
            Ref("com.example.b", "B"));

        var report = AnalysisReportBuilder.Build(new[] { card }, mods: null);

        Assert.False(report.ModsLoaded);
        var analysis = Assert.Single(report.Cards);
        Assert.False(analysis.ModsLoaded);
        Assert.Equal(2, analysis.References.Count);
        Assert.All(analysis.References, r => Assert.Equal(ReferenceStatus.Unchecked, r.Status));
        Assert.Equal(2, analysis.UncheckedCount);
        Assert.Empty(analysis.PossibleReferences);
        Assert.Empty(report.MissingMods);
        Assert.Empty(report.UnusedMods);
        Assert.Empty(report.PossibleReferences);
        Assert.Empty(report.Diagnostics);
    }

    [Fact]
    public void Empty_loaded_mod_set_marks_every_reference_missing_and_aggregates_across_cards()
    {
        var cardA = Card("A", CardGame.Koikatsu,
            Ref("com.example.shared", "Shared Mod"),
            Ref("com.example.shared", "Shared Mod"),
            Ref("com.example.onlya", "Only A"));
        var cardB = Card("B", CardGame.Koikatsu, Ref("COM.EXAMPLE.SHARED", null));

        var report = AnalysisReportBuilder.Build(new[] { cardA, cardB }, new ModSet());

        Assert.True(report.ModsLoaded);
        Assert.All(report.Cards.SelectMany(c => c.References), r => Assert.Equal(ReferenceStatus.Missing, r.Status));
        Assert.Equal(2, report.MissingMods.Count);
        var shared = Assert.Single(report.MissingMods, m => m.Guid.Equals("com.example.shared", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Shared Mod", shared.StoredName);
        Assert.Equal(2, shared.CardCount);
        Assert.Equal(3, shared.TotalOccurrences);
        Assert.Equal(new[] { "A", "B" }, shared.AffectedCards);
        var onlyA = Assert.Single(report.MissingMods, m => m.Guid == "com.example.onlya");
        Assert.Equal(1, onlyA.CardCount);
        Assert.Equal(1, onlyA.TotalOccurrences);
        Assert.Equal(new[] { "A" }, onlyA.AffectedCards);
        Assert.Empty(report.UnusedMods);
    }

    [Fact]
    public void Matches_guids_case_insensitively_and_lists_active_unused_mods()
    {
        var modA = Mod("com.example.a", "Alpha");
        var modB = Mod("com.example.b", "Beta");
        var card = Card("A", CardGame.Koikatsu,
            Ref("  COM.EXAMPLE.A  ", "Stored Name", "Stored Author", "https://stored", slot: 1),
            Ref("com.example.a", null, property: "Top"));
        var set = ModSetOf(modA, modB);

        var report = AnalysisReportBuilder.Build(new[] { card }, set);

        var group = Assert.Single(Assert.Single(report.Cards).References);
        Assert.Equal(ReferenceStatus.Used, group.Status);
        Assert.Equal(2, group.OccurrenceCount);
        Assert.Equal("Stored Name", group.StoredName);
        Assert.Equal("Stored Author", group.StoredAuthor);
        Assert.Equal("https://stored", group.StoredWebsite);
        Assert.Equal("Alpha", group.LoadedModName);
        Assert.Equal("1.0", group.LoadedModVersion);
        Assert.Equal(modA.FilePath, group.LoadedModFilePath);
        Assert.Equal("Alpha", group.DisplayModName);
        Assert.Null(group.StatusDetail);
        Assert.Equal(new[] { new SourceCount(ReferenceSource.CharacterCard, 2) }, group.SourceCounts);
        Assert.Equal("Character card x2", group.SourcesSummary);

        var analysis = Assert.Single(report.Cards);
        Assert.Equal(1, analysis.UsedCount);
        Assert.Equal(0, analysis.MissingCount);
        var unused = Assert.Single(report.UnusedMods);
        Assert.Equal("com.example.b", unused.Guid);
        Assert.Empty(report.MissingMods);
    }

    [Fact]
    public void Disabled_mod_is_reported_as_present_disabled_not_missing_and_not_unused()
    {
        var disabled = Mod("com.example.disabled", "Disabled Mod", disabled: true);
        var card = Card("A", CardGame.Koikatsu, Ref("com.example.disabled", "Stored"));
        var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(disabled));

        var group = Assert.Single(Assert.Single(report.Cards).References);
        Assert.Equal(ReferenceStatus.PresentDisabled, group.Status);
        Assert.Equal("Disabled Mod", group.LoadedModName);
        Assert.Equal(disabled.FilePath, group.LoadedModFilePath);
        Assert.Contains("disabled", group.StatusDetail, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(report.MissingMods);
        Assert.Empty(report.UnusedMods);
        Assert.Equal(1, Assert.Single(report.Cards).DisabledCount);
        Assert.Equal(1, Assert.Single(report.Cards).WarningReferenceCount);
    }

    [Theory]
    [InlineData(CardGame.Koikatsu, new[] { "koikatsu" }, ReferenceStatus.Used)]
    [InlineData(CardGame.Koikatsu, new[] { "koikatu" }, ReferenceStatus.Used)]
    [InlineData(CardGame.Koikatsu, new[] { "コイカツ" }, ReferenceStatus.Used)]
    [InlineData(CardGame.Koikatsu, new[] { "koikatsu sunshine" }, ReferenceStatus.GameMismatch)]
    [InlineData(CardGame.KoikatsuSunshine, new[] { "koikatsu sunshine" }, ReferenceStatus.Used)]
    [InlineData(CardGame.KoikatsuSunshine, new[] { "koikatu sunshine" }, ReferenceStatus.Used)]
    [InlineData(CardGame.KoikatsuSunshine, new[] { "コイカツ sunshine" }, ReferenceStatus.Used)]
    [InlineData(CardGame.KoikatsuSunshine, new[] { "Koikatsu" }, ReferenceStatus.GameMismatch)]
    [InlineData(CardGame.Koikatsu, new[] { "KKS", "KK" }, ReferenceStatus.GameMismatch)]
    [InlineData(CardGame.KoikatsuSunshine, new[] { "KKS", "KK" }, ReferenceStatus.GameMismatch)]
    [InlineData(CardGame.Koikatsu, new string[0], ReferenceStatus.Used)]
    [InlineData(CardGame.KoikatsuSunshine, new string[0], ReferenceStatus.Used)]
    [InlineData(CardGame.Unknown, new[] { "koikatsu sunshine" }, ReferenceStatus.Used)]
    public void Game_compatibility_follows_sideloader_tags(CardGame game, string[] modGames, ReferenceStatus expected)
    {
        var mod = Mod("com.example.mod", "Mod", games: modGames);
        var card = Card("Card", game, Ref("com.example.mod", "Mod"));

        var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(mod));

        var group = Assert.Single(Assert.Single(report.Cards).References);
        Assert.Equal(expected, group.Status);
        if (expected == ReferenceStatus.GameMismatch)
        {
            Assert.Contains("tagged for", group.StatusDetail, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(report.MissingMods);
            Assert.Empty(report.UnusedMods);
        }
        else
        {
            Assert.Null(group.StatusDetail);
        }
    }

    [Fact]
    public void Resolves_migration_chains_and_marks_target_mod_used_via_migration()
    {
        var target = Mod("com.example.new", "New Mod", migrations: new[]
        {
            new ModMigration(MigrationType.MigrateAll, "com.example.old1", "com.example.old2", null, null, null, "com.example.new"),
            new ModMigration(MigrationType.Migrate, "com.example.old2", "com.example.new", "Outfit", 10, 20, "com.example.new")
        });
        var unused = Mod("com.example.unused", "Unused");
        var card = Card("Card", CardGame.Koikatsu, Ref("com.example.old1", "Old Mod Name"));

        var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(target, unused));

        var group = Assert.Single(Assert.Single(report.Cards).References);
        Assert.Equal(ReferenceStatus.UsedViaMigration, group.Status);
        Assert.Equal("New Mod", group.LoadedModName);
        Assert.Equal(target.FilePath, group.LoadedModFilePath);
        Assert.Contains("com.example.old1 -> com.example.old2 -> com.example.new", group.StatusDetail);
        Assert.Contains("Migrate", group.StatusDetail);
        Assert.Equal("com.example.unused", Assert.Single(report.UnusedMods).Guid);
        Assert.Empty(report.MissingMods);
        Assert.Equal(1, Assert.Single(report.Cards).MigratedCount);
    }

    [Fact]
    public void Migration_to_disabled_or_incompatible_target_is_reported_accordingly()
    {
        var source = Mod("com.example.source", "Source", migrations: new[]
        {
            new ModMigration(MigrationType.MigrateAll, "com.example.to-disabled", "com.example.disabled-target", null, null, null, "com.example.source"),
            new ModMigration(MigrationType.MigrateAll, "com.example.to-kks", "com.example.kks-target", null, null, null, "com.example.source")
        });
        var disabledTarget = Mod("com.example.disabled-target", "Disabled Target", disabled: true);
        var kksTarget = Mod("com.example.kks-target", "KKS Target", games: new[] { "koikatsu sunshine" });
        var card = Card("Card", CardGame.Koikatsu,
            Ref("com.example.to-disabled"),
            Ref("com.example.to-kks"));

        var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(source, disabledTarget, kksTarget));

        var disabled = Assert.Single(Assert.Single(report.Cards).References, r => r.Guid == "com.example.to-disabled");
        Assert.Equal(ReferenceStatus.PresentDisabled, disabled.Status);
        Assert.Equal("Disabled Target", disabled.LoadedModName);
        Assert.Contains("Migrated", disabled.StatusDetail);

        var mismatch = Assert.Single(Assert.Single(report.Cards).References, r => r.Guid == "com.example.to-kks");
        Assert.Equal(ReferenceStatus.GameMismatch, mismatch.Status);
        Assert.Equal("KKS Target", mismatch.LoadedModName);
        Assert.Contains("Migrated", mismatch.StatusDetail);
        Assert.Contains("tagged for", mismatch.StatusDetail);
    }

    [Fact]
    public void Raw_guid_scan_reports_possible_references_separately_and_does_not_mark_mods_used()
    {
        var uar = Synthetic.CharacterUarPluginData(Synthetic.ResolveBlob("com.example.struct", name: "Struct Mod"));
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, uar),
            ("com.example.mysteryplugin", Synthetic.PluginData(1,
                ("a", "prefix com.example.heuristic suffix"),
                ("b", "com.example.heuristic"),
                ("c", "com.example.disabled-hit"))));
        var bytes = Synthetic.BuildCharacterCard(name: "Card", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var structMod = Mod("com.example.struct", "Struct Mod");
            var heuristicMod = Mod("com.example.heuristic", "Heuristic Mod");
            var neverReferenced = Mod("com.example.never", "Never Referenced");
            var disabledHit = Mod("com.example.disabled-hit", "Disabled Hit", disabled: true);

            var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(structMod, heuristicMod, neverReferenced, disabledHit));

            var analysis = Assert.Single(report.Cards);
            var reference = Assert.Single(analysis.References);
            Assert.Equal(ReferenceStatus.Used, reference.Status);
            Assert.Equal("com.example.struct", reference.Guid);

            var heuristic = Assert.Single(analysis.PossibleReferences, m => m.Guid == "com.example.heuristic");
            Assert.Equal(2, heuristic.Hits);
            Assert.Equal("Heuristic Mod", heuristic.ModName);
            Assert.False(heuristic.ModDisabled);
            Assert.Equal(heuristicMod.FilePath, heuristic.ModFilePath);
            var disabledPossible = Assert.Single(analysis.PossibleReferences, m => m.Guid == "com.example.disabled-hit");
            Assert.True(disabledPossible.ModDisabled);

            Assert.DoesNotContain(analysis.PossibleReferences, m => m.Guid == "com.example.struct");
            Assert.DoesNotContain(analysis.PossibleReferences, m => m.Guid == "com.example.never");
            Assert.Equal(2, analysis.PossibleReferences.Count);

            Assert.Equal(new[] { "com.example.heuristic", "com.example.never" },
                report.UnusedMods.Select(m => m.Guid).ToArray());
            Assert.Equal(2, report.PossibleReferences.Count);
            Assert.All(report.PossibleReferences, row => Assert.Same(card, row.Card));
            Assert.Empty(report.MissingMods);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Raw_guid_scan_ignores_short_guids_that_cause_false_positives()
    {
        var ext = Synthetic.ExtBlob(
            ("com.example.mysteryplugin", Synthetic.PluginData(1, ("note", "zzz 1999 tkc"))));
        var bytes = Synthetic.BuildCharacterCard(name: "Card", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var shortMods = new[]
            {
                Mod("zzz", "Short Z"),
                Mod("1999", "Short Year"),
                Mod("tkc", "Short TKC")
            };

            var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(shortMods));

            Assert.Empty(Assert.Single(report.Cards).PossibleReferences);
            Assert.Empty(report.PossibleReferences);
            Assert.Equal(3, report.UnusedMods.Count);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Parallel_heuristic_scanning_preserves_each_cards_matches()
    {
        var paths = new List<string>();
        try
        {
            var cards = new List<CardInfo>();
            for (var i = 0; i < 4; i++)
            {
                var ext = Synthetic.ExtBlob(
                    ("com.example.mysteryplugin", Synthetic.PluginData(1, ("note", $"raw com.example.heuristic{i}"))));
                var path = Synthetic.WriteTempFile(Synthetic.BuildCharacterCard(name: $"Card {i}", extBlob: ext), $"card{i}.png");
                paths.Add(path);
                cards.Add(CardReader.ReadFile(path).Card!);
            }

            var mods = Enumerable.Range(0, 4)
                .Select(i => Mod($"com.example.heuristic{i}", $"Heuristic {i}"))
                .ToArray();

            var report = AnalysisReportBuilder.Build(cards, ModSetOf(mods));

            Assert.Equal(4, report.Cards.Count);
            for (var i = 0; i < 4; i++)
            {
                var analysis = Assert.Single(report.Cards, c => c.Card.FileName == $"card{i}.png");
                var possible = Assert.Single(analysis.PossibleReferences);
                Assert.Equal($"com.example.heuristic{i}", possible.Guid);
            }
            Assert.Equal(4, report.PossibleReferences.Count);
            Assert.Empty(report.MissingMods);
        }
        finally
        {
            foreach (var path in paths)
                Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Heuristic_scan_can_be_disabled_without_affecting_structured_references()
    {
        var uar = Synthetic.CharacterUarPluginData(Synthetic.ResolveBlob("com.example.struct", name: "Struct Mod"));
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, uar),
            ("com.example.mysteryplugin", Synthetic.PluginData(1, ("note", "com.example.heuristic"))));
        var bytes = Synthetic.BuildCharacterCard(name: "Card", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var structMod = Mod("com.example.struct", "Struct Mod");
            var heuristicMod = Mod("com.example.heuristic", "Heuristic Mod");

            var report = AnalysisReportBuilder.Build(
                new[] { card },
                ModSetOf(structMod, heuristicMod),
                options: new AnalysisOptions(EnableHeuristicScan: false));

            var analysis = Assert.Single(report.Cards);
            Assert.Equal(ReferenceStatus.Used, Assert.Single(analysis.References).Status);
            Assert.Empty(analysis.PossibleReferences);
            Assert.Empty(report.PossibleReferences);
            Assert.Equal(new[] { "com.example.heuristic" }, report.UnusedMods.Select(m => m.Guid).ToArray());
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Large_non_uar_binary_values_are_skipped_by_the_heuristic_scan()
    {
        const string hiddenGuid = "com.example.hiddenbig";
        const string visibleGuid = "com.example.visibletext";
        var bigBlob = new byte[128 * 1024];
        var guidBytes = System.Text.Encoding.UTF8.GetBytes(hiddenGuid);
        Buffer.BlockCopy(guidBytes, 0, bigBlob, 1024, guidBytes.Length);
        var ext = Synthetic.ExtBlob(
            ("com.example.big", Synthetic.PluginData(1, ("Blob", bigBlob))),
            ("com.example.small", Synthetic.PluginData(1, ("Note", visibleGuid))));
        var bytes = Synthetic.BuildCharacterCard(name: "Skip Ranges", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            Assert.Contains(card.HeuristicSkipRanges, r => r.Length >= 128 * 1024);

            var report = AnalysisReportBuilder.Build(
                new[] { card },
                ModSetOf(
                    Mod(hiddenGuid, "Hidden Big"),
                    Mod(visibleGuid, "Visible Text")));

            var possible = Assert.Single(Assert.Single(report.Cards).PossibleReferences);
            Assert.Equal(visibleGuid, possible.Guid);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Material_editor_and_uncensor_references_mark_matching_mods_used_and_protect_base()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.MaterialEditorId, Synthetic.MaterialEditorPluginData("Az/TestShader", new byte[128 * 1024])),
            (Synthetic.UncensorSelectorId, Synthetic.UncensorSelectorPluginData(
                bodyGuid: "Body.Test",
                penisGuid: "Penis.Test",
                ballsGuid: "Balls.Test")));
        var bytes = Synthetic.BuildCharacterCard(name: "Plugin Dependencies", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var shaderMod = Mod("mod.shader", "Shader Mod", materialEditorShaders: new[] { "Az/TestShader" });
            var unusedShader = Mod("mod.shader.unused", "Unused Shader", materialEditorShaders: new[] { "Az/OtherShader" });
            var bodyMod = Mod("mod.body", "Body Mod", uncensorIds: new[]
            {
                new UncensorSelectorId(UncensorSelectorCategory.Body, "Body.Test")
            });
            var penisMod = Mod("mod.penis", "Penis Mod", uncensorIds: new[]
            {
                new UncensorSelectorId(UncensorSelectorCategory.Penis, "Penis.Test")
            });
            var ballsMod = Mod("mod.balls", "Balls Mod", uncensorIds: new[]
            {
                new UncensorSelectorId(UncensorSelectorCategory.Balls, "Balls.Test")
            });
            var baseMod = Mod("mod.base", "Uncensor Base", uncensorBase: true);

            var report = AnalysisReportBuilder.Build(
                new[] { card },
                ModSetOf(shaderMod, unusedShader, bodyMod, penisMod, ballsMod, baseMod));

            var analysis = Assert.Single(report.Cards);
            Assert.Equal(5, analysis.References.Count);
            Assert.Equal(new[] { "mod.shader.unused" }, report.UnusedMods.Select(m => m.Guid).ToArray());
            Assert.Empty(report.MissingMods);

            var shaderRef = Assert.Single(analysis.References, r => r.Guid == "mod.shader");
            Assert.Equal(ReferenceStatus.Used, shaderRef.Status);
            Assert.Contains(shaderRef.SourceCounts, s => s.Source == ReferenceSource.MaterialEditorShader);
            Assert.Contains("Az/TestShader", shaderRef.StatusDetail);

            var bodyRef = Assert.Single(analysis.References, r => r.Guid == "mod.body");
            Assert.Equal(ReferenceStatus.Used, bodyRef.Status);
            Assert.Contains(bodyRef.SourceCounts, s => s.Source == ReferenceSource.UncensorSelector);
            Assert.Contains("Body.Test", bodyRef.StatusDetail);

            var baseRef = Assert.Single(analysis.References, r => r.Guid == "mod.base");
            Assert.Equal(ReferenceStatus.Used, baseRef.Status);
            Assert.Contains("base support", baseRef.StatusDetail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Duplicate_shader_definitions_mark_all_matching_loaded_mods_used()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.MaterialEditorId, Synthetic.MaterialEditorPluginData("Shared/Shader")));
        var bytes = Synthetic.BuildCharacterCard(name: "Shared Shader", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var modA = Mod("mod.a", "Shader A", materialEditorShaders: new[] { "Shared/Shader" });
            var modB = Mod("mod.b", "Shader B", materialEditorShaders: new[] { "shared/shader" });

            var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(modA, modB));

            Assert.Empty(report.UnusedMods);
            var analysis = Assert.Single(report.Cards);
            Assert.Contains(analysis.References, r => r.Guid == "mod.a" && r.Status == ReferenceStatus.Used);
            Assert.Contains(analysis.References, r => r.Guid == "mod.b" && r.Status == ReferenceStatus.Used);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Legacy_uncensor_guid_uses_migration_and_marks_base_and_target_mods_used()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.UncensorSelectorId, Synthetic.UncensorSelectorPluginData(legacyGuid: "Old.Uncensor")));
        var bytes = Synthetic.BuildCharacterCard(name: "Legacy Uncensor", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var card = CardReader.ReadFile(path).Card!;
            var baseMod = Mod(
                "mod.base",
                "Uncensor Base",
                uncensorBase: true,
                uncensorMigrations: new[]
                {
                    new UncensorSelectorMigration("Old.Uncensor", "Body.Legacy", null, null)
                });
            var bodyMod = Mod(
                "mod.body",
                "Legacy Body",
                uncensorIds: new[]
                {
                    new UncensorSelectorId(UncensorSelectorCategory.Body, "Body.Legacy")
                });

            var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(baseMod, bodyMod));

            Assert.Empty(report.UnusedMods);
            var analysis = Assert.Single(report.Cards);
            Assert.Contains(analysis.References, r => r.Guid == "mod.base" && r.Status == ReferenceStatus.Used);
            Assert.Contains(analysis.References, r => r.Guid == "mod.body" && r.Status == ReferenceStatus.Used);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Progress_is_reported_and_cancellation_is_honored()
    {
        var card = Card("A", CardGame.Koikatsu, Ref("com.example.a"));
        var mod = Mod("com.example.a");
        var updates = new List<AnalysisProgress>();
        var progress = new SynchronousProgress<AnalysisProgress>(updates.Add);

        var report = AnalysisReportBuilder.Build(new[] { card }, ModSetOf(mod), progress);

        Assert.Equal(2, updates.Count);
        Assert.Equal(2, updates[^1].Processed);
        Assert.Equal(2, updates[^1].Total);
        Assert.Single(report.Cards);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            AnalysisReportBuilder.Build(new[] { card }, ModSetOf(mod), cancellationToken: cts.Token));
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private static CardInfo Card(string name, CardGame game, params ModReference[] refs) => new()
    {
        FilePath = $"/virtual/{name}.png",
        FileName = $"{name}.png",
        Type = CardType.Character,
        Game = game,
        CardName = name,
        FileSizeBytes = 1000,
        PayloadOffset = 100,
        References = refs
    };

    private static ModReference Ref(
        string guid,
        string? name = null,
        string? author = null,
        string? website = null,
        string? property = null,
        int? slot = null)
        => new(guid, name, author, website, ReferenceSource.CharacterCard, "Character card", property, slot, null, null);

    private static ModInfo Mod(
        string guid,
        string? name = null,
        string version = "1.0",
        bool disabled = false,
        string[]? games = null,
        IReadOnlyList<ModMigration>? migrations = null,
        IReadOnlyList<string>? materialEditorShaders = null,
        IReadOnlyList<UncensorSelectorId>? uncensorIds = null,
        IReadOnlyList<UncensorSelectorMigration>? uncensorMigrations = null,
        bool uncensorBase = false)
        => new()
        {
            Guid = guid,
            Name = name,
            Version = version,
            Games = games ?? Array.Empty<string>(),
            Migrations = migrations ?? Array.Empty<ModMigration>(),
            MaterialEditorShaderNames = materialEditorShaders ?? Array.Empty<string>(),
            UncensorSelectorIds = uncensorIds ?? Array.Empty<UncensorSelectorId>(),
            UncensorSelectorMigrations = uncensorMigrations ?? Array.Empty<UncensorSelectorMigration>(),
            IsUncensorSelectorBase = uncensorBase,
            FilePath = $"/virtual/mods/{guid}.zipmod",
            RelativePath = $"{guid}.zipmod",
            IsDisabled = disabled,
            IsActive = !disabled
        };

    private static ModSet ModSetOf(params ModInfo[] mods) => new() { Mods = mods };
}
