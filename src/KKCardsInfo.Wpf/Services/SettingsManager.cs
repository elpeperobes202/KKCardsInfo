using System.IO;
using System.Text.Json;
using KKCardsInfo.Core.Configuration;

namespace KKCardsInfo.Wpf.Services;

public sealed class StoragePaths
{
    private StoragePaths(string baseDirectory, bool usingFallback)
    {
        BaseDirectory = baseDirectory;
        UsingFallback = usingFallback;
    }

    public string BaseDirectory { get; }
    public bool UsingFallback { get; }
    public string SettingsPath => Path.Combine(BaseDirectory, "settings.json");
    public string LogPath => Path.Combine(BaseDirectory, "KKCardsInfo.log");

    public static StoragePaths Resolve()
    {
        var executableDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        return IsWritableDirectory(executableDirectory)
            ? new StoragePaths(executableDirectory, usingFallback: false)
            : CreateFallback();
    }

    public static StoragePaths CreateFallback()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KKCardsInfo");
        return new StoragePaths(directory, usingFallback: true);
    }

    private static bool IsWritableDirectory(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".kkcardsinfo-write-test-{Guid.NewGuid():N}");
            using var stream = new FileStream(
                probe,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

public sealed class SettingsManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private SettingsManager(StoragePaths paths, AppSettings settings)
    {
        Paths = paths;
        Current = settings.Clone();
        Current.Normalize();
    }

    public StoragePaths Paths { get; private set; }
    public AppSettings Current { get; private set; }
    public EffectiveSettings Effective => Current.Resolve();

    public static SettingsManager Load()
    {
        var paths = StoragePaths.Resolve();
        var settings = LoadSettingsFile(paths.SettingsPath) ?? AppSettings.Default.Clone();
        return new SettingsManager(paths, settings);
    }

    public bool TrySave(AppSettings updated, out string? error)
    {
        var candidate = updated.Clone();
        candidate.Normalize();
        if (TrySaveTo(Paths.SettingsPath, candidate, out error))
        {
            Current = candidate;
            return true;
        }

        if (!Paths.UsingFallback)
        {
            var fallback = StoragePaths.CreateFallback();
            if (TrySaveTo(fallback.SettingsPath, candidate, out var fallbackError))
            {
                Paths = fallback;
                Current = candidate;
                error = null;
                return true;
            }

            error = $"{error} Fallback save also failed: {fallbackError}";
        }

        return false;
    }

    private static AppSettings? LoadSettingsFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            settings?.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool TrySaveTo(string path, AppSettings settings, out string? error)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, path, overwrite: true);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            error = ex.Message;
            return false;
        }
    }
}
