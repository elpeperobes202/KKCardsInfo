namespace KKCardsInfo.Core.Cards;

/// <summary>
/// Small LZ4 block decompressor for legacy compressed card blocks (e.g. Parameter).
/// Implements the standard raw LZ4 block format without the frame header.
/// </summary>
internal static class Lz4Block
{
    public static byte[] Decompress(ReadOnlySpan<byte> input, int expectedLength)
    {
        if (expectedLength < 0 || expectedLength > 64 * 1024 * 1024)
            throw new InvalidDataException("Invalid LZ4 output length.");

        var output = new byte[expectedLength];
        var inputPos = 0;
        var outputPos = 0;

        while (inputPos < input.Length)
        {
            var token = input[inputPos++];

            var literalLength = token >> 4;
            if (literalLength == 15)
            {
                int extra;
                do
                {
                    if (inputPos >= input.Length)
                        throw new InvalidDataException("Truncated LZ4 literal length.");
                    extra = input[inputPos++];
                    literalLength += extra;
                } while (extra == 255);
            }

            if (inputPos + literalLength > input.Length || outputPos + literalLength > expectedLength)
                throw new InvalidDataException("LZ4 literals exceed output buffer.");

            input.Slice(inputPos, literalLength).CopyTo(output.AsSpan(outputPos, literalLength));
            inputPos += literalLength;
            outputPos += literalLength;

            if (inputPos >= input.Length)
                break;

            if (inputPos + 2 > input.Length)
                throw new InvalidDataException("Truncated LZ4 match offset.");
            var offset = input[inputPos] | (input[inputPos + 1] << 8);
            inputPos += 2;

            if (offset == 0 || offset > outputPos)
                throw new InvalidDataException("Invalid LZ4 match offset.");

            var matchLength = token & 0x0F;
            if (matchLength == 15)
            {
                int extra;
                do
                {
                    if (inputPos >= input.Length)
                        throw new InvalidDataException("Truncated LZ4 match length.");
                    extra = input[inputPos++];
                    matchLength += extra;
                } while (extra == 255);
            }

            matchLength += 4;
            if (outputPos + matchLength > expectedLength)
                throw new InvalidDataException("LZ4 match exceeds output buffer.");

            var matchPos = outputPos - offset;
            for (var i = 0; i < matchLength; i++)
                output[outputPos++] = output[matchPos++];
        }

        if (outputPos != expectedLength)
            throw new InvalidDataException("LZ4 output length mismatch.");

        return output;
    }
}
