using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using KKCardsInfo.Core.Cards;
using KKCardsInfo.Wpf.Services;

namespace KKCardsInfo.Wpf.ViewModels;

public sealed partial class CardItemViewModel : ObservableObject
{
    private readonly string _filePath;
    private readonly string _fileName;
    private readonly long _fileSizeBytes;

    public CardInfo? Card { get; }
    public string? ErrorMessage { get; }

    [ObservableProperty]
    private BitmapImage? _thumbnail;

    [ObservableProperty]
    private string _analysisStatus = "Not analyzed";

    public CardItemViewModel(CardInfo card)
    {
        Card = card;
        _filePath = card.FilePath;
        _fileName = card.FileName;
        _fileSizeBytes = card.FileSizeBytes;
    }

    private CardItemViewModel(string filePath, string errorMessage, long fileSizeBytes)
    {
        _filePath = filePath;
        _fileName = Path.GetFileName(filePath);
        _fileSizeBytes = fileSizeBytes;
        ErrorMessage = errorMessage;
        _analysisStatus = "Failed to load";
    }

    public static CardItemViewModel Failed(string filePath, string errorMessage, long fileSizeBytes = 0) =>
        new(filePath, errorMessage, fileSizeBytes);

    public bool IsFailed => Card == null;
    public bool IsScene => Card?.Type == CardType.Scene;
    public bool HasCardName => !IsFailed && !string.IsNullOrWhiteSpace(Card!.CardName);
    public string DisplayName => Card?.DisplayName ?? _fileName;
    public string FileName => _fileName;
    public string FilePath => _filePath;
    public string? CardName => Card?.CardName;
    public string GameText => IsFailed ? "Unreadable" : FormatGame(Card!.Game);
    public string TypeText => IsFailed ? "Failed card" : Card!.Type == CardType.Scene ? "Scene card" : "Character card";
    public string SizeText => FormatSize(_fileSizeBytes);
    public string EmbeddedCharactersText => Card?.Type == CardType.Scene
        ? $"Embedded characters: {Card.EmbeddedCharacterCount}"
        : string.Empty;
    public IReadOnlyList<string> Warnings => Card?.Warnings ?? Array.Empty<string>();
    public string WarningsHeader => IsFailed
        ? "Load error"
        : $"Format warnings ({Card!.Warnings.Count})";

    public void UpdateThumbnail(bool showThumbnails)
    {
        Thumbnail = showThumbnails ? ThumbnailService.Create(Card?.PreviewPng) : null;
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        var q = query.Trim();
        if (Contains(DisplayName, q) || Contains(FileName, q) || Contains(GameText, q) ||
            Contains(TypeText, q) || Contains(CardName, q) || Contains(FilePath, q) ||
            Contains(ErrorMessage, q))
            return true;

        if (Card == null)
            return false;

        foreach (var reference in Card.References)
        {
            if (Contains(reference.Guid, q) || Contains(reference.StoredName, q) ||
                Contains(reference.StoredAuthor, q) || Contains(reference.Property, q))
                return true;
        }

        return false;
    }

    private static bool Contains(string? text, string query) =>
        !string.IsNullOrEmpty(text) && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string FormatGame(CardGame game) => game switch
    {
        CardGame.Koikatsu => "Koikatsu",
        CardGame.KoikatsuSunshine => "Koikatsu Sunshine",
        _ => "Unknown game"
    };

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        double value = bytes;
        string[] units = { "KB", "MB", "GB" };
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        } while (value >= 1024 && unit < units.Length - 1);

        return value >= 100 ? $"{value:0} {units[unit]}" : value >= 10 ? $"{value:0.0} {units[unit]}" : $"{value:0.00} {units[unit]}";
    }
}
