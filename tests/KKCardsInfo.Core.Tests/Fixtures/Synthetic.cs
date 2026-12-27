using System.Buffers.Binary;
using System.Text;

namespace KKCardsInfo.Core.Tests.Fixtures;

internal static class Synthetic
{
    public const string MarkerKk = "【KoiKatuChara】";
    public const string MarkerKkS = "【KoiKatuCharaS】";
    public const string MarkerKkSp = "【KoiKatuCharaSP】";
    public const string MarkerKks = "【KoiKatuCharaSun】";
    public const string UarId = "com.bepis.sideloader.universalautoresolver";
    public const string UarLegacyId = "EC.Core.Sideloader.UniversalAutoResolver";
    public const string MaterialEditorId = "com.deathweasel.bepinex.materialeditor";
    public const string UncensorSelectorId = "com.deathweasel.bepinex.uncensorselector";

    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public static byte[] PluginData(int version, params (object? Key, object? Value)[] data) =>
        Mp.Encode(Mp.Arr(version, Mp.Map(data)));

    public static byte[] ExtBlob(params (string Id, byte[] PluginData)[] plugins)
    {
        var entries = new List<(object? Key, object? Value)>();
        foreach (var plugin in plugins)
            entries.Add((plugin.Id, Mp.Raw(plugin.PluginData)));
        return Mp.Encode(Mp.Map(entries.ToArray()));
    }

    public static byte[] ResolveBlob(
        string guid,
        string? name = null,
        string? author = null,
        string? website = null,
        string? property = null,
        int slot = 0,
        int localSlot = 0,
        int? category = null,
        int? group = null,
        int? sceneDicKey = null,
        int? sceneObjectOrder = null)
    {
        var entries = new List<(object? Key, object? Value)>
        {
            ("ModID", guid),
            ("Slot", slot),
            ("LocalSlot", localSlot)
        };
        if (property != null) entries.Add(("Property", property));
        if (category != null) entries.Add(("CategoryNo", category));
        if (group != null) entries.Add(("Group", group));
        if (sceneDicKey != null) entries.Add(("SceneDicKey", sceneDicKey));
        if (sceneObjectOrder != null) entries.Add(("SceneObjectOrder", sceneObjectOrder));
        if (name != null) entries.Add(("Name", name));
        if (author != null) entries.Add(("Author", author));
        if (website != null) entries.Add(("Website", website));
        return Mp.Encode(Mp.Map(entries.ToArray()));
    }

    public static byte[] PatternBlob(string guid, string? name = null, string? author = null)
    {
        var patternInfo = new List<(object? Key, object? Value)>
        {
            ("GUID", guid),
            ("Slot", 1),
            ("LocalSlot", 1)
        };
        if (name != null) patternInfo.Add(("Name", name));
        if (author != null) patternInfo.Add(("Author", author));

        var blob = Mp.Map(
            ("SceneDicKey", 42),
            ("SceneObjectOrder", 3),
            ("ObjectPatternInfo", Mp.Map((0, Mp.Map(patternInfo.ToArray())))));
        return Mp.Encode(blob);
    }

    public static byte[] CharacterUarPluginData(params byte[][] resolveBlobs) =>
        PluginData(1, ("info", Mp.Arr(resolveBlobs.Select(b => (object?)b).ToArray())));

    public static byte[] MaterialEditorPluginData(string shaderName, byte[]? textureDictionary = null)
    {
        var shaderBlob = Mp.Encode(Mp.Arr(Mp.Map(
            ("ObjectType", 4),
            ("CoordinateIndex", 0),
            ("Slot", 0),
            ("MaterialName", "test_material"),
            ("ShaderName", shaderName),
            ("ShaderNameOriginal", "orig_shader"),
            ("RenderQueue", null),
            ("RenderQueueOriginal", null))));
        return PluginData(
            0,
            ("TextureDictionary", textureDictionary ?? Array.Empty<byte>()),
            ("MaterialShaderList", shaderBlob));
    }

