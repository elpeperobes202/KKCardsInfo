using System.IO;
using System.Windows;
using KKCardsInfo.Core.Configuration;
using Microsoft.Win32;
using KKCardsInfo.Wpf.Views;

namespace KKCardsInfo.Wpf.Services;

public enum ModFolderLoadAction
{
    KeepAndAdd,
    Replace,
    Cancel
}

public enum ConfirmationTone
{
    Normal,
    Caution,
    StrongWarning
}

public interface IDialogService
{
    string[]? PickCardFiles();
    string? PickFolder(string title);
    bool Confirm(string title, string message);
    bool ConfirmWithTone(string title, string message, ConfirmationTone tone);
    void ShowInfo(string title, string message);
    ModFolderLoadAction AskModFolderAction(string newFolder);
    void ShowLongText(string title, string heading, string message, bool isError = false);
    AppSettings? ShowSettings(AppSettings current, string settingsPath, string logPath, bool usingFallback);
    void ShowAbout();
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

    public bool Confirm(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public bool ConfirmWithTone(string title, string message, ConfirmationTone tone)
    {
        var icon = tone switch
        {
            ConfirmationTone.StrongWarning => MessageBoxImage.Warning,
            ConfirmationTone.Caution => MessageBoxImage.Question,
            _ => MessageBoxImage.Question
        };
        return MessageBox.Show(message, title, MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;
    }

    public void ShowInfo(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public ModFolderLoadAction AskModFolderAction(string newFolder)
    {
        var message =
            "Mods are already loaded.\n\n" +
            $"New folder:\n{newFolder}\n\n" +
            "Yes = Keep currently loaded mods and add this folder (same GUID/version mods are skipped).\n" +
            "No = Replace the currently loaded mods with this folder.\n" +
            "Cancel = Keep everything unchanged.";
        var result = MessageBox.Show(message, "Load mods folder", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => ModFolderLoadAction.KeepAndAdd,
            MessageBoxResult.No => ModFolderLoadAction.Replace,
            _ => ModFolderLoadAction.Cancel
        };
    }

    public void ShowLongText(string title, string heading, string message, bool isError = false)
    {
        var dialog = new LongTextDialog(title, heading, message, isError);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner && !ReferenceEquals(owner, dialog))
            dialog.Owner = owner;
        dialog.ShowDialog();
    }

    public AppSettings? ShowSettings(AppSettings current, string settingsPath, string logPath, bool usingFallback)
    {
        var dialog = new SettingsWindow(current, settingsPath, logPath, usingFallback);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner && !ReferenceEquals(owner, dialog))
            dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public void ShowAbout()
    {
        var dialog = new InfoWindow();
        if (Application.Current?.MainWindow is { IsLoaded: true } owner && !ReferenceEquals(owner, dialog))
            dialog.Owner = owner;
        dialog.ShowDialog();
    }
}
