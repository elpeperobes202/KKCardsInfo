using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class CharacterCardTests
{
    [Fact]
    public void Reads_kk_character_card_with_uar_references_and_plugins()
    {
        var uar = Synthetic.CharacterUarPluginData(
            Synthetic.ResolveBlob("com.example.hair", name: "Hair Mod", author: "Alice", website: "https://a.test", property: "Hair", slot: 1, localSlot: 0, category: 3),
            Synthetic.ResolveBlob("com.example.outfit", name: "Outfit Mod", author: "Bob", property: "Top", slot: 2, localSlot: 1));
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, uar),
            (Synthetic.UarLegacyId, Synthetic.CharacterUarPluginData(
                Synthetic.ResolveBlob("com.example.legacy", name: "Legacy Mod"))),
            ("com.example.other", Synthetic.PluginData(1, ("foo", "bar"))));

        var bytes = Synthetic.BuildCharacterCard(name: "Aoi", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes, "card.png");
        try
        {
            var outcome = CardReader.ReadFile(path);

            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal(CardType.Character, card.Type);
            Assert.Equal(CardGame.Koikatsu, card.Game);
            Assert.Equal("Aoi", card.CardName);
            Assert.Equal("card.png", card.FileName);
            Assert.Equal("Aoi", card.DisplayName);
            Assert.Equal(Synthetic.Png, card.PreviewPng);
            Assert.Equal(Synthetic.Png.Length, card.PayloadOffset);
            Assert.Equal(bytes.LongLength, card.FileSizeBytes);
            Assert.Equal("0.0.0", card.FormatVersion);
            Assert.Equal(0, card.EmbeddedCharacterCount);
            Assert.Empty(card.Warnings);

            Assert.Equal(3, card.References.Count);
            var hair = Assert.Single(card.References, r => r.Guid == "com.example.hair");
            Assert.Equal("Legacy Mod", Assert.Single(card.References, r => r.Guid == "com.example.legacy").StoredName);
            Assert.Equal("Hair Mod", hair.StoredName);
            Assert.Equal("Alice", hair.StoredAuthor);
            Assert.Equal("https://a.test", hair.StoredWebsite);
            Assert.Equal("Hair", hair.Property);
            Assert.Equal(1, hair.Slot);
            Assert.Equal(0, hair.LocalSlot);
            Assert.Equal(3, hair.Category);
            Assert.Equal(ReferenceSource.CharacterCard, hair.Source);
            Assert.Equal("Character card", hair.Context);

            var other = Assert.Single(card.OtherPlugins);
            Assert.Equal("com.example.other", other.Id);
            Assert.Equal(1, other.Version);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Reads_kks_marker_and_name_fallbacks()
    {
        var ext = Synthetic.ExtBlob((Synthetic.UarId, Synthetic.CharacterUarPluginData(
            Synthetic.ResolveBlob("com.example.a", name: "A"))));
        var kksBytes = Synthetic.BuildCharacterCard(marker: Synthetic.MarkerKks, name: "Sunny", extBlob: ext);
        var kksPath = Synthetic.WriteTempFile(kksBytes, "kks.png");
        try
        {
            var outcome = CardReader.ReadFile(kksPath);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Equal(CardGame.KoikatsuSunshine, outcome.Card!.Game);
            Assert.Equal("Sunny", outcome.Card.CardName);
            Assert.Single(outcome.Card.References);
        }
        finally
        {
            Synthetic.CleanupTempFile(kksPath);
        }
    }

    [Theory]
    [InlineData(Synthetic.MarkerKkS)]
    [InlineData(Synthetic.MarkerKkSp)]
    public void Reads_kk_compatible_s_and_sp_markers_as_koikatsu(string marker)
    {
        var bytes = Synthetic.BuildCharacterCard(marker: marker, name: "Party Character");
        var path = Synthetic.WriteTempFile(bytes, "party.png");
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Equal(CardGame.Koikatsu, outcome.Card!.Game);
            Assert.Equal("Party Character", outcome.Card.CardName);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Extracts_material_editor_shaders_and_uncensor_values_and_skips_texture_blob()
    {
        var textureBlob = new byte[128 * 1024];
        textureBlob[0] = 0x89;
        var ext = Synthetic.ExtBlob(
            (Synthetic.MaterialEditorId, Synthetic.MaterialEditorPluginData("Az/TestShader", textureBlob)),
            (Synthetic.UncensorSelectorId, Synthetic.UncensorSelectorPluginData(
                bodyGuid: "Body.Test",
                penisGuid: "Penis.Test",
                ballsGuid: "Balls.Test",
                legacyGuid: "Legacy.Test")));
        var bytes = Synthetic.BuildCharacterCard(name: "Plugin Data", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal("Az/TestShader", Assert.Single(card.MaterialEditorShaderNames));
            Assert.True(card.HasUncensorSelectorData);
            Assert.Equal(3, card.UncensorSelectorIds.Count);
            Assert.Contains(card.UncensorSelectorIds, i => i.Category == KKCardsInfo.Core.Mods.UncensorSelectorCategory.Body && i.Id == "Body.Test");
            Assert.Contains(card.UncensorSelectorIds, i => i.Category == KKCardsInfo.Core.Mods.UncensorSelectorCategory.Penis && i.Id == "Penis.Test");
            Assert.Contains(card.UncensorSelectorIds, i => i.Category == KKCardsInfo.Core.Mods.UncensorSelectorCategory.Balls && i.Id == "Balls.Test");
            Assert.Equal("Legacy.Test", Assert.Single(card.LegacyUncensorGuids));
            Assert.Contains(card.HeuristicSkipRanges, r => r.Length >= 128 * 1024);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Streams_large_non_uar_plugin_data_while_keeping_uar_references()
    {
        var bigBlob = new byte[2 * 1024 * 1024];
        for (var i = 0; i < bigBlob.Length; i++)
            bigBlob[i] = (byte)(i % 251);
        var ext = Synthetic.ExtBlob(
            ("com.example.big", Synthetic.PluginData(7, ("Blob", bigBlob))),
            (Synthetic.UarId, Synthetic.CharacterUarPluginData(
                Synthetic.ResolveBlob("com.example.small", name: "Small Mod"))));
        var bytes = Synthetic.BuildCharacterCard(name: "Big Ext", extBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal("Small Mod", Assert.Single(card.References).StoredName);
            var other = Assert.Single(card.OtherPlugins);
            Assert.Equal("com.example.big", other.Id);
            Assert.Equal(7, other.Version);
            Assert.Empty(card.Warnings);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Truncated_character_payload_recovers_references_and_name_with_clear_warning()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, Synthetic.CharacterUarPluginData(
                Synthetic.ResolveBlob("com.example.truncated", name: "Truncated Mod"))),
            ("com.example.big", Synthetic.PluginData(1, ("Blob", new byte[4096]))));
        var full = Synthetic.BuildCharacterCard(name: "Truncated Char", extBlob: ext);
        var truncated = full.AsSpan(0, full.Length - 500).ToArray();
        var path = Synthetic.WriteTempFile(truncated);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal("Truncated Char", card.CardName);
            Assert.Equal("com.example.truncated", Assert.Single(card.References).Guid);
            Assert.Contains(card.Warnings, w =>
                w.Contains("Character file is truncated", StringComparison.Ordinal) &&
                w.Contains("missing", StringComparison.OrdinalIgnoreCase) &&
                w.Contains("results may be incomplete", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Reads_legacy_trailing_kkex_when_no_kkex_block_exists()
    {
        var ext = Synthetic.ExtBlob((Synthetic.UarId, Synthetic.CharacterUarPluginData(
            Synthetic.ResolveBlob("com.example.legacy", name: "Legacy Mod"))));
        var bytes = Synthetic.BuildCharacterCard(extBlob: null, includeKkExBlock: false, legacyExtBlob: ext);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var reference = Assert.Single(outcome.Card!.References);
            Assert.Equal("com.example.legacy", reference.Guid);
            Assert.Equal("Legacy Mod", reference.StoredName);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Extracts_name_from_lz4_compressed_parameter_block()
    {
        var bytes = Synthetic.BuildCharacterCard(name: "Compressed Name", literalCompressParameter: true);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Equal("Compressed Name", outcome.Card!.CardName);
            Assert.Empty(outcome.Card.Warnings);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Character_without_extended_data_succeeds_with_no_references()
    {
        var bytes = Synthetic.BuildCharacterCard(extBlob: null);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Empty(outcome.Card!.References);
            Assert.Empty(outcome.Card.OtherPlugins);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Rejects_coordinate_cards_and_non_cards()
    {
        var coordinate = Synthetic.Concat(Synthetic.Png, Synthetic.BuildCharacterPayload(marker: "【KoiKatuCoordinate】"));
        var coordinatePath = Synthetic.WriteTempFile(coordinate, "coord.png");
        var junkPath = Synthetic.WriteTempFile(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 }, "junk.png");
        var pngOnlyPath = Synthetic.WriteTempFile(Synthetic.Png, "plain.png");
        var truncatedPath = Synthetic.WriteTempFile(Synthetic.Concat(Synthetic.Png, new byte[] { 0, 0, 0, 0, 0 }), "trunc.png");
        try
        {
            var coordinateOutcome = CardReader.ReadFile(coordinatePath);
            Assert.False(coordinateOutcome.Success);
            Assert.Contains("Coordinate", Assert.Single(coordinateOutcome.Errors), StringComparison.OrdinalIgnoreCase);

            Assert.False(CardReader.ReadFile(junkPath).Success);

            var pngOnly = CardReader.ReadFile(pngOnlyPath);
            Assert.False(pngOnly.Success);
            Assert.Contains("no card data", Assert.Single(pngOnly.Errors), StringComparison.OrdinalIgnoreCase);

            Assert.False(CardReader.ReadFile(truncatedPath).Success);
            Assert.False(CardReader.ReadFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png")).Success);
            Assert.Throws<OperationCanceledException>(() =>
            {
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                CardReader.ReadFile(coordinatePath, cts.Token);
            });
        }
        finally
        {
            Synthetic.CleanupTempFile(coordinatePath);
            Synthetic.CleanupTempFile(junkPath);
            Synthetic.CleanupTempFile(pngOnlyPath);
            Synthetic.CleanupTempFile(truncatedPath);
        }
    }

    [Fact]
    public void IsSupportedCardExtension_accepts_png_only()
    {
        Assert.True(CardReader.IsSupportedCardExtension("C:\\cards\\A.PNG"));
        Assert.False(CardReader.IsSupportedCardExtension("C:\\cards\\A.png.tmp"));
        Assert.False(CardReader.IsSupportedCardExtension("C:\\cards\\A.jpg"));
        Assert.False(CardReader.IsSupportedCardExtension("C:\\cards\\A"));
    }
}
