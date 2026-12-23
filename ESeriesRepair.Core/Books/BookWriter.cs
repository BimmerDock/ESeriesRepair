using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Tis;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Books;

/// <summary>Adds the pages of scanned books to a library, as pictures, with the recognised text for the search.</summary>
sealed partial class BookWriter(SqliteConnection connection, BookFolder folder, IBookReader reader, IProgress<BuildProgress>? progress, CancellationToken cancel) : LibraryWriter(connection, progress, cancel)
{
    /// <summary>Opening a book takes longer than reading a page.</summary>
    const int AtOnce = 8;

    protected override double[] Shares { get; } = [0, 0.05, 0.95, 0, 0];

    /// <param name="Page">Without its pixels, which would fill the memory.</param>
    sealed record Prepared(FoundBook Book, int Number, BookPage Page, bool IsBlank, byte[] Picture);

    public BuildResult Run()
    {
        using var transaction = Connection.BeginTransaction();
        using (var source = Command("INSERT INTO source VALUES ($id, 'BMW Technical Documentation', '1996-2000', '', $imported)", "$id", "$imported"))
            Run(source, LibraryFormat.Books, DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture));
        var groups = new Dictionary<string, string>();
        using (var read = Command("SELECT code, name FROM grp"))
        using (var rows = read.ExecuteReader())
        {
            while (rows.Read())
                groups[rows.GetString(0)] = rows.GetString(1);
        }
        using (var read = Command("SELECT id, data FROM fit"))
        using (var rows = read.ExecuteReader())
        {
            while (rows.Read())
                Fits[rows.GetString(1)] = rows.GetInt32(0);
        }

