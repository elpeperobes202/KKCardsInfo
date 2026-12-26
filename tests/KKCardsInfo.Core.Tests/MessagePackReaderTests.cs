using System.Buffers.Binary;
using KKCardsInfo.Core.ExtData;
using KKCardsInfo.Core.Tests.Fixtures;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class MessagePackReaderTests
{
    [Fact]
    public void Reads_nested_maps_arrays_and_primitives()
    {
        var blob = Mp.Encode(Mp.Map(
            ("name", "abc"),
            ("count", 42),
            ("flag", true),
            ("none", null),
            ("list", Mp.Arr(1, 2, "three")),
            ("inner", Mp.Map(("key", "value"))),
            ("blob", new byte[] { 1, 2, 3 })));

        var root = Assert.IsType<MpMap>(MessagePackReader.ReadSingle(blob, out var consumed));
        Assert.Equal(blob.Length, consumed);
        Assert.Equal("abc", root.GetString("name"));
        Assert.Equal("value", Assert.IsType<MpMap>(root.Get("inner")).GetString("key"));
        Assert.Equal(42L, root.Get("count"));
        Assert.Equal(true, root.Get("flag"));
        Assert.Null(root.Get("none"));
        Assert.Equal(3, Assert.IsType<List<object?>>(root.Get("list")).Count);
        Assert.Equal(new byte[] { 1, 2, 3 }, root.Get("blob"));
    }

    [Fact]
    public void Reads_negative_and_large_integers()
    {
        var blob = Mp.Encode(Mp.Arr(-5, 127, 128, -1000, 5_000_000_000L));
        var list = Assert.IsType<List<object?>>(MessagePackReader.ReadSingle(blob, out _));
        Assert.Equal(-5L, list[0]);
        Assert.Equal(127L, list[1]);
        Assert.Equal(128L, list[2]);
        Assert.Equal(-1000L, list[3]);
        Assert.Equal(5_000_000_000L, list[4]);
    }

    [Fact]
    public void Reads_spec_encodings_not_emitted_by_fixture_writer()
    {
        var bytes = new List<byte> { 0x94 };
        bytes.Add(0xca);
        bytes.AddRange(BigEndian(1.5f));
        bytes.Add(0xcb);
        bytes.AddRange(BigEndian(2.25d));
        bytes.Add(0xc4);
        bytes.Add(0x03);
        bytes.AddRange(new byte[] { 9, 8, 7 });
        bytes.Add(0xc7);
        bytes.Add(0x02);
        bytes.Add(0x63);
        bytes.AddRange(new byte[] { 0xaa, 0xbb });

        var list = Assert.IsType<List<object?>>(MessagePackReader.ReadSingle(bytes.ToArray(), out _));
        Assert.Equal(1.5f, Assert.IsType<float>(list[0]));
        Assert.Equal(2.25d, Assert.IsType<double>(list[1]));
        Assert.Equal(new byte[] { 9, 8, 7 }, list[2]);
        var ext = Assert.IsType<MpExt>(list[3]);
        Assert.Equal(99, ext.TypeCode);
        Assert.Equal(new byte[] { 0xaa, 0xbb }, ext.Data);
    }

    [Fact]
    public void Throws_on_truncated_or_invalid_data()
    {
        Assert.Throws<MessagePackFormatException>(() => MessagePackReader.ReadSingle(new byte[] { 0x92, 0x01 }, out _));
        Assert.Throws<MessagePackFormatException>(() => MessagePackReader.ReadSingle(new byte[] { 0xc1 }, out _));
        Assert.Throws<MessagePackFormatException>(() => MessagePackReader.ReadSingle(new byte[] { 0xa5, 0x41 }, out _));
    }

    private static byte[] BigEndian(float value)
    {
        var buffer = new byte[4];
        BinaryPrimitives.WriteSingleBigEndian(buffer, value);
        return buffer;
    }

    private static byte[] BigEndian(double value)
    {
        var buffer = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(buffer, value);
        return buffer;
    }
}
