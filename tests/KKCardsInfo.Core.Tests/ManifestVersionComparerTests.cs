using KKCardsInfo.Core.Mods;
using Xunit;

namespace KKCardsInfo.Core.Tests;

public class ManifestVersionComparerTests
{
    [Theory]
    [InlineData("1.2", "1.10", -1)]
    [InlineData("2.0", "1.9.9", 1)]
    [InlineData("1.0", "1.0.0", 0)]
    [InlineData("v1.0", "1.0", 0)]
    [InlineData("r2", "2", 0)]
    [InlineData("", "0", 0)]
    [InlineData("1.0a", "1.0b", -1)]
    [InlineData("1.0", "1.0-beta", -1)]
    [InlineData("3", "2.999", 1)]
    public void Compares_versions_like_sideloader(string first, string second, int expected)
    {
        Assert.Equal(expected, Math.Sign(ManifestVersionComparer.CompareVersions(first, second)));
        Assert.Equal(-expected, Math.Sign(ManifestVersionComparer.CompareVersions(second, first)));
    }

    [Fact]
    public void Implements_generic_comparer()
    {
        var list = new[] { "1.0", "1.10", "1.2", "2.0" };
        Array.Sort(list, new ManifestVersionComparer());
        Assert.Equal(new[] { "1.0", "1.2", "1.10", "2.0" }, list);
    }
}
