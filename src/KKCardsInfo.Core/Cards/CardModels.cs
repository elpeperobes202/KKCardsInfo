using KKCardsInfo.Core.Common;

namespace KKCardsInfo.Core.Cards;

public enum CardType
{
    Character,
    Scene
}

public enum CardGame
{
    Unknown,
    Koikatsu,
    KoikatsuSunshine
}

public enum ReferenceSource
{
    CharacterCard,
    SceneCharacter,
    SceneItem,
    ScenePattern,
    SceneMap,
    SceneFilter,
    SceneRamp,
    SceneBgm
}

public enum ReferenceStatus
{
    Unchecked,
    Used,
    UsedViaMigration,
    Missing,
    PresentDisabled,
    GameMismatch
}

public sealed record ModReference(
    string Guid,
    string? StoredName,
    string? StoredAuthor,
    string? StoredWebsite,
    ReferenceSource Source,
    string? Context = null,
    string? Property = null,
    int? Slot = null,
    int? LocalSlot = null,
    int? Category = null);

public sealed record PluginInfo(string Id, int Version);

public sealed class CardInfo
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public CardType Type { get; init; }
    public CardGame Game { get; init; }
    public string? CardName { get; init; }
    public byte[]? PreviewPng { get; init; }
    public long FileSizeBytes { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public long PayloadOffset { get; init; }
    public int EmbeddedCharacterCount { get; init; }
    public IReadOnlyList<ModReference> References { get; init; } = Array.Empty<ModReference>();
    public IReadOnlyList<PluginInfo> OtherPlugins { get; init; } = Array.Empty<PluginInfo>();
    public IReadOnlyList<FileByteRange> HeuristicSkipRanges { get; init; } = Array.Empty<FileByteRange>();
    public string? FormatVersion { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public string DisplayName => string.IsNullOrWhiteSpace(CardName) ? FileName : CardName!;
}

public sealed class CardReadOutcome
{
    public required string FilePath { get; init; }
    public CardInfo? Card { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

    public bool Success => Card != null;
}
