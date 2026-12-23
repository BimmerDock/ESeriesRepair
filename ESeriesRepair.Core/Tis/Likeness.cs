using System.Text.RegularExpressions;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Core.Tis;

/// <summary>
/// Tells whether two pages are editions of the same document, though BMW translated it again: "Rear light unit" became "Rear
/// light cluster". Careful: a page too many does no harm, but one that is missing does.
/// </summary>
sealed partial class Likeness
{
    /// <summary>What changes the meaning of a title, by what it stands for.</summary>
    static readonly Dictionary<string, string> Telling = new[]
    {
        "left", "right", "front", "rear", "inner", "outer", "manual", "electric", "automatic", "sport", "overdrive", "awd",
        "upper=upper top", "lower=lower bottom", "sedan=sedan saloon sal lim", "touring=touring tour wagon", "convertible=convertible cabrio", "coupe=coupe coupé coup", "compact=compact comp",
    }.Select(g => g.Split('=')).SelectMany(g => g[^1].Split(' ').Select(w => (Word: w, Means: g[0]))).ToDictionary(w => w.Word, w => w.Means);

    readonly HashSet<string> words, codes, telling;
    readonly bool isJob;

    /// <param name="title">With what the library shows as its variant.</param>
    public Likeness(DocumentKind kind, string title)
    {
        isJob = kind is DocumentKind.Repair or DocumentKind.RepairNote;
        string text = title.ToLowerInvariant().Replace("sports wagon", "wagon", StringComparison.Ordinal).Replace("mech", "manual", StringComparison.Ordinal);
        words = Word().Matches(text).Select(m => m.Value).ToHashSet();
        telling = words.Select(w => Telling.GetValueOrDefault(w)).OfType<string>().ToHashSet();
        // The chassis is no code: the car tells it already
        codes = Code().Matches(text).Select(m => m.Value).Where(c => !Chassis().IsMatch(c)).ToHashSet();
    }

    /// <summary>Whether the titles allow it; the texts have to be compared then.</summary>
    /// <param name="older">Of the TIS.</param>
    public static bool MayBe(Likeness older, Likeness newer) =>
        older.codes.IsSubsetOf(newer.codes) && older.telling.SetEquals(newer.telling) && (!older.isJob || newer.codes.SetEquals(older.codes) && Share(older.words, newer.words) >= 0.5);

    /// <param name="older">The words of the page of the TIS.</param>
    public bool IsSame(string older, string newer)
    {
        var numbers = (Older: NumbersOf(older), Newer: NumbersOf(newer));
        // Values are not translated
        if (!isJob)
            return numbers.Older.Count >= 4 && Share(numbers.Older, numbers.Newer) >= 0.7;
        return Share(WordsOf(older), WordsOf(newer)) >= 0.75 && (numbers.Older.Count < 4 || Share(numbers.Older, numbers.Newer) >= 0.5);
    }

    static HashSet<string> NumbersOf(string text) => Number().Matches(text.Replace(',', '.')).Select(m => m.Value).ToHashSet();

    static HashSet<string> WordsOf(string text) => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length > 3).ToHashSet();

    static double Share(HashSet<string> a, HashSet<string> b)
    {
        int both = a.Count(b.Contains);
        return both == 0 ? 0 : both / (double)(a.Count + b.Count - both);
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    // N52K, 260/5, 03/2003, B30
    [GeneratedRegex(@"[\p{L}]*\d[\p{L}\d/.-]*")]
    private static partial Regex Code();

    [GeneratedRegex(@"^[efr]\d\d(/\d+)?$")]
    private static partial Regex Chassis();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex Number();
}
