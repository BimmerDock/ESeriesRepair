using ESeriesRepair.Core.Books;

namespace ESeriesRepair.Core.Library;

/// <summary>What a library has from one of its sources, and what is missing.</summary>
/// <param name="Lacking">Documents that the source lists, but has no text or picture for: nothing can bring them.</param>
/// <param name="Failed">What is there but could not be read, or books that were not in the folder: worth another try.</param>
public sealed record SourceContents(DocumentSource Source, string Version, string Date, int Documents, int Pictures, IReadOnlyList<string> Lacking, IReadOnlyList<string> Failed)
{
    /// <summary>The TIS was added by an app that did not know its tree of symptoms yet.</summary>
    public bool LacksSymptoms { get; init; }

    public bool IsComplete => Documents > 0 && Failed.Count == 0 && !LacksSymptoms;
}

public sealed partial class RepairLibrary
{
    /// <summary>Source by source, as far as they were read in.</summary>
    public IReadOnlyList<SourceContents> Contents()
    {
        var documents = Query("SELECT source, COUNT(*) FROM document GROUP BY source", r => (r.GetInt32(0), r.GetInt32(1))).ToDictionary(d => d.Item1, d => d.Item2);
        var pictures = Query("SELECT d.source, COUNT(DISTINCT u.picture) FROM document_picture u JOIN document d ON d.id = u.document GROUP BY d.source", r => (r.GetInt32(0), r.GetInt32(1)))
            .ToDictionary(p => p.Item1, p => p.Item2);
        var problems = Problems.ToLookup(p => SourceOf(p.Item));
        return Query("SELECT id, version, date FROM source ORDER BY id", r => (Source: (DocumentSource)r.GetInt32(0), Version: r.GetString(1), Date: r.GetString(2))).Select(s =>
        {
            var failed = problems[s.Source].Where(p => !IsLacking(p)).Select(p => $"{p.Item}: {p.Message}").ToList();
            if (s.Source == DocumentSource.Book)
                failed.AddRange(BookFolder.MissingFrom(Query("SELECT key FROM document WHERE source = $0", r => r.GetString(0), (int)DocumentSource.Book)));
            return new SourceContents(s.Source, s.Version, s.Date, documents.GetValueOrDefault((int)s.Source), pictures.GetValueOrDefault((int)s.Source),
                problems[s.Source].Where(IsLacking).Select(p => p.Item).ToList(), failed) { LacksSymptoms = s.Source == DocumentSource.Tis && !HasSymptoms };
        }).ToList();
    }

    /// <summary>The import says so when ISTA itself has nothing.</summary>
    static bool IsLacking(BuildProblem problem) => problem.Message is LibraryBuilder.NoText or LibraryBuilder.NoPicture;

    static DocumentSource SourceOf(string item) =>
        item.StartsWith("TIS ", StringComparison.Ordinal) ? DocumentSource.Tis : item.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ? DocumentSource.Book : DocumentSource.Ista;
}
