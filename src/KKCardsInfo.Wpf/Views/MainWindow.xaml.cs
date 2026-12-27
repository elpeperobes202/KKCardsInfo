using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Wpf.Services;
using KKCardsInfo.Wpf.ViewModels;

namespace KKCardsInfo.Wpf.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _suppressUnusedSelectionChanged;

    public MainWindow(SettingsManager settings)
    {
        InitializeComponent();
        _viewModel = new MainViewModel(new WpfDialogService(), settings);
        DataContext = _viewModel;
        _viewModel.UnusedSelectionRequested += SelectUnusedMods;
    }

    private void SelectUnusedMods(IReadOnlyList<ModInfo> mods)
    {
        _suppressUnusedSelectionChanged = true;
        try
        {
            UnusedModsGrid.SelectedItems.Clear();
            foreach (var mod in mods)
                UnusedModsGrid.SelectedItems.Add(mod);
        }
        finally
        {
            _suppressUnusedSelectionChanged = false;
        }

        _viewModel.SetSelectedUnusedMods(UnusedModsGrid.SelectedItems.OfType<ModInfo>());
        if (mods.Count > 0)
            UnusedModsGrid.ScrollIntoView(mods[0]);
    }

    private void UnusedModsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUnusedSelectionChanged)
            return;
        if (DataContext is MainViewModel viewModel && sender is DataGrid grid)
            viewModel.SetSelectedUnusedMods(grid.SelectedItems.OfType<ModInfo>());
    }

    private void CardsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox listBox && listBox.SelectedItem != null)
            listBox.ScrollIntoView(listBox.SelectedItem);
    }

    private void CardsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(CardsListBox, source) is ListBoxItem item &&
            item.DataContext is CardItemViewModel card)
        {
            viewModel.RevealCard(card);
            e.Handled = true;
        }
    }

    private void UnusedModsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || sender is not DataGrid grid)
            return;
        ModInfo? mod = grid.SelectedItem as ModInfo;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(grid, source) is DataGridRow row &&
            row.Item is ModInfo clicked)
            mod = clicked;
        if (mod != null)
        {
            viewModel.RevealPath(mod.FilePath);
            e.Handled = true;
        }
    }

    private void LoadedModsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || sender is not DataGrid grid)
            return;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(grid, source) is DataGridRow row &&
            row.Item is LoadedModRow loaded &&
            !string.IsNullOrWhiteSpace(loaded.FilePath))
        {
            viewModel.RevealPath(loaded.FilePath);
            e.Handled = true;
        }
    }
}
