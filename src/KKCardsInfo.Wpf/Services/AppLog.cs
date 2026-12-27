using System.IO;
using System.Text;

namespace KKCardsInfo.Wpf.Services;

public static class AppLog
{
    private static readonly object Gate = new();

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KKCardsInfo",
        "logs");

    public static void Error(string context, Exception exception) => Write(context, exception);

    public static void Write(string context, Exception exception)
    {
        try
        {
            var entry = new StringBuilder()
                .Append('[').Append(DateTime.Now.ToString("O")).Append("] ")
                .AppendLine(context)
                .AppendLine($"{exception.GetType().FullName}: {exception.Message}")
                .AppendLine(exception.StackTrace)
                .AppendLine()
                .ToString();
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                var file = Path.Combine(LogDirectory, $"kkcardsinfo-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(file, entry, Encoding.UTF8);
            }
        }
        catch
        {
        }
    }
}
