using System.IO;
using Microsoft.Win32;

namespace KKCardsInfo.Wpf.Services;

public interface IDialogService
{
    string[]? PickCardFiles();
    string? PickFolder(string title);
}

public sealed class WpfDialogService : IDialogService
{
    private string? _lastFolder;

    public string[]? PickCardFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add Koikatsu cards",
            Filter = "Koikatsu cards (*.png)|*.png|All files (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder))
            dialog.InitialDirectory = _lastFolder;

        if (dialog.ShowDialog() != true)
            return null;

        _lastFolder = Path.GetDirectoryName(dialog.FileNames[0]);
        return dialog.FileNames;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };
        if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder))
            dialog.InitialDirectory = _lastFolder;

        if (dialog.ShowDialog() != true)
            return null;

        _lastFolder = dialog.FolderName;
        return dialog.FolderName;
    }
}
