namespace KKCardsInfo.Core.Common;

public readonly record struct FileByteRange(long Start, long Length)
{
    public long End => Start + Length;
}
