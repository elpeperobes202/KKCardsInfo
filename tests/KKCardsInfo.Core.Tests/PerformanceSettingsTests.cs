using KKCardsInfo.Core.Configuration;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class PerformanceSettingsTests
{
    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(4, 4, 4, 4)]
    [InlineData(12, 8, 8, 4)]
    [InlineData(64, 8, 8, 4)]
    public void Default_mode_resolves_safe_cpu_based_values(int cpu, int expectedCard, int expectedAnalysis, int expectedMod)
    {
        var settings = new AppSettings { CardWorkers = 32, AnalysisWorkers = 32, ModScanWorkers = 16, ScanBufferMb = 64, EnableHeuristicScan = false };

        var effective = settings.Resolve(cpu);

        Assert.Equal(expectedCard, effective.CardWorkers);
        Assert.Equal(expectedAnalysis, effective.AnalysisWorkers);
        Assert.Equal(expectedMod, effective.ModScanWorkers);
        Assert.Equal(4 * 1024 * 1024, effective.ScanBufferBytes);
        Assert.True(effective.EnableHeuristicScan);
    }

    [Fact]
    public void High_performance_mode_uses_clamped_user_values()
    {
        var settings = new AppSettings
        {
            HighPerformanceMode = true,
            CardWorkers = 999,
            AnalysisWorkers = 0,
            ModScanWorkers = -3,
            ScanBufferMb = 200,
            EnableHeuristicScan = false
        };

        var effective = settings.Resolve(12);

        Assert.Equal(AppSettings.MaxCardWorkers, effective.CardWorkers);
        Assert.Equal(AppSettings.MinWorkers, effective.AnalysisWorkers);
        Assert.Equal(AppSettings.MinWorkers, effective.ModScanWorkers);
        Assert.Equal(AppSettings.MaxScanBufferMb, effective.ScanBufferMb);
        Assert.Equal(AppSettings.MaxScanBufferMb * 1024 * 1024, effective.ScanBufferBytes);
        Assert.False(effective.EnableHeuristicScan);
    }

    [Fact]
    public void Advisor_warns_about_aggressive_high_performance_values_and_requires_confirmation()
    {
        var settings = new AppSettings
        {
            HighPerformanceMode = true,
            CardWorkers = 16,
            AnalysisWorkers = 16,
            ModScanWorkers = 12,
            ScanBufferMb = 64,
            EnableHeuristicScan = false
        };

        var warnings = PerformanceAdvisor.GetWarnings(settings, cpuCount: 8);

        Assert.Contains(warnings, w => w.Field == "Card workers" && w.Severe);
        Assert.Contains(warnings, w => w.Field == "Analysis workers" && w.Severe);
        Assert.Contains(warnings, w => w.Field == "Mod-scan workers" && w.Severe);
        Assert.Contains(warnings, w => w.Field == "Scan buffer" && w.Severe);
        Assert.Contains(warnings, w => w.Field == "Heuristic scan" && !w.Severe);
        Assert.True(PerformanceAdvisor.RequiresConfirmation(warnings));
    }

    [Fact]
    public void Advisor_is_silent_in_default_mode_and_for_safe_high_performance_values()
    {
        Assert.Empty(PerformanceAdvisor.GetWarnings(AppSettings.Default, cpuCount: 8));

        var safe = new AppSettings
        {
            HighPerformanceMode = true,
            CardWorkers = 4,
            AnalysisWorkers = 4,
            ModScanWorkers = 4,
            ScanBufferMb = 8,
            EnableHeuristicScan = true
        };
        var warnings = PerformanceAdvisor.GetWarnings(safe, cpuCount: 8);
        Assert.Empty(warnings);
        Assert.False(PerformanceAdvisor.RequiresConfirmation(warnings));
    }

    [Fact]
    public void Normalize_clamps_all_settings_fields()
    {
        var settings = new AppSettings
        {
            CardWorkers = 0,
            AnalysisWorkers = 100,
            ModScanWorkers = 0,
            ScanBufferMb = 0
        };

        settings.Normalize();

        Assert.Equal(AppSettings.MinWorkers, settings.CardWorkers);
        Assert.Equal(AppSettings.MaxAnalysisWorkers, settings.AnalysisWorkers);
        Assert.Equal(AppSettings.MinWorkers, settings.ModScanWorkers);
        Assert.Equal(AppSettings.MinScanBufferMb, settings.ScanBufferMb);
    }
}
