using BimmerDock.Ista;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Core.Books;

enum BookKind
{
    /// <summary>A repair manual with a page number like "12-14/3", which names main group and subgroup.</summary>
    Manual,
    /// <summary>Test plans, each with its name at the top.</summary>
    Plans,
    /// <summary>One document.</summary>
    Whole,
    /// <summary>Only one job of it is in no newer source.</summary>
    Job,
}

/// <param name="File">The end of the path.</param>
/// <param name="Name">What the reader is told about the origin.</param>
/// <param name="Job">The number of the only job that counts.</param>
sealed record KnownBook(string File, BookKind Kind, string Name, CarFit Fit, string Job = "");

/// <param name="Path">Where it is.</param>
sealed record FoundBook(KnownBook Book, string Path);

/// <summary>
/// The collection "BMW Technical Documentation" (1996–2000) as PDF files. Most of it is wiring diagrams, or in ISTA and the
/// TIS in a newer edition. Only the books that are in neither, or for the most part not (E31), are read.
/// </summary>
public sealed class BookFolder
{
    static readonly KnownBook[] Known =
    [
        E31("11motor/m60_62/rep_01.pdf", "M60", "M62"),
        E31("11motor/m73/rep_02.pdf", "M73"),
        E31("12motore/rep_03.pdf"),
        E31("13kstauf/rep_04.pdf"),
        E31("16kstver/rep_05.pdf"),
        E31("18auspuf/rep_06.pdf"),
        E31("23gtmec/rep_07.pdf"),
        E31("24gtaut/rep_08.pdf"),
        E31("25schalt/rep_09.pdf"),
        E31("61elallg/rep_10.pdf"),
        E31("62instr/rep_11.pdf"),
        new("diag/ms42test.pdf", BookKind.Plans, "DME MS42 (M52TU)", Ms42),
        new("diag/table.pdf", BookKind.Whole, "DME MS42 (M52TU)", Ms42),
        new("e36/repinstr/61elallg/rep_21.pdf", BookKind.Job, "E36 repair manual", For(["E36"]), "6121011"),
    ];

    BookFolder(string folder, IReadOnlyList<FoundBook> books)
    {
        Folder = folder;
        Books = books;
    }

    public string Folder { get; }

    internal IReadOnlyList<FoundBook> Books { get; }

    /// <summary>Looks in all folders below too; null: none of the books is there.</summary>
    public static BookFolder? Find(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        var files = Directory.EnumerateFiles(folder, "*.pdf", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, MaxRecursionDepth = 12 })
            .Select(f => (Path: f, Plain: "/" + Path.GetRelativePath(folder, f).Replace('\\', '/'))).OrderBy(f => f.Plain, StringComparer.OrdinalIgnoreCase).ToList();
        var books = Known.Select(k => (Book: k, files.FirstOrDefault(f => f.Plain.EndsWith("/" + k.File, StringComparison.OrdinalIgnoreCase)).Path)).Where(b => b.Path != null).Select(b => new FoundBook(b.Book, b.Path)).ToList();
        return books.Count == 0 ? null : new BookFolder(folder, books);
    }

    /// <summary>The key of a document from a book starts with this.</summary>
    internal static string KeyOf(string file) => $"PDF-{Path.GetFileNameWithoutExtension(file).ToUpperInvariant()}-";

    /// <summary>The books of which no document has a key.</summary>
    internal static IEnumerable<string> MissingFrom(IReadOnlyCollection<string> keys) =>
        Known.Where(k => !keys.Any(key => key.StartsWith(KeyOf(k.File), StringComparison.OrdinalIgnoreCase))).Select(k => k.File);

    static KnownBook E31(string file, params string[] engines) => new($"e31/repinstr/{file}", BookKind.Manual, "E31 repair manual", For(["E31"], engines));

    /// <summary>The control unit came with the technical update of the engine in September 1998; the E46 had it from the start.</summary>
    static CarFit Ms42 => new([.. For(["E46"], ["M52"]).Entries, .. For(["E36", "E38", "E39"], ["M52"], 199809).Entries]);

    internal static CarFit For(string[] chassis, string[]? engines = null, int from = 0) =>
        new((engines is { Length: > 0 } ? engines : [""]).SelectMany(e => chassis.Select(c => new FitEntry(c, e, Steering.Unknown, from == 0 ? 0 : FitEntry.Months(from), CarFit.Always))).ToList());
}
