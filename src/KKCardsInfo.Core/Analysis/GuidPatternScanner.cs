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

    private sealed class Node
    {
        public Dictionary<byte, int> Next { get; } = new();
        public int Fail { get; set; }
        public List<int> Outputs { get; } = new();
    }

    private readonly List<Node> _nodes = new() { new Node() };
    private readonly Dictionary<int, string> _patternGuid = new();
    private readonly Dictionary<string, string> _originalGuidByNormalized = new(StringComparer.OrdinalIgnoreCase);

    public int PatternCount => _patternGuid.Count;

    public GuidPatternScanner(IEnumerable<string> guids)
    {
        var patternIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in guids)
        {
            var original = raw?.Trim();
            if (string.IsNullOrEmpty(original) || original.Length < MinimumGuidLength)
                continue;

            var normalized = original.ToLowerInvariant();
            if (_originalGuidByNormalized.ContainsKey(normalized))
                continue;

            var id = _patternGuid.Count;
            _originalGuidByNormalized[normalized] = original!;
            patternIds[normalized] = id;
            _patternGuid[id] = original!;

            var node = 0;
            foreach (var b in Encoding.UTF8.GetBytes(normalized))
            {
                if (!_nodes[node].Next.TryGetValue(b, out var next))
                {
                    next = _nodes.Count;
                    _nodes.Add(new Node());
                    _nodes[node].Next[b] = next;
                }
                node = next;
            }
            _nodes[node].Outputs.Add(id);
        }

        BuildFailLinks();
    }

    private void BuildFailLinks()
    {
        var queue = new Queue<int>();
        foreach (var child in _nodes[0].Next.Values)
        {
            _nodes[child].Fail = 0;
            queue.Enqueue(child);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var (b, child) in _nodes[current].Next)
            {
                var fail = _nodes[current].Fail;
                while (fail != 0 && !_nodes[fail].Next.TryGetValue(b, out _))
                    fail = _nodes[fail].Fail;

                if (_nodes[fail].Next.TryGetValue(b, out var target) && target != child)
                    _nodes[child].Fail = target;
                else
                    _nodes[child].Fail = 0;

                var failNode = _nodes[_nodes[child].Fail];
                if (failNode.Outputs.Count > 0)
                    _nodes[child].Outputs.AddRange(failNode.Outputs);

                queue.Enqueue(child);
            }
        }
    }

    /// <summary>
    /// Scans the byte range [start, end) and returns the canonical GUID strings that were found,
    /// with the number of occurrences for each.
    /// </summary>
    public Dictionary<string, int> Scan(Stream stream, long start, long end, CancellationToken cancellationToken = default, int chunkSize = 256 * 1024)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (_patternGuid.Count == 0 || end <= start)
            return counts;

        var buffer = new byte[chunkSize];
        stream.Position = start;
        long position = start;
        var state = 0;

        while (position < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(chunkSize, end - position);
            var read = stream.Read(buffer, 0, toRead);
            if (read <= 0)
                break;

            for (var i = 0; i < read; i++)
            {
                var b = buffer[i];
                if (b >= (byte)'A' && b <= (byte)'Z')
                    b = (byte)(b + 32);

                while (state != 0 && !_nodes[state].Next.ContainsKey(b))
                    state = _nodes[state].Fail;

                if (_nodes[state].Next.TryGetValue(b, out var next))
                    state = next;

                foreach (var patternId in _nodes[state].Outputs)
                {
                    var canonical = _patternGuid[patternId];
                    counts[canonical] = counts.TryGetValue(canonical, out var count) ? count + 1 : 1;
                }
            }

            position += read;
        }

        return counts;
    }

    public string? GetOriginalGuid(string normalizedOrOriginal)
    {
        var key = normalizedOrOriginal.Trim().ToLowerInvariant();
        return _originalGuidByNormalized.TryGetValue(key, out var original) ? original : null;
    }
}
