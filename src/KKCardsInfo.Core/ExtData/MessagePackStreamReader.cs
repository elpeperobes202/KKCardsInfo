using System.Buffers.Binary;
using System.Text;

namespace KKCardsInfo.Core.ExtData;

internal enum MpTokenKind
{
    Map,
    Array,
    String,
    Bin,
    Ext,
    Nil,
    Bool,
    Integer,
    UnsignedInteger,
    Float,
    Double
}

internal readonly struct MpToken
{
    public MpToken(MpTokenKind kind, long count = 0, long integer = 0, ulong unsigned = 0, double floating = 0, bool boolean = false)
    {
        Kind = kind;
        Count = count;
        Integer = integer;
        Unsigned = unsigned;
        Floating = floating;
        Boolean = boolean;
    }

    public MpTokenKind Kind { get; }
    public long Count { get; }
    public long Integer { get; }
    public ulong Unsigned { get; }
    public double Floating { get; }
    public bool Boolean { get; }
}

/// <summary>
/// Forward-only MessagePack reader over a bounded stream slice.
/// Large values can be skipped without allocating them.
/// </summary>
internal sealed class MessagePackStreamReader
{
    private const int MaxDepth = 128;
    private const int MaxCollectionCount = 2_000_000;
    private const int MaxAllocatedStringBytes = 16 * 1024 * 1024;
    private const int MaxAllocatedBinaryBytes = 32 * 1024 * 1024;

    private readonly Stream _stream;
    private readonly long _start;
    private readonly long _length;
    private readonly byte[] _buffer;
    private long _position;
    private long _bufferOffset = -1;
    private int _bufferCount;

