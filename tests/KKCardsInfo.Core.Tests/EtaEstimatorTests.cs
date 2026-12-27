using KKCardsInfo.Core.Common;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class EtaEstimatorTests
{
    [Fact]
    public void Estimates_remaining_time_from_recent_work_rate()
    {
        var eta = new EtaEstimator();
        eta.Reset(100, 0);

        Assert.Null(eta.Update(0, 1.0));
        Assert.Null(eta.Update(10, 0.05));

        var remaining = eta.Update(20, 1.0);

        Assert.NotNull(remaining);
        Assert.InRange(remaining.Value.TotalSeconds, 3.9, 4.1);
    }

    [Fact]
    public void Uses_sliding_window_and_handles_completion_and_invalid_samples()
    {
        var eta = new EtaEstimator(windowSize: 2);
        eta.Reset(100, 0);
        Assert.Null(eta.Update(10, 0.05));
        Assert.Null(eta.Update(20, 0.10));

        Assert.Equal(TimeSpan.Zero, eta.Update(100, 2.0).GetValueOrDefault());
        Assert.Null(eta.Update(120, 1.5));
        Assert.Null(eta.Update(0, 3.0));
    }

    [Fact]
    public void Reset_starts_a_new_measurement()
    {
        var eta = new EtaEstimator();
        eta.Reset(100, 0);
        Assert.Null(eta.Update(10, 0.05));
        Assert.NotNull(eta.Update(20, 1.0));

        eta.Reset(50, 10);
        Assert.Null(eta.Update(10, 10.1));
        var remaining = eta.Update(25, 12.0);

        Assert.NotNull(remaining);
        Assert.InRange(remaining.Value.TotalSeconds, 1.9, 2.1);
    }

    [Theory]
    [InlineData(null, "estimating...")]
    [InlineData(-1d, "almost done")]
    [InlineData(0d, "almost done")]
    [InlineData(0.4d, "<1s left")]
    [InlineData(9.2d, "~10s left")]
    [InlineData(60d, "~1m 00s left")]
    [InlineData(125d, "~2m 05s left")]
    [InlineData(3600d, "~1h 00m left")]
    public void Formats_remaining_time(double? seconds, string expected)
    {
        TimeSpan? value = seconds == null ? null : TimeSpan.FromSeconds(seconds.Value);
        Assert.Equal(expected, EtaEstimator.FormatRemaining(value));
    }
}
