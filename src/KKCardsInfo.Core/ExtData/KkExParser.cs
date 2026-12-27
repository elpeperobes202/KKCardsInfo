using System.Globalization;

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
