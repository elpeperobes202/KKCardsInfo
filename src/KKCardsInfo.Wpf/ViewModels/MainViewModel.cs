using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KKCardsInfo.Core.Analysis;
using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Common;
using KKCardsInfo.Core.Configuration;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Wpf.Services;

namespace KKCardsInfo.Wpf.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly SettingsManager _settings;
    private readonly IExplorerService _explorer = new WindowsExplorerService();
    private readonly IRecycleBinService _recycleBin = new SafeRecycleBinService();
    private readonly IModFileRemover _permanentRemover = new PermanentFileRemover();
    private readonly ObservableCollection<CardItemViewModel> _cards = new();
    private readonly List<(string Path, string Message)> _cardErrors = new();
    private readonly List<(string File, string Message)> _cleanupErrors = new();
    private readonly Dictionary<string, CardAnalysis> _analysisByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _operationStopwatch = new();
    private IReadOnlyList<ModInfo> _selectedUnusedMods = Array.Empty<ModInfo>();
    private CancellationTokenSource? _operationCts;
    private AnalysisReport? _report;
    private ModSet? _modSet;

    public ICollectionView CardsView { get; }

    public event Action<IReadOnlyList<ModInfo>>? UnusedSelectionRequested;

    [ObservableProperty]
    private CardItemViewModel? _selectedCard;

    [ObservableProperty]
    private DiagnosticRow? _selectedDiagnostic;

    [ObservableProperty]
    private string _selectedUnusedSummary = "No mods selected";

    [ObservableProperty]
    private string _unusedSelectionInfo = string.Empty;

    [ObservableProperty]
    private bool _showThumbnails = true;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Add cards or a folder to begin.";

    [ObservableProperty]
    private string _summaryText = "0 cards/scenes · no mods loaded";

    [ObservableProperty]
    private string _cardListHeader = "Cards / Scenes (0)";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string _modsSourceText = "No mods folder loaded";

    [ObservableProperty]
    private IReadOnlyList<ReferenceRow> _selectedReferences = Array.Empty<ReferenceRow>();

    [ObservableProperty]
    private string _referencesTabHeader = "References";

    [ObservableProperty]
    private string _selectedStatusSummary = string.Empty;

    [ObservableProperty]
    private string _emptyReferencesText = "Select a card to inspect its references.";

    [ObservableProperty]
    private IReadOnlyList<string> _selectedWarnings = Array.Empty<string>();

    [ObservableProperty]
    private string _selectedWarningsHeader = "Format warnings (0)";

    [ObservableProperty]
    private IReadOnlyList<MissingModRow> _missingModRows = Array.Empty<MissingModRow>();

    [ObservableProperty]
    private IReadOnlyList<ModInfo> _unusedMods = Array.Empty<ModInfo>();

    [ObservableProperty]
    private IReadOnlyList<PossibleReferenceRow> _possibleReferenceRows = Array.Empty<PossibleReferenceRow>();

    [ObservableProperty]
    private IReadOnlyList<LoadedModRow> _loadedModRows = Array.Empty<LoadedModRow>();

    [ObservableProperty]
    private IReadOnlyList<DiagnosticRow> _diagnosticRows = Array.Empty<DiagnosticRow>();

    [ObservableProperty]
    private string _emptyMissingText = "Load a mods folder to check for missing mods.";

    [ObservableProperty]
    private string _emptyUnusedText = "Load a mods folder to find unused mods.";

    [ObservableProperty]
    private string _emptyPossibleText = "Load a mods folder to scan for possible raw GUID matches.";

    [ObservableProperty]
    private string _emptyLoadedModsText = "Load a mods folder to see scanned mod archives.";

    [ObservableProperty]
    private string _missingTabHeader = "Total missing mods";

    [ObservableProperty]
    private string _missingSummaryText = "Load a mods folder to check for missing mods across all cards/scenes.";

    [ObservableProperty]
    private string _unusedTabHeader = "Unused mods";

    [ObservableProperty]
    private string _possibleTabHeader = "Possible references";

    [ObservableProperty]
    private string _loadedTabHeader = "Loaded mods";

    [ObservableProperty]
    private string _diagnosticsTabHeader = "Diagnostics";

    public bool IsNotBusy => !IsBusy;
    public bool HasCards => _cards.Count > 0;
    public bool HasModsLoaded => _modSet != null;
    public bool HasSelectedCard => SelectedCard != null;
    public bool HasSelectedDiagnostic => SelectedDiagnostic != null;
    public bool HasSelectedReferences => SelectedReferences.Count > 0;
    public bool HasSelectedWarnings => SelectedWarnings.Count > 0;
    public bool ShowSelectedWarnings => HasSelectedCard && HasSelectedWarnings;
    public bool HasMissingMods => MissingModRows.Count > 0;
    public bool HasUnusedMods => UnusedMods.Count > 0;
    public bool HasPossibleReferences => PossibleReferenceRows.Count > 0;
    public bool HasLoadedModRows => LoadedModRows.Count > 0;
    public bool HasDiagnostics => DiagnosticRows.Count > 0;

    public bool CanCleanupUnused =>
        !IsBusy &&
        _cards.Any(c => c.Card != null) &&
        _report != null &&
        _selectedUnusedMods.Count > 0 &&
        _selectedUnusedMods.All(m => _report.UnusedMods.Any(u =>
            string.Equals(u.FilePath, m.FilePath, StringComparison.OrdinalIgnoreCase)));

    public MainViewModel(IDialogService dialogs, SettingsManager settings)
    {
        _dialogs = dialogs;
        _settings = settings;
        CardsView = CollectionViewSource.GetDefaultView(_cards);
        CardsView.Filter = FilterCard;
        ApplyReport(AnalysisReportBuilder.Build(Array.Empty<CardInfo>(), null));
    }

    partial void OnSelectedCardChanged(CardItemViewModel? value) => UpdateSelectedCardDetails();

    partial void OnSelectedDiagnosticChanged(DiagnosticRow? value)
    {
        OnPropertyChanged(nameof(HasSelectedDiagnostic));
        if (value?.CardPath is not { Length: > 0 } path)
            return;
        var card = _cards.FirstOrDefault(c =>
            string.Equals(c.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (card == null)
            return;
        if (!string.IsNullOrWhiteSpace(SearchText) && !card.Matches(SearchText))
            SearchText = string.Empty;
        SelectedCard = card;
    }

    partial void OnShowThumbnailsChanged(bool value)
    {
        foreach (var card in _cards)
            card.UpdateThumbnail(value);
    }

    partial void OnSearchTextChanged(string value)
    {
        CardsView.Refresh();
        UpdateCardListHeader();
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotBusy));
        BusyCursor.SetBusy(value);
        NotifyCleanupCanExecute();
    }

    partial void OnMissingModRowsChanged(IReadOnlyList<MissingModRow> value) => OnPropertyChanged(nameof(HasMissingMods));

    partial void OnUnusedModsChanged(IReadOnlyList<ModInfo> value)
    {
        OnPropertyChanged(nameof(HasUnusedMods));
        UnusedSelectionInfo = string.Empty;
        SetSelectedUnusedMods(Array.Empty<ModInfo>());
    }

    partial void OnPossibleReferenceRowsChanged(IReadOnlyList<PossibleReferenceRow> value) => OnPropertyChanged(nameof(HasPossibleReferences));

    partial void OnLoadedModRowsChanged(IReadOnlyList<LoadedModRow> value) => OnPropertyChanged(nameof(HasLoadedModRows));

    partial void OnDiagnosticRowsChanged(IReadOnlyList<DiagnosticRow> value) => OnPropertyChanged(nameof(HasDiagnostics));

    public void SetSelectedUnusedMods(IEnumerable<ModInfo> mods)
    {
        _selectedUnusedMods = mods.ToList();
        if (_selectedUnusedMods.Count == 0)
        {
            SelectedUnusedSummary = "No mods selected";
        }
        else
        {
            var totalBytes = _selectedUnusedMods.Sum(m => Math.Max(0, m.FileSizeBytes));
            SelectedUnusedSummary =
                $"{_selectedUnusedMods.Count} mod(s) selected · {CardItemViewModel.FormatSize(totalBytes)}";
        }
        NotifyCleanupCanExecute();
    }

    private void NotifyCleanupCanExecute()
    {
        OnPropertyChanged(nameof(CanCleanupUnused));
        MoveSelectedUnusedCommand.NotifyCanExecuteChanged();
        DeleteSelectedUnusedCommand.NotifyCanExecuteChanged();
        SelectAllUnusedCommand.NotifyCanExecuteChanged();
        SelectUnusedExceptPossibleReferencesCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void OpenInfo() => _dialogs.ShowAbout();

    [RelayCommand]
    private void OpenSettings()
    {
        if (IsBusy)
            return;

        var updated = _dialogs.ShowSettings(
            _settings.Current,
            _settings.Paths.SettingsPath,
            _settings.Paths.LogPath,
            _settings.Paths.UsingFallback);
        if (updated == null)
            return;

        if (!_settings.TrySave(updated, out var error))
        {
            AppLog.Error("Could not save settings", new IOException(error ?? "Unknown error"));
            _dialogs.ShowLongText(
                "Settings",
                "Could not save settings.json.",
                error ?? "Unknown error",
                isError: true);
            return;
        }

        AppLog.Configure(_settings.Current.EnableLogging, _settings.Paths.LogPath);
        var mode = _settings.Current.HighPerformanceMode ? "High performance" : "Default";
        StatusMessage = $"Settings saved ({mode} mode). Performance changes apply to the next load or analysis.";
    }

    [RelayCommand]
    private void OpenSelectedCardInExplorer() => RevealCard(SelectedCard);

    public void RevealCard(CardItemViewModel? card)
    {
        if (card != null)
            RevealPath(card.FilePath);
    }

    public void RevealPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (_explorer.RevealFile(path, out var error))
        {
            StatusMessage = $"Opened Explorer for '{Path.GetFileName(path)}'.";
            return;
        }

        StatusMessage = $"Could not open Explorer for '{Path.GetFileName(path)}': {error}";
        _dialogs.ShowLongText(
            "Open in Explorer",
            "Could not open File Explorer for the selected file.",
            error ?? "Unknown error.",
            isError: true);
    }

    [RelayCommand]
    private async Task AddCardsAsync()
    {
        if (IsBusy)
            return;

        var files = _dialogs.PickCardFiles();
        if (files == null || files.Length == 0)
            return;

        var cts = BeginOperation();
        var ct = cts.Token;
        var applied = false;
        try
        {
            var (added, failed) = await AddCardPathsCoreAsync(files, ct);
            applied = added > 0 || failed > 0;
            if (added > 0)
            {
                await AnalyzeCoreAsync(ct);
                StatusMessage = BuildAddStatus(added, failed);
            }
            else if (failed > 0)
            {
                RefreshDiagnostics();
            }
        }
        catch (OperationCanceledException)
        {
            if (applied)
            {
                ApplyReport(null);
                StatusMessage = "Analysis cancelled. Add/remove a card or reload the mods folder to analyze again.";
            }
            else
            {
                StatusMessage = "Cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (applied)
                ApplyReport(null);
            AppLog.Error("Could not add cards", ex);
            StatusMessage = $"Could not add cards: {ex.Message}";
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (IsBusy)
            return;

        var folder = _dialogs.PickFolder("Select a folder containing Koikatsu cards");
        if (string.IsNullOrEmpty(folder))
            return;

        var cts = BeginOperation();
        var ct = cts.Token;
        var applied = false;
        try
        {
            IsProgressIndeterminate = true;
            StatusMessage = "Searching for PNG cards...";
            var files = await Task.Run(
                () => Directory.EnumerateFiles(folder, "*.png", new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        MatchCasing = MatchCasing.CaseInsensitive
                    })
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                ct);

            if (files.Length == 0)
            {
                StatusMessage = "No PNG files were found in that folder.";
                return;
            }

            var (added, failed) = await AddCardPathsCoreAsync(files, ct);
            applied = added > 0 || failed > 0;
            if (added > 0)
            {
                await AnalyzeCoreAsync(ct);
                StatusMessage = BuildAddStatus(added, failed);
            }
            else if (failed > 0)
            {
                RefreshDiagnostics();
            }
        }
        catch (OperationCanceledException)
        {
            if (applied)
            {
                ApplyReport(null);
                StatusMessage = "Analysis cancelled. Add/remove a card or reload the mods folder to analyze again.";
            }
            else
            {
                StatusMessage = "Cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (applied)
                ApplyReport(null);
            AppLog.Error("Could not add cards from folder", ex);
            StatusMessage = $"Could not add cards from folder: {ex.Message}";
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand]
    private async Task RemoveSelectedAsync()
    {
        if (IsBusy || SelectedCard == null)
            return;

        var target = SelectedCard;
        var cts = BeginOperation();
        var ct = cts.Token;
        var applied = false;
        try
        {
            var index = _cards.IndexOf(target);
            if (index < 0)
                return;

            _cards.RemoveAt(index);
            applied = true;
            SelectedCard = _cards.Count == 0 ? null : _cards[Math.Min(index, _cards.Count - 1)];
            OnCardsChanged();

            await AnalyzeCoreAsync(ct);
            StatusMessage = $"Removed '{target.DisplayName}'.";
        }
        catch (OperationCanceledException)
        {
            if (applied)
            {
                ApplyReport(null);
                StatusMessage = "Analysis cancelled. Add/remove a card or reload the mods folder to analyze again.";
            }
            else
            {
                StatusMessage = "Cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (applied)
                ApplyReport(null);
            AppLog.Error("Could not remove card", ex);
            StatusMessage = $"Could not remove card: {ex.Message}";
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand]
    private void ClearCards()
    {
        if (IsBusy || (_cards.Count == 0 && _cardErrors.Count == 0))
            return;

        _cards.Clear();
        _cardErrors.Clear();
        SelectedCard = null;
        OnCardsChanged();
        ApplyReport(AnalysisReportBuilder.Build(Array.Empty<CardInfo>(), _modSet));
        StatusMessage = _modSet == null
            ? "Cleared all cards."
            : "Cleared all cards. Every active mod is now listed under Unused mods.";
    }

    [RelayCommand]
    private async Task LoadModsFolderAsync()
    {
        if (IsBusy)
            return;

        var folder = _dialogs.PickFolder("Select the mods folder to scan");
        if (string.IsNullOrEmpty(folder))
            return;

        var action = ModFolderLoadAction.Replace;
        if (_modSet != null && _modSet.Roots.Count > 0)
        {
            action = _dialogs.AskModFolderAction(folder);
            if (action == ModFolderLoadAction.Cancel)
                return;
        }

        var cts = BeginOperation();
        var ct = cts.Token;
        var applied = false;
        try
        {
            StatusMessage = action == ModFolderLoadAction.KeepAndAdd
                ? "Scanning additional mods folder..."
                : "Scanning mods folder...";
            var scanEta = new EtaEstimator();
            var scanEtaStarted = false;
            var progress = new Progress<ModScanProgress>(p =>
            {
                if (!IsBusy)
                    return;
                if (!scanEtaStarted)
                {
                    scanEta.Reset(Math.Max(1, p.Total), 0);
                    scanEtaStarted = true;
                }

                var remaining = scanEta.Update(p.Processed, _operationStopwatch.Elapsed.TotalSeconds);
                ReportProgress(p.Processed, p.Total, "Scanning mods", remaining);
            });

            var effective = _settings.Effective;
            var scanned = await Task.Run(() => ModScanner.ScanFolder(folder, ct, progress, effective.ModScanWorkers), ct);
            ct.ThrowIfCancellationRequested();

            IReadOnlyList<SkippedMod> skipped = Array.Empty<SkippedMod>();
            if (action == ModFolderLoadAction.KeepAndAdd && _modSet != null)
            {
                var merge = ModScanner.MergeAddition(_modSet, scanned);
                _modSet = merge.Set;
                skipped = merge.Skipped;
            }
            else
            {
                _modSet = scanned;
            }

            applied = true;
            OnPropertyChanged(nameof(HasModsLoaded));
            await AnalyzeCoreAsync(ct);

            var active = _modSet.Mods.Count(m => m.IsActive);
            var disabled = _modSet.Mods.Count(m => m.IsDisabled);
            var text = $"Loaded {_modSet.Mods.Count} mod file(s): {active} active, {disabled} disabled.";
            if (skipped.Count > 0)
                text += $" Skipped {skipped.Count} duplicate mod(s) already loaded with the same version.";
            if (_modSet.Diagnostics.Count > 0)
                text += $" {_modSet.Diagnostics.Count} diagnostic(s) — see the Diagnostics tab.";
            StatusMessage = text;

            if (skipped.Count > 0)
            {
                var heading = skipped.Count == 1
                    ? "1 mod was skipped because the same GUID and version is already loaded."
                    : $"{skipped.Count} mods were skipped because the same GUID and version is already loaded.";
                _dialogs.ShowLongText("Skipped mods", heading, FormatSkippedMods(skipped));
            }
        }
        catch (OperationCanceledException)
        {
            if (applied)
            {
                ApplyReport(null);
                StatusMessage = "Analysis cancelled. Reload the mods folder or add/remove a card to analyze again.";
            }
            else
            {
                StatusMessage = "Cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (applied)
                ApplyReport(null);
            AppLog.Error("Could not load mods folder", ex);
            StatusMessage = $"Could not load mods folder: {ex.Message}";
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand]
    private void ClearMods()
    {
        if (IsBusy || _modSet == null)
            return;

        _modSet = null;
        OnPropertyChanged(nameof(HasModsLoaded));
        ApplyReport(AnalysisReportBuilder.Build(_cards.Where(c => c.Card != null).Select(c => c.Card!).ToList(), null));
        StatusMessage = "Mods cleared. References are no longer checked.";
    }

    private bool CanSelectUnused() => !IsBusy && UnusedMods.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSelectUnused))]
    private void SelectAllUnused()
    {
        if (!CanSelectUnused())
            return;
        var all = UnusedMods.ToList();
        var message =
            $"This will select all {all.Count} mod(s) currently listed as unused.\n\n" +
            "Important: \"Unused\" only reflects the currently loaded cards/scenes and the loaded mods folder. " +
            "Some mods may still be used by cards you have not loaded, other mod folders, plugins, or unstructured/Possible-reference data.\n\n" +
            $"Select all {all.Count} unused mod(s)?";
        if (!_dialogs.ConfirmWithTone("Select all unused mods", message, ConfirmationTone.StrongWarning))
            return;

        UnusedSelectionInfo = $"Selected all {all.Count} unused mod(s).";
        StatusMessage = UnusedSelectionInfo;
        UnusedSelectionRequested?.Invoke(all);
    }

    [RelayCommand(CanExecute = nameof(CanSelectUnused))]
    private void SelectUnusedExceptPossibleReferences()
    {
        if (!CanSelectUnused())
            return;

        var possibleGuids = (_report?.PossibleReferences ?? Array.Empty<CardHeuristicMatch>())
            .Select(p => p.Match.Guid.Trim())
            .Where(g => g.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var excluded = UnusedMods
            .Where(m => possibleGuids.Contains(m.Guid.Trim()))
            .ToList();
        var selected = UnusedMods
            .Where(m => !possibleGuids.Contains(m.Guid.Trim()))
            .ToList();

        var confirmMessage = excluded.Count == 0
            ? $"This will select {selected.Count} unused mod(s), excluding mods listed under Possible references. " +
              "None of the Possible-reference mods currently appear in Unused mods. " +
              "Mods used only by unloaded cards, other folders, or plugins may still be selected.\n\nContinue?"
            : $"This will select {selected.Count} of {UnusedMods.Count} unused mod(s) and exclude {excluded.Count} mod(s) listed under Possible references. " +
              "Mods used only by unloaded cards, other folders, or plugins may still be selected.\n\nContinue?";
        if (!_dialogs.ConfirmWithTone("Select unused except Possible references", confirmMessage, ConfirmationTone.Caution))
            return;

        if (excluded.Count == 0)
        {
            var reason = possibleGuids.Count == 0
                ? "No Possible references are currently listed."
                : "None of the mods listed under Possible references appear in Unused mods.";
            UnusedSelectionInfo = $"{reason} Selected all {selected.Count} unused mod(s).";
            StatusMessage = UnusedSelectionInfo;
            UnusedSelectionRequested?.Invoke(selected);
            _dialogs.ShowInfo("Unused mods", UnusedSelectionInfo);
            return;
        }

        var names = string.Join(", ", excluded.Take(10).Select(m =>
            string.IsNullOrWhiteSpace(m.Version) ? m.DisplayName : $"{m.DisplayName} v{m.Version}"));
        if (excluded.Count > 10)
            names += $", ... (+{excluded.Count - 10} more)";
        UnusedSelectionInfo =
            $"Selected {selected.Count} of {UnusedMods.Count} unused mod(s); excluded {excluded.Count} Possible-reference mod(s): {names}.";
        StatusMessage = UnusedSelectionInfo;
        UnusedSelectionRequested?.Invoke(selected);
    }

    [RelayCommand(CanExecute = nameof(CanCleanupUnused))]
    private async Task MoveSelectedUnusedAsync()
    {
        if (IsBusy || !CanCleanupUnused || _modSet == null)
            return;

        var modSet = _modSet;
        var selected = _selectedUnusedMods.ToList();
        var targetFolder = ModCleanupService.GetUnusedModsDirectory(modSet);
        var destinationText = string.IsNullOrWhiteSpace(targetFolder) ? "{unknown unusedMods folder}" : targetFolder;
        if (!_dialogs.Confirm(
                "Move unused mods",
                $"Move {selected.Count} selected unused mod(s) to:\n{destinationText}\n\n{FormatModSelectionPreview(selected)}"))
            return;

        var cts = BeginOperation();
        var ct = cts.Token;
        try
        {
            StatusMessage = "Moving unused mods...";
            IsProgressIndeterminate = true;
            var result = await Task.Run(() => ModCleanupService.MoveToUnusedMods(modSet, selected, ct), CancellationToken.None);
            await CompleteCleanupAsync(modSet, result, "Moved", ModCleanupService.UnusedFolderName, ct, openUnusedFolder: true);
        }
        catch (OperationCanceledException)
        {
            ApplyReport(null);
            StatusMessage = "Cleanup cancelled. Reload mods or re-analyze to refresh results.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Could not move unused mods", ex);
            StatusMessage = $"Could not move unused mods: {ex.Message}";
            _dialogs.ShowLongText("Move failed", "Moving the selected unused mods failed.", ex.Message, isError: true);
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCleanupUnused))]
    private async Task DeleteSelectedUnusedAsync()
    {
        if (IsBusy || !CanCleanupUnused || _modSet == null)
            return;

        var modSet = _modSet;
        var selected = _selectedUnusedMods.ToList();
        var totalBytes = selected.Sum(m => Math.Max(0, m.FileSizeBytes));
        if (!_dialogs.ConfirmWithTone(
                "Send unused mods to Recycle Bin",
                $"Send {selected.Count} selected unused mod(s) ({CardItemViewModel.FormatSize(totalBytes)}) to the Windows Recycle Bin?\n\n" +
                $"{FormatModSelectionPreview(selected)}\n\n" +
                "If Windows cannot recycle a file, it will be left untouched and you will be asked what to do with all such files.",
                ConfirmationTone.StrongWarning))
            return;

        var cts = BeginOperation();
        var ct = cts.Token;
        string? summaryHeading = null;
        string? summaryText = null;
        string? unusedFolderToOpen = null;
        try
        {
            StatusMessage = "Sending mods to the Recycle Bin...";
            IsProgressIndeterminate = true;
            var recycleResult = await Task.Run(
                () => ModCleanupService.RecycleMods(modSet, selected, _recycleBin, ct),
                CancellationToken.None);
            var failedItems = recycleResult.Failed.ToList();
            var removedPaths = new List<string>(recycleResult.Recycled.Select(m => m.FilePath));
            var unprocessed = Math.Max(
                0,
                selected.Count - recycleResult.Recycled.Count - recycleResult.CannotRecycle.Count - recycleResult.Failed.Count);
            var leftInPlace = recycleResult.CannotRecycle.Count + unprocessed;
            var movedToUnused = 0;
            var permanentlyDeleted = 0;
            var permanentDeleteDeclined = false;

            if (recycleResult.CannotRecycle.Count > 0 && !recycleResult.Cancelled && !ct.IsCancellationRequested)
            {
                var choice = _dialogs.AskUnrecyclableModsAction(recycleResult.CannotRecycle);
                var mods = recycleResult.CannotRecycle.Select(r => r.Mod).ToList();
                switch (choice)
                {
                    case UnrecyclableModsAction.MoveToUnusedMods:
                        StatusMessage = "Moving unrecyclable mods to unusedMods...";
                        var moveResult = await Task.Run(
                            () => ModCleanupService.MoveToUnusedMods(modSet, mods, ct),
                            CancellationToken.None);
                        movedToUnused = moveResult.Succeeded;
                        unusedFolderToOpen = moveResult.UnusedModsFolder;
                        foreach (var item in moveResult.Items)
                        {
                            if (item.Success)
                                removedPaths.Add(item.Mod.FilePath);
                            else
                                failedItems.Add(item);
                        }
                        leftInPlace = Math.Max(0, mods.Count - moveResult.Items.Count);
                        break;

                    case UnrecyclableModsAction.DeletePermanently:
                        var deleteBytes = mods.Sum(m => Math.Max(0, m.FileSizeBytes));
                        var confirmed = _dialogs.ConfirmWithTone(
                            "Permanently delete mods",
                            $"Permanently delete {mods.Count} mod file(s) ({CardItemViewModel.FormatSize(deleteBytes)})?\n\n" +
                            "This CANNOT be undone and the files will NOT be sent to the Recycle Bin.\n\n" +
                            FormatModSelectionPreview(mods),
                            ConfirmationTone.StrongWarning);
                        if (confirmed)
                        {
                            StatusMessage = "Permanently deleting mods...";
                            var deleteResult = await Task.Run(
                                () => ModCleanupService.DeleteMods(modSet, mods, _permanentRemover, ct),
                                CancellationToken.None);
                            permanentlyDeleted = deleteResult.Succeeded;
                            foreach (var item in deleteResult.Items)
                            {
                                if (item.Success)
                                    removedPaths.Add(item.Mod.FilePath);
                                else
                                    failedItems.Add(item);
                            }
                            leftInPlace = Math.Max(0, mods.Count - deleteResult.Items.Count);
                        }
                        else
                        {
                            permanentDeleteDeclined = true;
                            leftInPlace = mods.Count;
                        }
                        break;

                    default:
                        leftInPlace = mods.Count;
                        break;
                }
            }
            else if (recycleResult.CannotRecycle.Count == 0)
            {
                leftInPlace = 0;
            }

            foreach (var failure in failedItems)
                _cleanupErrors.Add((Path.GetFileName(failure.Mod.FilePath), failure.Error ?? "Unknown error"));

            if (removedPaths.Count > 0)
            {
                _modSet = ModScanner.RemoveMods(modSet, removedPaths);
                OnPropertyChanged(nameof(HasModsLoaded));
                var analysisToken = ct.IsCancellationRequested ? CancellationToken.None : ct;
                await AnalyzeCoreAsync(analysisToken);
            }
            RefreshDiagnostics();

            var summary = new StringBuilder();
            summary.AppendLine($"Recycled to Recycle Bin: {recycleResult.Recycled.Count}");
            summary.AppendLine($"Moved to unusedMods: {movedToUnused}");
            summary.AppendLine($"Permanently deleted: {permanentlyDeleted}");
            summary.AppendLine($"Left in place: {leftInPlace}");
            summary.AppendLine($"Failed: {failedItems.Count}");
            if (recycleResult.Cancelled)
                summary.AppendLine("The operation was cancelled before all selected files were processed.");
            if (permanentDeleteDeclined)
                summary.AppendLine("Permanent deletion was declined; the unrecyclable files were left in place.");
            if (!string.IsNullOrWhiteSpace(unusedFolderToOpen))
                summary.AppendLine($"unusedMods folder: {unusedFolderToOpen}");
            if (failedItems.Count > 0)
            {
                summary.AppendLine();
                summary.AppendLine("Failures:");
                foreach (var failure in failedItems)
                    summary.AppendLine($"- {failure.Mod.DisplayName} ({failure.Mod.RelativePath}): {failure.Error ?? "Unknown error"}");
            }
            if (leftInPlace > 0)
            {
                summary.AppendLine();
                summary.AppendLine("Files left in place:");
                foreach (var rejection in recycleResult.CannotRecycle)
                    summary.AppendLine($"- {rejection.Mod.DisplayName} ({rejection.Mod.RelativePath}): {rejection.Reason ?? "Cannot recycle"}");
            }

            summaryHeading = recycleResult.Cancelled &&
                             recycleResult.Recycled.Count == 0 &&
                             recycleResult.CannotRecycle.Count == 0 &&
                             recycleResult.Failed.Count == 0
                ? "Recycle Bin operation cancelled"
                : "Recycle Bin cleanup complete";
            summaryText = summary.ToString().TrimEnd();
            StatusMessage =
                $"Recycled {recycleResult.Recycled.Count} mod(s); moved to unusedMods {movedToUnused}; permanently deleted {permanentlyDeleted}; left {leftInPlace}; failed {failedItems.Count}.";
        }
        catch (OperationCanceledException)
        {
            ApplyReport(null);
            StatusMessage = "Cleanup cancelled. Reload mods or re-analyze to refresh results.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Error("Could not delete unused mods", ex);
            StatusMessage = $"Could not delete unused mods: {ex.Message}";
            _dialogs.ShowLongText("Delete failed", "Deleting the selected unused mods failed.", ex.Message, isError: true);
        }
        finally
        {
            EndOperation();
        }

        if (summaryText != null)
            _dialogs.ShowLongText("Recycle Bin cleanup", summaryHeading ?? "Recycle Bin cleanup", summaryText);
        if (!string.IsNullOrWhiteSpace(unusedFolderToOpen))
            OpenUnusedFolder(unusedFolderToOpen);
    }

    private void OpenUnusedFolder(string folder)
    {
        if (_explorer.OpenFolder(folder, out var error))
        {
            StatusMessage += " Opened unusedMods in Explorer.";
            return;
        }

        AppLog.Error("Could not open unusedMods folder", new IOException(error ?? "Unknown error"));
        _dialogs.ShowLongText(
            "Open in Explorer",
            "Could not open the unusedMods folder.",
            error ?? "Unknown error.",
            isError: true);
    }

    private async Task CompleteCleanupAsync(
        ModSet modSet,
        ModCleanupResult result,
        string verb,
        string destination,
        CancellationToken ct,
        bool openUnusedFolder = false)
    {
        var succeeded = result.Items.Where(i => i.Success).ToList();
        var failed = result.Items.Where(i => !i.Success).ToList();
        foreach (var failure in failed)
            _cleanupErrors.Add((Path.GetFileName(failure.Mod.FilePath), failure.Error ?? "Unknown error"));

        if (succeeded.Count > 0)
        {
            _modSet = ModScanner.RemoveMods(modSet, succeeded.Select(i => i.Mod.FilePath));
            OnPropertyChanged(nameof(HasModsLoaded));
            var analysisToken = ct.IsCancellationRequested ? CancellationToken.None : ct;
            await AnalyzeCoreAsync(analysisToken);
        }

        RefreshDiagnostics();

        var text = succeeded.Count > 0
            ? $"{verb} {succeeded.Count} mod(s) to {destination}."
            : result.Cancelled ? "Cleanup cancelled. No mods were changed." : "No mods were changed.";
        if (failed.Count > 0)
            text += $" {failed.Count} failed — see Diagnostics.";
        if (result.Cancelled && succeeded.Count > 0)
            text += " Cancelled before finishing.";
        StatusMessage = text;

        if (failed.Count > 0)
        {
            var details = string.Join("\n", failed.Select(f =>
                $"- {f.Mod.DisplayName} ({f.Mod.RelativePath}): {f.Error ?? "Unknown error"}"));
            _dialogs.ShowLongText(
                "Cleanup failures",
                $"{failed.Count} mod file(s) could not be processed.",
                details,
                isError: true);
        }

        if (openUnusedFolder && succeeded.Count > 0 && !string.IsNullOrWhiteSpace(result.UnusedModsFolder))
        {
            if (_explorer.OpenFolder(result.UnusedModsFolder!, out var openError))
            {
                StatusMessage = text + " Opened unusedMods in Explorer.";
            }
            else
            {
                AppLog.Error("Could not open unusedMods folder", new IOException(openError ?? "Unknown error"));
                StatusMessage = text + $" Could not open Explorer: {openError}";
            }
        }
    }

    private static string FormatModSelectionPreview(IReadOnlyList<ModInfo> mods)
    {
        var lines = mods.Take(15)
            .Select(m => $"- {m.DisplayName}{(string.IsNullOrWhiteSpace(m.Version) ? string.Empty : $" ({m.Version})")} — {m.RelativePath}")
            .ToList();
        if (mods.Count > 15)
            lines.Add($"... and {mods.Count - 15} more");
        return string.Join("\n", lines);
    }

    private static string FormatSkippedMods(IReadOnlyList<SkippedMod> skipped)
    {
        var builder = new StringBuilder();
        foreach (var item in skipped
                     .OrderBy(s => s.Name ?? s.Guid, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(s => s.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append(item.Name ?? "(unknown mod)");
            if (!string.IsNullOrWhiteSpace(item.Version))
                builder.Append(" (v").Append(item.Version).Append(')');
            builder.AppendLine();
            builder.Append("  GUID: ").AppendLine(item.Guid);
            builder.Append("  Skipped file: ").AppendLine(item.FilePath);
            builder.Append("  Already loaded: ").AppendLine(item.ExistingFilePath);
            builder.AppendLine();
        }
        return builder.ToString().TrimEnd();
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy)
            return;
        StatusMessage = "Cancelling...";
        _operationCts?.Cancel();
    }

    private CancellationTokenSource BeginOperation()
    {
        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        _operationStopwatch.Restart();
        IsBusy = true;
        IsProgressIndeterminate = false;
        ProgressValue = 0;
        ProgressMaximum = 1;
        return _operationCts;
    }

    private void EndOperation()
    {
        IsBusy = false;
        IsProgressIndeterminate = false;
        ProgressValue = 0;
        ProgressMaximum = 1;
        _operationStopwatch.Stop();
        _operationCts?.Dispose();
        _operationCts = null;
    }

    private void ReportProgress(int processed, int total, string stage, TimeSpan? eta = null)
    {
        if (!IsBusy)
            return;
        IsProgressIndeterminate = false;
        ProgressMaximum = Math.Max(1, total);
        ProgressValue = Math.Clamp(processed, 0, ProgressMaximum);
        var etaText = total > 0 && processed < total
            ? $" — {EtaEstimator.FormatRemaining(eta)}"
            : string.Empty;
        StatusMessage = total > 0 ? $"{stage} ({processed}/{total}){etaText}..." : $"{stage}...";
    }

    private async Task<(int Added, int Failed)> AddCardPathsCoreAsync(IEnumerable<string> rawPaths, CancellationToken ct)
    {
        var effective = _settings.Effective;
        var seen = new HashSet<string>(
            _cards.Where(c => c.Card != null).Select(c => c.Card!.FilePath),
            StringComparer.OrdinalIgnoreCase);
        var batchSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var raw in rawPaths)
        {
            if (string.IsNullOrWhiteSpace(raw) || !CardReader.IsSupportedCardExtension(raw))
                continue;
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (seen.Add(fullPath) && batchSeen.Add(fullPath))
                paths.Add(fullPath);
        }

        if (paths.Count == 0)
        {
            StatusMessage = "No new PNG cards were found.";
            return (0, 0);
        }

        IsProgressIndeterminate = false;
        ProgressMaximum = paths.Count;
        ProgressValue = 0;
        var planned = new List<(string Path, long Size)>(paths.Count);
        long totalBytes = 0;
        foreach (var path in paths)
        {
            long size = 1;
            try
            {
                size = Math.Max(1, new FileInfo(path).Length);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            planned.Add((path, size));
            totalBytes += size;
        }
        var sizeByPath = planned.ToDictionary(p => p.Path, p => p.Size, StringComparer.OrdinalIgnoreCase);

        var eta = new EtaEstimator();
        eta.Reset(Math.Max(1, totalBytes), _operationStopwatch.Elapsed.TotalSeconds);
        var maxParallelism = Math.Max(1, effective.CardWorkers);
        var progress = new Progress<(int Completed, long Bytes)>(update =>
        {
            if (!IsBusy)
                return;
            ProgressValue = update.Completed;
            var remaining = eta.Update(update.Bytes, _operationStopwatch.Elapsed.TotalSeconds);
            StatusMessage = $"Reading cards ({update.Completed}/{planned.Count}) — {EtaEstimator.FormatRemaining(remaining)}...";
        });

        StatusMessage = $"Reading cards (0/{planned.Count}) — {EtaEstimator.FormatRemaining(null)}...";
        var outcomes = new CardReadOutcome[planned.Count];
        var completed = 0;
        var completedBytes = 0L;
        await Task.Run(() =>
        {
            Parallel.For(
                0,
                planned.Count,
                new ParallelOptions { MaxDegreeOfParallelism = maxParallelism, CancellationToken = ct },
                i =>
                {
                    var outcome = CardReader.ReadFile(planned[i].Path, ct, effective.ScanBufferBytes);
                    outcomes[i] = outcome;
                    var done = Interlocked.Increment(ref completed);
                    var bytes = Interlocked.Add(ref completedBytes, planned[i].Size);
                    ((IProgress<(int Completed, long Bytes)>)progress).Report((done, bytes));
                });
        }, ct);

        ct.ThrowIfCancellationRequested();
        var addedCards = new List<CardItemViewModel>();
        var failedCards = new List<CardItemViewModel>();
        var failures = 0;
        foreach (var outcome in outcomes)
        {
            RemoveCardsByPath(outcome.FilePath);
            if (outcome.Success && outcome.Card != null)
            {
                _cardErrors.RemoveAll(e => string.Equals(e.Path, outcome.FilePath, StringComparison.OrdinalIgnoreCase));
                var cardVm = new CardItemViewModel(outcome.Card);
                cardVm.UpdateThumbnail(ShowThumbnails);
                _cards.Add(cardVm);
                addedCards.Add(cardVm);
            }
            else
            {
                failures++;
                var message = outcome.Errors.Count == 0 ? "Could not read card." : string.Join(" ", outcome.Errors);
                _cardErrors.RemoveAll(e => string.Equals(e.Path, outcome.FilePath, StringComparison.OrdinalIgnoreCase));
                _cardErrors.Add((outcome.FilePath, message));
                var failedVm = CardItemViewModel.Failed(
                    outcome.FilePath,
                    message,
                    sizeByPath.TryGetValue(outcome.FilePath, out var size) ? size : 0);
                _cards.Add(failedVm);
                failedCards.Add(failedVm);
            }
        }

        if (addedCards.Count > 0 || failedCards.Count > 0)
        {
            OnCardsChanged();
            SelectedCard ??= addedCards.FirstOrDefault() ?? failedCards.FirstOrDefault();
        }

        StatusMessage = failures == 0
            ? $"Added {addedCards.Count} card(s)."
            : $"Added {addedCards.Count} card(s); {failures} failed to read — see Diagnostics.";
        return (addedCards.Count, failures);
    }

    private void RemoveCardsByPath(string path)
    {
        for (var i = _cards.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_cards[i].FilePath, path, StringComparison.OrdinalIgnoreCase))
                _cards.RemoveAt(i);
        }
    }

    private static string BuildAddStatus(int added, int failed) => failed == 0
        ? $"Added {added} card(s)."
        : $"Added {added} card(s); {failed} failed to read — see Diagnostics.";

    private async Task AnalyzeCoreAsync(CancellationToken ct)
    {
        var effective = _settings.Effective;
        var cards = _cards.Where(c => c.Card != null).Select(c => c.Card!).ToList();
        var mods = _modSet;
        var runHeuristic = mods != null && effective.EnableHeuristicScan;
        IsProgressIndeterminate = false;
        ProgressMaximum = Math.Max(1, cards.Count * (runHeuristic ? 2 : 1));
        ProgressValue = 0;
        StatusMessage = "Analyzing cards...";

        var startTime = _operationStopwatch.Elapsed.TotalSeconds;
        var structuralEta = new EtaEstimator();
        structuralEta.Reset(Math.Max(1, cards.Count), startTime);
        var scanEta = new EtaEstimator();
        var scanStarted = false;

        var progress = new Progress<AnalysisProgress>(p =>
        {
            if (!IsBusy)
                return;

            var now = _operationStopwatch.Elapsed.TotalSeconds;
            TimeSpan? eta;
            if (runHeuristic && p.TotalWork > 0)
            {
                if (!scanStarted)
                {
                    scanEta.Reset(p.TotalWork, now, p.CompletedWork);
                    scanStarted = true;
                }

                eta = scanEta.Update(p.CompletedWork, now);
            }
            else
            {
                eta = structuralEta.Update(p.Processed, now);
            }

            ReportProgress(p.Processed, p.Total, p.Stage, eta);
        });
        var options = new AnalysisOptions(
            effective.AnalysisWorkers,
            effective.ScanBufferBytes,
            effective.EnableHeuristicScan);
        var report = await Task.Run(() => AnalysisReportBuilder.Build(cards, mods, progress, ct, options), ct);
        ct.ThrowIfCancellationRequested();
        ApplyReport(report);
    }

    private void ApplyReport(AnalysisReport? report)
    {
        SetSelectedUnusedMods(Array.Empty<ModInfo>());
        _report = report;
        _analysisByPath.Clear();
        if (report != null)
        {
            foreach (var analysis in report.Cards)
                _analysisByPath[analysis.Card.FilePath] = analysis;
        }

        foreach (var cardVm in _cards)
        {
            if (cardVm.Card == null)
            {
                cardVm.AnalysisStatus = "Failed to load";
                continue;
            }

            cardVm.AnalysisStatus = report != null && _analysisByPath.TryGetValue(cardVm.Card.FilePath, out var analysis)
                ? BuildListStatus(analysis)
                : "Not analyzed";
        }

        MissingModRows = (report?.MissingMods ?? Array.Empty<MissingModSummary>())
            .Select(m => new MissingModRow(
                m.DisplayName,
                m.Guid,
                m.CardCount,
                m.TotalOccurrences,
                m.AffectedCards.Count == 0 ? string.Empty : string.Join(", ", m.AffectedCards)))
            .ToList();
        UnusedMods = report?.UnusedMods ?? Array.Empty<ModInfo>();
        PossibleReferenceRows = report == null
            ? Array.Empty<PossibleReferenceRow>()
            : report.PossibleReferences
                .Select(p => new PossibleReferenceRow(
                    p.Card.DisplayName,
                    p.Card.FileName,
                    p.Match.ModName,
                    p.Match.Guid,
                    p.Match.Hits,
                    p.Match.ModDisabled ? "Disabled mod" : "Mod loaded",
                    p.Match.ModFilePath ?? string.Empty))
                .ToList();
        LoadedModRows = BuildLoadedModRows(_modSet);
        UpdateDiagnostics();

        MissingTabHeader = $"Total missing mods ({MissingModRows.Count})";
        MissingSummaryText = _modSet == null
            ? "Load a mods folder to check for missing mods across all cards/scenes."
            : report == null
                ? "Analysis did not finish. Add/remove a card or reload the mods folder to analyze again."
                : $"Across all loaded cards/scenes: {MissingModRows.Count} unique missing mod(s), {report.MissingMods.Sum(m => m.TotalOccurrences)} total reference(s).";
        UnusedTabHeader = $"Unused mods ({UnusedMods.Count})";
        PossibleTabHeader = $"Possible references ({PossibleReferenceRows.Count})";
        LoadedTabHeader = $"Loaded mods ({LoadedModRows.Count})";
        DiagnosticsTabHeader = $"Diagnostics ({DiagnosticRows.Count})";
        ModsSourceText = _modSet == null
            ? "No mods folder loaded"
            : "Mods folder: " + string.Join("; ", _modSet.Roots);

        UpdateEmptyTexts(report);
        UpdateSummary();
        UpdateSelectedCardDetails();
    }

    private void RefreshDiagnostics()
    {
        UpdateDiagnostics();
        DiagnosticsTabHeader = $"Diagnostics ({DiagnosticRows.Count})";
    }

    private void UpdateDiagnostics()
    {
        var rows = new List<DiagnosticRow>();
        foreach (var (path, message) in _cardErrors)
            rows.Add(new DiagnosticRow("Error", "Cards", Path.GetFileName(path), message, path));

        foreach (var (file, message) in _cleanupErrors)
            rows.Add(new DiagnosticRow("Error", "Cleanup", file, message));

        if (_modSet != null)
        {
            foreach (var diagnostic in _modSet.Diagnostics)
            {
                var file = string.IsNullOrWhiteSpace(diagnostic.RelativePath)
                    ? Path.GetFileName(diagnostic.FilePath)
                    : diagnostic.RelativePath!;
                rows.Add(new DiagnosticRow(diagnostic.Severity.ToString(), "Mods", file, diagnostic.Message));
            }

            foreach (var skipped in _modSet.SkippedMods)
            {
                rows.Add(new DiagnosticRow(
                    "Info",
                    "Mods",
                    Path.GetFileName(skipped.FilePath),
                    $"Skipped '{skipped.Name ?? skipped.Guid}' (GUID {skipped.Guid}, version {skipped.Version ?? "(none)"}): the same version is already loaded from '{skipped.ExistingFilePath}'."));
            }
        }

        if (_report != null)
        {
            foreach (var diagnostic in _report.Diagnostics)
                rows.Add(new DiagnosticRow("Warning", "Analysis", Path.GetFileName(diagnostic.FilePath), diagnostic.Message, diagnostic.FilePath));
        }

        foreach (var cardVm in _cards)
        {
            if (cardVm.Card == null)
                continue;
            foreach (var warning in cardVm.Card.Warnings)
                rows.Add(new DiagnosticRow("Warning", "Cards", cardVm.FileName, warning, cardVm.FilePath));
        }

        SelectedDiagnostic = null;
        DiagnosticRows = rows
            .OrderBy(r => SeverityRank(r.Severity))
            .ThenBy(r => r.Source, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Message, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int SeverityRank(string severity) => severity switch
    {
        "Error" => 0,
        "Warning" => 1,
        _ => 2
    };

    private static IReadOnlyList<LoadedModRow> BuildLoadedModRows(ModSet? set)
    {
        if (set == null)
            return Array.Empty<LoadedModRow>();

        return set.Mods
            .OrderByDescending(m => m.IsActive)
            .ThenByDescending(m => m.IsDisabled)
            .ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .Select(m =>
            {
                var status = m.IsActive ? "Active" : m.IsDisabled ? "Disabled" : m.ShadowedBy != null ? "Shadowed" : "Inactive";
                var note = m.IsActive
                    ? string.Empty
                    : m.IsDisabled
                        ? "Ignored by Sideloader (disabled file name)"
                        : m.ShadowedBy != null
                            ? $"Shadowed by {Path.GetFileName(m.ShadowedBy)}"
                            : string.Empty;
                if (m.Warnings.Count > 0)
                    note = string.IsNullOrEmpty(note) ? $"{m.Warnings.Count} warning(s)" : $"{note}; {m.Warnings.Count} warning(s)";
                return new LoadedModRow(
                    m.DisplayName,
                    m.Version ?? string.Empty,
                    m.Guid,
                    status,
                    m.Games.Count == 0 ? "Any game" : string.Join(", ", m.Games),
                    m.RelativePath,
                    note,
                    m.FilePath);
            })
            .ToList();
    }

    private void UpdateEmptyTexts(AnalysisReport? report)
    {
        var modsLoaded = _modSet != null;
        var noCards = !_cards.Any(c => c.Card != null);
        var incomplete = "Analysis did not finish. Add/remove a card or reload the mods folder to analyze again.";

        if (!modsLoaded)
        {
            EmptyMissingText = "Load a mods folder to check for missing mods.";
            EmptyUnusedText = "Load a mods folder to find unused mods.";
            EmptyPossibleText = "Load a mods folder to scan for possible raw GUID matches.";
        }
        else if (report == null)
        {
            EmptyMissingText = incomplete;
            EmptyUnusedText = incomplete;
            EmptyPossibleText = incomplete;
        }
        else
        {
            EmptyMissingText = noCards
                ? "Add cards/scenes to check for missing mods."
                : "No missing mods across all loaded cards/scenes.";
            EmptyPossibleText = !_settings.Effective.EnableHeuristicScan
                ? "Raw-GUID heuristic scan is disabled in Settings."
                : noCards
                    ? "Add cards to scan for possible raw GUID matches."
                    : "No additional raw GUID matches were found in the cards.";
            if (UnusedMods.Count > 0)
                EmptyUnusedText = string.Empty;
            else if (_modSet != null && _modSet.Mods.All(m => !m.IsActive))
                EmptyUnusedText = "No active mods are loaded.";
            else
                EmptyUnusedText = noCards
                    ? "No active mods are available."
                    : "Every active mod is referenced by at least one card.";
        }

        EmptyLoadedModsText = !modsLoaded
            ? "Load a mods folder to see scanned mod archives."
            : "No mod archives were recognized in the selected folder(s). See Diagnostics for details.";
    }

    private void UpdateSummary()
    {
        var loadedCount = _cards.Count(c => c.Card != null);
        var failedCount = _cards.Count - loadedCount;
        var cardPart = loadedCount == 1 ? "1 card/scene" : $"{loadedCount} cards/scenes";
        if (failedCount > 0)
            cardPart += $" · {failedCount} failed";
        string modPart;
        if (_modSet == null)
        {
            modPart = "no mods loaded";
        }
        else
        {
            var active = _modSet.Mods.Count(m => m.IsActive);
            var disabled = _modSet.Mods.Count(m => m.IsDisabled);
            var shadowed = _modSet.Mods.Count(m => !m.IsActive && !m.IsDisabled);
            var parts = new List<string> { $"{active} active" };
            if (disabled > 0) parts.Add($"{disabled} disabled");
            if (shadowed > 0) parts.Add($"{shadowed} shadowed");
            modPart = $"{_modSet.Mods.Count} mod file(s) ({string.Join(", ", parts)})";
        }

        SummaryText = $"{cardPart} · {modPart}";
    }

    private void UpdateCardListHeader()
    {
        var total = _cards.Count;
        if (total == 0)
        {
            CardListHeader = "Cards / Scenes (0)";
            return;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            CardListHeader = $"Cards / Scenes ({total})";
            return;
        }

        var visible = 0;
        foreach (var _ in CardsView)
            visible++;
        CardListHeader = $"Cards / Scenes ({visible} of {total})";
    }

    private void OnCardsChanged()
    {
        CardsView.Refresh();
        UpdateCardListHeader();
        UpdateSummary();
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(HasSelectedCard));
        NotifyCleanupCanExecute();
    }

    private void UpdateSelectedCardDetails()
    {
        OnPropertyChanged(nameof(HasSelectedCard));
        var cardVm = SelectedCard;
        if (cardVm == null)
        {
            SelectedReferences = Array.Empty<ReferenceRow>();
            ReferencesTabHeader = "References";
            SelectedStatusSummary = string.Empty;
            EmptyReferencesText = "Select a card to inspect its references.";
            SelectedWarnings = Array.Empty<string>();
            SelectedWarningsHeader = "Format warnings (0)";
            OnPropertyChanged(nameof(HasSelectedReferences));
            OnPropertyChanged(nameof(HasSelectedWarnings));
            OnPropertyChanged(nameof(ShowSelectedWarnings));
            return;
        }

        if (cardVm.IsFailed)
        {
            var error = string.IsNullOrWhiteSpace(cardVm.ErrorMessage) ? "Could not read card." : cardVm.ErrorMessage!;
            SelectedWarnings = new[] { error };
            SelectedWarningsHeader = "Load error";
            OnPropertyChanged(nameof(HasSelectedWarnings));
            OnPropertyChanged(nameof(ShowSelectedWarnings));
            SelectedReferences = Array.Empty<ReferenceRow>();
            ReferencesTabHeader = "References";
            SelectedStatusSummary = $"Failed to load: {error}";
            EmptyReferencesText = "This file could not be read; see the load error and Diagnostics.";
            OnPropertyChanged(nameof(HasSelectedReferences));
            return;
        }

        var warnings = cardVm.Card!.Warnings;
        SelectedWarnings = warnings.Count == 0 ? Array.Empty<string>() : warnings;
        SelectedWarningsHeader = $"Format warnings ({warnings.Count})";
        OnPropertyChanged(nameof(HasSelectedWarnings));
        OnPropertyChanged(nameof(ShowSelectedWarnings));

        if (_report == null || !_analysisByPath.TryGetValue(cardVm.Card.FilePath, out var analysis))
        {
            SelectedReferences = Array.Empty<ReferenceRow>();
            ReferencesTabHeader = "References";
            SelectedStatusSummary = "Analysis did not finish. Add or remove a card, or reload the mods folder, to analyze again.";
            EmptyReferencesText = SelectedStatusSummary;
            OnPropertyChanged(nameof(HasSelectedReferences));
            return;
        }

        var rows = analysis.References
            .Select(r => new ReferenceRow(
                r.DisplayModName,
                r.Guid,
                StatusLabel(r.Status),
                r.SourcesSummary,
                r.OccurrenceCount,
                string.IsNullOrWhiteSpace(r.LoadedModVersion) ? "—" : r.LoadedModVersion!,
                r.StatusDetail ?? string.Empty))
            .ToList();
        SelectedReferences = rows;
        ReferencesTabHeader = $"References ({rows.Count})";
        EmptyReferencesText = rows.Count == 0
            ? "This card contains no structured Sideloader references."
            : string.Empty;
        SelectedStatusSummary = BuildSelectedStatusSummary(analysis);
        OnPropertyChanged(nameof(HasSelectedReferences));
    }

    private static string BuildSelectedStatusSummary(CardAnalysis analysis)
    {
        if (!analysis.ModsLoaded)
        {
            if (analysis.Card.References.Count == 0)
            {
                var text = "No structured Sideloader references.";
                if (analysis.PossibleReferences.Count > 0)
                    text += $" {analysis.PossibleReferences.Count} possible raw match(es); see the Possible references tab.";
                return text;
            }

            return $"{analysis.Card.References.Count} structured reference(s) — not checked yet. Load your mods folder to verify availability.";
        }

        if (analysis.References.Count == 0)
        {
            var text = "No structured Sideloader references.";
            if (analysis.PossibleReferences.Count > 0)
                text += $" {analysis.PossibleReferences.Count} possible raw match(es); see the Possible references tab.";
            return text;
        }

        var parts = new List<string>();
        var used = analysis.UsedCount + analysis.MigratedCount;
        if (used > 0)
        {
            var migrated = analysis.MigratedCount > 0 ? $" ({analysis.MigratedCount} via migration)" : string.Empty;
            parts.Add($"{used} used{migrated}");
        }
        if (analysis.MissingCount > 0) parts.Add($"{analysis.MissingCount} missing");
        if (analysis.DisabledCount > 0) parts.Add($"{analysis.DisabledCount} disabled");
        if (analysis.GameMismatchCount > 0) parts.Add($"{analysis.GameMismatchCount} game mismatch");
        if (analysis.UncheckedCount > 0) parts.Add($"{analysis.UncheckedCount} not checked");

        var summary = $"{analysis.References.Count} distinct mod reference(s): {string.Join(", ", parts)}.";
        if (analysis.PossibleReferences.Count > 0)
            summary += $" {analysis.PossibleReferences.Count} possible raw match(es) in the Possible references tab.";
        return summary;
    }

    private static string BuildListStatus(CardAnalysis analysis)
    {
        if (!analysis.ModsLoaded)
        {
            if (analysis.Card.References.Count == 0)
                return analysis.PossibleReferences.Count > 0 ? $"{analysis.PossibleReferences.Count} possible match(es)" : "No references";
            return $"{analysis.Card.References.Count} reference(s) · not checked";
        }

        var parts = new List<string>();
        var used = analysis.UsedCount + analysis.MigratedCount;
        if (used > 0) parts.Add($"{used} used");
        if (analysis.MissingCount > 0) parts.Add($"{analysis.MissingCount} missing");
        if (analysis.DisabledCount > 0) parts.Add($"{analysis.DisabledCount} disabled");
        if (analysis.GameMismatchCount > 0) parts.Add($"{analysis.GameMismatchCount} mismatch");
        if (analysis.UncheckedCount > 0) parts.Add($"{analysis.UncheckedCount} not checked");
        if (parts.Count == 0) parts.Add("No references");
        if (analysis.PossibleReferences.Count > 0) parts.Add($"{analysis.PossibleReferences.Count} possible");
        return string.Join(" · ", parts);
    }

    private static string StatusLabel(ReferenceStatus status) => status switch
    {
        ReferenceStatus.Unchecked => "Not checked",
        ReferenceStatus.Used => "Used",
        ReferenceStatus.UsedViaMigration => "Used via migration",
        ReferenceStatus.Missing => "Missing",
        ReferenceStatus.PresentDisabled => "Disabled",
        ReferenceStatus.GameMismatch => "Game mismatch",
        _ => status.ToString()
    };

    private bool FilterCard(object obj) => obj is CardItemViewModel card && card.Matches(SearchText);
}
