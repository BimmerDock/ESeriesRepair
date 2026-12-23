using System.Text.RegularExpressions;
using ESeriesRepair.Core.Search;

namespace ESeriesRepair.Core.Library;

public enum MatchKind
{
    /// <summary>The number of the job or tool begins with it.</summary>
    Number,
    Title,
    /// <summary>Only in the text of the page.</summary>
    Text,
}

public sealed record SearchHit(Document Document, MatchKind Match);

public sealed partial class RepairLibrary
{
    /// <summary>
    /// Searches all documents: by number ("34 11 220", "3411", tools by their old and new number) and by the beginnings
    /// of words. Numbers come first, then titles, then texts; jobs before the rest.
    /// </summary>
    /// <param name="take">Which documents count, for the car.</param>
    /// <param name="meanings">What the words stand for in English; null: they are English.</param>
    public IReadOnlyList<SearchHit> Search(string text, Func<Document, bool> take, int most, IReadOnlyList<WordMeaning>? meanings = null)
    {
        var words = WordsOf(text);
        if (words.Count == 0)
            return [];
        var hits = new Dictionary<int, SearchHit>();
        bool isNumber = words.All(w => w.All(char.IsAsciiDigit));
        string compact = string.Concat(words);
        // The non-breaking space is part of some numbers
        if (char.IsAsciiDigit(compact[0]) && compact.Length >= 3)
            Add(MatchKind.Number, $"""
                SELECT {DocumentColumns} FROM {DocumentTables}
                WHERE replace(replace(d.number, ' ', ''), char(160), '') LIKE $0 OR d.kind = {(int)DocumentKind.SpecialTool} AND d.key LIKE $1
                ORDER BY d.kind, d.number, d.id
                """, compact + "%", "SWZ-SWZ-" + compact + "%");
        // A number stands in the text as it is; "34* 1* 280*" would find nearly everything
        meanings ??= WordMeaning.AsTyped(text);
        string query = isNumber ? $"\"{string.Join(' ', words)}\"" : string.Join(" AND ", meanings.Select(m => m.Expression));
        const string Found = $"SELECT {DocumentColumns} FROM document_search s JOIN document d ON d.id = s.rowid JOIN document_text t ON t.document = d.id AND t.language = 'en' WHERE document_search MATCH $0 ORDER BY d.kind <> 1, bm25(document_search, 1, 100, 0.1), d.id";
        Add(MatchKind.Title, Found, $"{{number title}} : ({query})");
        // Next, the titles that do not tell the place, unless they tell another one
        var places = meanings.Where(m => m.OtherPlaces.Count > 0).ToList();
        if (places.Count > 0 && places.Count < meanings.Count)
            Add(MatchKind.Title, Found, $"({{title}} : ({string.Join(" AND ", meanings.Except(places).Select(m => m.Expression))})) NOT ({{title}} : ({string.Join(" OR ", places.SelectMany(p => p.OtherPlaces).Select(o => $"\"{o}\""))}))");
        Add(MatchKind.Text, Found, query);
        return hits.Values.ToList();

        void Add(MatchKind match, string sql, params object[] values)
        {
            if (hits.Count >= most)
                return;
            foreach (var document in Query(sql, ReadDocument, values))
            {
                if (hits.Count < most && !hits.ContainsKey(document.Id) && take(document))
                    hits.Add(document.Id, new SearchHit(document, match));
            }
        }
    }

    /// <summary>
    /// The symptoms that are named so, each with all that is above it ("oil leak" is below "Leakage"). Those below one that was
    /// found are not told again.
    /// </summary>
    public static IReadOnlyList<Symptom> SearchSymptoms(IReadOnlyList<Symptom> symptoms, IReadOnlyList<WordMeaning> meanings)
    {
        var byId = symptoms.ToDictionary(s => s.Id);
        var names = symptoms.ToDictionary(s => s.Id, s => " " + string.Join(' ', WordsOf(s.Name)));
        return symptoms.Where(s => IsNamed(s) && !(byId.TryGetValue(s.Parent, out var above) && IsNamed(above))).ToList();

        bool IsNamed(Symptom symptom)
        {
            string path = names[symptom.Id];
            for (var at = symptom; byId.TryGetValue(at.Parent, out at);)
                path = names[at.Id] + path;
            // Without a word of its own, it would be all that is below the one that is meant
            return meanings.Count > 0 && meanings.All(m => m.IsIn(path)) && meanings.Any(m => m.IsIn(names[symptom.Id]));
        }
    }

    internal static List<string> WordsOf(string text) => Words().Matches(text).Select(m => m.Value).ToList();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();
}
