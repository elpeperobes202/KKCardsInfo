using System.Text;
using KKCardsInfo.Core.Analysis;
using KKCardsInfo.Core.Common;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class GuidPatternScannerTests
{
    [Fact]
    public void Dense_and_sparse_scanners_agree_across_chunk_boundaries()
    {
        var guids = new[]
        {
            "com.example.alpha",
            "COM.EXAMPLE.BETA",
            "short",
            "com.example.alpha.extra"
        };
        var data = Encoding.UTF8.GetBytes(
            "xx COM.EXAMPLE.ALPHA yy com.example.beta ... com.example.alpha.extra ... com.example.alpha");
        using var stream = new MemoryStream(data);

        var dense = new GuidPatternScanner(guids);
        var sparse = new GuidPatternScanner(guids, forceSparse: true);
        var denseCounts = dense.Scan(stream, 0, data.Length, chunkSize: 7);
        var sparseCounts = sparse.Scan(stream, 0, data.Length, chunkSize: 7);

        Assert.Equal(3, dense.PatternCount);
        Assert.Equal(3, sparse.PatternCount);
        Assert.Equal(denseCounts.Count, sparseCounts.Count);
        foreach (var pair in denseCounts)
            Assert.Equal(pair.Value, sparseCounts[pair.Key]);

        Assert.Equal(2, denseCounts["com.example.alpha"]);
        Assert.Equal(1, denseCounts["com.example.beta"]);
        Assert.Equal(1, denseCounts["com.example.alpha.extra"]);
        Assert.Equal("COM.EXAMPLE.BETA", dense.GetOriginalGuid("com.example.beta"));
        Assert.Null(dense.GetOriginalGuid("missing"));
    }

    [Fact]
    public void Ignores_short_and_duplicate_guids_and_respects_bounds()
    {
        var guids = new[] { "abcde", "abcdef", "ABCDEF", "  com.example.long  " };
        var data = Encoding.UTF8.GetBytes("abcdef ABCDEF com.example.long abcde");
        using var stream = new MemoryStream(data);
        var scanner = new GuidPatternScanner(guids);

        Assert.Equal(2, scanner.PatternCount);
        var counts = scanner.Scan(stream, 0, data.Length, chunkSize: 5);
        Assert.Equal(2, counts["abcdef"]);
        Assert.Equal(1, counts["com.example.long"]);
        Assert.False(counts.ContainsKey("abcde"));

        var bounded = scanner.Scan(stream, 7, data.Length, chunkSize: 4);
        Assert.Equal(1, bounded["abcdef"]);
        Assert.Equal(1, bounded["com.example.long"]);

        var empty = scanner.Scan(stream, 0, 0);
        Assert.Empty(empty);
    }

    [Fact]
    public void Rejects_matches_inside_longer_tokens_but_accepts_delimited_matches()
    {
        var scanner = new GuidPatternScanner(new[] { "RandomPlay", "com.example.mod" });
        var data = Encoding.UTF8.GetBytes(
            "RandomPlay5 RandomPlay2x xRandomPlay RandomPlay [RandomPlay] com.example.mod.extra com.example.mod/id");
        using var stream = new MemoryStream(data);

        var counts = scanner.Scan(stream, 0, data.Length, chunkSize: 7);

        Assert.Equal(2, counts["RandomPlay"]);
        Assert.Equal(1, counts["com.example.mod"]);
    }

    [Fact]
    public void File_scanner_parallel_chunks_agree_with_stream_scanner_and_respect_skip_ranges()
    {
        const string visibleGuid = "com.example.visible";
        const string hiddenGuid = "com.example.hidden";
        var data = Encoding.UTF8.GetBytes($"prefix {visibleGuid} suffix {hiddenGuid} end");
        var path = Synthetic.WriteTempFile(data, "scan.bin");
        try
        {
            var scanner = new GuidPatternScanner(new[] { visibleGuid, hiddenGuid });
            var streamCounts = scanner.Scan(new MemoryStream(data), 0, data.Length, chunkSize: 7);
            Assert.Equal(1, streamCounts[visibleGuid]);
            Assert.Equal(1, streamCounts[hiddenGuid]);

            var hiddenStart = data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(hiddenGuid));
            var fileCounts = scanner.ScanFile(
                path,
                0,
                data.Length,
                new[] { new FileByteRange(hiddenStart, hiddenGuid.Length) },
                maxDegreeOfParallelism: 4,
                chunkSize: 8,
                CancellationToken.None);

            Assert.Equal(1, fileCounts[visibleGuid]);
            Assert.False(fileCounts.ContainsKey(hiddenGuid));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Empty_pattern_set_returns_no_matches()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abcdefghij"));
        var scanner = new GuidPatternScanner(Array.Empty<string>());
        Assert.Equal(0, scanner.PatternCount);
        Assert.Empty(scanner.Scan(stream, 0, stream.Length));
    }
}
