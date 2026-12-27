using System.Windows;
using System.Windows.Threading;
using KKCardsInfo.Wpf.Services;
using KKCardsInfo.Wpf.Views;

namespace KKCardsInfo.Wpf;

public partial class App : Application
{
    private bool _showingFatalDialog;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        base.OnStartup(e);

        var settings = SettingsManager.Load();
        AppLog.Configure(settings.Current.EnableLogging, settings.Paths.LogPath);
        var window = new MainWindow(settings);
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled UI exception", e.Exception);
        e.Handled = true;
        BusyCursor.Reset();
        if (_showingFatalDialog)
            return;

        _showingFatalDialog = true;
        try
        {
            var logNote = AppLog.Enabled
                ? $"Details were written to:\n{AppLog.LogFilePath}"
                : "Exception logging is disabled. Enable it in Settings to save details.";
            MessageBox.Show(
                $"An unexpected error occurred.\n\n{e.Exception.Message}\n\n{logNote}",
                "KKCardsInfo",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _showingFatalDialog = false;
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            AppLog.Error("Unhandled application exception", exception);
        else
            AppLog.Error("Unhandled application exception", new InvalidOperationException(e.ExceptionObject?.ToString() ?? "Unknown error"));
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Error("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        BusyCursor.Reset();
        base.OnExit(e);
    }
}
