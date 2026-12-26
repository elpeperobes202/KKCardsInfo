using System.Windows;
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
}
