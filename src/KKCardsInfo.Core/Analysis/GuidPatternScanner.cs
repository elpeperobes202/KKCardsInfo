using KKCardsInfo.Core.Common;
using Microsoft.Win32.SafeHandles;
using System.Buffers;
using System.Text;

namespace KKCardsInfo.Core.Analysis;

/// <summary>
/// Aho-Corasick byte scanner used for the heuristic "possibly referenced" pass.
/// It searches the card payload for loaded mod GUID strings that were not found
/// in structured UAR data.
/// </summary>
public sealed class GuidPatternScanner
{
    public const int MinimumGuidLength = 6;

    private const int MaxDenseStates = 32_768;

    private readonly bool _useDense;
    private readonly int[]? _transitions;
    private readonly Dictionary<byte, int>[]? _sparseNext;
    private readonly int[] _fail;
    private readonly int[][] _outputs;
    private readonly byte[] _byteMap;
    private readonly byte[] _tokenMap;
    private readonly int[] _patternLengths;
    private readonly int _maxPatternLength;
    private readonly string[] _canonicalGuids;
    private readonly Dictionary<string, string> _originalGuidByNormalized = new(StringComparer.OrdinalIgnoreCase);

    public int PatternCount => _canonicalGuids.Length;

    public GuidPatternScanner(IEnumerable<string> guids)
        : this(guids, forceSparse: false)
    {
    }

    internal GuidPatternScanner(IEnumerable<string> guids, bool forceSparse)
    {
        var patterns = new List<byte[]>();
        var canonical = new List<string>();

        foreach (var raw in guids)
        {
            var original = raw?.Trim();
            if (string.IsNullOrEmpty(original) || original.Length < MinimumGuidLength)
                continue;

            var normalized = original.ToLowerInvariant();
            if (_originalGuidByNormalized.ContainsKey(normalized))
                continue;

            _originalGuidByNormalized[normalized] = original;
            canonical.Add(original);
            patterns.Add(Encoding.UTF8.GetBytes(normalized));
        }

        _canonicalGuids = canonical.ToArray();
        _patternLengths = patterns.Select(p => p.Length).ToArray();
        _maxPatternLength = _patternLengths.Length == 0 ? 0 : _patternLengths.Max();
        _byteMap = new byte[256];
        _tokenMap = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            _byteMap[i] = i >= 'A' && i <= 'Z' ? (byte)(i + 32) : (byte)i;
            if (i is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' ||
                i is (byte)'_' or (byte)'-' or (byte)'.')
                _tokenMap[i] = 1;
        }

        var children = new List<Dictionary<byte, int>> { new() };
        var directOutputs = new List<List<int>> { new() };
        for (var id = 0; id < patterns.Count; id++)
        {
            var node = 0;
            foreach (var b in patterns[id])
            {
                if (!children[node].TryGetValue(b, out var next))
                {
                    next = children.Count;
                    children[node][b] = next;
                    children.Add(new Dictionary<byte, int>());
                    directOutputs.Add(new List<int>());
                }
                node = next;
            }
            directOutputs[node].Add(id);
        }

        var nodeCount = children.Count;
        _outputs = new int[nodeCount][];
        _fail = new int[nodeCount];
        _useDense = !forceSparse && nodeCount <= MaxDenseStates;
        _transitions = _useDense ? new int[nodeCount * 256] : null;
        _sparseNext = _useDense ? null : children.ToArray();

        var queue = new Queue<int>();
        for (var b = 0; b < 256; b++)
        {
            if (children[0].TryGetValue((byte)b, out var child))
            {
                if (_useDense)
                    _transitions![b] = child;
                _fail[child] = 0;
                queue.Enqueue(child);
            }
            else if (_useDense)
            {
                _transitions![b] = 0;
            }
        }
        _outputs[0] = directOutputs[0].ToArray();

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            var failOutputs = _outputs[_fail[node]];
            if (failOutputs.Length == 0)
                _outputs[node] = directOutputs[node].ToArray();
            else if (directOutputs[node].Count == 0)
                _outputs[node] = failOutputs;
            else
                _outputs[node] = directOutputs[node].Concat(failOutputs).ToArray();

