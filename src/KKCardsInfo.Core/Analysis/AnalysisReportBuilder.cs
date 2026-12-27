using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Mods;

namespace KKCardsInfo.Core.Analysis;

public static class AnalysisReportBuilder
{
    private sealed record MigrationEdge(string GuidNew, MigrationType Type, string SourceModGuid);

    private sealed record Resolution(ReferenceStatus Status, ModInfo? Mod, string? Detail);

    private sealed class CardBuild
    {
        public required CardInfo Card { get; init; }
        public List<ReferenceGroup> References { get; } = new();
        public List<HeuristicMatch> Possible { get; } = new();
    }

    public static AnalysisReport Build(
        IReadOnlyList<CardInfo> cards,
        ModSet? mods,
        IProgress<AnalysisProgress>? progress = null,
        CancellationToken cancellationToken = default,
        AnalysisOptions? options = null)
    {
        options ??= AnalysisOptions.Default;
        var runHeuristic = mods != null && options.EnableHeuristicScan;
        var lookup = mods?.BuildLookup();
        var migrations = lookup != null ? BuildMigrationMap(lookup) : new Dictionary<string, List<MigrationEdge>>(StringComparer.OrdinalIgnoreCase);
        var usedModGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var shaderModGuids = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var uncensorModGuids = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var uncensorMigrationsByOldGuid = new Dictionary<string, List<(string SourceModGuid, UncensorSelectorMigration Migration)>>(StringComparer.OrdinalIgnoreCase);
        var uncensorBaseGuids = new List<string>();
        if (mods != null)
        {
            foreach (var mod in mods.Mods)
            {
                foreach (var shader in mod.MaterialEditorShaderNames)
                    AddDistinctGuid(shaderModGuids, shader.Trim(), mod.Guid);
                foreach (var selector in mod.UncensorSelectorIds)
                    AddDistinctGuid(uncensorModGuids, UncensorKey(selector.Category, selector.Id), mod.Guid);
                foreach (var migration in mod.UncensorSelectorMigrations)
                {
                    if (string.IsNullOrWhiteSpace(migration.GuidUncensor))
                        continue;
                    if (!uncensorMigrationsByOldGuid.TryGetValue(migration.GuidUncensor, out var entries))
                    {
                        entries = new List<(string, UncensorSelectorMigration)>();
                        uncensorMigrationsByOldGuid[migration.GuidUncensor] = entries;
                    }
                    entries.Add((mod.Guid, migration));
                }
                if (mod.IsUncensorSelectorBase)
                    AddDistinctGuid(uncensorBaseGuids, mod.Guid);
            }
        }

        void AddUncensorReferences(List<ModReference> target, UncensorSelectorCategory category, string? selectorId)
        {
            var id = selectorId?.Trim();
            if (string.IsNullOrEmpty(id))
                return;
            if (!uncensorModGuids.TryGetValue(UncensorKey(category, id), out var guids))
                return;
            var context = $"Uncensor Selector {CategoryLabel(category)} '{id}'";
            foreach (var guid in guids)
            {
                target.Add(new ModReference(
                    guid,
                    StoredName: null,
                    StoredAuthor: null,
                    StoredWebsite: null,
                    Source: ReferenceSource.UncensorSelector,
                    Context: context,
                    Property: context));
            }
        }

        var builds = new List<CardBuild>(cards.Count);
        var totalSteps = cards.Count * (runHeuristic ? 2 : 1);
        var processedSteps = 0;

        foreach (var card in cards)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var build = new CardBuild { Card = card };
            var syntheticReferences = new List<ModReference>();

            foreach (var shader in card.MaterialEditorShaderNames)
            {
                if (!shaderModGuids.TryGetValue(shader, out var guids))
                    continue;
                var context = $"Material Editor shader '{shader}'";
                foreach (var guid in guids)
                {
                    syntheticReferences.Add(new ModReference(
                        guid,
                        StoredName: null,
                        StoredAuthor: null,
                        StoredWebsite: null,
                        Source: ReferenceSource.MaterialEditorShader,
                        Context: context,
                        Property: shader));
                }
            }

            foreach (var selector in card.UncensorSelectorIds)
                AddUncensorReferences(syntheticReferences, selector.Category, selector.Id);

            foreach (var legacyGuid in card.LegacyUncensorGuids)
            {
                if (uncensorMigrationsByOldGuid.TryGetValue(legacyGuid, out var migrationEntries))
                {
                    foreach (var (sourceModGuid, migration) in migrationEntries)
                    {
                        var context = $"Uncensor Selector migration '{legacyGuid}'";
                        syntheticReferences.Add(new ModReference(
                            sourceModGuid,
                            StoredName: null,
                            StoredAuthor: null,
                            StoredWebsite: null,
                            Source: ReferenceSource.UncensorSelector,
                            Context: context,
                            Property: legacyGuid));
                        AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Body, migration.GuidBody);
                        AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Penis, migration.GuidPenis);
                        AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Balls, migration.GuidBalls);
                    }
                }
                else
                {
                    AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Body, legacyGuid);
                    AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Penis, legacyGuid);
                    AddUncensorReferences(syntheticReferences, UncensorSelectorCategory.Balls, legacyGuid);
                }
            }

            if (card.HasUncensorSelectorData)
            {
                foreach (var baseGuid in uncensorBaseGuids)
                {
                    syntheticReferences.Add(new ModReference(
                        baseGuid,
                        StoredName: null,
                        StoredAuthor: null,
                        StoredWebsite: null,
                        Source: ReferenceSource.UncensorSelector,
                        Context: "Uncensor Selector base support",
                        Property: "base"));
                }
            }

            var allOccurrences = card.References.Concat(syntheticReferences).ToList();
            foreach (var group in allOccurrences.GroupBy(r => r.Guid.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(group.Key))
                    continue;
                build.References.Add(BuildReferenceGroup(card, group.Key, group.ToList(), lookup, migrations, usedModGuids));
            }

            builds.Add(build);
            processedSteps++;
            progress?.Report(new AnalysisProgress(processedSteps, totalSteps, "Analyzing card references"));
        }

        var diagnostics = new List<AnalysisDiagnostic>();
        if (runHeuristic && lookup != null && builds.Count > 0 && lookup.AllByGuid.Count > 0)
        {
            var scanner = new GuidPatternScanner(lookup.AllByGuid.Values.Select(m => m.Guid));
            var scanWork = builds.ToDictionary(
                b => b.Card.FilePath,
                b =>
                {
                    var start = Math.Min(b.Card.PayloadOffset, b.Card.FileSizeBytes);
                    return Math.Max(1L, GuidPatternScanner.GetScannableByteCount(start, b.Card.FileSizeBytes, b.Card.HeuristicSkipRanges));
                },
                StringComparer.OrdinalIgnoreCase);
            var totalScanWork = scanWork.Values.Sum();
            var completedScanWork = 0L;
            var diagnosticsLock = new object();
            var maxParallelism = options.MaxDegreeOfParallelism > 0
                ? Math.Min(options.MaxDegreeOfParallelism, 32)
                : Math.Min(8, Math.Max(1, Environment.ProcessorCount));
            var scanChunkBytes = Math.Max(4096, options.ScanChunkBytes);

            void ScanBuild(CardBuild build)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var structural = new HashSet<string>(
                    build.References.SelectMany(r => r.Occurrences).Select(r => r.Guid.Trim()).Where(g => g.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                var workForCard = scanWork[build.Card.FilePath];
                var cardScanned = new long[1];
                var reportSubProgress = progress != null && workForCard > scanChunkBytes * 2L;
                Action<long>? onBytesScanned = null;
                if (reportSubProgress)
                {
                    onBytesScanned = delta =>
                    {
                        Interlocked.Add(ref cardScanned[0], delta);
                        var totalDone = Interlocked.Add(ref completedScanWork, delta);
                        progress!.Report(new AnalysisProgress(
                            Volatile.Read(ref processedSteps),
                            totalSteps,
                            "Scanning card data for possible references",
                            totalDone,
                            totalScanWork));
                    };
                }

                try
                {
                    var fileLength = new FileInfo(build.Card.FilePath).Length;
                    var end = Math.Min(build.Card.FileSizeBytes, fileLength);
                    var scanStart = Math.Min(build.Card.PayloadOffset, end);
                    var innerDegree = builds.Count > 1 ? 1 : maxParallelism;
                    var counts = scanner.ScanFile(
                        build.Card.FilePath,
                        scanStart,
                        end,
                        build.Card.HeuristicSkipRanges,
                        innerDegree,
                        scanChunkBytes,
                        cancellationToken,
                        onBytesScanned);
                    foreach (var pair in counts)
                    {
                        if (structural.Contains(pair.Key))
                            continue;

                        ModInfo? mod = null;
                        if (!lookup.ActiveByGuid.TryGetValue(pair.Key, out mod))
                        {
                            if (!lookup.DisabledByGuid.TryGetValue(pair.Key, out mod))
                                lookup.AllByGuid.TryGetValue(pair.Key, out mod);
                        }

                        if (mod == null)
                            continue;

                        build.Possible.Add(new HeuristicMatch
                        {
                            Guid = mod.Guid,
                            ModName = mod.DisplayName,
                            ModVersion = mod.Version,
                            ModDisabled = mod.IsDisabled,
                            Hits = pair.Value,
                            ModFilePath = mod.FilePath
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    lock (diagnosticsLock)
                    {
                        diagnostics.Add(new AnalysisDiagnostic
                        {
                            FilePath = build.Card.FilePath,
                            Message = $"Could not scan raw card data for possible references: {ex.Message}"
                        });
                    }
                }

                var remainingWork = Math.Max(0, workForCard - Interlocked.Read(ref cardScanned[0]));
                if (remainingWork > 0)
                    Interlocked.Add(ref completedScanWork, remainingWork);
                var processed = Interlocked.Increment(ref processedSteps);
                var completedWork = Interlocked.Read(ref completedScanWork);
                progress?.Report(new AnalysisProgress(
                    processed,
                    totalSteps,
                    "Scanning card data for possible references",
                    completedWork,
                    totalScanWork));
            }

            if (builds.Count > 1 && maxParallelism > 1)
            {
                Parallel.ForEach(
                    builds,
                    new ParallelOptions { MaxDegreeOfParallelism = maxParallelism, CancellationToken = cancellationToken },
                    ScanBuild);
            }
            else
            {
                foreach (var build in builds)
                    ScanBuild(build);
            }

            diagnostics.Sort((a, b) =>
            {
                var byFile = StringComparer.OrdinalIgnoreCase.Compare(a.FilePath, b.FilePath);
                return byFile != 0 ? byFile : StringComparer.Ordinal.Compare(a.Message, b.Message);
            });
        }

        var analyses = new List<CardAnalysis>(builds.Count);
        foreach (var build in builds)
        {
            var possible = build.Possible
                .OrderByDescending(m => m.Hits)
                .ThenBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
                .ToList();

            analyses.Add(new CardAnalysis
            {
                Card = build.Card,
                ModsLoaded = mods != null,
                References = build.References,
                PossibleReferences = possible
            });
        }

        var missing = BuildMissingSummaries(analyses);
        var unused = lookup == null
            ? Array.Empty<ModInfo>()
            : lookup.ActiveByGuid.Values
                .Where(m => !m.IsDisabled && !usedModGuids.Contains(m.Guid))
                .OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
                .ToArray();

        var possibleRows = analyses
            .SelectMany(a => a.PossibleReferences.Select(m => new CardHeuristicMatch { Card = a.Card, Match = m }))
            .OrderBy(r => r.Card.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(r => r.Match.Hits)
            .ThenBy(r => r.Match.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AnalysisReport
        {
            ModsLoaded = mods != null,
            Cards = analyses,
            MissingMods = missing,
            UnusedMods = unused,
            PossibleReferences = possibleRows,
            Diagnostics = diagnostics
        };
    }

    private static ReferenceGroup BuildReferenceGroup(
        CardInfo card,
        string guid,
        List<ModReference> occurrences,
        ModSetLookup? lookup,
        Dictionary<string, List<MigrationEdge>> migrations,
        HashSet<string> usedModGuids)
    {
        string? storedName = FirstNonEmpty(occurrences.Select(o => o.StoredName));
        string? storedAuthor = FirstNonEmpty(occurrences.Select(o => o.StoredAuthor));
        string? storedWebsite = FirstNonEmpty(occurrences.Select(o => o.StoredWebsite));

        ReferenceStatus status;
        string? detail = null;
        ModInfo? resolvedMod = null;

        if (lookup == null)
        {
            status = ReferenceStatus.Unchecked;
        }
        else
        {
            var resolution = Resolve(card.Game, guid, lookup, migrations);
            status = resolution.Status;
            detail = resolution.Detail;
            resolvedMod = resolution.Mod;
            if (resolvedMod != null)
                usedModGuids.Add(resolvedMod.Guid);
        }

        if (detail == null)
            detail = BuildSyntheticReferenceDetail(occurrences);

        var sourceCounts = occurrences
            .GroupBy(o => o.Source)
            .OrderBy(g => (int)g.Key)
            .Select(g => new SourceCount(g.Key, g.Count()))
            .ToList();

        return new ReferenceGroup
        {
            Guid = guid,
            StoredName = storedName,
            StoredAuthor = storedAuthor,
            StoredWebsite = storedWebsite,
            LoadedModName = resolvedMod?.Name,
            LoadedModVersion = resolvedMod?.Version,
            LoadedModFilePath = resolvedMod?.FilePath,
            Status = status,
            StatusDetail = detail,
            OccurrenceCount = occurrences.Count,
            SourceCounts = sourceCounts,
            Occurrences = occurrences
        };
    }

    private static Resolution Resolve(
        CardGame cardGame,
        string guid,
        ModSetLookup lookup,
        Dictionary<string, List<MigrationEdge>> migrations)
    {
        if (lookup.ActiveByGuid.TryGetValue(guid, out var active))
        {
            if (!active.SupportsGame(cardGame))
            {
                return new Resolution(
                    ReferenceStatus.GameMismatch,
                    active,
                    $"Mod is tagged for {DescribeGames(active)} but the card is {GameLabel(cardGame)}.");
            }

            return new Resolution(ReferenceStatus.Used, active, null);
        }

        if (lookup.DisabledByGuid.TryGetValue(guid, out var disabled))
        {
            return new Resolution(
                ReferenceStatus.PresentDisabled,
                disabled,
                "Matching mod file is disabled; the game will not load it.");
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Guid, string Path, int Depth)>();
        queue.Enqueue((guid, guid, 0));
        visited.Add(guid);

        while (queue.Count > 0)
        {
            var (current, path, depth) = queue.Dequeue();
            if (depth >= 16 || !migrations.TryGetValue(current, out var edges))
                continue;

            foreach (var edge in edges)
            {
                if (!visited.Add(edge.GuidNew))
                    continue;

                var newPath = path + " -> " + edge.GuidNew;
                if (lookup.ActiveByGuid.TryGetValue(edge.GuidNew, out var target))
                {
                    var migrationDetail = $"Migrated: {newPath} ({edge.Type}).";
                    if (!target.SupportsGame(cardGame))
                    {
                        return new Resolution(
                            ReferenceStatus.GameMismatch,
                            target,
                            $"{migrationDetail} Target mod is tagged for {DescribeGames(target)} but the card is {GameLabel(cardGame)}.");
                    }

                    return new Resolution(ReferenceStatus.UsedViaMigration, target, migrationDetail);
                }

                if (lookup.DisabledByGuid.TryGetValue(edge.GuidNew, out var disabledTarget))
                {
                    return new Resolution(
                        ReferenceStatus.PresentDisabled,
                        disabledTarget,
                        $"Migrated: {newPath} ({edge.Type}), but the target mod file is disabled.");
                }

                queue.Enqueue((edge.GuidNew, newPath, depth + 1));
            }
        }

        return new Resolution(ReferenceStatus.Missing, null, null);
    }

    private static Dictionary<string, List<MigrationEdge>> BuildMigrationMap(ModSetLookup lookup)
    {
        var map = new Dictionary<string, List<MigrationEdge>>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in lookup.ActiveByGuid.Values)
        {
            foreach (var migration in mod.Migrations)
            {
                var oldGuid = migration.GuidOld.Trim();
                var newGuid = migration.GuidNew.Trim();
                if (oldGuid.Length == 0 || newGuid.Length == 0 || string.Equals(oldGuid, newGuid, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!map.TryGetValue(oldGuid, out var edges))
                {
                    edges = new List<MigrationEdge>();
                    map[oldGuid] = edges;
                }

                edges.Add(new MigrationEdge(newGuid, migration.Type, mod.Guid));
            }
        }

        return map;
    }

    private static void AddDistinctGuid(Dictionary<string, List<string>> map, string key, string guid)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(guid))
            return;
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<string>();
            map[key] = list;
        }
        if (!list.Contains(guid, StringComparer.OrdinalIgnoreCase))
            list.Add(guid);
    }

    private static void AddDistinctGuid(List<string> list, string guid)
    {
        if (!string.IsNullOrWhiteSpace(guid) && !list.Contains(guid, StringComparer.OrdinalIgnoreCase))
            list.Add(guid);
    }

    private static string UncensorKey(UncensorSelectorCategory category, string id) =>
        $"{(int)category}:{id.Trim()}";

    private static string CategoryLabel(UncensorSelectorCategory category) => category switch
    {
        UncensorSelectorCategory.Body => "body",
        UncensorSelectorCategory.Penis => "penis",
        UncensorSelectorCategory.Balls => "balls",
        _ => category.ToString()
    };

    private static string? BuildSyntheticReferenceDetail(IReadOnlyList<ModReference> occurrences)
    {
        var parts = new List<string>();
        var shaderNames = occurrences
            .Where(o => o.Source == ReferenceSource.MaterialEditorShader)
            .Select(o => (o.Property ?? o.Context ?? string.Empty).Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (shaderNames.Count > 0)
            parts.Add("Material Editor shader(s): " + string.Join(", ", shaderNames.Select(s => $"'{s}'")));

        var uncensorLabels = occurrences
            .Where(o => o.Source == ReferenceSource.UncensorSelector)
            .Select(o => (o.Context ?? o.Property ?? string.Empty).Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (uncensorLabels.Count > 0)
            parts.Add(string.Join("; ", uncensorLabels));

        return parts.Count == 0 ? null : "Used via " + string.Join("; ", parts) + ".";
    }

    private static List<MissingModSummary> BuildMissingSummaries(IReadOnlyList<CardAnalysis> analyses)
    {
        var byGuid = new Dictionary<string, (string? StoredName, int CardCount, int Occurrences, List<string> Cards)>(StringComparer.OrdinalIgnoreCase);
        var cardSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var analysis in analyses)
        {
            foreach (var reference in analysis.References.Where(r => r.Status == ReferenceStatus.Missing))
            {
                var key = reference.Guid.Trim();
                if (!byGuid.TryGetValue(key, out var entry))
                    entry = (null, 0, 0, new List<string>());

                var storedName = entry.StoredName ?? reference.StoredName;
                entry.Occurrences += reference.OccurrenceCount;
                if (!cardSets.TryGetValue(key, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    cardSets[key] = set;
                }
                if (set.Add(analysis.Card.FilePath))
                {
                    entry.CardCount++;
                    entry.Cards.Add(analysis.Card.DisplayName);
                }

                byGuid[key] = (storedName, entry.CardCount, entry.Occurrences, entry.Cards);
            }
        }

        return byGuid
            .Select(pair => new MissingModSummary
            {
                Guid = pair.Key,
                StoredName = pair.Value.StoredName,
                CardCount = pair.Value.CardCount,
                TotalOccurrences = pair.Value.Occurrences,
                AffectedCards = pair.Value.Cards
            })
            .OrderByDescending(m => m.CardCount)
            .ThenBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? FirstNonEmpty(IEnumerable<string?> values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private static string GameLabel(CardGame game) => game switch
    {
        CardGame.Koikatsu => "Koikatsu",
        CardGame.KoikatsuSunshine => "Koikatsu Sunshine",
        _ => "an unknown game"
    };

    private static string DescribeGames(ModInfo mod) =>
        mod.Games.Count == 0 ? "any game" : string.Join(", ", mod.Games);
}
