using System.Buffers.Binary;
using System.Text;

namespace KKCardsInfo.Core.Tests.Fixtures;

internal sealed record MpRaw(byte[] Bytes);

internal static class Mp
{
    public static List<KeyValuePair<object?, object?>> Map(params (object? Key, object? Value)[] entries) =>
        entries.Select(e => new KeyValuePair<object?, object?>(e.Key, e.Value)).ToList();

    public static List<object?> Arr(params object?[] items) => items.ToList();

    public static MpRaw Raw(byte[] bytes) => new(bytes);

    public static byte[] Encode(object? value)
    {
        using var stream = new MemoryStream();
        Write(stream, value);
        return stream.ToArray();
    }

    private static void Write(Stream stream, object? value)
    {
        switch (value)
        {
            case null:
                stream.WriteByte(0xc0);
                return;
            case bool b:
                stream.WriteByte(b ? (byte)0xc3 : (byte)0xc2);
                return;
            case byte[] bytes:
                WriteBin(stream, bytes);
                return;
            case MpRaw raw:
                stream.Write(raw.Bytes, 0, raw.Bytes.Length);
                return;
            case string s:
                WriteString(stream, s);
                return;
            case int i:
                WriteInt(stream, i);
                return;
            case long l:
                WriteLong(stream, l);
                return;
            case IEnumerable<KeyValuePair<object?, object?>> map:
                WriteMap(stream, map);
                return;
            case IEnumerable<object?> list:
                WriteArray(stream, list);
                return;
            default:
                throw new NotSupportedException($"Unsupported MessagePack fixture value type {value.GetType()}.");
        }
    }

    private static void WriteInt(Stream stream, int value)
    {
        if (value is >= 0 and <= 127)
        {
            stream.WriteByte((byte)value);
            return;
        }
        if (value is >= -32 and < 0)
        {
            stream.WriteByte((byte)(sbyte)value);
            return;
        }

        stream.WriteByte(0xd2);
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteLong(Stream stream, long value)
    {
        if (value is >= int.MinValue and <= int.MaxValue)
        {
            WriteInt(stream, (int)value);
            return;
        }

        stream.WriteByte(0xd3);
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length <= 31)
        {
            stream.WriteByte((byte)(0xa0 | bytes.Length));
        }
        else if (bytes.Length <= byte.MaxValue)
        {
            stream.WriteByte(0xd9);
            stream.WriteByte((byte)bytes.Length);
        }
        else if (bytes.Length <= ushort.MaxValue)
        {
            stream.WriteByte(0xda);
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)bytes.Length);
            stream.Write(buffer);
        }
        else
        {
            throw new NotSupportedException("Fixture string too long.");
        }

        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteBin(Stream stream, byte[] bytes)
    {
        if (bytes.Length <= byte.MaxValue)
        {
            stream.WriteByte(0xc4);
            stream.WriteByte((byte)bytes.Length);
        }
        else if (bytes.Length <= ushort.MaxValue)
        {
            stream.WriteByte(0xc5);
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)bytes.Length);
            stream.Write(buffer);
        }
        else
        {
            stream.WriteByte(0xc6);
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)bytes.Length);
            stream.Write(buffer);
        }

        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteArray(Stream stream, IEnumerable<object?> items)
    {
        var list = items.ToList();
        if (list.Count <= 15)
        {
            stream.WriteByte((byte)(0x90 | list.Count));
        }
        else if (list.Count <= ushort.MaxValue)
        {
            stream.WriteByte(0xdc);
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)list.Count);
            stream.Write(buffer);
        }
        else
        {
            stream.WriteByte(0xdd);
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)list.Count);
            stream.Write(buffer);
        }

        foreach (var item in list)
            Write(stream, item);
    }

    private static void WriteMap(Stream stream, IEnumerable<KeyValuePair<object?, object?>> items)
    {
        var list = items.ToList();
        if (list.Count <= 15)
        {
            stream.WriteByte((byte)(0x80 | list.Count));
        }
        else if (list.Count <= ushort.MaxValue)
        {
            stream.WriteByte(0xde);
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)list.Count);
            stream.Write(buffer);
        }
        else
        {
            throw new NotSupportedException("Fixture map too large.");
        }

        foreach (var item in list)
        {
            Write(stream, item.Key);
            Write(stream, item.Value);
        }
    }
}
