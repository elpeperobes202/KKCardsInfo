using KKCardsInfo.Core.Cards;

namespace KKCardsInfo.Core.Mods;

public enum ModDiagnosticKind
{
    InvalidArchive,
    MissingManifest,
    NestedManifest,
    ManifestCaseMismatch,
    InvalidManifest,
    MissingGuid,
    SchemaVersion,
    InvalidMigration,
    Duplicate,
    Disabled,
    Other
}

public enum ModDiagnosticSeverity
{
    Info,
    Warning,
    Error
}

public sealed class ModDiagnostic
{
    public required string FilePath { get; init; }
    public string? RelativePath { get; init; }
    public ModDiagnosticKind Kind { get; init; }
    public ModDiagnosticSeverity Severity { get; init; }
    public required string Message { get; init; }
    public string? ModGuid { get; init; }
}

public enum MigrationType
{
    Migrate,
    MigrateAll,
    StripAll
}

public sealed record ModMigration(
    MigrationType Type,
    string GuidOld,
    string GuidNew,
    string? Category,
    int? IdOld,
    int? IdNew,
    string SourceModGuid);

public enum UncensorSelectorCategory
{
    Body,
    Penis,
    Balls
}

public sealed record UncensorSelectorId(UncensorSelectorCategory Category, string Id);

public sealed record UncensorSelectorMigration(
    string GuidUncensor,
    string? GuidBody,
    string? GuidPenis,
    string? GuidBalls);

public sealed class ModInfo
{
    public required string Guid { get; init; }
    public string? Name { get; init; }
    public string? Version { get; init; }
    public string? Author { get; init; }
    public string? Website { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Games { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ModMigration> Migrations { get; init; } = Array.Empty<ModMigration>();
    public IReadOnlyList<string> MaterialEditorShaderNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<UncensorSelectorId> UncensorSelectorIds { get; init; } = Array.Empty<UncensorSelectorId>();
    public IReadOnlyList<UncensorSelectorMigration> UncensorSelectorMigrations { get; init; } = Array.Empty<UncensorSelectorMigration>();
    public bool IsUncensorSelectorBase { get; init; }
    public required string FilePath { get; init; }
    public required string RelativePath { get; init; }
    public long FileSizeBytes { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public bool IsDisabled { get; init; }
    public bool IsActive { get; set; }
    public string? ShadowedBy { get; set; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Path.GetFileName(FilePath) : Name!;

    public bool SupportsGame(CardGame game)
    {
        if (game == CardGame.Unknown || Games.Count == 0)
            return true;

        foreach (var tag in Games)
        {
            var normalized = tag.Trim().ToLowerInvariant();
            if (game == CardGame.Koikatsu && normalized is "koikatsu" or "koikatu" or "コイカツ")
                return true;
            if (game == CardGame.KoikatsuSunshine && normalized is "koikatsu sunshine" or "koikatu sunshine" or "コイカツ sunshine")
                return true;
        }

        return false;
    }
}

public sealed class ModSet
{
    public IReadOnlyList<string> Roots { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ModInfo> Mods { get; init; } = Array.Empty<ModInfo>();
    public IReadOnlyList<ModDiagnostic> Diagnostics { get; init; } = Array.Empty<ModDiagnostic>();
    public IReadOnlyList<SkippedMod> SkippedMods { get; init; } = Array.Empty<SkippedMod>();
    public DateTime ScannedAtUtc { get; init; }

    public ModSetLookup BuildLookup() => new(Mods);
}

public sealed record SkippedMod(
    string Guid,
    string? Name,
    string? Version,
    string FilePath,
    string? RelativePath,
    string ExistingFilePath);

public sealed class ModMergeResult
{
    public required ModSet Set { get; init; }
    public IReadOnlyList<SkippedMod> Skipped { get; init; } = Array.Empty<SkippedMod>();
}

public sealed class ModSetLookup
{
    public Dictionary<string, ModInfo> ActiveByGuid { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ModInfo> DisabledByGuid { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ModInfo> AllByGuid { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ModSetLookup(IReadOnlyList<ModInfo> mods)
    {
        foreach (var mod in mods)
        {
            if (!AllByGuid.ContainsKey(mod.Guid) || (mod.IsActive && !AllByGuid[mod.Guid].IsActive))
                AllByGuid[mod.Guid] = mod;

            if (mod.IsActive && !mod.IsDisabled)
                ActiveByGuid.TryAdd(mod.Guid, mod);
            else if (mod.IsDisabled)
                DisabledByGuid.TryAdd(mod.Guid, mod);
        }
    }
}
