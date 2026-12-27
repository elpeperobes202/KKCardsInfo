namespace KKCardsInfo.Core.ExtData;

public static class MaterialEditorData
{
    public const string PluginId = "com.deathweasel.bepinex.materialeditor";

    public static IReadOnlySet<string> CapturedFields { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MaterialShaderList" };

    public static bool IsPlugin(string pluginId) =>
        string.Equals(pluginId, PluginId, StringComparison.OrdinalIgnoreCase);

    public static List<string> ExtractShaderNames(KkExParseResult ext, List<string> warnings)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var plugin in ext.Plugins.Values.Where(p => IsPlugin(p.Id)))
        {
            var raw = plugin.GetData("MaterialShaderList");
            byte[]? bytes = raw switch
            {
                byte[] b => b,
                string s => System.Text.Encoding.UTF8.GetBytes(s),
                _ => null
            };
            if (bytes == null || bytes.Length == 0)
                continue;

            try
            {
                var root = MessagePackReader.ReadSingle(bytes, out _);
                if (root is not List<object?> entries)
                {
                    warnings.Add("Material Editor shader list is not a MessagePack list.");
                    continue;
                }

                foreach (var entry in entries)
                {
                    if (entry is not MpMap map)
                        continue;
                    var shaderName = map.GetString("ShaderName")?.Trim();
                    if (!string.IsNullOrEmpty(shaderName) && seen.Add(shaderName))
                        result.Add(shaderName);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                warnings.Add($"Could not read Material Editor shader list: {ex.Message}");
            }
        }

        return result;
    }
}
