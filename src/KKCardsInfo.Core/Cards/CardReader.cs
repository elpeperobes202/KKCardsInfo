using System.Buffers.Binary;
using System.Text;
using KKCardsInfo.Core.Common;
using KKCardsInfo.Core.ExtData;
using KKCardsInfo.Core.Mods;
using KKCardsInfo.Core.Studio;

namespace KKCardsInfo.Core.Cards;

internal sealed class CardFormatException : Exception
{
    public CardFormatException(string message) : base(message)
    {
    }
}

internal sealed record BlockEntry(string Name, string Version, long Position, long Size);

internal sealed class CharacterPayload
{
    public required string Marker { get; init; }
    public required CardGame Game { get; init; }
    public required string FormatVersion { get; init; }
    public string? Name { get; init; }
    public long EndPosition { get; init; }
    public KkExParseResult Ext { get; init; } = new();
    public List<ModReference> References { get; init; } = new();
    public List<PluginInfo> OtherPlugins { get; init; } = new();
    public List<FileByteRange> ScanSkipRanges { get; init; } = new();
    public List<string> MaterialEditorShaderNames { get; init; } = new();
    public List<UncensorSelectorId> UncensorSelectorIds { get; init; } = new();
    public List<string> LegacyUncensorGuids { get; init; } = new();
    public bool HasUncensorSelectorData { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public static class CardReader
{
    private const int MaxBlockIndexBytes = 64 * 1024 * 1024;
    private const int MaxParameterBlockBytes = 16 * 1024 * 1024;
    private const int MaxParameterBytes = 16 * 1024 * 1024;
    private const long MaxPreviewBytes = 64L * 1024 * 1024;

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] KStudioMarkerBytes = Encoding.UTF8.GetBytes("【KStudio】");
    private static readonly byte[] CharacterMarkerKk = Encoding.UTF8.GetBytes("【KoiKatuChara】");
    private static readonly byte[] CharacterMarkerKkS = Encoding.UTF8.GetBytes("【KoiKatuCharaS】");
    private static readonly byte[] CharacterMarkerKkSp = Encoding.UTF8.GetBytes("【KoiKatuCharaSP】");
    private static readonly byte[] CharacterMarkerKks = Encoding.UTF8.GetBytes("【KoiKatuCharaSun】");
    private static readonly byte[][] CharacterMarkers =
    {
        CharacterMarkerKk,
        CharacterMarkerKkS,
        CharacterMarkerKkSp,
        CharacterMarkerKks
    };
    private static readonly byte[][] SceneMarkerPatterns =
    {
        KStudioMarkerBytes,
        CharacterMarkerKk,
        CharacterMarkerKkS,
        CharacterMarkerKkSp,
        CharacterMarkerKks
    };

    public static bool IsSupportedCardExtension(string path) =>
        string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase);

