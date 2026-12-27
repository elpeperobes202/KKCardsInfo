using System.Diagnostics;
using System.Reflection;
using System.Windows;
using KKCardsInfo.Wpf.Services;

namespace KKCardsInfo.Wpf.Views;

public partial class InfoWindow : Window
{
    private const string RepositoryUrl = "https://github.com/elpeperobes202/KKCardsInfo";

    public InfoWindow()
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version == null ? "Version 1.0.0" : $"Version {version.Major}.{version.Minor}.{version.Build}";
    }

    private void OpenRepository_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(RepositoryUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            AppLog.Error("Could not open repository URL", ex);
            MessageBox.Show(
                $"Could not open the browser.\n\n{RepositoryUrl}\n\n{ex.Message}",
                "KKCardsInfo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
