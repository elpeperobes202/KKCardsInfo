namespace KKCardsInfo.Core.Cards;

internal static class BytePatternScanner
{
    public const int DefaultChunkSize = 4 * 1024 * 1024;

    public static List<long>[] FindAllMany(
        Stream stream,
        long start,
        long end,
        IReadOnlyList<byte[]> patterns,
        CancellationToken cancellationToken,
        int chunkSize = DefaultChunkSize)
    {
        var results = new List<long>[patterns.Count];
        for (var i = 0; i < results.Length; i++)
            results[i] = new List<long>();

        if (patterns.Count == 0 || end <= start)
            return results;

        var active = new List<(byte[] Pattern, int Index)>(patterns.Count);
        var maxPatternLength = 0;
        for (var i = 0; i < patterns.Count; i++)
        {
            var pattern = patterns[i];
            if (pattern.Length == 0)
                continue;
            active.Add((pattern, i));
            if (pattern.Length > maxPatternLength)
                maxPatternLength = pattern.Length;
        }

        if (active.Count == 0)
            return results;

        if (chunkSize < 1)
            throw new ArgumentOutOfRangeException(nameof(chunkSize));

        var window = new byte[chunkSize + maxPatternLength];
        var lastFound = new long[patterns.Count];
        Array.Fill(lastFound, start - 1);
        long position = start;
        var carry = 0;

        stream.Position = start;
        while (position < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(chunkSize, end - position);
            var read = stream.Read(window, carry, toRead);
            if (read <= 0)
                break;

            var total = carry + read;
            var windowStart = position - carry;
            var span = window.AsSpan(0, total);

            foreach (var (pattern, index) in active)
            {
                var offset = 0;
                while (offset <= span.Length - pattern.Length)
                {
                    var found = span.Slice(offset).IndexOf(pattern);
                    if (found < 0)
                        break;

                    var actual = offset + found;
                    var absolute = windowStart + actual;
                    if (absolute >= start && absolute < end && absolute > lastFound[index])
                    {
                        results[index].Add(absolute);
                        lastFound[index] = absolute;
                    }

                    offset = actual + 1;
                }
            }

            position += read;
            if (position >= end)
                break;

            var keep = Math.Min(maxPatternLength - 1, total);
            if (keep > 0)
                Buffer.BlockCopy(window, total - keep, window, 0, keep);
            carry = keep;
        }

        return results;
    }
}
