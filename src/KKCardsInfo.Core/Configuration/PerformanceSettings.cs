namespace KKCardsInfo.Core.Configuration;

public sealed class AppSettings
{
    public const int MinWorkers = 1;
    public const int MaxCardWorkers = 32;
    public const int MaxAnalysisWorkers = 32;
    public const int MaxModScanWorkers = 16;
    public const int MinScanBufferMb = 1;
    public const int MaxScanBufferMb = 64;

    public int SchemaVersion { get; set; } = 1;
    public bool HighPerformanceMode { get; set; }
    public int CardWorkers { get; set; } = 8;
    public int AnalysisWorkers { get; set; } = 8;
    public int ModScanWorkers { get; set; } = 4;
    public int ScanBufferMb { get; set; } = 4;
    public bool EnableHeuristicScan { get; set; } = true;
    public bool EnableLogging { get; set; }

    public static AppSettings Default => new();

    public EffectiveSettings Resolve(int? cpuCount = null)
    {
        var cpu = Math.Max(1, cpuCount ?? Environment.ProcessorCount);
        if (!HighPerformanceMode)
        {
            return new EffectiveSettings(
                CardWorkers: Math.Min(8, cpu),
                AnalysisWorkers: Math.Min(8, cpu),
                ModScanWorkers: Math.Min(4, cpu),
                ScanBufferBytes: 4 * 1024 * 1024,
                EnableHeuristicScan: true);
        }

        return new EffectiveSettings(
            CardWorkers: Math.Clamp(CardWorkers, MinWorkers, MaxCardWorkers),
            AnalysisWorkers: Math.Clamp(AnalysisWorkers, MinWorkers, MaxAnalysisWorkers),
            ModScanWorkers: Math.Clamp(ModScanWorkers, MinWorkers, MaxModScanWorkers),
            ScanBufferBytes: Math.Clamp(ScanBufferMb, MinScanBufferMb, MaxScanBufferMb) * 1024 * 1024,
            EnableHeuristicScan: EnableHeuristicScan);
    }

    public void Normalize()
    {
        CardWorkers = Math.Clamp(CardWorkers, MinWorkers, MaxCardWorkers);
        AnalysisWorkers = Math.Clamp(AnalysisWorkers, MinWorkers, MaxAnalysisWorkers);
        ModScanWorkers = Math.Clamp(ModScanWorkers, MinWorkers, MaxModScanWorkers);
        ScanBufferMb = Math.Clamp(ScanBufferMb, MinScanBufferMb, MaxScanBufferMb);
    }

    public AppSettings Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        HighPerformanceMode = HighPerformanceMode,
        CardWorkers = CardWorkers,
        AnalysisWorkers = AnalysisWorkers,
        ModScanWorkers = ModScanWorkers,
        ScanBufferMb = ScanBufferMb,
        EnableHeuristicScan = EnableHeuristicScan,
        EnableLogging = EnableLogging
    };
}

public sealed record EffectiveSettings(
    int CardWorkers,
    int AnalysisWorkers,
    int ModScanWorkers,
    int ScanBufferBytes,
    bool EnableHeuristicScan)
{
    public int ScanBufferMb => ScanBufferBytes / (1024 * 1024);
}

public sealed record SettingWarning(string Field, string Message, bool Severe);

public static class PerformanceAdvisor
{
    public static IReadOnlyList<SettingWarning> GetWarnings(AppSettings settings, int? cpuCount = null)
    {
        var warnings = new List<SettingWarning>();
        if (!settings.HighPerformanceMode)
            return warnings;

        var cpu = Math.Max(1, cpuCount ?? Environment.ProcessorCount);
        var effective = settings.Resolve(cpu);

        if (effective.CardWorkers > cpu)
        {
            warnings.Add(new SettingWarning(
                "Card workers",
                $"Using {effective.CardWorkers} workers on {cpu} logical CPU(s) can starve the UI/desktop and multiply memory use because each worker holds a scan buffer plus parsed card data.",
                Severe: true));
        }
        else if (effective.CardWorkers == cpu && cpu >= 4)
        {
            warnings.Add(new SettingWarning(
                "Card workers",
                $"Using all {cpu} logical CPUs leaves no headroom for the interface or other applications; the system may feel unresponsive while loading large cards.",
                Severe: true));
        }

        if (effective.AnalysisWorkers > cpu)
        {
            warnings.Add(new SettingWarning(
                "Analysis workers",
                $"Using {effective.AnalysisWorkers} analysis workers on {cpu} logical CPU(s) can saturate the CPU and disk and make the system unresponsive.",
                Severe: true));
        }
        else if (effective.AnalysisWorkers == cpu && cpu >= 4)
        {
            warnings.Add(new SettingWarning(
                "Analysis workers",
                $"Using all {cpu} logical CPUs for analysis can make the desktop and UI sluggish or temporarily unresponsive.",
                Severe: true));
        }

        if (effective.ModScanWorkers > 8)
        {
            warnings.Add(new SettingWarning(
                "Mod-scan workers",
                $"Using {effective.ModScanWorkers} mod-scan workers can cause HDD seek thrashing, many open archive handles, and heavy antivirus load. This is only recommended on fast SSD/NVMe storage.",
                Severe: true));
        }
        else if (effective.ModScanWorkers > Math.Min(4, cpu))
        {
            warnings.Add(new SettingWarning(
                "Mod-scan workers",
                $"Higher mod-scan parallelism ({effective.ModScanWorkers}) may slow down on mechanical drives (HDD seek thrashing) and increases open archive handles.",
                Severe: false));
        }

        var estimatedBufferMb = (long)(effective.CardWorkers + effective.AnalysisWorkers) * effective.ScanBufferMb;
        if (effective.ScanBufferMb >= 32 || estimatedBufferMb >= 512)
        {
            warnings.Add(new SettingWarning(
                "Scan buffer",
                $"A {effective.ScanBufferMb} MB scan buffer with {effective.CardWorkers + effective.AnalysisWorkers} total card/analysis workers can reserve roughly {estimatedBufferMb} MB of scan buffers at peak, before large KKEx parsing memory.",
                Severe: true));
        }
        else if (effective.ScanBufferMb >= 16 || estimatedBufferMb >= 256)
        {
            warnings.Add(new SettingWarning(
                "Scan buffer",
                $"Larger scan buffers improve throughput but use more memory: about {estimatedBufferMb} MB at peak with the current worker counts.",
                Severe: false));
        }

        if (!effective.EnableHeuristicScan)
        {
            warnings.Add(new SettingWarning(
                "Heuristic scan",
                "Disabling the raw-GUID heuristic scan skips Possible references; analysis checks structured Sideloader references only.",
                Severe: false));
        }

        return warnings;
    }

    public static bool RequiresConfirmation(IReadOnlyList<SettingWarning> warnings) =>
        warnings.Any(w => w.Severe);
}