    public static byte[] UncensorSelectorPluginData(
        string? bodyGuid = null,
        string? penisGuid = null,
        string? ballsGuid = null,
        string? legacyGuid = null)
    {
        var entries = new List<(object? Key, object? Value)>
        {
            ("DisplayPenis", false),
            ("DisplayBalls", false)
        };
        if (bodyGuid != null) entries.Add(("BodyGUID", bodyGuid));
        if (penisGuid != null) entries.Add(("PenisGUID", penisGuid));
        if (ballsGuid != null) entries.Add(("BallsGUID", ballsGuid));
        if (legacyGuid != null) entries.Add(("UncensorGUID", legacyGuid));
        return PluginData(2, entries.ToArray());
    }

    public static byte[] SceneUarPluginData(
        byte[][]? itemInfo = null,
        byte[][]? patternInfo = null,
        string? mapGuid = null,
        string? mapName = null,
        string? filterGuid = null,
        string? rampGuid = null,
        string? bgmGuid = null,
        string? bgmName = null)
    {
        var data = new List<(object? Key, object? Value)>();
        if (itemInfo is { Length: > 0 })
            data.Add(("itemInfo", Mp.Arr(itemInfo.Select(b => (object?)b).ToArray())));
        if (patternInfo is { Length: > 0 })
            data.Add(("patternInfo", Mp.Arr(patternInfo.Select(b => (object?)b).ToArray())));
        if (mapGuid != null)
        {
            data.Add(("mapInfoGUID", mapGuid));
            if (mapName != null) data.Add(("mapInfoName", mapName));
            data.Add(("mapInfoAuthor", "MapAuthor"));
            data.Add(("mapInfoWebsite", "https://example.test/map"));
        }
        if (filterGuid != null) data.Add(("filterInfoGUID", filterGuid));
        if (rampGuid != null) data.Add(("rampInfoGUID", rampGuid));
        if (bgmGuid != null)
        {
            data.Add(("bgmInfoGUID", bgmGuid));
            if (bgmName != null) data.Add(("bgmInfoName", bgmName));
        }
        return PluginData(1, data.ToArray());
    }

    public static byte[] BuildCharacterPayload(
        string marker = MarkerKk,
        string version = "0.0.0",
        string? name = "Test Character",
        byte[]? extBlob = null,
        bool includeKkExBlock = true,
        byte[]? legacyExtBlob = null,
        bool literalCompressParameter = false)
    {
        var parameterBlob = Mp.Encode(Mp.Map(("version", "0.0.5"), ("fullname", name), ("sex", 1)));
        if (literalCompressParameter)
            parameterBlob = CompressLz4Literals(parameterBlob);

        var blocks = new List<(string Name, string Version, byte[] Data)>
        {
            ("Custom", "0.0.0", Mp.Encode(Mp.Map(("version", "0.0.0")))),
            ("Coordinate", "0.0.0", Mp.Encode(Mp.Map(("version", "0.0.0")))),
            ("Parameter", "0.0.5", parameterBlob),
            ("Status", "0.0.0", Mp.Encode(Mp.Map(("version", "0.0.0"))))
        };
        if (extBlob != null && includeKkExBlock)
            blocks.Add(("KKEx", "3", extBlob));

        var payload = new MemoryStream();
        var infos = new List<object?>();
        long position = 0;
        foreach (var block in blocks)
        {
            infos.Add(Mp.Map(
                ("name", block.Name),
                ("version", block.Version),
                ("pos", (int)position),
                ("size", block.Data.Length)));
            payload.Write(block.Data, 0, block.Data.Length);
            position += block.Data.Length;
        }

        var indexBlob = Mp.Encode(Mp.Map(("lstInfo", Mp.Arr(infos.ToArray()))));
        using var header = new MemoryStream();
        WriteInt32(header, 100);
        Write7BitString(header, marker);
        Write7BitString(header, version);
        WriteInt32(header, Png.Length);
        header.Write(Png, 0, Png.Length);
        WriteInt32(header, indexBlob.Length);
        header.Write(indexBlob, 0, indexBlob.Length);
        WriteInt64(header, payload.Length);
        payload.Position = 0;
        payload.CopyTo(header);

        if (legacyExtBlob != null)
        {
            Write7BitString(header, "KKEx");
            WriteInt32(header, 2);
            WriteInt32(header, legacyExtBlob.Length);
            header.Write(legacyExtBlob, 0, legacyExtBlob.Length);
        }

        return header.ToArray();
    }

