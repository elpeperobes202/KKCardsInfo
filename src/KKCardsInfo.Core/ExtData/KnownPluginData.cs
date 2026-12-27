namespace KKCardsInfo.Core.ExtData;

public static class KnownPluginData
{
    public static IReadOnlySet<string>? GetFieldsToCapture(string pluginId)
    {
        if (MaterialEditorData.IsPlugin(pluginId))
            return MaterialEditorData.CapturedFields;
        if (UncensorSelectorData.IsPlugin(pluginId))
            return UncensorSelectorData.CapturedFields;
        return null;
    }
}
