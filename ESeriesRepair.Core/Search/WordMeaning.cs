namespace ESeriesRepair.Core.Search;

/// <summary>What a word of the search stands for.</summary>
/// <param name="Own">The word itself, as it was typed; null: it is not searched for.</param>
/// <param name="Parts">
/// Its English meaning. All parts must be there, each in one of its forms: "féktárcsacsere" is "brake disc", and one of
/// "replac", "renew". Empty: the word is searched for as it is.
/// </param>
public sealed record WordMeaning(string? Own, IReadOnlyList<IReadOnlyList<string>> Parts)
{
    /// <summary>The words of a search in English.</summary>
    public static IReadOnlyList<WordMeaning> AsTyped(string text) => Library.RepairLibrary.WordsOf(text).Select(w => new WordMeaning(w, [])).ToList();

    static readonly (string One, string Other)[] Opposites = [("front", "rear"), ("left", "right"), ("upper", "lower"), ("top", "bottom"), ("inner", "outer"), ("inside", "outside"), ("interior", "exterior")];

    /// <summary>
    /// The word only tells where at the car, "rear"; then this is what stands for the other place, "front". Empty: it is another
    /// word. BMW often leaves the place out of the title: "Replacing both brake discs" are the rear ones.
    /// </summary>
    internal IReadOnlyList<string> OtherPlaces
    {
        get
        {
            var words = Parts.Count == 0 ? [Own!] : Parts.Count == 1 && Own == null ? Parts[0] : [];
            var others = words.Select(w => Opposites.Where(o => o.One.Equals(w, StringComparison.OrdinalIgnoreCase)).Select(o => o.Other)
                .Concat(Opposites.Where(o => o.Other.Equals(w, StringComparison.OrdinalIgnoreCase)).Select(o => o.One)).FirstOrDefault()).ToList();
            return others.Count > 0 && !others.Contains(null) ? others.OfType<string>().ToList() : [];
        }
    }

    /// <summary>For the full text search of SQLite; every phrase is the beginning of a word.</summary>
    internal string Expression
    {
        get
        {
            var ways = new List<string>();
            if (Own != null)
                ways.Add(Quoted(Own));
            if (Parts.Count > 0)
                ways.Add($"({string.Join(" AND ", Parts.Select(p => $"({string.Join(" OR ", p.Select(Quoted))})"))})");
            return $"({string.Join(" OR ", ways)})";

            // On some pages of BMW it is a "disk"
            static string Quoted(string phrase) => $"\"{(phrase == "brake disc" ? "brake dis" : phrase)}\"*";
        }
    }

    /// <param name="text">Small letters and digits, with a space before each word.</param>
    internal bool IsIn(string text) => Own != null && Has(text, Own) || Parts.Count > 0 && Parts.All(p => p.Any(w => Has(text, w)));

    static bool Has(string text, string phrase) => text.Contains(" " + phrase, StringComparison.OrdinalIgnoreCase);
}
