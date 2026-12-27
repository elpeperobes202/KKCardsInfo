using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using KKCardsInfo.Core.Configuration;

namespace KKCardsInfo.Wpf.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _original;
    private bool _initializing;

    public AppSettings? Result { get; private set; }

    public SettingsWindow(AppSettings current, string settingsPath, string logPath, bool usingFallback)
    {
        _initializing = true;
        InitializeComponent();
        _original = current.Clone();

        HighPerformanceCheck.IsChecked = current.HighPerformanceMode;
        CardWorkersBox.Text = current.CardWorkers.ToString(CultureInfo.InvariantCulture);
        AnalysisWorkersBox.Text = current.AnalysisWorkers.ToString(CultureInfo.InvariantCulture);
        ModWorkersBox.Text = current.ModScanWorkers.ToString(CultureInfo.InvariantCulture);
        BufferBox.Text = current.ScanBufferMb.ToString(CultureInfo.InvariantCulture);
        HeuristicCheck.IsChecked = current.EnableHeuristicScan;
        LoggingCheck.IsChecked = current.EnableLogging;

        if (usingFallback)
        {
            PathsText.Text =
                "The program folder is read-only, so settings and logs use the fallback location:\n" +
                $"Settings: {settingsPath}\nLog file: {logPath}";
        }
        else
        {
            PathsText.Text = $"Settings: {settingsPath}\nLog file (when logging is enabled): {logPath}";
        }

        _initializing = false;
        UpdateState();
    }

    private void HighPerformanceCheck_Changed(object sender, RoutedEventArgs e) => UpdateState();

    private void Value_TextChanged(object sender, TextChangedEventArgs e) => UpdateState();

    private void Value_Changed(object sender, RoutedEventArgs e) => UpdateState();

    private void UpdateState()
    {
        if (_initializing)
            return;

        var highPerformance = HighPerformanceCheck.IsChecked == true;
        CardWorkersBox.IsEnabled = highPerformance;
        AnalysisWorkersBox.IsEnabled = highPerformance;
        ModWorkersBox.IsEnabled = highPerformance;
        BufferBox.IsEnabled = highPerformance;
        HeuristicCheck.IsEnabled = highPerformance;

        var settings = BuildSettings(validate: false);
        var effective = settings.Resolve();
        ModeSummary.Text = highPerformance
            ? $"High performance mode uses the values above ({Environment.ProcessorCount} logical CPU(s) detected)."
            : $"Default mode uses fixed safe values: {effective.CardWorkers} card worker(s), {effective.AnalysisWorkers} analysis worker(s), {effective.ModScanWorkers} mod-scan worker(s), {effective.ScanBufferMb} MB scan buffer, heuristic scan enabled.";

        var warnings = PerformanceAdvisor.GetWarnings(settings, Environment.ProcessorCount);
        var estimatedBufferMb = (long)(effective.CardWorkers + effective.AnalysisWorkers) * effective.ScanBufferMb;
        var lines = warnings.Select(w => $"- {w.Field}: {w.Message}").ToList();
        if (lines.Count == 0)
            lines.Add(highPerformance ? "No warnings for the current values." : "No warnings.");
        lines.Add($"Estimated peak scan buffers: ~{estimatedBufferMb} MB.");
        WarningsText.Text = string.Join("\n", lines);
    }

    private AppSettings BuildSettings(bool validate)
    {
        var settings = _original.Clone();
        var highPerformance = HighPerformanceCheck.IsChecked == true;
        settings.HighPerformanceMode = highPerformance;

        settings.CardWorkers = ReadInt(CardWorkersBox.Text, _original.CardWorkers, AppSettings.MinWorkers, AppSettings.MaxCardWorkers, "Card-loading workers", validate);
        settings.AnalysisWorkers = ReadInt(AnalysisWorkersBox.Text, _original.AnalysisWorkers, AppSettings.MinWorkers, AppSettings.MaxAnalysisWorkers, "Analysis workers", validate);
        settings.ModScanWorkers = ReadInt(ModWorkersBox.Text, _original.ModScanWorkers, AppSettings.MinWorkers, AppSettings.MaxModScanWorkers, "Mod-scan workers", validate);
        settings.ScanBufferMb = ReadInt(BufferBox.Text, _original.ScanBufferMb, AppSettings.MinScanBufferMb, AppSettings.MaxScanBufferMb, "Scan buffer size", validate);
        settings.EnableHeuristicScan = HeuristicCheck.IsChecked == true;
        settings.EnableLogging = LoggingCheck.IsChecked == true;
        settings.Normalize();
        return settings;
    }

    private static int ReadInt(string text, int fallback, int min, int max, string label, bool validate)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            if (validate)
                throw new SettingsValidationException($"{label} must be an integer between {min} and {max}.");
            return Math.Clamp(fallback, min, max);
        }

        if (value < min || value > max)
        {
            if (validate)
                throw new SettingsValidationException($"{label} must be between {min} and {max}.");
            return Math.Clamp(value, min, max);
        }

        return value;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var defaults = AppSettings.Default;
        _initializing = true;
        HighPerformanceCheck.IsChecked = defaults.HighPerformanceMode;
        CardWorkersBox.Text = defaults.CardWorkers.ToString(CultureInfo.InvariantCulture);
        AnalysisWorkersBox.Text = defaults.AnalysisWorkers.ToString(CultureInfo.InvariantCulture);
        ModWorkersBox.Text = defaults.ModScanWorkers.ToString(CultureInfo.InvariantCulture);
        BufferBox.Text = defaults.ScanBufferMb.ToString(CultureInfo.InvariantCulture);
        HeuristicCheck.IsChecked = defaults.EnableHeuristicScan;
        LoggingCheck.IsChecked = defaults.EnableLogging;
        _initializing = false;
        UpdateState();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = BuildSettings(validate: true);
            var warnings = PerformanceAdvisor.GetWarnings(settings, Environment.ProcessorCount);
            if (PerformanceAdvisor.RequiresConfirmation(warnings))
            {
                var severe = string.Join("\n", warnings.Where(w => w.Severe).Select(w => $"- {w.Field}: {w.Message}"));
                var choice = MessageBox.Show(
                    $"These settings may make the system or UI unresponsive and/or use large amounts of memory:\n\n{severe}\n\nApply them anyway?",
                    "High performance warning",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (choice != MessageBoxResult.Yes)
                    return;
            }

            Result = settings;
            DialogResult = true;
        }
        catch (SettingsValidationException ex)
        {
            MessageBox.Show(ex.Message, "Invalid setting", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private sealed class SettingsValidationException : Exception
    {
        public SettingsValidationException(string message) : base(message)
        {
        }
    }
}
