using System.Windows;
using System.Windows.Threading;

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
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Services.AppLog.Error("Unhandled UI exception", e.Exception);
        e.Handled = true;
        if (_showingFatalDialog)
            return;

        _showingFatalDialog = true;
        try
        {
            MessageBox.Show(
                $"An unexpected error occurred.\n\n{e.Exception.Message}\n\nDetails were written to:\n{Services.AppLog.LogDirectory}",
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
            Services.AppLog.Error("Unhandled application exception", exception);
        else
            Services.AppLog.Write("Unhandled application exception", new InvalidOperationException(e.ExceptionObject?.ToString() ?? "Unknown error"));
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Services.AppLog.Error("Unobserved task exception", e.Exception);
        e.SetObserved();
    }
}
