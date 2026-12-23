using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ESeriesRepair.Core.Search;

/// <summary>
/// Hungarian words of the workshop with what BMW calls them in English, so that the English documents are found with them.
/// Accents do not matter, nor do the usual endings, and words that are put together are taken apart.
/// </summary>
public static partial class HungarianWords
{
    const int ShortestStart = 4, MostStarts = 4;

    static readonly Dictionary<string, string[]> Meanings = Read();

    /// <summary>The words that say nothing about what is looked for.</summary>
    static readonly HashSet<string> Fillers = ["a", "az", "es", "egy", "is", "van", "vagy", "meg", "nel", "nal", "hogy", "kell", "auto", "kocsi"];

    /// <summary>The endings, without their accents: "-kat", "-jának", "-ban", "-hoz".</summary>
    [GeneratedRegex(@"^(j?[aeo]i?|i)?(k|[aeo]k)?(t|[aeo]t|b[ae]n|b[oe]l|b[ae]|h[oe]z|n[ae]l|n|[aeo]n|r[ae]|r[oe]l|t[oe]l|.[ae]l|n[ae]k|s|[aeo]s|ig|ert)?$")]
    private static partial Regex Ending();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();

    internal static IEnumerable<(string Hungarian, IReadOnlyList<string> English)> All => Meanings.Select(m => (m.Key, (IReadOnlyList<string>)m.Value));

    /// <summary>The words of a search, those of Hungarian with their meaning.</summary>
    public static IReadOnlyList<WordMeaning> Translate(string text)
    {
        var words = Words().Matches(text).Select(m => m.Value).ToList();
        var result = new List<WordMeaning>();
        for (int i = 0; i < words.Count; i++)
        {
            // "nem indul" means something only together
            if (i + 1 < words.Count && Whole(Plain(words[i]) + " " + Plain(words[i + 1])) is { } both)
            {
                result.Add(new WordMeaning(null, [both]));
                i++;
                continue;
            }
            result.Add(Translate(words[i], Plain(words[i])));
        }
        var telling = result.Where((m, _) => m.Own == null || !Fillers.Contains(Plain(m.Own))).ToList();
        return telling.Count > 0 ? telling : result;
    }

    static WordMeaning Translate(string word, string plain)
    {
        if (plain.Length < 3 || plain.Any(char.IsAsciiDigit) || Fillers.Contains(plain))
            return new WordMeaning(word, []);
        if (Whole(plain) is { } whole)
            return new WordMeaning(null, [whole]);
        if (Apart(plain) is { } parts)
            return new WordMeaning(word, parts);
        // It is still being typed
        if (plain.Length >= ShortestStart && Meanings.Keys.Where(k => k.StartsWith(plain, StringComparison.Ordinal)).OrderBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).Take(MostStarts).ToList() is { Count: > 0 } starts)
            return new WordMeaning(word, [starts.SelectMany(s => Meanings[s]).Distinct().ToList()]);
        return new WordMeaning(word, []);
    }

    /// <summary>A word of the list, with or without an ending; the longest that fits.</summary>
    static string[]? Whole(string plain)
    {
        for (int length = plain.Length; length >= 3; length--)
        {
            if (Meanings.TryGetValue(plain[..length], out string[]? meaning) && (length == plain.Length || Ending().IsMatch(plain[length..])))
                return meaning;
        }
        return null;
    }

    /// <summary>"fektarcsacsere": "fektarcsa" and "csere". The first part is as long as possible.</summary>
    static List<IReadOnlyList<string>>? Apart(string plain)
    {
        for (int length = plain.Length - 3; length >= 3; length--)
        {
            if (!Meanings.TryGetValue(plain[..length], out string[]? first))
                continue;
            if (Whole(plain[length..]) is { } last)
                return [first, last];
            if (Apart(plain[length..]) is { } rest)
                return [first, .. rest];
        }
        return null;
    }

    /// <summary>"Féktárcsa" → "fektarcsa"</summary>
    static string Plain(string text) => string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    static Dictionary<string, string[]> Read()
    {
        var all = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string line in List.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] sides = line.Split('=', StringSplitOptions.TrimEntries);
            string[] english = sides[1].Split(',', StringSplitOptions.TrimEntries);
            // Without the accents two of them can be the same
            foreach (string hungarian in sides[0].Split(',', StringSplitOptions.TrimEntries).Select(Plain))
                all[hungarian] = [.. all.GetValueOrDefault(hungarian, []).Union(english)];
        }
        return all;
    }
}
