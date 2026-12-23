using System.Text.RegularExpressions;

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
    public IReadOnlyList<SearchHit> Search(string text, Func<Document, bool> take, int most)
    {
        var words = Words().Matches(text).Select(m => m.Value).ToList();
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
        string query = isNumber ? $"\"{string.Join(' ', words)}\"" : string.Join(' ', words.Select(w => $"\"{w}\"*"));
        const string Found = $"SELECT {DocumentColumns} FROM document_search s JOIN document d ON d.id = s.rowid JOIN document_text t ON t.document = d.id AND t.language = 'en' WHERE document_search MATCH $0 ORDER BY d.kind <> 1, bm25(document_search, 1, 10, 1), d.id";
        Add(MatchKind.Title, Found, $"{{number title}} : ({query})");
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

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();
}
