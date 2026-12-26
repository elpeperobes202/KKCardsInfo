namespace KKCardsInfo.Core.Cards;

internal static class BytePatternScanner
{
    public static List<long> FindAll(Stream stream, long start, long end, IReadOnlyList<byte[]> patterns, CancellationToken cancellationToken, int chunkSize = 1024 * 1024)
    {
        var found = new HashSet<long>();
        if (patterns.Count == 0 || end <= start)
            return new List<long>();

        var maxPatternLength = patterns.Max(p => p.Length);
        if (maxPatternLength == 0)
            return new List<long>();

        var window = new byte[chunkSize + maxPatternLength];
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

            for (var i = 0; i < total; i++)
            {
                foreach (var pattern in patterns)
                {
                    if (i + pattern.Length > total)
                        continue;
                    if (window.AsSpan(i, pattern.Length).SequenceEqual(pattern))
                    {
                        var absolute = windowStart + i;
                        if (absolute >= start && absolute < end)
                            found.Add(absolute);
                    }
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

        var results = found.ToList();
        results.Sort();
        return results;
    }
}
