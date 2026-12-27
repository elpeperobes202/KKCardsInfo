using System.Text;
using KKCardsInfo.Core.Cards;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class SceneCardTests
{
    [Fact]
    public void Reads_scene_with_all_uar_sources_and_embedded_character()
    {
        var sceneUar = Synthetic.SceneUarPluginData(
            itemInfo: new[]
            {
                Synthetic.ResolveBlob("com.example.item", name: "Item Mod", slot: 5, sceneDicKey: 1, sceneObjectOrder: 0),
                Synthetic.ResolveBlob("com.example.item", name: "Item Mod", slot: 6, sceneDicKey: 2, sceneObjectOrder: 1)
            },
            patternInfo: new[] { Synthetic.PatternBlob("com.example.pattern", "Pattern Mod", "Pat") },
            mapGuid: "com.example.map",
            mapName: "Map Mod",
            filterGuid: "com.example.filter",
            rampGuid: "com.example.ramp",
            bgmGuid: "com.example.bgm",
            bgmName: "Bgm Mod");
        var sceneExt = Synthetic.ExtBlob(
            (Synthetic.UarId, sceneUar),
            ("com.example.sceneplugin", Synthetic.PluginData(1, ("k", "v"))));

        var charUar = Synthetic.CharacterUarPluginData(Synthetic.ResolveBlob("com.example.charcoat", name: "Coat Mod", property: "Top"));
        var embedded = Synthetic.BuildCharacterPayload(
            marker: Synthetic.MarkerKk,
            name: "Embedded",
            extBlob: Synthetic.ExtBlob(
                (Synthetic.UarId, charUar),
                ("com.example.charplugin", Synthetic.PluginData(2, ("x", 1)))));

        var bytes = Synthetic.BuildSceneCard(
            extBlob: sceneExt,
            embeddedCharacters: new[] { embedded },
            extraBeforeTail: new byte[] { 1, 2, 3 });
        var path = Synthetic.WriteTempFile(bytes, "scene.png");
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;

            Assert.Equal(CardType.Scene, card.Type);
            Assert.Equal(CardGame.Koikatsu, card.Game);
            Assert.Null(card.CardName);
            Assert.Equal("scene.png", card.DisplayName);
            Assert.Equal(1, card.EmbeddedCharacterCount);
            Assert.Equal("1.1.2.1", card.FormatVersion);
            Assert.Equal(Synthetic.Png, card.PreviewPng);
            Assert.Empty(card.Warnings);

            Assert.Equal(8, card.References.Count);
            var itemRefs = card.References.Where(r => r.Guid == "com.example.item").ToList();
            Assert.Equal(2, itemRefs.Count);
            Assert.All(itemRefs, r => Assert.Equal(ReferenceSource.SceneItem, r.Source));
            Assert.All(itemRefs, r => Assert.Equal("Scene item", r.Context));
            Assert.All(itemRefs, r => Assert.Null(r.Property));
            Assert.Contains(itemRefs, r => r.Slot == 5);
            Assert.Contains(itemRefs, r => r.Slot == 6);

            var patternRef = Assert.Single(card.References, r => r.Guid == "com.example.pattern");
            Assert.Equal(ReferenceSource.ScenePattern, patternRef.Source);
            Assert.Equal("Pattern", patternRef.Context);
            Assert.Equal("Pattern Mod", patternRef.StoredName);
            Assert.Equal("Pat", patternRef.StoredAuthor);
            Assert.Equal(ReferenceSource.SceneMap, Assert.Single(card.References, r => r.Guid == "com.example.map").Source);
            Assert.Equal("Map Mod", Assert.Single(card.References, r => r.Guid == "com.example.map").StoredName);
            Assert.Equal("MapAuthor", Assert.Single(card.References, r => r.Guid == "com.example.map").StoredAuthor);
            Assert.Equal(ReferenceSource.SceneFilter, Assert.Single(card.References, r => r.Guid == "com.example.filter").Source);
            Assert.Equal(ReferenceSource.SceneRamp, Assert.Single(card.References, r => r.Guid == "com.example.ramp").Source);
            Assert.Equal(ReferenceSource.SceneBgm, Assert.Single(card.References, r => r.Guid == "com.example.bgm").Source);
            Assert.Equal("Bgm Mod", Assert.Single(card.References, r => r.Guid == "com.example.bgm").StoredName);

            var charRef = Assert.Single(card.References, r => r.Guid == "com.example.charcoat");
            Assert.Equal(ReferenceSource.SceneCharacter, charRef.Source);
            Assert.Equal("Embedded character 1", charRef.Context);
            Assert.Equal("Coat Mod", charRef.StoredName);

            Assert.Equal(new[] { "com.example.charplugin", "com.example.sceneplugin" },
                card.OtherPlugins.Select(p => p.Id).ToArray());
            Assert.Equal(2, card.OtherPlugins[0].Version);
            Assert.Equal(1, card.OtherPlugins[1].Version);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Detects_kks_game_from_embedded_character_and_ignores_marker_text_inside_ext_data()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, Synthetic.SceneUarPluginData(mapGuid: "com.example.map")),
            ("com.example.text", Synthetic.PluginData(1, ("note", "junk\r【KStudio】junk"))));
        var embedded = Synthetic.BuildCharacterPayload(marker: Synthetic.MarkerKks, name: "Sunny Char", extBlob: null);
        var bytes = Synthetic.BuildSceneCard(extBlob: ext, embeddedCharacters: new[] { embedded });
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal(CardGame.KoikatsuSunshine, card.Game);
            Assert.Equal(1, card.EmbeddedCharacterCount);
            Assert.Equal("com.example.map", Assert.Single(card.References).Guid);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Detects_embedded_sp_character_marker_as_koikatsu()
    {
        var embedded = Synthetic.BuildCharacterPayload(
            marker: Synthetic.MarkerKkSp,
            name: "Party Char",
            extBlob: Synthetic.ExtBlob((Synthetic.UarId, Synthetic.CharacterUarPluginData(
                Synthetic.ResolveBlob("com.example.spchar", name: "SP Char Mod")))));
        var bytes = Synthetic.BuildSceneCard(extBlob: null, embeddedCharacters: new[] { embedded });
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal(CardGame.Koikatsu, card.Game);
            Assert.Equal(1, card.EmbeddedCharacterCount);
            Assert.Equal("com.example.spchar", Assert.Single(card.References).Guid);
            Assert.Empty(card.Warnings);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Embedded_character_with_large_plugin_data_still_extracts_uar_references()
    {
        var bigBlob = new byte[1024 * 1024];
        var embedded = Synthetic.BuildCharacterPayload(
            marker: Synthetic.MarkerKk,
            name: "Big Embedded",
            extBlob: Synthetic.ExtBlob(
                ("com.example.bigembedded", Synthetic.PluginData(3, ("Blob", bigBlob))),
                (Synthetic.UarId, Synthetic.CharacterUarPluginData(
                    Synthetic.ResolveBlob("com.example.embeddedmod", name: "Embedded Mod")))));
        var bytes = Synthetic.BuildSceneCard(extBlob: null, embeddedCharacters: new[] { embedded });
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal(1, card.EmbeddedCharacterCount);
            Assert.Equal("com.example.embeddedmod", Assert.Single(card.References).Guid);
            var other = Assert.Single(card.OtherPlugins);
            Assert.Equal("com.example.bigembedded", other.Id);
            Assert.Equal(3, other.Version);
            Assert.Empty(card.Warnings);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Truncated_scene_extended_data_recovers_complete_uar_entries_with_clear_warning()
    {
        var ext = Synthetic.ExtBlob(
            (Synthetic.UarId, Synthetic.SceneUarPluginData(mapGuid: "com.example.map")),
            ("com.example.big", Synthetic.PluginData(1, ("Blob", new byte[4096]))));
        var full = Synthetic.BuildSceneCard(extBlob: ext, embeddedCharacters: null);
        var truncated = full.AsSpan(0, full.Length - 1000).ToArray();
        var path = Synthetic.WriteTempFile(truncated);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal("com.example.map", Assert.Single(card.References).Guid);
            Assert.Contains(card.Warnings, w =>
                w.Contains("Scene file is truncated", StringComparison.Ordinal) &&
                w.Contains("missing", StringComparison.OrdinalIgnoreCase) &&
                w.Contains("references may be incomplete", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Malformed_trailing_kkex_data_warns_instead_of_failing_the_scene()
    {
        var badExt = Mp.Encode(Mp.Arr(1, 2));
        var bytes = Synthetic.BuildSceneCard(extBlob: badExt, embeddedCharacters: null);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Empty(outcome.Card!.References);
            Assert.Contains(outcome.Card.Warnings, w => w.Contains("could not be parsed", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Scene_without_extended_data_or_characters_is_unknown_game_with_no_references()
    {
        var bytes = Synthetic.BuildSceneCard(extBlob: null, embeddedCharacters: null);
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            Assert.Equal(CardType.Scene, card.Type);
            Assert.Equal(CardGame.Unknown, card.Game);
            Assert.Equal(0, card.EmbeddedCharacterCount);
            Assert.Empty(card.References);
            Assert.Empty(card.Warnings);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Scene_with_unparseable_trailing_ext_data_warns_and_keeps_embedded_character_refs()
    {
        var embedded = Synthetic.BuildCharacterPayload(
            marker: Synthetic.MarkerKk,
            name: "Embedded",
            extBlob: Synthetic.ExtBlob((Synthetic.UarId, Synthetic.CharacterUarPluginData(
                Synthetic.ResolveBlob("com.example.char", name: "Char Mod")))));
        var bytes = Synthetic.BuildSceneCard(
            extBlob: null,
            embeddedCharacters: new[] { embedded },
            extraAfterTail: new byte[] { 1, 2, 3, 4, 5 });
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            var card = outcome.Card!;
            var reference = Assert.Single(card.References);
            Assert.Equal("com.example.char", reference.Guid);
            Assert.Contains(card.Warnings, w => w.Contains("could not be parsed", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Trailing_bytes_after_valid_scene_ext_data_add_a_warning()
    {
        var ext = Synthetic.ExtBlob((Synthetic.UarId, Synthetic.SceneUarPluginData(mapGuid: "com.example.map")));
        var bytes = Synthetic.BuildSceneCard(extBlob: ext, extraAfterTail: Encoding.UTF8.GetBytes("trailing"));
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Equal("com.example.map", Assert.Single(outcome.Card!.References).Guid);
            Assert.Contains(outcome.Card.Warnings, w => w.Contains("trailing byte", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Scene_marker_shaped_bytes_without_valid_structure_are_rejected()
    {
        var notAScene = Synthetic.Concat(
            Synthetic.Png,
            Synthetic.BuildCharacterPayload(marker: Synthetic.MarkerKk, extBlob: null).AsSpan(0, 4).ToArray(),
            Encoding.UTF8.GetBytes("\x05not-a-marker"));
        var path = Synthetic.WriteTempFile(notAScene);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.False(outcome.Success);
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }

    [Fact]
    public void Malformed_embedded_character_produces_warning_not_failure()
    {
        var ext = Synthetic.ExtBlob((Synthetic.UarId, Synthetic.SceneUarPluginData(mapGuid: "com.example.map")));
        var fakeEmbedded = Synthetic.Concat(new byte[] { 0, 0, 0, 0 }, new byte[] { 18 }, Encoding.UTF8.GetBytes(Synthetic.MarkerKk), new byte[] { 1, 2 });
        var bytes = Synthetic.BuildSceneCard(extBlob: ext, embeddedCharacters: new[] { fakeEmbedded });
        var path = Synthetic.WriteTempFile(bytes);
        try
        {
            var outcome = CardReader.ReadFile(path);
            Assert.True(outcome.Success, string.Join("; ", outcome.Errors));
            Assert.Equal(0, outcome.Card!.EmbeddedCharacterCount);
            Assert.Equal("com.example.map", Assert.Single(outcome.Card.References).Guid);
            Assert.Contains(outcome.Card.Warnings, w => w.Contains("embedded character", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Synthetic.CleanupTempFile(path);
        }
    }
}
