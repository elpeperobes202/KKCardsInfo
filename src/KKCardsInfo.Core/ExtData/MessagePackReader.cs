using System.Buffers.Binary;
using System.Text;

namespace KKCardsInfo.Core.ExtData;

public sealed record MpExt(int TypeCode, byte[] Data);

public sealed class MpMap
{
    private readonly List<KeyValuePair<object?, object?>> _entries = new();

    public IReadOnlyList<KeyValuePair<object?, object?>> Entries => _entries;

    public int Count => _entries.Count;

    public void Add(object? key, object? value) => _entries.Add(new KeyValuePair<object?, object?>(key, value));

    public bool TryGet(string key, out object? value)
    {
        foreach (var entry in _entries)
        {
            if (entry.Key is string s && string.Equals(s, key, StringComparison.OrdinalIgnoreCase))
            {
                value = entry.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    public bool TryGet(int key, out object? value)
    {
        foreach (var entry in _entries)
        {
            if (entry.Key is not null && Convert.ToInt64(entry.Key) == key)
            {
                value = entry.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    public object? Get(string key) => TryGet(key, out var value) ? value : null;

    public string? GetString(string key) => Get(key) as string;

    public bool Has(string key) => TryGet(key, out _);
}

public sealed class MessagePackFormatException : Exception
{
    public MessagePackFormatException(string message) : base(message)
    {
    }
}

/// <summary>
/// Minimal, dependency-free MessagePack reader used for card and mod extended data.
/// Supports every MessagePack type; values are decoded into plain CLR objects.
/// </summary>
public sealed class MessagePackReader
{
    private const int MaxDepth = 128;
    private const int MaxCollectionCount = 2_000_000;

    private readonly byte[] _data;
    private readonly int _end;
    private int _position;

    public int Position => _position;

    public int Remaining => _end - _position;

    private MessagePackReader(byte[] data, int start, int length)
    {
        if (start < 0 || length < 0 || start + length > data.Length)
            throw new ArgumentOutOfRangeException(nameof(length));
        _data = data;
        _position = start;
        _end = start + length;
    }

    public static object? ReadSingle(byte[] data, out int bytesConsumed)
    {
        var reader = new MessagePackReader(data, 0, data.Length);
        var value = reader.ReadValue(0);
        bytesConsumed = reader._position;
        return value;
    }

    public static object? ReadSingle(byte[] data, int offset, int length, out int bytesConsumed)
    {
        var reader = new MessagePackReader(data, offset, length);
        var value = reader.ReadValue(0);
        bytesConsumed = reader._position - offset;
        return value;
    }

    private byte ReadByte()
    {
        if (_position >= _end)
            throw new MessagePackFormatException("Unexpected end of MessagePack data.");
        return _data[_position++];
    }

    private ReadOnlySpan<byte> ReadSpan(int count)
    {
        if (count < 0 || count > _end - _position)
            throw new MessagePackFormatException("MessagePack length exceeds available data.");
        var span = _data.AsSpan(_position, count);
        _position += count;
        return span;
    }

    private object? ReadValue(int depth)
    {
        if (depth > MaxDepth)
            throw new MessagePackFormatException("MessagePack nesting is too deep.");

        var code = ReadByte();

        if (code <= 0x7f)
            return (long)code;
        if (code >= 0xe0)
            return (long)(sbyte)code;
        if (code >= 0xa0 && code <= 0xbf)
            return ReadUtf8(code & 0x1f);
        if (code >= 0x90 && code <= 0x9f)
            return ReadArray(code & 0x0f, depth);
        if (code >= 0x80 && code <= 0x8f)
            return ReadMap(code & 0x0f, depth);

        switch (code)
        {
            case 0xc0: return null;
            case 0xc2: return false;
            case 0xc3: return true;
            case 0xc4: return ReadSpan(ReadByte()).ToArray();
            case 0xc5: return ReadSpan(BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2))).ToArray();
            case 0xc6:
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
                if (length > int.MaxValue) throw new MessagePackFormatException("Binary payload too large.");
                return ReadSpan((int)length).ToArray();
            }
            case 0xc7: return ReadExt(ReadByte());
            case 0xc8: return ReadExt(BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2)));
            case 0xc9:
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
                if (length > int.MaxValue) throw new MessagePackFormatException("Ext payload too large.");
                return ReadExt((int)length);
            }
            case 0xca: return BinaryPrimitives.ReadSingleBigEndian(ReadSpan(4));
            case 0xcb: return BinaryPrimitives.ReadDoubleBigEndian(ReadSpan(8));
            case 0xcc: return (long)ReadByte();
            case 0xcd: return (long)BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2));
            case 0xce: return (long)BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
            case 0xcf: return ReadUInt64();
            case 0xd0: return (long)(sbyte)ReadByte();
            case 0xd1: return (long)BinaryPrimitives.ReadInt16BigEndian(ReadSpan(2));
            case 0xd2: return (long)BinaryPrimitives.ReadInt32BigEndian(ReadSpan(4));
            case 0xd3: return BinaryPrimitives.ReadInt64BigEndian(ReadSpan(8));
            case 0xd4: return ReadFixExt(1);
            case 0xd5: return ReadFixExt(2);
            case 0xd6: return ReadFixExt(4);
            case 0xd7: return ReadFixExt(8);
            case 0xd8: return ReadFixExt(16);
            case 0xd9: return ReadUtf8(ReadByte());
            case 0xda: return ReadUtf8(BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2)));
            case 0xdb:
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
                if (length > int.MaxValue) throw new MessagePackFormatException("String payload too large.");
                return ReadUtf8((int)length);
            }
            case 0xdc: return ReadArray(BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2)), depth);
            case 0xdd:
            {
                var count = BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
                if (count > MaxCollectionCount) throw new MessagePackFormatException("Array too large.");
                return ReadArray((int)count, depth);
            }
            case 0xde: return ReadMap(BinaryPrimitives.ReadUInt16BigEndian(ReadSpan(2)), depth);
            case 0xdf:
            {
                var count = BinaryPrimitives.ReadUInt32BigEndian(ReadSpan(4));
                if (count > MaxCollectionCount) throw new MessagePackFormatException("Map too large.");
                return ReadMap((int)count, depth);
            }
            default:
                throw new MessagePackFormatException($"Unsupported MessagePack code 0x{code:x2}.");
        }
    }

    private object ReadUInt64()
    {
        var value = BinaryPrimitives.ReadUInt64BigEndian(ReadSpan(8));
        return value <= long.MaxValue ? (long)value : value;
    }

    private string ReadUtf8(int length)
    {
        if (length < 0)
            throw new MessagePackFormatException("Negative string length.");
        if (length > _end - _position)
            throw new MessagePackFormatException("String length exceeds available data.");
        var span = ReadSpan(length);
        return Encoding.UTF8.GetString(span);
    }

    private List<object?> ReadArray(int count, int depth)
    {
        if (count < 0 || count > MaxCollectionCount)
            throw new MessagePackFormatException("Array too large.");
        var list = new List<object?>(Math.Min(count, 1024));
        for (var i = 0; i < count; i++)
            list.Add(ReadValue(depth + 1));
        return list;
    }

    private MpMap ReadMap(int count, int depth)
    {
        if (count < 0 || count > MaxCollectionCount)
            throw new MessagePackFormatException("Map too large.");
        var map = new MpMap();
        for (var i = 0; i < count; i++)
        {
            var key = ReadValue(depth + 1);
            var value = ReadValue(depth + 1);
            map.Add(key, value);
        }
        return map;
    }

    private MpExt ReadFixExt(int length)
    {
        var typeCode = (sbyte)ReadByte();
        return new MpExt(typeCode, ReadSpan(length).ToArray());
    }

    private MpExt ReadExt(int length)
    {
        if (length < 0 || length > _end - _position - 1)
            throw new MessagePackFormatException("Ext length exceeds available data.");
        var typeCode = (sbyte)ReadByte();
        return new MpExt(typeCode, ReadSpan(length).ToArray());
    }
}
