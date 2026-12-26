using System.Text;
using KKCardsInfo.Core.Cards;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class Lz4BlockTests
{
    [Fact]
    public void Decompresses_literals_and_overlapping_matches()
    {
        // Literals "abc" followed by a 9-byte back-reference to offset 3.
        var block = new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 0x03, 0x00 };

        var output = Lz4Block.Decompress(block, 12);

        Assert.Equal("abcabcabcabc", Encoding.ASCII.GetString(output));
    }

    [Fact]
    public void Decompresses_extended_match_length_with_overlap()
    {
        // Literals "ab", match nibble 15 + one extra byte (0) => 19-byte match at offset 2.
        var block = new byte[] { 0x2F, (byte)'a', (byte)'b', 0x02, 0x00, 0x00 };

        var output = Lz4Block.Decompress(block, 21);

        Assert.Equal(string.Concat(Enumerable.Repeat("ab", 10)) + "a", Encoding.ASCII.GetString(output));
    }

    [Fact]
    public void Decompresses_multiple_sequences_and_rejects_invalid_blocks()
    {
        // "abcd" literal, match offset 4 length 5 => "abcdabcda", then literal 'z'.
        var block = new byte[] { 0x41, (byte)'a', (byte)'b', (byte)'c', (byte)'d', 0x04, 0x00, 0x10, (byte)'z' };
        Assert.Equal("abcdabcdaz", Encoding.ASCII.GetString(Lz4Block.Decompress(block, 10)));

        Assert.Throws<InvalidDataException>(() => Lz4Block.Decompress(new byte[] { 0x10, (byte)'a', 0x00, 0x00 }, 5));
        Assert.Throws<InvalidDataException>(() => Lz4Block.Decompress(new byte[] { 0x10, (byte)'a' }, 2));
        Assert.Throws<InvalidDataException>(() => Lz4Block.Decompress(Array.Empty<byte>(), 1));
        Assert.Throws<InvalidDataException>(() => Lz4Block.Decompress(new byte[] { 0x10, (byte)'a', 0x02, 0x00 }, 5));
    }
}
