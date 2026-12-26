using System.Globalization;
using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.ExtData;

namespace KKCardsInfo.Core.Studio;

public sealed class ExtractedReferences
{
    public List<ModReference> References { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Extracts UniversalAutoResolver (Sideloader) references from parsed KKEx data.
/// Character data stores its markers in the "info" list; Studio scenes use
/// "itemInfo", "patternInfo" and the map/filter/ramp/bgm "InfoGUID" keys.
/// </summary>
public static class UniversalAutoResolverData
{
    public const string ExtId = "com.bepis.sideloader.universalautoresolver";
    public const string LegacyExtId = "EC.Core.Sideloader.UniversalAutoResolver";

    public static bool IsUarId(string id) =>
        string.Equals(id, ExtId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, LegacyExtId, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<PluginInfo> GetOtherPlugins(KkExParseResult ext) =>
        ext.Plugins.Values
            .Where(p => !IsUarId(p.Id))
            .Select(p => new PluginInfo(p.Id, p.Version));

    public static ExtractedReferences ExtractCharacter(KkExParseResult ext, string origin)
    {
        var result = new ExtractedReferences();
        foreach (var plugin in ext.Plugins.Values.Where(p => IsUarId(p.Id)))
        {
            if (!plugin.DataValid)
            {
                result.Warnings.Add($"Sideloader data from '{plugin.Id}' ({origin}) is invalid.");
                continue;
            }

            if (plugin.GetData("info") is { } info)
                ExtractResolveInfoList(info, ReferenceSource.CharacterCard, origin, result, "info", useStudioKeys: false);
        }

        return result;
    }

    public static ExtractedReferences ExtractScene(KkExParseResult ext)
    {
        var result = new ExtractedReferences();
        foreach (var plugin in ext.Plugins.Values.Where(p => IsUarId(p.Id)))
        {
            if (!plugin.DataValid)
            {
                result.Warnings.Add($"Sideloader scene data from '{plugin.Id}' is invalid.");
                continue;
            }

            if (plugin.GetData("itemInfo") is { } itemInfo)
                ExtractResolveInfoList(itemInfo, ReferenceSource.SceneItem, "Scene item", result, "itemInfo", useStudioKeys: true);

            if (plugin.GetData("patternInfo") is { } patternInfo)
                ExtractPatternInfo(patternInfo, result);

            if (plugin.GetData("info") is { } legacyInfo)
                ExtractResolveInfoList(legacyInfo, ReferenceSource.SceneItem, "Scene item", result, "info", useStudioKeys: false);

            ExtractSceneObjectInfo(plugin, "map", "Map", ReferenceSource.SceneMap, result);
            ExtractSceneObjectInfo(plugin, "filter", "Filter", ReferenceSource.SceneFilter, result);
            ExtractSceneObjectInfo(plugin, "ramp", "Ramp", ReferenceSource.SceneRamp, result);
            ExtractSceneObjectInfo(plugin, "bgm", "BGM", ReferenceSource.SceneBgm, result);
        }

        return result;
    }

    private static void ExtractSceneObjectInfo(PluginEntry plugin, string prefix, string label, ReferenceSource source, ExtractedReferences result)
    {
        var guid = (plugin.GetData(prefix + "InfoGUID") as string)?.Trim();
        if (string.IsNullOrEmpty(guid))
            return;

        result.References.Add(new ModReference(
            guid,
            StoredName: TrimmedString(plugin.GetData(prefix + "InfoName") as string),
            StoredAuthor: TrimmedString(plugin.GetData(prefix + "InfoAuthor") as string),
            StoredWebsite: TrimmedString(plugin.GetData(prefix + "InfoWebsite") as string),
            Source: source,
            Context: label));
    }

    private static void ExtractResolveInfoList(object? rawList, ReferenceSource source, string context, ExtractedReferences result, string keyName, bool useStudioKeys)
    {
        if (rawList is not List<object?> items)
        {
            result.Warnings.Add($"Sideloader '{keyName}' data is not a list.");
            return;
        }

        foreach (var item in items)
        {
            try
            {
                MpMap? map = item switch
                {
                    byte[] bytes => ReadMap(bytes, out _),
                    MpMap m => m,
                    _ => null
                };

                if (map == null)
                {
                    result.Warnings.Add($"Could not parse an entry in Sideloader '{keyName}' data.");
                    continue;
                }

                var guid = ExtractGuid(map);
                if (string.IsNullOrEmpty(guid))
                    continue;

                result.References.Add(new ModReference(
                    guid,
                    StoredName: TrimmedString(GetString(map, "Name")),
                    StoredAuthor: TrimmedString(GetString(map, "Author")),
                    StoredWebsite: TrimmedString(GetString(map, "Website")),
                    Source: source,
                    Context: context,
                    Property: useStudioKeys ? null : TrimmedString(GetString(map, "Property")),
                    Slot: GetInt(map, "Slot"),
                    LocalSlot: GetInt(map, "LocalSlot"),
                    Category: GetInt(map, "CategoryNo") ?? GetInt(map, "Category")));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result.Warnings.Add($"Could not parse an entry in Sideloader '{keyName}' data: {ex.Message}");
            }
        }
    }

    private static void ExtractPatternInfo(object? rawList, ExtractedReferences result)
    {
        if (rawList is not List<object?> items)
        {
            result.Warnings.Add("Sideloader 'patternInfo' data is not a list.");
            return;
        }

        foreach (var item in items)
        {
            try
            {
                MpMap? map = item switch
                {
                    byte[] bytes => ReadMap(bytes, out _),
                    MpMap m => m,
                    _ => null
                };
                if (map == null)
                {
                    result.Warnings.Add("Could not parse an entry in Sideloader 'patternInfo' data.");
                    continue;
                }

                CollectPatternEntries(map, map, result);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result.Warnings.Add($"Could not parse an entry in Sideloader 'patternInfo' data: {ex.Message}");
            }
        }
    }

    private static void CollectPatternEntries(MpMap root, MpMap current, ExtractedReferences result)
    {
        var guid = ExtractGuid(current);
        if (!string.IsNullOrEmpty(guid))
        {
            result.References.Add(new ModReference(
                guid,
                StoredName: TrimmedString(GetString(current, "Name")),
                StoredAuthor: TrimmedString(GetString(current, "Author")),
                StoredWebsite: TrimmedString(GetString(current, "Website")),
                Source: ReferenceSource.ScenePattern,
                Context: "Pattern",
                Slot: GetInt(current, "Slot"),
                LocalSlot: GetInt(current, "LocalSlot")));
            return;
        }

        foreach (var pair in current.Entries)
        {
            if (ReferenceEquals(current, root) && pair.Key is string key &&
                string.Equals(key, "SceneDicKey", StringComparison.OrdinalIgnoreCase))
                continue;

            switch (pair.Value)
            {
                case MpMap nested:
                    CollectPatternEntries(root, nested, result);
                    break;
                case List<object?> list:
                    foreach (var element in list)
                        if (element is MpMap nestedMap)
                            CollectPatternEntries(root, nestedMap, result);
                    break;
            }
        }
    }

    private static MpMap? ReadMap(byte[] bytes, out int consumed)
    {
        var value = MessagePackReader.ReadSingle(bytes, out consumed);
        return value as MpMap;
    }

    private static string? ExtractGuid(MpMap map)
    {
        var guid = GetString(map, "ModID") ?? GetString(map, "GUID");
        return string.IsNullOrWhiteSpace(guid) ? null : guid.Trim();
    }

    private static string? GetString(MpMap map, string key) => map.Get(key) as string;

    private static string? TrimmedString(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static int? GetInt(MpMap map, string key)
    {
        if (!map.TryGet(key, out var raw) || raw == null)
            return null;
        if (raw is long l && l >= int.MinValue && l <= int.MaxValue)
            return (int)l;
        if (raw is ulong ul && ul <= int.MaxValue)
            return (int)ul;
        if (raw is int i)
            return i;
        if (raw is short s)
            return s;
        if (raw is byte b)
            return b;
        if (raw is string text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }
}
