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
        _byteMap = new byte[256];
        for (var i = 0; i < 256; i++)
            _byteMap[i] = i >= 'A' && i <= 'Z' ? (byte)(i + 32) : (byte)i;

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
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            stream.Position = start;
            long position = start;
            var state = 0;
            var byteMap = _byteMap;
            var outputs = _outputs;
            var fail = _fail;

            while (position < end)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var toRead = (int)Math.Min(chunkSize, end - position);
                var read = stream.Read(buffer, 0, toRead);
                if (read <= 0)
                    break;

                if (_useDense)
                {
                    var transitions = _transitions!;
                    for (var i = 0; i < read; i++)
                    {
                        state = transitions[(state << 8) + byteMap[buffer[i]]];
                        var matched = outputs[state];
                        for (var j = 0; j < matched.Length; j++)
                            matchCounts[matched[j]]++;
                    }
                }
                else
                {
                    var sparseNext = _sparseNext!;
                    for (var i = 0; i < read; i++)
                    {
                        var b = byteMap[buffer[i]];
                        while (state != 0 && !sparseNext[state].ContainsKey(b))
                            state = fail[state];
                        if (sparseNext[state].TryGetValue(b, out var next))
                            state = next;

                        var matched = outputs[state];
                        for (var j = 0; j < matched.Length; j++)
                            matchCounts[matched[j]]++;
                    }
                }

                position += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        for (var i = 0; i < matchCounts.Length; i++)
        {
            if (matchCounts[i] > 0)
                counts[_canonicalGuids[i]] = matchCounts[i];
        }

        return counts;
    }

    public string? GetOriginalGuid(string normalizedOrOriginal)
    {
        var key = normalizedOrOriginal.Trim().ToLowerInvariant();
        return _originalGuidByNormalized.TryGetValue(key, out var original) ? original : null;
    }
}
