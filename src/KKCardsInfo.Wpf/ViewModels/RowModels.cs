namespace KKCardsInfo.Wpf.ViewModels;

public sealed record ReferenceRow(
    string ModName,
    string Guid,
    string Status,
    string Sources,
    int Occurrences,
    string Version,
    string Details);

public sealed record MissingModRow(
    string Name,
    string Guid,
    int CardCount,
    int Occurrences,
    string AffectedCards);

public sealed record PossibleReferenceRow(
    string CardName,
    string CardFile,
    string ModName,
    string Guid,
    int Hits,
    string State,
    string ModFile);

public sealed record LoadedModRow(
    string Name,
    string Version,
    string Guid,
    string Status,
    string Games,
    string File,
    string Note,
    string FilePath = "");

public sealed record DiagnosticRow(
    string Severity,
    string Source,
    string File,
    string Message,
    string? CardPath = null);
