using System.Globalization;
using System.Text;
using KKCardsInfo.Core.Common;

namespace KKCardsInfo.Core.ExtData;

public sealed class PluginEntry
{
    public required string Id { get; init; }
    public int Version { get; init; }
    public Dictionary<string, object?> Data { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool DataValid { get; init; } = true;

    public object? GetData(string key) => Data.TryGetValue(key, out var value) ? value : null;
}

public sealed class KkExParseResult
{
    public Dictionary<string, PluginEntry> Plugins { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Warnings { get; } = new();
    public List<FileByteRange> ScanSkipRanges { get; } = new();
    public bool WasTruncated { get; internal set; }
    public bool RootMapRecognized { get; internal set; }
}

/// <summary>
/// Parses the KKEx extended save block shared by character cards, scene cards and embedded scene characters.
/// Top level: map plugin GUID -> PluginData [version, data map].
/// </summary>
public static class KkExParser
{
    public static KkExParseResult Parse(byte[] blob)
    {
        var result = new KkExParseResult();
        if (blob.Length == 0)
            return result;

        object? root;
        int consumed;
        try
        {
            root = MessagePackReader.ReadSingle(blob, out consumed);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result.Warnings.Add($"Extended save data is not valid MessagePack: {ex.Message}");
            return result;
        }

        if (root is not MpMap topMap)
        {
            result.Warnings.Add("Extended save data is not a MessagePack map.");
            return result;
        }

        foreach (var pair in topMap.Entries)
        {
            var id = pair.Key as string ?? Convert.ToString(pair.Key, CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var entry = ParsePlugin(id, pair.Value, result.Warnings);
            if (entry != null)
                result.Plugins[id] = entry;
        }

        return result;
    }

    private const long MinSkippedBinaryRange = 64 * 1024;

    public static KkExParseResult ParseStream(
        Stream stream,
        long offset,
        long declaredLength,
        long availableLength,
        bool allowTruncated,
        Func<string, bool>? needsFullData = null,
        Func<string, IReadOnlySet<string>?>? fieldsToCapture = null,
        CancellationToken cancellationToken = default)
    {
        var result = new KkExParseResult();
        if (declaredLength <= 0 || availableLength <= 0)
            return result;

        if (offset < 0 || offset > stream.Length)
        {
            result.Warnings.Add("Extended save data offset is outside the file.");
            return result;
        }

        var truncated = declaredLength > availableLength;
        var actualAvailable = Math.Min(Math.Min(declaredLength, availableLength), stream.Length - offset);
        if (actualAvailable < declaredLength)
            truncated = true;
        result.WasTruncated = truncated;

        if (actualAvailable <= 0)
        {
            result.Warnings.Add("Extended save data has no available bytes.");
            return result;
        }

        var reader = new MessagePackStreamReader(stream, offset, actualAvailable);
        try
        {
            var topToken = reader.ReadHeader();
            if (topToken.Kind != MpTokenKind.Map)
            {
                reader.SkipPayload(topToken);
                result.Warnings.Add("Extended save data is not a MessagePack map.");
                return result;
            }

            result.RootMapRecognized = true;
            for (var i = 0L; i < topToken.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var keyToken = reader.ReadHeader();
                if (keyToken.Kind != MpTokenKind.String)
                {
                    reader.SkipPayload(keyToken);
                    if (!(truncated && allowTruncated))
                        result.Warnings.Add($"Plugin key at extended-data entry {i} is not a string; remaining extended data could not be parsed.");
                    break;
                }
                if (keyToken.Count > int.MaxValue)
                    throw new MessagePackFormatException("Plugin key is too large.");
                var id = reader.ReadString((int)keyToken.Count);

                if (string.IsNullOrWhiteSpace(id))
                {
                    reader.SkipValue(0);
                    continue;
                }

                var parseData = needsFullData == null || needsFullData(id);
                var captureFields = parseData ? null : fieldsToCapture?.Invoke(id);
                var entry = ParsePluginStream(
                    reader,
                    id,
                    parseData,
                    captureFields,
                    result.Warnings,
                    parseData ? null : result.ScanSkipRanges,
                    offset,
                    cancellationToken);
                if (entry != null)
                    result.Plugins[id] = entry;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (truncated && allowTruncated)
                result.Warnings.Add($"Extended save data ended prematurely after {result.Plugins.Count} plugin(s): {ex.Message}");
            else
                result.Warnings.Add($"Extended save data is not valid MessagePack: {ex.Message}");
        }

        return result;
    }

    private static PluginEntry? ParsePluginStream(
        MessagePackStreamReader reader,
        string id,
        bool parseData,
        IReadOnlySet<string>? captureFields,
        List<string> warnings,
        List<FileByteRange>? skipRanges,
        long blockOffset,
        CancellationToken cancellationToken)
    {
        Action<long, long>? onBinary = null;
        if (!parseData && skipRanges != null)
        {
            onBinary = (relativeStart, length) =>
            {
                if (length >= MinSkippedBinaryRange)
                    skipRanges.Add(new FileByteRange(blockOffset + relativeStart, length));
            };
        }

        var version = 0;
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var token = reader.ReadHeader();

        if (token.Kind == MpTokenKind.Nil)
            return new PluginEntry { Id = id, Version = 0, Data = data };

        if (token.Kind == MpTokenKind.Array)
        {
            for (var i = 0L; i < token.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (i == 0)
                {
                    var value = reader.ReadValue(0);
                    if (TryToInt(value, out var parsedVersion))
                        version = parsedVersion;
                }
                else if (i == 1)
                {
                    if (parseData)
                    {
                        var value = reader.ReadValue(0);
                        data = NormalizeDataMap(value, warnings, id);
                    }
                    else if (captureFields is { Count: > 0 })
                    {
                        ReadSelectedDataMap(reader, id, captureFields, data, onBinary, cancellationToken);
                    }
                    else
                    {
                        reader.SkipValue(0, onBinary);
                    }
                }
                else
                {
                    reader.SkipValue(0, onBinary);
                }
            }

            return new PluginEntry { Id = id, Version = version, Data = data };
        }

        if (token.Kind == MpTokenKind.Map)
        {
            for (var i = 0L; i < token.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = reader.ReadValue(0);
                var keyName = key as string ?? Convert.ToString(key, CultureInfo.InvariantCulture);
                if (keyName == "0" || string.Equals(keyName, "version", StringComparison.OrdinalIgnoreCase))
                {
                    var value = reader.ReadValue(0);
                    if (TryToInt(value, out var parsedVersion))
                        version = parsedVersion;
                }
                else if (keyName == "1" || string.Equals(keyName, "data", StringComparison.OrdinalIgnoreCase))
                {
                    if (parseData)
                    {
                        var value = reader.ReadValue(0);
                        data = NormalizeDataMap(value, warnings, id);
                    }
                    else if (captureFields is { Count: > 0 })
                    {
                        ReadSelectedDataMap(reader, id, captureFields, data, onBinary, cancellationToken);
                    }
                    else
                    {
                        reader.SkipValue(0, onBinary);
                    }
                }
                else
                {
                    reader.SkipValue(0, onBinary);
                }
            }

            return new PluginEntry { Id = id, Version = version, Data = data };
        }

        if (!parseData && token.Kind == MpTokenKind.Bin && token.Count >= MinSkippedBinaryRange && skipRanges != null)
            skipRanges.Add(new FileByteRange(blockOffset + reader.Position, token.Count));
        reader.SkipPayload(token);
        warnings.Add($"Plugin '{id}' has an unexpected extended data payload.");
        return new PluginEntry { Id = id, Version = 0, DataValid = false };
    }

    private static void ReadSelectedDataMap(
        MessagePackStreamReader reader,
        string pluginId,
        IReadOnlySet<string> fields,
        Dictionary<string, object?> target,
        Action<long, long>? onBinary,
        CancellationToken cancellationToken)
    {
        var token = reader.ReadHeader();
        if (token.Kind == MpTokenKind.Nil)
            return;
        if (token.Kind != MpTokenKind.Map)
        {
            SkipTokenValue(reader, token, onBinary);
            return;
        }

        for (var i = 0L; i < token.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = reader.ReadValue(0);
            var keyName = key as string ?? Convert.ToString(key, CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(keyName) && fields.Contains(keyName))
            {
                var value = reader.ReadValue(0);
                target[keyName] = value;
            }
            else
            {
                reader.SkipValue(0, onBinary);
            }
        }
    }

    private static void SkipTokenValue(MessagePackStreamReader reader, MpToken token, Action<long, long>? onBinary)
    {
        switch (token.Kind)
        {
            case MpTokenKind.String:
            case MpTokenKind.Bin:
                if (token.Kind == MpTokenKind.Bin)
                {
                    var start = reader.Position;
                    reader.Skip(token.Count);
                    onBinary?.Invoke(start, token.Count);
                }
                else
                {
                    reader.Skip(token.Count);
                }
                break;
            case MpTokenKind.Ext:
                reader.Skip(1 + token.Count);
                break;
            case MpTokenKind.Array:
                for (var i = 0L; i < token.Count; i++)
                    reader.SkipValue(0, onBinary);
                break;
            case MpTokenKind.Map:
                for (var i = 0L; i < token.Count; i++)
                {
                    reader.SkipValue(0, onBinary);
                    reader.SkipValue(0, onBinary);
                }
                break;
        }
    }

    private static PluginEntry? ParsePlugin(string id, object? value, List<string> warnings)
    {
        try
        {
            int version = 0;
            Dictionary<string, object?> data = new(StringComparer.OrdinalIgnoreCase);

            if (value is List<object?> list)
            {
                if (list.Count > 0 && TryToInt(list[0], out var parsedVersion))
                    version = parsedVersion;
                if (list.Count > 1)
                    data = NormalizeDataMap(list[1], warnings, id);
            }
            else if (value is MpMap map)
            {
                object? rawVersion = null;
                object? rawData = null;
                if (map.TryGet(0, out var v))
                    rawVersion = v;
                if (map.TryGet(1, out var d))
                    rawData = d;
                if (rawVersion == null && map.TryGet("version", out var v2))
                    rawVersion = v2;
                if (rawData == null && map.TryGet("data", out var d2))
                    rawData = d2;
                if (rawVersion != null && TryToInt(rawVersion, out var parsedVersion))
                    version = parsedVersion;
                if (rawData != null)
                    data = NormalizeDataMap(rawData, warnings, id);
            }
            else if (value == null)
            {
                // Empty plugin data is legal in some legacy cards.
            }
            else
            {
                warnings.Add($"Plugin '{id}' has an unexpected extended data payload.");
                return new PluginEntry { Id = id, Version = 0, DataValid = false };
            }

            return new PluginEntry { Id = id, Version = version, Data = data };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            warnings.Add($"Could not read extended data for plugin '{id}': {ex.Message}");
            return new PluginEntry { Id = id, DataValid = false };
        }
    }

    private static Dictionary<string, object?> NormalizeDataMap(object? value, List<string> warnings, string pluginId)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (value is not MpMap map)
        {
            if (value != null)
                warnings.Add($"Plugin '{pluginId}' data is not a map.");
            return result;
        }

        foreach (var pair in map.Entries)
        {
            var key = pair.Key as string ?? Convert.ToString(pair.Key, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(key))
                continue;
            result[key] = pair.Value;
        }

        return result;
    }

    internal static bool TryToInt(object? value, out int result)
    {
        switch (value)
        {
            case long l when l >= int.MinValue && l <= int.MaxValue:
                result = (int)l;
                return true;
            case int i:
                result = i;
                return true;
            case short s:
                result = s;
                return true;
            case byte b:
                result = b;
                return true;
            case ulong ul when ul <= int.MaxValue:
                result = (int)ul;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}