    public static byte[] BuildCharacterCard(
        string marker = MarkerKk,
        string? name = "Test Character",
        byte[]? extBlob = null,
        bool includeKkExBlock = true,
        byte[]? legacyExtBlob = null,
        bool literalCompressParameter = false)
    {
        return Concat(Png, BuildCharacterPayload(marker, "0.0.0", name, extBlob, includeKkExBlock, legacyExtBlob, literalCompressParameter));
    }

    private static byte[] CompressLz4Literals(byte[] raw)
    {
        var block = new List<byte>();
        if (raw.Length < 15)
        {
            block.Add((byte)(raw.Length << 4));
        }
        else
        {
            block.Add(0xF0);
            var remaining = raw.Length - 15;
            while (remaining >= 255)
            {
                block.Add(255);
                remaining -= 255;
            }
            block.Add((byte)remaining);
        }
        block.AddRange(raw);

        var result = new byte[4 + block.Count];
        BinaryPrimitives.WriteInt32LittleEndian(result, raw.Length);
        block.CopyTo(result, 4);
        return result;
    }

    public static byte[] BuildScenePayload(
        byte[]? extBlob = null,
        IReadOnlyList<byte[]>? embeddedCharacters = null,
        byte[]? extraBeforeTail = null,
        byte[]? extraAfterTail = null,
        string version = "1.1.2.1")
    {
        using var stream = new MemoryStream();
        Write7BitString(stream, version);
        WriteInt32(stream, embeddedCharacters?.Count ?? 0);
        if (extraBeforeTail != null)
            stream.Write(extraBeforeTail, 0, extraBeforeTail.Length);
        if (embeddedCharacters != null)
        {
            foreach (var character in embeddedCharacters)
                stream.Write(character, 0, character.Length);
        }

        Write7BitString(stream, "【KStudio】");
        if (extBlob != null)
        {
            Write7BitString(stream, "KKEx");
            WriteInt32(stream, 3);
            WriteInt32(stream, extBlob.Length);
            stream.Write(extBlob, 0, extBlob.Length);
        }

        if (extraAfterTail != null)
            stream.Write(extraAfterTail, 0, extraAfterTail.Length);

        return stream.ToArray();
    }

    public static byte[] BuildSceneCard(
        byte[]? extBlob = null,
        IReadOnlyList<byte[]>? embeddedCharacters = null,
        byte[]? extraBeforeTail = null,
        byte[]? extraAfterTail = null,
        string version = "1.1.2.1")
    {
        return Concat(Png, BuildScenePayload(extBlob, embeddedCharacters, extraBeforeTail, extraAfterTail, version));
    }

    public static byte[] Concat(params byte[][] chunks)
    {
        var length = chunks.Sum(c => c.Length);
        var result = new byte[length];
        var offset = 0;
        foreach (var chunk in chunks)
        {
            Buffer.BlockCopy(chunk, 0, result, offset, chunk.Length);
            offset += chunk.Length;
        }
        return result;
    }

    public static string WriteTempFile(byte[] bytes, string? fileName = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "KKCardsInfoTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName ?? "card.png");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static string CreateTempFolder()
    {
        var directory = Path.Combine(Path.GetTempPath(), "KKCardsInfoTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static void CleanupTempFile(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (directory != null && directory.Contains("KKCardsInfoTests", StringComparison.Ordinal))
                Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public static void CleanupTempFolder(string folder)
    {
        try
        {
            if (folder.Contains("KKCardsInfoTests", StringComparison.Ordinal))
                Directory.Delete(folder, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void WriteInt32(Stream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteInt64(Stream stream, long value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    public static void Write7BitString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var length = bytes.Length;
        do
        {
            var b = (byte)(length & 0x7F);
            length >>= 7;
            if (length > 0)
                b |= 0x80;
            stream.WriteByte(b);
        } while (length > 0);

        stream.Write(bytes, 0, bytes.Length);
    }
}