    public static CardReadOutcome ReadFile(
        string path,
        CancellationToken cancellationToken = default,
        int scanChunkBytes = 4 * 1024 * 1024)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (scanChunkBytes < 1024)
                throw new ArgumentOutOfRangeException(nameof(scanChunkBytes));
            var info = new FileInfo(path);
            if (!info.Exists)
                return Failure(path, "File not found.");

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.RandomAccess);
            var fileLength = stream.Length;
            if (fileLength < 16)
                return Failure(path, "File is too small to be a card.");

            var png = ReadPng(stream, fileLength);
            if (png == null)
                return Failure(path, "Not a PNG file.");

            cancellationToken.ThrowIfCancellationRequested();
            var payloadStart = png.PayloadOffset;
            if (payloadStart >= fileLength)
                return Failure(path, "PNG contains no card data.");

            if (TryPeekMarker(stream, payloadStart, fileLength, out var peekMarker) && peekMarker != null &&
                peekMarker.StartsWith("【KoiKatu", StringComparison.Ordinal))
            {
                if (peekMarker.Contains("Coordinate", StringComparison.OrdinalIgnoreCase))
                    return Failure(path, "Coordinate cards are not supported.");
                if (!peekMarker.Contains("KoiKatuChara", StringComparison.Ordinal))
                    return Failure(path, $"Unsupported card type '{peekMarker}'.");

                var card = ReadCharacterCard(stream, path, info, png, fileLength, cancellationToken);
                return new CardReadOutcome { FilePath = path, Card = card };
            }

            var sceneCard = ReadSceneCard(stream, path, info, png, fileLength, scanChunkBytes, cancellationToken);
            return new CardReadOutcome { FilePath = path, Card = sceneCard };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return Failure(path, ex.Message);
        }
    }

    private static CardReadOutcome Failure(string path, string error) =>
        new() { FilePath = path, Errors = new[] { error } };

    private sealed record PngInfo(long PayloadOffset, byte[]? Prefix, List<string> Warnings);

    private static PngInfo? ReadPng(FileStream stream, long fileLength)
    {
        stream.Position = 0;
        Span<byte> signature = stackalloc byte[8];
        stream.ReadExactly(signature);
        if (!signature.SequenceEqual(PngSignature))
            return null;

        long position = 8;
        var warnings = new List<string>();
        var chunkCount = 0;
        Span<byte> header = stackalloc byte[8];

        while (position + 12 <= fileLength)
        {
            if (++chunkCount > 100_000)
                throw new CardFormatException("PNG has too many chunks.");

            stream.Position = position;
            stream.ReadExactly(header);
            var length = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(0, 4));
            if (length > int.MaxValue)
                throw new CardFormatException("PNG chunk is too large.");
            var next = position + 8 + length + 4;
            if (next > fileLength)
                throw new CardFormatException("PNG chunk extends past the end of the file.");

            var isIend = header[4] == (byte)'I' && header[5] == (byte)'E' && header[6] == (byte)'N' && header[7] == (byte)'D';
            position = next;
            if (isIend)
            {
                byte[]? prefix = null;
                if (position <= MaxPreviewBytes)
                {
                    prefix = new byte[position];
                    stream.Position = 0;
                    stream.ReadExactly(prefix);
                }
                else
                {
                    warnings.Add("Preview image is too large to load.");
                }

                return new PngInfo(position, prefix, warnings);
            }
        }

        throw new CardFormatException("PNG has no IEND chunk.");
    }

    private static bool TryPeekMarker(FileStream stream, long payloadOffset, long fileLength, out string? marker)
    {
        marker = null;
        if (payloadOffset + 5 > fileLength)
            return false;

        stream.Position = payloadOffset;
        Span<byte> ignored = stackalloc byte[4];
        stream.ReadExactly(ignored);
        if (!TryRead7BitString(stream, 64, out var bytes))
            return false;

        marker = Encoding.UTF8.GetString(bytes);
        return marker.Length > 0;
    }

    private static CardInfo ReadCharacterCard(FileStream stream, string path, FileInfo info, PngInfo png, long fileLength, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = ParseCharacterPayload(stream, png.PayloadOffset, fileLength, embedded: false, origin: "Character card", extractName: true, allowLegacyTrailing: true);

        var warnings = new List<string>(png.Warnings);
        warnings.AddRange(payload.Warnings);

        return new CardInfo
        {
            FilePath = path,
            FileName = info.Name,
            Type = CardType.Character,
            Game = payload.Game,
            CardName = payload.Name,
            PreviewPng = png.Prefix,
            FileSizeBytes = fileLength,
            LastWriteTimeUtc = info.LastWriteTimeUtc,
            PayloadOffset = png.PayloadOffset,
            EmbeddedCharacterCount = 0,
            References = payload.References,
            OtherPlugins = payload.OtherPlugins,
            HeuristicSkipRanges = payload.ScanSkipRanges,
            MaterialEditorShaderNames = payload.MaterialEditorShaderNames,
            UncensorSelectorIds = payload.UncensorSelectorIds,
            LegacyUncensorGuids = payload.LegacyUncensorGuids,
            HasUncensorSelectorData = payload.HasUncensorSelectorData,
            FormatVersion = payload.FormatVersion,
            Warnings = warnings
        };
    }

    private static CardInfo ReadSceneCard(FileStream stream, string path, FileInfo info, PngInfo png, long fileLength, int scanChunkBytes, CancellationToken cancellationToken)
    {
        stream.Position = png.PayloadOffset;
        if (!TryRead7BitString(stream, 64, out var versionBytes))
            throw new CardFormatException("Not a recognized Koikatsu character or scene card.");

        var version = Encoding.UTF8.GetString(versionBytes);
        if (!IsSceneVersion(version))
            throw new CardFormatException("Not a recognized Koikatsu character or scene card.");

        var warnings = new List<string>(png.Warnings);

        var markerPositions = BytePatternScanner.FindAllMany(
            stream,
            png.PayloadOffset,
            fileLength,
            SceneMarkerPatterns,
            cancellationToken,
            chunkSize: scanChunkBytes);
        var tailPositions = markerPositions[0];
        var prefixedTails = tailPositions.Where(p => p > png.PayloadOffset && ReadByteAt(stream, p - 1) == KStudioMarkerBytes.Length).ToList();
        var tailCandidates = prefixedTails.Count > 0 ? prefixedTails : tailPositions;
        tailCandidates.Sort();

        long tailMarkerStart = -1;
        KkExParseResult? sceneExt = null;
        string? lastTailFailure = null;

        for (var i = tailCandidates.Count - 1; i >= 0; i--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var markerStart = tailCandidates[i];
            var trailingStart = markerStart + KStudioMarkerBytes.Length;
            if (TryParseSceneTrailing(stream, trailingStart, fileLength, cancellationToken, out var ext, out var trailingWarning, out var failureReason))
            {
                tailMarkerStart = markerStart;
                sceneExt = ext;
                if (trailingWarning != null)
                    warnings.Add(trailingWarning);
                break;
            }
            lastTailFailure = failureReason;
        }

        if (tailMarkerStart < 0)
        {
            if (tailCandidates.Count == 0)
                throw new CardFormatException("Not a recognized Koikatsu character or scene card.");

            tailMarkerStart = tailCandidates[^1];
            var suffix = string.IsNullOrWhiteSpace(lastTailFailure) ? string.Empty : $" ({lastTailFailure})";
            warnings.Add($"Scene extended data after 【KStudio】 could not be parsed{suffix}; mod references from it are unavailable.");
        }

        var references = new List<ModReference>();
        var otherPlugins = new List<PluginInfo>();
        var scanSkipRanges = new List<FileByteRange>();
        var shaderNames = new List<string>();
        var shaderSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uncensorIds = new List<UncensorSelectorId>();
        var uncensorSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var legacyUncensorGuids = new List<string>();
        var legacyUncensorSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasUncensorSelectorData = false;

        void AddShaderNames(IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                var trimmed = name.Trim();
                if (trimmed.Length > 0 && shaderSeen.Add(trimmed))
                    shaderNames.Add(trimmed);
            }
        }

        void AddUncensorIds(IEnumerable<UncensorSelectorId> ids)
        {
            foreach (var id in ids)
            {
                if (uncensorSeen.Add($"{id.Category}:{id.Id}"))
                    uncensorIds.Add(id);
            }
        }

        void AddLegacyUncensorGuids(IEnumerable<string> guids)
        {
            foreach (var guid in guids)
            {
                var trimmed = guid.Trim();
                if (trimmed.Length > 0 && legacyUncensorSeen.Add(trimmed))
                    legacyUncensorGuids.Add(trimmed);
            }
        }

        if (sceneExt != null)
        {
            scanSkipRanges.AddRange(sceneExt.ScanSkipRanges);
            warnings.AddRange(sceneExt.Warnings);
            var sceneRefs = UniversalAutoResolverData.ExtractScene(sceneExt);
            references.AddRange(sceneRefs.References);
            warnings.AddRange(sceneRefs.Warnings);
            otherPlugins.AddRange(UniversalAutoResolverData.GetOtherPlugins(sceneExt));
            AddShaderNames(MaterialEditorData.ExtractShaderNames(sceneExt, warnings));
            var sceneUncensor = UncensorSelectorData.Extract(sceneExt);
            hasUncensorSelectorData |= sceneUncensor.HasPluginData;
            AddUncensorIds(sceneUncensor.Ids);
            AddLegacyUncensorGuids(sceneUncensor.LegacyGuids);
        }

        var embeddedCharacters = 0;
        var hasKksCharacter = false;
        var hasKkCharacter = false;

        var characterCandidates = new List<(long Position, int MarkerLength)>();
        for (var markerIndex = 0; markerIndex < CharacterMarkers.Length; markerIndex++)
        {
            var marker = CharacterMarkers[markerIndex];
            var positions = markerPositions[markerIndex + 1];
            foreach (var position in positions)
            {
                if (position < tailMarkerStart)
                    characterCandidates.Add((position, marker.Length));
            }
        }
        characterCandidates.Sort((a, b) => a.Position.CompareTo(b.Position));

        long lastCandidate = -1;
        foreach (var candidate in characterCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var markerStart = candidate.Position;
            if (markerStart == lastCandidate)
                continue;
            lastCandidate = markerStart;

            var charStart = markerStart - 5;
            if (charStart < png.PayloadOffset)
                continue;
            if (ReadByteAt(stream, markerStart - 1) != candidate.MarkerLength)
                continue;

            try
            {
                var number = embeddedCharacters + 1;
                var charPayload = ParseCharacterPayload(stream, charStart, fileLength, embedded: true, origin: $"Embedded character {number}", extractName: false, allowLegacyTrailing: false);
                if (charPayload.EndPosition > tailMarkerStart)
                {
                    warnings.Add($"Embedded character #{number} extends past the scene data and was ignored.");
                    continue;
                }

                embeddedCharacters = number;
                if (charPayload.Game == CardGame.KoikatsuSunshine)
                    hasKksCharacter = true;
                else if (charPayload.Game == CardGame.Koikatsu)
                    hasKkCharacter = true;

                references.AddRange(charPayload.References);
                warnings.AddRange(charPayload.Warnings.Select(w => $"Embedded character #{number}: {w}"));
                otherPlugins.AddRange(charPayload.OtherPlugins);
                scanSkipRanges.AddRange(charPayload.ScanSkipRanges);
                AddShaderNames(charPayload.MaterialEditorShaderNames);
                AddUncensorIds(charPayload.UncensorSelectorIds);
                AddLegacyUncensorGuids(charPayload.LegacyUncensorGuids);
                hasUncensorSelectorData |= charPayload.HasUncensorSelectorData;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                warnings.Add($"Possible embedded character data at offset {charStart} could not be parsed: {ex.Message}");
            }
        }

        var game = hasKksCharacter ? CardGame.KoikatsuSunshine : hasKkCharacter ? CardGame.Koikatsu : CardGame.Unknown;
        var distinctPlugins = otherPlugins
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(p => p.Version).First())
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CardInfo
        {
            FilePath = path,
            FileName = info.Name,
            Type = CardType.Scene,
            Game = game,
            CardName = null,
            PreviewPng = png.Prefix,
            FileSizeBytes = fileLength,
            LastWriteTimeUtc = info.LastWriteTimeUtc,
            PayloadOffset = png.PayloadOffset,
            EmbeddedCharacterCount = embeddedCharacters,
            References = references,
            OtherPlugins = distinctPlugins,
            HeuristicSkipRanges = scanSkipRanges,
            MaterialEditorShaderNames = shaderNames,
            UncensorSelectorIds = uncensorIds,
            LegacyUncensorGuids = legacyUncensorGuids,
            HasUncensorSelectorData = hasUncensorSelectorData,
            FormatVersion = version,
            Warnings = warnings
        };
    }

    private static bool IsSceneVersion(string version)
    {
        if (string.IsNullOrEmpty(version) || version.Length > 32)
            return false;
        var sawDigit = false;
        foreach (var ch in version)
        {
            if (char.IsDigit(ch))
            {
                sawDigit = true;
                continue;
            }
            if (ch == '.')
                continue;
            return false;
        }
        return sawDigit;
    }

    private static bool TryParseSceneTrailing(
        FileStream stream,
        long trailingStart,
        long fileLength,
        CancellationToken cancellationToken,
        out KkExParseResult? ext,
        out string? warning,
        out string? failureReason)
    {
        ext = null;
        warning = null;
        failureReason = null;
        if (trailingStart == fileLength)
            return true;
        if (trailingStart > fileLength)
        {
            failureReason = "the 【KStudio】 marker is past the end of the file";
            return false;
        }

        stream.Position = trailingStart;
        if (!TryRead7BitString(stream, 16, out var markerBytes))
        {
            failureReason = "truncated header after 【KStudio】";
            return false;
        }
        var marker = Encoding.UTF8.GetString(markerBytes);
        if (marker != "KKEx")
        {
            failureReason = $"expected 'KKEx' after 【KStudio】 but found '{marker}'";
            return false;
        }

        Span<byte> buffer = stackalloc byte[4];
        if (stream.Length - stream.Position < 4)
        {
            failureReason = "truncated KKEx version";
            return false;
        }
        stream.ReadExactly(buffer);
        var version = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (version < 0 || version > 100)
        {
            failureReason = $"unsupported KKEx version {version}";
            return false;
        }

        if (stream.Length - stream.Position < 4)
        {
            failureReason = "truncated KKEx length";
            return false;
        }
        stream.ReadExactly(buffer);
        var length = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (length < 0)
        {
            failureReason = $"invalid KKEx length {length}";
            return false;
        }

        var dataStart = stream.Position;
        var available = fileLength - dataStart;
        if (length == 0)
        {
            ext = new KkExParseResult { RootMapRecognized = true };
            if (available > 0)
                warning = $"Unexpected {available} trailing byte(s) after scene extended data.";
            return true;
        }

        if (available <= 0)
        {
            failureReason = "KKEx extended data is missing";
            return false;
        }

        var truncated = length > available;
        var actualAvailable = Math.Min(length, available);
        var parsed = KkExParser.ParseStream(
            stream,
            dataStart,
            length,
            actualAvailable,
            allowTruncated: truncated,
            needsFullData: UniversalAutoResolverData.IsUarId,
            fieldsToCapture: KnownPluginData.GetFieldsToCapture,
            cancellationToken: cancellationToken);

        if (!parsed.RootMapRecognized)
        {
            failureReason = parsed.Warnings.FirstOrDefault() ?? "extended data is not a valid MessagePack map";
            return false;
        }

        ext = parsed;
        if (truncated)
        {
            var missing = length - available;
            warning = $"Scene file is truncated: extended data declares {length} byte(s) but only {available} byte(s) are present ({missing} byte(s) missing). Recovered {parsed.Plugins.Count} plugin entry/entries; references may be incomplete.";
        }
        else
        {
            stream.Position = dataStart + length;
            if (stream.Position < fileLength)
                warning = $"Unexpected {fileLength - stream.Position} trailing byte(s) after scene extended data.";
        }

        return true;
    }

    private static CharacterPayload ParseCharacterPayload(FileStream stream, long start, long fileLength, bool embedded, string origin, bool extractName, bool allowLegacyTrailing)
    {
        stream.Position = start;
        _ = ReadInt32(stream);

        if (!TryRead7BitString(stream, 64, out var markerBytes))
            throw new CardFormatException("Truncated character header (marker).");
        var marker = Encoding.UTF8.GetString(markerBytes);
        if (!marker.Contains("KoiKatuChara", StringComparison.Ordinal))
            throw new CardFormatException($"Unsupported character card marker '{marker}'.");

        if (!TryRead7BitString(stream, 64, out var versionBytes))
            throw new CardFormatException("Truncated character header (version).");
        var formatVersion = Encoding.UTF8.GetString(versionBytes);

        var faceImageLength = ReadInt32(stream);
        if (faceImageLength < 0 || faceImageLength > fileLength - stream.Position)
            throw new CardFormatException("Invalid character face thumbnail length.");
        stream.Position += faceImageLength;

        var warnings = new List<string>();
        var indexLength = ReadInt32(stream);
        if (indexLength <= 0 || indexLength > MaxBlockIndexBytes || indexLength > fileLength - stream.Position)
            throw new CardFormatException("Invalid character block index length.");
        var indexBlob = new byte[indexLength];
        stream.ReadExactly(indexBlob);
        var blocks = ParseBlockIndex(indexBlob);

        var payloadLength = ReadInt64(stream);
        var payloadStart = stream.Position;
        if (payloadLength < 0)
            throw new CardFormatException($"Invalid character payload length {payloadLength} at offset {payloadStart}.");
        var availablePayload = fileLength - payloadStart;
        var payloadTruncated = payloadLength > availablePayload;
        var actualPayloadLength = Math.Min(payloadLength, availablePayload);
        var payloadEnd = payloadStart + actualPayloadLength;
        if (payloadTruncated)
        {
            var missing = payloadLength - availablePayload;
            var subject = embedded ? "Embedded character data" : "Character file";
            warnings.Add($"{subject} is truncated: payload declares {payloadLength} byte(s) but only {availablePayload} byte(s) are present ({missing} byte(s) missing). Recovered references from complete blocks; results may be incomplete.");
        }

        var ext = new KkExParseResult();

        var kkexBlock = blocks.FirstOrDefault(b => string.Equals(b.Name, "KKEx", StringComparison.OrdinalIgnoreCase));
        if (kkexBlock != null)
        {
            ValidateBlock(payloadStart, payloadLength, kkexBlock, kkexBlock.Name);
            var kkexStart = payloadStart + kkexBlock.Position;
            var availableInPayload = Math.Max(0, payloadEnd - kkexStart);
            var kkexAvailable = Math.Min(kkexBlock.Size, availableInPayload);
            if (kkexAvailable > 0)
            {
                var kkexTruncated = kkexAvailable < kkexBlock.Size;
                var parsed = KkExParser.ParseStream(
                    stream,
                    kkexStart,
                    kkexBlock.Size,
                    kkexAvailable,
                    allowTruncated: kkexTruncated,
                    needsFullData: UniversalAutoResolverData.IsUarId,
                    fieldsToCapture: KnownPluginData.GetFieldsToCapture);
                MergeExt(ext, parsed);
            }
            else
            {
                warnings.Add("Character extended data (KKEx) is missing because the file ended before that block.");
            }
        }

        if (allowLegacyTrailing && !payloadTruncated && payloadEnd < fileLength)
        {
            var legacy = TryParseLegacyKkEx(stream, payloadEnd, fileLength);
            if (legacy != null)
                MergeExt(ext, legacy);
        }

        string? name = null;
        if (extractName)
        {
            var parameterBlock = blocks.FirstOrDefault(b => string.Equals(b.Name, "Parameter", StringComparison.OrdinalIgnoreCase));
            if (parameterBlock != null)
            {
                try
                {
                    var blockBytes = ReadBlock(stream, payloadStart, actualPayloadLength, parameterBlock);
                    name = TryExtractCharacterName(blockBytes, warnings);
                }
                catch (Exception ex) when (ex is CardFormatException or MessagePackFormatException or InvalidDataException or EndOfStreamException or IOException)
                {
                    warnings.Add($"Could not read the Parameter block: {ex.Message}");
                }
            }
        }

        var extracted = UniversalAutoResolverData.ExtractCharacter(ext, origin);
        warnings.AddRange(ext.Warnings);
        warnings.AddRange(extracted.Warnings);
        var materialShaderNames = MaterialEditorData.ExtractShaderNames(ext, warnings);
        var uncensor = UncensorSelectorData.Extract(ext);

        var references = embedded
            ? extracted.References.Select(r => r with { Source = ReferenceSource.SceneCharacter, Context = origin }).ToList()
            : extracted.References;

        var otherPlugins = UniversalAutoResolverData.GetOtherPlugins(ext)
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(p => p.Version).First())
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CharacterPayload
        {
            Marker = marker,
            Game = marker.Contains("Sun", StringComparison.OrdinalIgnoreCase) ? CardGame.KoikatsuSunshine : CardGame.Koikatsu,
            FormatVersion = formatVersion,
            Name = name,
            EndPosition = payloadEnd,
            Ext = ext,
            References = references,
            OtherPlugins = otherPlugins,
            ScanSkipRanges = ext.ScanSkipRanges.ToList(),
            MaterialEditorShaderNames = materialShaderNames,
            UncensorSelectorIds = uncensor.Ids,
            LegacyUncensorGuids = uncensor.LegacyGuids,
            HasUncensorSelectorData = uncensor.HasPluginData,
            Warnings = warnings
        };
    }

    private static List<BlockEntry> ParseBlockIndex(byte[] indexBlob)
    {
        var root = MessagePackReader.ReadSingle(indexBlob, out _);
        if (root is not MpMap rootMap || rootMap.Get("lstInfo") is not List<object?> list)
            throw new CardFormatException("Invalid character block index.");

        var blocks = new List<BlockEntry>();
        foreach (var item in list)
        {
            if (item is not MpMap map)
                continue;
            var name = map.Get("name") as string;
            var version = map.Get("version") as string ?? string.Empty;
            var pos = ToLong(map.Get("pos"));
            var size = ToLong(map.Get("size"));
            if (string.IsNullOrEmpty(name) || pos == null || size == null || pos < 0 || size < 0)
                throw new CardFormatException("Invalid block entry in character block index.");
            blocks.Add(new BlockEntry(name!, version, pos.Value, size.Value));
        }

        return blocks;
    }

    private static void ValidateBlock(long payloadStart, long payloadLength, BlockEntry block, string displayName)
    {
        if (block.Position > payloadLength || block.Size > payloadLength - block.Position)
            throw new CardFormatException($"Block '{displayName}' lies outside the character payload.");
    }

    private static byte[] ReadBlock(FileStream stream, long payloadStart, long payloadLength, BlockEntry block)
    {
        ValidateBlock(payloadStart, payloadLength, block, block.Name);
        if (block.Size > MaxParameterBlockBytes)
            throw new CardFormatException($"Block '{block.Name}' is too large.");

        stream.Position = payloadStart + block.Position;
        var bytes = new byte[block.Size];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static KkExParseResult? TryParseLegacyKkEx(FileStream stream, long start, long fileLength)
    {
        if (start >= fileLength)
            return null;

        stream.Position = start;
        if (!TryRead7BitString(stream, 16, out var markerBytes))
            return null;
        if (Encoding.UTF8.GetString(markerBytes) != "KKEx")
            return null;
        if (fileLength - stream.Position < 8)
            return null;

        Span<byte> buffer = stackalloc byte[4];
        stream.ReadExactly(buffer);
        var version = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (version != 2)
            return null;
        stream.ReadExactly(buffer);
        var length = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (length < 0 || length > fileLength - stream.Position)
            return null;

        var blob = new byte[length];
        stream.ReadExactly(blob);
        if (blob.Length == 0)
            return new KkExParseResult();
        return KkExParser.Parse(blob);
    }

    private static void MergeExt(KkExParseResult target, KkExParseResult source)
    {
        foreach (var pair in source.Plugins)
        {
            if (!target.Plugins.ContainsKey(pair.Key))
                target.Plugins[pair.Key] = pair.Value;
        }
        target.Warnings.AddRange(source.Warnings);
        target.ScanSkipRanges.AddRange(source.ScanSkipRanges);
    }

    private static string? TryExtractCharacterName(byte[] block, List<string> warnings)
    {
        MpMap? map = TryParseMap(block);
        if (map == null && block.Length >= 4)
        {
            var expected = BinaryPrimitives.ReadInt32LittleEndian(block);
            if (expected > 0 && expected <= MaxParameterBytes)
            {
                try
                {
                    var decompressed = Lz4Block.Decompress(block.AsSpan(4), expected);
                    map = TryParseMap(decompressed);
                }
                catch (InvalidDataException)
                {
                    // Fall through to a warning below.
                }
            }
        }

        if (map == null)
        {
            warnings.Add("Could not read the character name from the Parameter block.");
            return null;
        }

        var fullname = (map.Get("fullname") as string)?.Trim();
        if (!string.IsNullOrEmpty(fullname))
            return fullname;

        var last = (map.Get("lastname") as string)?.Trim();
        var first = (map.Get("firstname") as string)?.Trim();
        var combined = string.Join(' ', new[] { last, first }.Where(s => !string.IsNullOrEmpty(s)));
        if (!string.IsNullOrEmpty(combined))
            return combined;

        var nickname = (map.Get("nickname") as string)?.Trim();
        return string.IsNullOrEmpty(nickname) ? null : nickname;
    }

    private static MpMap? TryParseMap(byte[] bytes)
    {
        try
        {
            return MessagePackReader.ReadSingle(bytes, out _) as MpMap;
        }
        catch (MessagePackFormatException)
        {
            return null;
        }
    }

    private static int ReadInt32(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[4];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    private static long ReadInt64(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[8];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }

    private static byte ReadByteAt(Stream stream, long position)
    {
        var restore = stream.Position;
        stream.Position = position;
        var b = stream.ReadByte();
        stream.Position = restore;
        return b < 0 ? (byte)0 : (byte)b;
    }

    private static bool TryRead7BitString(Stream stream, int maxBytes, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var start = stream.Position;
        var length = 0;
        var shift = 0;

        while (true)
        {
            var b = stream.ReadByte();
            if (b < 0)
            {
                stream.Position = start;
                return false;
            }
            if (shift >= 35)
            {
                stream.Position = start;
                return false;
            }

            length |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                break;
            shift += 7;
        }

        if (length < 0 || length > maxBytes || stream.Length - stream.Position < length)
        {
            stream.Position = start;
            return false;
        }

        bytes = new byte[length];
        stream.ReadExactly(bytes);
        return true;
    }

    private static long? ToLong(object? value) => value switch
    {
        long l => l,
        int i => i,
        short s => s,
        byte b => b,
        ulong ul when ul <= long.MaxValue => (long)ul,
        uint ui => ui,
        _ => null
    };
}
