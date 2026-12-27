namespace KKCardsInfo.Core.Common;

public sealed class EtaEstimator
{
    private readonly int _windowSize;
    private readonly Queue<(double Time, double Work)> _samples = new();
    private double _totalWork;
    private bool _started;

    public EtaEstimator(int windowSize = 8)
    {
        if (windowSize < 2)
            throw new ArgumentOutOfRangeException(nameof(windowSize));
        _windowSize = windowSize;
    }

    public void Reset(double totalWork, double startTimeSeconds, double initialWork = 0)
    {
        _samples.Clear();
        _totalWork = Math.Max(0, totalWork);
        _samples.Enqueue((startTimeSeconds, Math.Clamp(initialWork, 0, Math.Max(0, totalWork))));
        _started = true;
    }

    public TimeSpan? Update(double completedWork, double nowSeconds)
    {
        if (!_started)
        {
            Reset(completedWork, nowSeconds);
            return null;
        }

        completedWork = Math.Clamp(completedWork, 0, _totalWork > 0 ? _totalWork : completedWork);
        if (_totalWork <= 0 || completedWork <= 0)
            return null;

        if (_samples.Count > 0 && nowSeconds <= _samples.Last().Time)
            return null;

        _samples.Enqueue((nowSeconds, completedWork));
        while (_samples.Count > _windowSize + 1)
            _samples.Dequeue();

        if (_samples.Count < 2)
            return null;

        var oldest = _samples.Peek();
        var newest = _samples.Last();
        var elapsed = newest.Time - oldest.Time;
        var workDone = newest.Work - oldest.Work;
        if (elapsed < 0.15 || workDone <= 0)
            return null;

        var remainingWork = _totalWork - newest.Work;
        if (remainingWork <= 0)
            return TimeSpan.Zero;

        var rate = workDone / elapsed;
        if (rate <= 0 || double.IsNaN(rate) || double.IsInfinity(rate))
            return null;

        var seconds = remainingWork / rate;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
            return TimeSpan.Zero;
        return TimeSpan.FromSeconds(seconds);
    }

    public static string FormatRemaining(TimeSpan? remaining)
    {
        if (remaining == null)
            return "estimating...";

        var seconds = remaining.Value.TotalSeconds;
        if (seconds <= 0)
            return "almost done";
        if (seconds < 1)
            return "<1s left";
        if (seconds < 60)
            return $"~{Math.Ceiling(seconds):0}s left";
        if (seconds < 3600)
        {
            var totalSeconds = (int)Math.Ceiling(seconds);
            return $"~{totalSeconds / 60}m {totalSeconds % 60:00}s left";
        }

        var totalMinutes = (int)Math.Ceiling(seconds / 60);
        return $"~{totalMinutes / 60}h {totalMinutes % 60:00}m left";
    }
}