    public MessagePackStreamReader(Stream stream, long start, long length, int bufferSize = 64 * 1024)
    {
        if (start < 0 || length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        _stream = stream;
        _start = start;
        _length = length;
        _buffer = new byte[Math.Max(1024, bufferSize)];
    }

    public long Position => _position;
    public long Remaining => _length - _position;

    private void EnsureBuffer()
    {
        if (_position >= _bufferOffset && _position < _bufferOffset + _bufferCount)
            return;
        if (_position >= _length)
            throw new MessagePackFormatException("Unexpected end of MessagePack data.");

        _stream.Position = _start + _position;
        var toRead = (int)Math.Min(_buffer.Length, _length - _position);
        var read = _stream.Read(_buffer, 0, toRead);
        if (read <= 0)
            throw new MessagePackFormatException("Unexpected end of MessagePack data.");
        _bufferOffset = _position;
        _bufferCount = read;
    }

    public byte ReadByte()
    {
        EnsureBuffer();
        var index = (int)(_position - _bufferOffset);
        if (index < 0 || index >= _bufferCount)
            throw new MessagePackFormatException("Unexpected end of MessagePack data.");
        _position++;
        return _buffer[index];
    }

    private uint ReadUInt32BigEndian()
    {
        var bytes = ReadBytes(4);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    private ulong ReadUInt64BigEndian()
    {
        var bytes = ReadBytes(8);
        return BinaryPrimitives.ReadUInt64BigEndian(bytes);
    }

    private int ReadLength32()
    {
        var length = ReadUInt32BigEndian();
        if (length > int.MaxValue)
            throw new MessagePackFormatException("MessagePack length is too large.");
        return (int)length;
    }

    public MpToken ReadHeader()
    {
        var code = ReadByte();
        if (code <= 0x7f)
            return new MpToken(MpTokenKind.Integer, integer: code);
        if (code >= 0xe0)
            return new MpToken(MpTokenKind.Integer, integer: (sbyte)code);
        if (code >= 0xa0 && code <= 0xbf)
            return new MpToken(MpTokenKind.String, count: code & 0x1f);
        if (code >= 0x90 && code <= 0x9f)
            return ArrayToken(code & 0x0f);
        if (code >= 0x80 && code <= 0x8f)
            return MapToken(code & 0x0f);

        switch (code)
        {
            case 0xc0: return new MpToken(MpTokenKind.Nil);
            case 0xc2: return new MpToken(MpTokenKind.Bool, boolean: false);
            case 0xc3: return new MpToken(MpTokenKind.Bool, boolean: true);
            case 0xc4: return new MpToken(MpTokenKind.Bin, count: ReadByte());
            case 0xc5: return new MpToken(MpTokenKind.Bin, count: BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xc6: return new MpToken(MpTokenKind.Bin, count: ReadLength32());
            case 0xc7: return new MpToken(MpTokenKind.Ext, count: ReadByte());
            case 0xc8: return new MpToken(MpTokenKind.Ext, count: BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xc9: return new MpToken(MpTokenKind.Ext, count: ReadLength32());
            case 0xca: return new MpToken(MpTokenKind.Float, floating: BinaryPrimitives.ReadSingleBigEndian(ReadBytes(4)));
            case 0xcb: return new MpToken(MpTokenKind.Double, floating: BinaryPrimitives.ReadDoubleBigEndian(ReadBytes(8)));
            case 0xcc: return new MpToken(MpTokenKind.Integer, integer: ReadByte());
            case 0xcd: return new MpToken(MpTokenKind.Integer, integer: BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xce: return new MpToken(MpTokenKind.Integer, integer: ReadUInt32BigEndian());
            case 0xcf:
            {
                var value = ReadUInt64BigEndian();
                return value <= long.MaxValue
                    ? new MpToken(MpTokenKind.Integer, integer: (long)value)
                    : new MpToken(MpTokenKind.UnsignedInteger, unsigned: value);
            }
            case 0xd0: return new MpToken(MpTokenKind.Integer, integer: (sbyte)ReadByte());
            case 0xd1: return new MpToken(MpTokenKind.Integer, integer: BinaryPrimitives.ReadInt16BigEndian(ReadBytes(2)));
            case 0xd2: return new MpToken(MpTokenKind.Integer, integer: BinaryPrimitives.ReadInt32BigEndian(ReadBytes(4)));
            case 0xd3: return new MpToken(MpTokenKind.Integer, integer: BinaryPrimitives.ReadInt64BigEndian(ReadBytes(8)));
            case 0xd4: return new MpToken(MpTokenKind.Ext, count: 1);
            case 0xd5: return new MpToken(MpTokenKind.Ext, count: 2);
            case 0xd6: return new MpToken(MpTokenKind.Ext, count: 4);
            case 0xd7: return new MpToken(MpTokenKind.Ext, count: 8);
            case 0xd8: return new MpToken(MpTokenKind.Ext, count: 16);
            case 0xd9: return new MpToken(MpTokenKind.String, count: ReadByte());
            case 0xda: return new MpToken(MpTokenKind.String, count: BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xdb: return new MpToken(MpTokenKind.String, count: ReadLength32());
            case 0xdc: return ArrayToken(BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xdd: return ArrayToken(ReadUInt32BigEndian());
            case 0xde: return MapToken(BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2)));
            case 0xdf: return MapToken(ReadUInt32BigEndian());
            default:
                throw new MessagePackFormatException($"Unsupported MessagePack code 0x{code:x2}.");
        }
    }

    private static MpToken ArrayToken(long count)
    {
        if (count < 0 || count > MaxCollectionCount)
            throw new MessagePackFormatException("Array too large.");
        return new MpToken(MpTokenKind.Array, count: count);
    }

    private static MpToken MapToken(long count)
    {
        if (count < 0 || count > MaxCollectionCount)
            throw new MessagePackFormatException("Map too large.");
        return new MpToken(MpTokenKind.Map, count: count);
    }

    public void Skip(long byteCount)
    {
        if (byteCount < 0 || byteCount > Remaining)
            throw new MessagePackFormatException("MessagePack length exceeds available data.");
        _position += byteCount;
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0 || count > Remaining)
            throw new MessagePackFormatException("MessagePack length exceeds available data.");
        var result = new byte[count];
        var copied = 0;
        while (copied < count)
        {
            EnsureBuffer();
            var available = (int)Math.Min(count - copied, _bufferOffset + _bufferCount - _position);
            if (available <= 0)
                throw new MessagePackFormatException("Unexpected end of MessagePack data.");
            Buffer.BlockCopy(_buffer, (int)(_position - _bufferOffset), result, copied, available);
            _position += available;
            copied += available;
        }
        return result;
    }

    public string ReadString(int byteCount)
    {
        if (byteCount > MaxAllocatedStringBytes)
            throw new MessagePackFormatException("String payload is too large.");
        return Encoding.UTF8.GetString(ReadBytes(byteCount));
    }

    public void SkipPayload(MpToken token)
    {
        switch (token.Kind)
        {
            case MpTokenKind.String:
            case MpTokenKind.Bin:
                Skip(token.Count);
                break;
            case MpTokenKind.Ext:
                Skip(1 + token.Count);
                break;
        }
    }

    public void SkipValue(int depth, Action<long, long>? onBinary = null)
    {
        if (depth > MaxDepth)
            throw new MessagePackFormatException("MessagePack nesting is too deep.");

        var token = ReadHeader();
        switch (token.Kind)
        {
            case MpTokenKind.String:
                Skip(token.Count);
                break;
            case MpTokenKind.Bin:
            {
                var dataStart = _position;
                Skip(token.Count);
                onBinary?.Invoke(dataStart, token.Count);
                break;
            }
            case MpTokenKind.Ext:
                Skip(1 + token.Count);
                break;
            case MpTokenKind.Array:
                for (var i = 0L; i < token.Count; i++)
                    SkipValue(depth + 1, onBinary);
                break;
            case MpTokenKind.Map:
                for (var i = 0L; i < token.Count; i++)
                {
                    SkipValue(depth + 1, onBinary);
                    SkipValue(depth + 1, onBinary);
                }
                break;
        }
    }

    public object? ReadValue(int depth)
    {
        if (depth > MaxDepth)
            throw new MessagePackFormatException("MessagePack nesting is too deep.");

        var token = ReadHeader();
        switch (token.Kind)
        {
            case MpTokenKind.Nil: return null;
            case MpTokenKind.Bool: return token.Boolean;
            case MpTokenKind.Integer: return token.Integer;
            case MpTokenKind.UnsignedInteger: return token.Unsigned;
            case MpTokenKind.Float:
            case MpTokenKind.Double: return token.Floating;
            case MpTokenKind.String:
                return ReadString(checked((int)token.Count));
            case MpTokenKind.Bin:
            {
                if (token.Count > MaxAllocatedBinaryBytes)
                    throw new MessagePackFormatException("Binary payload is too large.");
                return ReadBytes((int)token.Count);
            }
            case MpTokenKind.Ext:
            {
                if (token.Count > MaxAllocatedBinaryBytes)
                    throw new MessagePackFormatException("Ext payload is too large.");
                var typeCode = (sbyte)ReadByte();
                return new MpExt(typeCode, ReadBytes((int)token.Count));
            }
            case MpTokenKind.Array:
            {
                var list = new List<object?>(Math.Min((int)token.Count, 1024));
                for (var i = 0L; i < token.Count; i++)
                    list.Add(ReadValue(depth + 1));
                return list;
            }
            case MpTokenKind.Map:
            {
                var map = new MpMap();
                for (var i = 0L; i < token.Count; i++)
                {
                    var key = ReadValue(depth + 1);
                    var value = ReadValue(depth + 1);
                    map.Add(key, value);
                }
                return map;
            }
            default:
                throw new MessagePackFormatException("Unsupported MessagePack token.");
        }
    }
}