            if (_useDense)
            {
                var baseIndex = node * 256;
                var failBase = _fail[node] * 256;
                foreach (var pair in children[node])
                {
                    var b = pair.Key;
                    var child = pair.Value;
                    _fail[child] = _transitions![failBase + b];
                    _transitions![baseIndex + b] = child;
                    queue.Enqueue(child);
                }

                for (var b = 0; b < 256; b++)
                {
                    if (!children[node].ContainsKey((byte)b))
                        _transitions![baseIndex + b] = _transitions![failBase + b];
                }
            }
            else
            {
                foreach (var pair in children[node])
                {
                    var b = pair.Key;
                    var child = pair.Value;
                    var fail = _fail[node];
                    while (fail != 0 && !children[fail].ContainsKey(b))
                        fail = _fail[fail];
                    if (children[fail].TryGetValue(b, out var target) && target != child)
                        _fail[child] = target;
                    else
                        _fail[child] = 0;
                    queue.Enqueue(child);
                }
            }
        }
    }

    public Dictionary<string, int> Scan(
        Stream stream,
        long start,
        long end,
        CancellationToken cancellationToken = default,
        int chunkSize = 256 * 1024)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (_canonicalGuids.Length == 0 || end <= start)
            return counts;
        if (chunkSize < 1)
            throw new ArgumentOutOfRangeException(nameof(chunkSize));

        var matchCounts = new int[_canonicalGuids.Length];
        var chunks = BuildChunks(BuildAllowedRanges(start, end, null), chunkSize);
        var maxLen = _maxPatternLength;

        foreach (var (ownedStart, ownedEnd) in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var windowStart = Math.Max(start, ownedStart - maxLen);
            var windowEnd = Math.Min(end, ownedEnd + maxLen);
            var windowLength = checked((int)(windowEnd - windowStart));
            var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, windowLength));
            try
            {
                ReadExactly(stream, buffer, windowLength, windowStart);
                ScanChunk(buffer, windowLength, windowStart, ownedStart, ownedEnd, start, end, matchCounts);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        return ToResult(matchCounts);
    }

    internal Dictionary<string, int> ScanFile(
        string path,
        long start,
        long end,
        IReadOnlyList<FileByteRange>? skipRanges,
        int maxDegreeOfParallelism,
        int chunkSize,
        CancellationToken cancellationToken,
        Action<long>? onBytesScanned = null)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (_canonicalGuids.Length == 0 || end <= start)
            return counts;
        if (chunkSize < 1)
            throw new ArgumentOutOfRangeException(nameof(chunkSize));

        var allowed = BuildAllowedRanges(start, end, skipRanges);
        var chunks = BuildChunks(allowed, chunkSize);
        if (chunks.Count == 0)
            return counts;

        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            FileOptions.RandomAccess);
        var handle = stream.SafeFileHandle;
        var matchCounts = new int[_canonicalGuids.Length];
        var maxLen = _maxPatternLength;
        var degree = Math.Min(Math.Max(1, maxDegreeOfParallelism), chunks.Count);

        if (degree <= 1)
        {
            foreach (var (ownedStart, ownedEnd) in chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ScanFileChunk(handle, ownedStart, ownedEnd, start, end, maxLen, matchCounts);
                onBytesScanned?.Invoke(ownedEnd - ownedStart);
            }
        }
        else
        {
            var chunkCounts = new int[chunks.Count][];
            Parallel.For(
                0,
                chunks.Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = degree,
                    CancellationToken = cancellationToken
                },
                index =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (ownedStart, ownedEnd) = chunks[index];
                    var localCounts = new int[_canonicalGuids.Length];
                    ScanFileChunk(handle, ownedStart, ownedEnd, start, end, maxLen, localCounts);
                    chunkCounts[index] = localCounts;
                    onBytesScanned?.Invoke(ownedEnd - ownedStart);
                });

            for (var i = 0; i < chunkCounts.Length; i++)
            {
                var local = chunkCounts[i];
                if (local == null)
                    continue;
                for (var p = 0; p < matchCounts.Length; p++)
                    matchCounts[p] += local[p];
            }
        }

        return ToResult(matchCounts);
    }

    internal static long GetScannableByteCount(long start, long end, IReadOnlyList<FileByteRange>? skipRanges)
    {
        if (end <= start)
            return 0;
        var allowed = BuildAllowedRanges(start, end, skipRanges);
        long total = 0;
        foreach (var (s, e) in allowed)
            total += e - s;
        return total;
    }

    private void ScanFileChunk(
        SafeFileHandle handle,
        long ownedStart,
        long ownedEnd,
        long overallStart,
        long overallEnd,
        int maxLen,
        int[] counts)
    {
        var windowStart = Math.Max(overallStart, ownedStart - maxLen);
        var windowEnd = Math.Min(overallEnd, ownedEnd + maxLen);
        var windowLength = checked((int)(windowEnd - windowStart));
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, windowLength));
        try
        {
            ReadExactly(handle, buffer, windowLength, windowStart);
            ScanChunk(buffer, windowLength, windowStart, ownedStart, ownedEnd, overallStart, overallEnd, counts);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void ScanChunk(
        byte[] buffer,
        int windowLength,
        long windowStart,
        long ownedStart,
        long ownedEnd,
        long overallStart,
        long overallEnd,
        int[] counts)
    {
        var state = 0;
        var outputs = _outputs;
        var byteMap = _byteMap;

        if (_useDense)
        {
            var transitions = _transitions!;
            for (var i = 0; i < windowLength; i++)
            {
                state = transitions[(state << 8) + byteMap[buffer[i]]];
                var matched = outputs[state];
                if (matched.Length == 0)
                    continue;
                var matchEndAbs = windowStart + i;
                for (var j = 0; j < matched.Length; j++)
                    AcceptMatch(buffer, windowLength, windowStart, ownedStart, ownedEnd, overallStart, overallEnd, counts, matched[j], matchEndAbs);
            }
        }
        else
        {
            var sparseNext = _sparseNext!;
            var fail = _fail;
            for (var i = 0; i < windowLength; i++)
            {
                var b = byteMap[buffer[i]];
                while (state != 0 && !sparseNext[state].ContainsKey(b))
                    state = fail[state];
                if (sparseNext[state].TryGetValue(b, out var next))
                    state = next;

                var matched = outputs[state];
                if (matched.Length == 0)
                    continue;
                var matchEndAbs = windowStart + i;
                for (var j = 0; j < matched.Length; j++)
                    AcceptMatch(buffer, windowLength, windowStart, ownedStart, ownedEnd, overallStart, overallEnd, counts, matched[j], matchEndAbs);
            }
        }
    }

    private void AcceptMatch(
        byte[] buffer,
        int windowLength,
        long windowStart,
        long ownedStart,
        long ownedEnd,
        long overallStart,
        long overallEnd,
        int[] counts,
        int id,
        long matchEndAbs)
    {
        var length = _patternLengths[id];
        var matchStartAbs = matchEndAbs - length + 1;
        if (matchStartAbs < ownedStart || matchStartAbs >= ownedEnd)
            return;
        if (matchStartAbs < overallStart || matchStartAbs + length > overallEnd)
            return;

        if (matchStartAbs > overallStart)
        {
            var leftIndex = (int)(matchStartAbs - 1 - windowStart);
            if (leftIndex < 0 || leftIndex >= windowLength)
                return;
            if (_tokenMap[buffer[leftIndex]] != 0)
                return;
        }

        var rightAbs = matchStartAbs + length;
        if (rightAbs < overallEnd)
        {
            var rightIndex = (int)(rightAbs - windowStart);
            if (rightIndex < 0 || rightIndex >= windowLength)
                return;
            if (_tokenMap[buffer[rightIndex]] != 0)
                return;
        }

        counts[id]++;
    }

    private Dictionary<string, int> ToResult(int[] matchCounts)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < matchCounts.Length; i++)
        {
            if (matchCounts[i] > 0)
                counts[_canonicalGuids[i]] = matchCounts[i];
        }
        return counts;
    }

    private static List<(long Start, long End)> BuildAllowedRanges(
        long start,
        long end,
        IReadOnlyList<FileByteRange>? skipRanges)
    {
        if (skipRanges == null || skipRanges.Count == 0)
            return new List<(long Start, long End)> { (start, end) };

        var clamped = new List<(long Start, long End)>();
        foreach (var range in skipRanges)
        {
            if (range.Length <= 0)
                continue;
            var s = Math.Max(start, range.Start);
            var e = Math.Min(end, range.End);
            if (e > s)
                clamped.Add((s, e));
        }

        if (clamped.Count == 0)
            return new List<(long Start, long End)> { (start, end) };

        clamped.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(long Start, long End)>();
        foreach (var range in clamped)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                var last = merged[^1];
                if (range.End > last.End)
                    merged[^1] = (last.Start, range.End);
            }
            else
            {
                merged.Add(range);
            }
        }

        var allowed = new List<(long Start, long End)>();
        var position = start;
        foreach (var skipped in merged)
        {
            if (skipped.Start > position)
                allowed.Add((position, Math.Min(skipped.Start, end)));
            position = Math.Max(position, skipped.End);
            if (position >= end)
                break;
        }
        if (position < end)
            allowed.Add((position, end));
        return allowed;
    }

    private static List<(long Start, long End)> BuildChunks(IReadOnlyList<(long Start, long End)> allowed, int chunkSize)
    {
        var chunks = new List<(long Start, long End)>();
        foreach (var (rangeStart, rangeEnd) in allowed)
        {
            var position = rangeStart;
            while (position < rangeEnd)
            {
                var next = Math.Min(rangeEnd, position + chunkSize);
                chunks.Add((position, next));
                position = next;
            }
        }
        return chunks;
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int count, long offset)
    {
        stream.Position = offset;
        var read = 0;
        while (read < count)
        {
            var n = stream.Read(buffer, read, count - read);
            if (n <= 0)
                throw new EndOfStreamException("Unexpected end of card data while scanning.");
            read += n;
        }
    }

    private static void ReadExactly(SafeFileHandle handle, byte[] buffer, int count, long offset)
    {
        var read = 0;
        while (read < count)
        {
            var n = RandomAccess.Read(handle, buffer.AsSpan(read, count - read), offset + read);
            if (n <= 0)
                throw new EndOfStreamException("Unexpected end of card data while scanning.");
            read += n;
        }
    }

    public string? GetOriginalGuid(string normalizedOrOriginal)
    {
        var key = normalizedOrOriginal.Trim().ToLowerInvariant();
        return _originalGuidByNormalized.TryGetValue(key, out var original) ? original : null;
    }
}
