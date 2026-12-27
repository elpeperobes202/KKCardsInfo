using KKCardsInfo.Core.Mods;

namespace KKCardsInfo.Core.ExtData;

public sealed class UncensorSelectorExtraction
{
    public bool HasPluginData { get; set; }
    public List<UncensorSelectorId> Ids { get; } = new();
    public List<string> LegacyGuids { get; } = new();
}

public static class UncensorSelectorData
{
    public const string PluginId = "com.deathweasel.bepinex.uncensorselector";

    public static IReadOnlySet<string> CapturedFields { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "BodyGUID",
        "PenisGUID",
        "BallsGUID",
        "UncensorGUID"
    };

    public static bool IsPlugin(string pluginId) =>
        string.Equals(pluginId, PluginId, StringComparison.OrdinalIgnoreCase);

    public static UncensorSelectorExtraction Extract(KkExParseResult ext)
    {
        var result = new UncensorSelectorExtraction();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLegacy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddId(UncensorSelectorCategory category, string? value)
        {
            var id = value?.Trim();
            if (string.IsNullOrEmpty(id))
                return;
            if (seenIds.Add($"{category}:{id}"))
                result.Ids.Add(new UncensorSelectorId(category, id));
        }

        foreach (var plugin in ext.Plugins.Values.Where(p => IsPlugin(p.Id)))
        {
            result.HasPluginData = true;
            AddId(UncensorSelectorCategory.Body, plugin.GetData("BodyGUID") as string);
            AddId(UncensorSelectorCategory.Penis, plugin.GetData("PenisGUID") as string);
            AddId(UncensorSelectorCategory.Balls, plugin.GetData("BallsGUID") as string);
            var legacy = (plugin.GetData("UncensorGUID") as string)?.Trim();
            if (!string.IsNullOrEmpty(legacy) && seenLegacy.Add(legacy))
                result.LegacyGuids.Add(legacy);
        }

        return result;
    }
}
