using System.Diagnostics;
using System.IO;

namespace KKCardsInfo.Wpf.Services;

public interface IExplorerService
{
    bool RevealFile(string path, out string? error);
}

public sealed class WindowsExplorerService : IExplorerService
{
    public bool RevealFile(string path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "No file path is selected.";
            return false;
        }

        try
        {
            var isFile = File.Exists(path);
            if (!isFile && !Directory.Exists(path))
            {
                error = $"File not found:\n{path}";
                return false;
            }

            var arguments = isFile ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments)
            {
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            AppLog.Error("Could not open File Explorer", ex);
            error = ex.Message;
            return false;
        }
    }
}
