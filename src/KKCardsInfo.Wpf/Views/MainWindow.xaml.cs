using System.Windows;
using System.Windows.Controls;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Wpf.Services;
using KKCardsInfo.Wpf.ViewModels;

namespace KKCardsInfo.Wpf.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(new WpfDialogService());
    }

    private void UnusedModsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is DataGrid grid)
            viewModel.SetSelectedUnusedMods(grid.SelectedItems.OfType<ModInfo>());
    }
}
