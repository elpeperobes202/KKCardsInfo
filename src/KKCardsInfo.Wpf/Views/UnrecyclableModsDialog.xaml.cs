using System.ComponentModel;
using System.Windows;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Wpf.Services;
using KKCardsInfo.Wpf.ViewModels;

namespace KKCardsInfo.Wpf.Views;

public sealed record UnrecyclableModRow(
    string Name,
    string Version,
    string Size,
    string Guid,
    string File,
    string Reason);

public partial class UnrecyclableModsDialog : Window
{
    public UnrecyclableModsAction Result { get; private set; } = UnrecyclableModsAction.LeaveInPlace;

    public UnrecyclableModsDialog(IReadOnlyList<ModRecycleRejection> files)
    {
        InitializeComponent();
        HeadingText.Text = files.Count == 1
            ? "1 file cannot be sent to the Recycle Bin"
            : $"{files.Count} files cannot be sent to the Recycle Bin";
        BatchNoteText.Text = $"Batch choice: applies to all {files.Count} file(s).";
        FilesGrid.ItemsSource = files.Select(f => new UnrecyclableModRow(
            f.Mod.DisplayName,
            f.Mod.Version ?? string.Empty,
            CardItemViewModel.FormatSize(Math.Max(0, f.Mod.FileSizeBytes)),
            f.Mod.Guid,
            f.Mod.FilePath,
            string.IsNullOrWhiteSpace(f.Reason) ? "Windows cannot recycle this file." : f.Reason!)).ToList();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (Result == UnrecyclableModsAction.LeaveInPlace)
            return;
    }

    private void Leave_Click(object sender, RoutedEventArgs e)
    {
        Result = UnrecyclableModsAction.LeaveInPlace;
        DialogResult = true;
    }

    private void MoveToUnusedMods_Click(object sender, RoutedEventArgs e)
    {
        Result = UnrecyclableModsAction.MoveToUnusedMods;
        DialogResult = true;
    }

    private void DeletePermanently_Click(object sender, RoutedEventArgs e)
    {
        Result = UnrecyclableModsAction.DeletePermanently;
        DialogResult = true;
    }
}
