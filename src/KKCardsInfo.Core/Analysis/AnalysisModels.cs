using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Mods;

namespace KKCardsInfo.Core.Analysis;

public sealed record SourceCount(ReferenceSource Source, int Count);

public sealed class ReferenceGroup
{
    public required string Guid { get; init; }
    public string? StoredName { get; init; }
    public string? StoredAuthor { get; init; }
    public string? StoredWebsite { get; init; }
    public string? LoadedModName { get; init; }
    public string? LoadedModVersion { get; init; }
    public string? LoadedModFilePath { get; init; }
    public ReferenceStatus Status { get; init; }
    public string? StatusDetail { get; init; }
    public int OccurrenceCount { get; init; }
    public IReadOnlyList<SourceCount> SourceCounts { get; init; } = Array.Empty<SourceCount>();
    public IReadOnlyList<ModReference> Occurrences { get; init; } = Array.Empty<ModReference>();

    public string DisplayModName => !string.IsNullOrWhiteSpace(LoadedModName)
        ? LoadedModName!
        : !string.IsNullOrWhiteSpace(StoredName) ? StoredName! : "(unknown mod)";

    public string SourcesSummary => string.Join(", ", SourceCounts.Select(sc => $"{SourceLabel(sc.Source)} x{sc.Count}"));

    public static string SourceLabel(ReferenceSource source) => source switch
    {
        ReferenceSource.CharacterCard => "Character card",
        ReferenceSource.SceneCharacter => "Scene character",
        ReferenceSource.SceneItem => "Scene item",
        ReferenceSource.ScenePattern => "Pattern",
        ReferenceSource.SceneMap => "Map",
        ReferenceSource.SceneFilter => "Filter",
        ReferenceSource.SceneRamp => "Ramp",
        ReferenceSource.SceneBgm => "BGM",
        ReferenceSource.MaterialEditorShader => "Material Editor shader",
        ReferenceSource.UncensorSelector => "Uncensor Selector",
        _ => source.ToString()
    };
}

public sealed class HeuristicMatch
{
    public required string Guid { get; init; }
    public required string ModName { get; init; }
    public string? ModVersion { get; init; }
    public bool ModDisabled { get; init; }
    public int Hits { get; init; }
    public string? ModFilePath { get; init; }
}

public sealed class CardHeuristicMatch
{
    public required CardInfo Card { get; init; }
    public required HeuristicMatch Match { get; init; }
}

public sealed class CardAnalysis
{
    public required CardInfo Card { get; init; }
    public bool ModsLoaded { get; init; }
    public IReadOnlyList<ReferenceGroup> References { get; init; } = Array.Empty<ReferenceGroup>();
    public IReadOnlyList<HeuristicMatch> PossibleReferences { get; init; } = Array.Empty<HeuristicMatch>();

    public int UncheckedCount => References.Count(r => r.Status == ReferenceStatus.Unchecked);
    public int UsedCount => References.Count(r => r.Status == ReferenceStatus.Used);
    public int MigratedCount => References.Count(r => r.Status == ReferenceStatus.UsedViaMigration);
    public int MissingCount => References.Count(r => r.Status == ReferenceStatus.Missing);
    public int DisabledCount => References.Count(r => r.Status == ReferenceStatus.PresentDisabled);
    public int GameMismatchCount => References.Count(r => r.Status == ReferenceStatus.GameMismatch);
    public int WarningReferenceCount => DisabledCount + GameMismatchCount;
    public int TotalOccurrences => References.Sum(r => r.OccurrenceCount);
}

public sealed class MissingModSummary
{
    public required string Guid { get; init; }
    public string? StoredName { get; init; }
    public int CardCount { get; init; }
    public int TotalOccurrences { get; init; }
    public IReadOnlyList<string> AffectedCards { get; init; } = Array.Empty<string>();

    public string DisplayName => string.IsNullOrWhiteSpace(StoredName) ? "(unknown mod)" : StoredName!;
}

public sealed class AnalysisDiagnostic
{
    public required string FilePath { get; init; }
    public required string Message { get; init; }
}

public sealed class AnalysisReport
{
    public bool ModsLoaded { get; init; }
    public IReadOnlyList<CardAnalysis> Cards { get; init; } = Array.Empty<CardAnalysis>();
    public IReadOnlyList<MissingModSummary> MissingMods { get; init; } = Array.Empty<MissingModSummary>();
    public IReadOnlyList<ModInfo> UnusedMods { get; init; } = Array.Empty<ModInfo>();
    public IReadOnlyList<CardHeuristicMatch> PossibleReferences { get; init; } = Array.Empty<CardHeuristicMatch>();
    public IReadOnlyList<AnalysisDiagnostic> Diagnostics { get; init; } = Array.Empty<AnalysisDiagnostic>();
}

public sealed record AnalysisProgress(int Processed, int Total, string Stage, long CompletedWork = 0, long TotalWork = 0);

public sealed record AnalysisOptions(
    int MaxDegreeOfParallelism = 0,
    int ScanChunkBytes = 256 * 1024,
    bool EnableHeuristicScan = true)
{
    public static AnalysisOptions Default { get; } = new();
}
