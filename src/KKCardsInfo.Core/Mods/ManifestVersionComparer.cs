namespace KKCardsInfo.Core.Mods;

/// <summary>
/// Port of Sideloader's ManifestVersionComparer so duplicate mod resolution picks
/// the same archive the game would load.
/// </summary>
public sealed class ManifestVersionComparer : IComparer<string>
{
    public int Compare(string? x, string? y) => CompareVersions(x, y);

    public static int CompareVersions(string? firstVer, string? secondVer)
    {
        firstVer = firstVer?.Trim().TrimStart('v', 'V', 'r', 'R', ' ');
        if (string.IsNullOrEmpty(firstVer)) firstVer = "0";
        secondVer = secondVer?.Trim().TrimStart('v', 'V', 'r', 'R', ' ');
        if (string.IsNullOrEmpty(secondVer)) secondVer = "0";

        if (firstVer == secondVer) return 0;

        var firstTokens = Tokenize(firstVer);
        var secondTokens = Tokenize(secondVer);
        var limit = Math.Max(firstTokens.Count, secondTokens.Count);
        for (var i = 0; i < limit; i++)
        {
            IComparable first = i < firstTokens.Count ? firstTokens[i] : 0;
            IComparable second = i < secondTokens.Count ? secondTokens[i] : 0;
            try
            {
                var result = first.CompareTo(second);
                if (result != 0)
                    return result;
            }
            catch (ArgumentException)
            {
                var s1 = first.ToString() ?? "";
                var s2 = second.ToString() ?? "";
                if (s1 == "0" && s2 != "0") return -1;
                if (s2 == "0" && s1 != "0") return 1;
                var result = string.CompareOrdinal(s1, s2);
                if (result != 0)
                    return result;
            }
        }

        return 0;
    }

    private static List<IComparable> Tokenize(string version)
    {
        var results = new List<IComparable>(2);
        foreach (var part in version.Trim().Split('.', ' ', '-', ',', '_'))
        {
            if (part.Length == 0)
            {
                results.Add(0);
                continue;
            }

            var isDigit = char.IsDigit(part[0]);
            var current = part[0].ToString();
            for (var i = 1; i < part.Length; i++)
            {
                if (isDigit == char.IsDigit(part[i]))
                {
                    current += part[i];
                }
                else
                {
                    results.Add(Parse(current));
                    current = part[i].ToString();
                    isDigit = !isDigit;
                }
            }

            results.Add(Parse(current));
        }

        return results;
    }

    private static IComparable Parse(string version) =>
        int.TryParse(version, out var result) ? (IComparable)result : version;
}