        Report(BuildPhase.Documents, 0, 1);
        var parts = new List<(FoundBook Book, int First, int Count)>();
        foreach (var book in folder.Books)
        {
            Cancel.ThrowIfCancellationRequested();
            try
            {
                using var open = reader.Open(book.Path);
                for (int first = 0; first < open.PageCount; first += AtOnce)
                    parts.Add((book, first, Math.Min(AtOnce, open.PageCount - first)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                Problems.Add(new BuildProblem(Path.GetFileName(book.Path), ex.Message));
            }
        }
        var pages = new List<Prepared>();
        InParallel(BuildPhase.Pictures, parts, p => $"{Path.GetFileName(p.Book.Path)} {p.First + 1}", Prepare, pages.AddRange, ahead: 8);

        int documents = 0;
        using var insertPicture = Command("INSERT INTO picture (hash, film, data) VALUES ($hash, '', $data) ON CONFLICT (hash) DO UPDATE SET film = film RETURNING id", "$hash", "$data");
        using var insertContent = Command("INSERT INTO content (hash, data) VALUES ($hash, $data) ON CONFLICT (hash) DO UPDATE SET hash = hash RETURNING id", "$hash", "$data");
        using var insertDocument = Command("INSERT INTO document VALUES ($id, $key, $source, $kind, $number, '', $fit, $group)", "$id", "$key", "$source", "$kind", "$number", "$fit", "$group");
        using var insertText = Command($"INSERT INTO document_text VALUES ($document, '{LibraryFormat.English}', $title, $variant, $content)", "$document", "$title", "$variant", "$content");
        using var insertSearch = Command("INSERT INTO document_search (rowid, number, title, body) VALUES ($id, $number, $title, $body)", "$id", "$number", "$title", "$body");
        using var insertUse = Command("INSERT INTO document_picture VALUES ($document, $link, $picture)", "$document", "$link", "$picture");
        using var highest = Command("SELECT COALESCE(MAX(id), 0) FROM document");
        long next = (long)Scalar(highest)!;
        int pictures = 0;
        foreach (var book in folder.Books)
        {
            var own = pages.Where(p => p.Book == book).OrderBy(p => p.Number).ToList();
            var all = own.Select(p => p.IsBlank ? p.Page with { Lines = [] } : p.Page).ToList();
            foreach (var section in BookSections.Of(book.Book.Kind, all, book.Book.Job).Where(s => s.Pages.Count > 0))
            {
                long id = ++next;
                documents++;
                var sheets = section.Pages.Select(i => own[i]).ToList();
                string xml = new XDocument(new XElement("BOOKPAGES", sheets.Select((_, i) => new XElement("ILLUSTRATION", new XAttribute("GRAPHICSIZE", "SHEET"),
                    new XElement("GRAPHIC", new XAttribute("SRC", $"{i + 1}"), new XAttribute("LINKID", $"P{i + 1}")))))).ToString(SaveOptions.DisableFormatting);
                long content = (long)Scalar(insertContent, SHA256.HashData(Encoding.UTF8.GetBytes(xml)), LibraryFormat.Pack(xml))!;
                string group = groups.ContainsKey(section.Main + section.Sub) ? section.Main + section.Sub : groups.ContainsKey(section.Main) ? section.Main : "";
                string number = book.Book.Job is { Length: 7 } job ? $"{job[..2]} {job[2..4]} {job[4..]}" : $"{section.Main} {section.Sub}".Trim() + (section.Main.Length > 0 ? " ..." : "");
                string title = TitleOf(section, groups.GetValueOrDefault(group) ?? "");
                string variant = string.Join(" · ", new[] { book.Book.Name, string.Join(", ", section.Engines), section.IsContents ? "" : section.First == section.Last ? section.First : $"{section.First} – {section.Last}" }.Where(t => t.Length > 0));
                Run(insertDocument, id, $"{BookFolder.KeyOf(book.Path)}{sheets[0].Number + 1}", LibraryFormat.Books, (int)DocumentKind.Repair, number, NumberOf(FitOf(book.Book, section)), group);
                Run(insertText, id, title, variant, content);
                Run(insertSearch, id, number, $"{title} {variant}", string.Join('\n', sheets.SelectMany(s => s.Page.Lines).Select(l => JobNumber().Replace(l.Text, "$1 $2 $3"))));
                for (int i = 0; i < sheets.Count; i++)
                    Run(insertUse, id, $"P{i + 1}", Scalar(insertPicture, SHA256.HashData(sheets[i].Picture), sheets[i].Picture));
                pictures += sheets.Count;
            }
        }
        StoreProblems();
        transaction.Commit();
        return new BuildResult(documents, pictures, Problems, TimeSpan.Zero);
    }

    static string TitleOf(BookSection section, string group)
    {
        string title = section.Title.Length > 0 ? section.Title : group.Length > 0 ? group : "Repair manual";
        title = char.ToUpperInvariant(title[0]) + title[1..];
        return section.IsContents ? $"{title}: contents" : section is { Title: "", Sub: "" } ? $"{title}: general" : title;
    }

    /// <summary>A table of contents that names an engine has the pages after it for that one only.</summary>
    static CarFit FitOf(KnownBook book, BookSection section) =>
        section.Engines.Count == 0 || book.Fit.Entries.Any(e => e.Engine.Length > 0) ? book.Fit
            : BookFolder.For([.. book.Fit.Entries.Select(e => e.Chassis).Distinct()], [.. section.Engines.SelectMany(e => e == "M60" ? new[] { "M60", "M62" } : [e]).Distinct()]);

    List<Prepared> Prepare((FoundBook Book, int First, int Count) part)
    {
        using var book = reader.Open(part.Book.Path);
        var result = new List<Prepared>();
        for (int i = part.First; i < part.First + part.Count; i++)
        {
            Cancel.ThrowIfCancellationRequested();
            var page = book.Read(i);
            bool isBlank = page.IsBlank;
            result.Add(new Prepared(part.Book, i, page with { Grey = isBlank ? [] : [0] }, isBlank, isBlank ? [] : GreyPng.WriteFew(page.Width, page.Height, page.Grey)));
        }
        return result;
    }

    [GeneratedRegex(@"\b(\d\d) ?(\d\d) ?(\d\d\d)\b")]
    private static partial Regex JobNumber();
}
