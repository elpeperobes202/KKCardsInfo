using System.IO;
using System.Text;

namespace KKCardsInfo.Wpf.Services;

public static class AppLog
{
    private static readonly object Gate = new();
    private static bool _enabled;
    private static string _logFilePath = Path.Combine(AppContext.BaseDirectory, "KKCardsInfo.log");

    public static string LogFilePath
    {
        get
        {
            lock (Gate)
                return _logFilePath;
        }
    }

    public static bool Enabled
    {
        get
        {
            lock (Gate)
                return _enabled;
        }
    }

    public static void Configure(bool enabled, string logFilePath)
    {
        lock (Gate)
        {
            _enabled = enabled;
            _logFilePath = logFilePath;
        }

        if (enabled)
            WriteEntry($"Logging enabled. Log file: {logFilePath}");
    }

    public static void Error(string context, Exception exception)
    {
        WriteEntry($"{context}{Environment.NewLine}{exception.GetType().FullName}: {exception.Message}{Environment.NewLine}{exception.StackTrace}");
    }

    public static void WriteEntry(string message)
    {
        lock (Gate)
        {
            if (!_enabled)
                return;
            try
            {
                var directory = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.AppendAllText(
                    _logFilePath,
                    $"[{DateTime.Now:O}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
