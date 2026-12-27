using System.Text;
using KKCardsInfo.Core.Cards;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class BytePatternScannerTests
{
    [Fact]
    public void Finds_multiple_patterns_across_small_chunks_without_duplicates()
    {
        var patternA = Encoding.UTF8.GetBytes("ABCD");
        var patternB = Encoding.UTF8.GetBytes("BC");
        var data = Encoding.UTF8.GetBytes("xxABCDxxBCABCDBCAx");
        using var stream = new MemoryStream(data);

        var results = BytePatternScanner.FindAllMany(
            stream,
            0,
            data.Length,
            new[] { patternA, patternB },
            CancellationToken.None,
            chunkSize: 5);

        Assert.Equal(new long[] { 2, 10 }, results[0]);
        Assert.Equal(new long[] { 3, 8, 11, 14 }, results[1]);
    }

    [Fact]
    public void Respects_start_and_end_bounds_and_empty_results()
    {
        var patternA = Encoding.UTF8.GetBytes("ABCD");
        var patternB = Encoding.UTF8.GetBytes("BC");
        var data = Encoding.UTF8.GetBytes("xxABCDxxBCABCDBCAx");
        using var stream = new MemoryStream(data);

        var bounded = BytePatternScanner.FindAllMany(
            stream,
            3,
            12,
            new[] { patternA, patternB },
            CancellationToken.None,
            chunkSize: 4);

        Assert.Empty(bounded[0]);
        Assert.Equal(new long[] { 3, 8 }, bounded[1]);

        var empty = BytePatternScanner.FindAllMany(
            stream,
            0,
            data.Length,
            Array.Empty<byte[]>(),
            CancellationToken.None);
        Assert.Empty(empty);

        var noMatch = BytePatternScanner.FindAllMany(
            stream,
            0,
            data.Length,
            new[] { Encoding.UTF8.GetBytes("ZZZZ") },
            CancellationToken.None,
            chunkSize: 3);
        Assert.Empty(Assert.Single(noMatch));
    }

    [Fact]
    public void Finds_pattern_at_the_very_start_and_very_end()
    {
        var pattern = Encoding.UTF8.GetBytes("MARK");
        var data = Encoding.UTF8.GetBytes("MARKxxMARK");
        using var stream = new MemoryStream(data);

        var results = BytePatternScanner.FindAllMany(
            stream,
            0,
            data.Length,
            new[] { pattern },
            CancellationToken.None,
            chunkSize: 4);

        Assert.Equal(new long[] { 0, 6 }, Assert.Single(results));
    }
}
