using BimmerDock.Ista;
using ESeriesRepair.Core.Books;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;

namespace ESeriesRepair.Tests;

public sealed class BookTests : IDisposable
{
    readonly MadeUpIsta ista = new();

    public void Dispose() => ista.Dispose();

    /// <summary>Books of made-up pages, by the name of the file.</summary>
    sealed class MadeUpReader(Dictionary<string, BookPage[]> books) : IBookReader
    {
        public IBook Open(string path) => new MadeUpBook(books.GetValueOrDefault(Path.GetFileName(path)) ?? throw new InvalidDataException("damaged"));

        sealed class MadeUpBook(BookPage[] pages) : IBook
        {
            public int PageCount => pages.Length;

            public BookPage Read(int page) => pages[page];

            public void Dispose()
            {
            }
        }
    }

    /// <param name="lines">Each with its place, in tens of pixels: "x,y text".</param>
    static BookPage Page(bool isWide, params string[] lines)
    {
        var (width, height) = isWide ? (2600, 2000) : (1600, 2400);
        var grey = Enumerable.Repeat((byte)255, width * height).ToArray();
        // Every page looks different
        for (int i = 0; i < lines.Sum(l => l.Length); i++)
            grey[i * 7] = 0;
        return new BookPage(width, height, grey, lines.Select(l =>
        {
            var place = l[..l.IndexOf(' ')].Split(',');
            return new BookLine(l[(l.IndexOf(' ') + 1)..], 10 * int.Parse(place[0]), 10 * int.Parse(place[1]));
        }).ToList());
    }

    static readonly BookPage[] Manual =
    [
        Page(true, "9,9 34 Brake System M60", "20,20 34 11 010 Brake pads - replace", "200,20 34-11/1", "20,30 34 21 010 Widget - replace", "200,30 . 34-21/1"),
        Page(true, "9,9 34 Brake System M70", "20,20 34 11 010 Brake pads - replace", "200,20 34-11/31", "20,30 34 21 010 Widget - replace", "200,30 34-21/31"),
        Page(false, "10,5 34-0/1", "20,30 General notes", "20,40 Take care"),
        Page(false, "10,5 34 - 11/1", "20,30 34 11 010 Brake pads", "20,60 3411777"),
        Page(false, "20,30 Go on", "20,40 with the pads", "20,50 of the back"),
        // The back of a sheet
        Page(false),
        // The scan makes this of 34-21/1
        Page(false, "10,5 34-2111", "20,30 Turn the widget", "20,40 slowly"),
        Page(false, "20,3 34 11 020 Only the back of the sheet", "20,40 is about", "20,50 another group"),
        Page(false, "20,30 3431", "20,40 Without a page number", "20,50 but another group"),
        Page(false, "10,5 34-11/31", "20,30 34 11 010 Brake pads", "20,60 of the other engine"),
    ];

    static readonly BookPage[] Plans =
    [
        Page(false, "20,1 DME in E46:", "90,1 Compiler:", "20,5 Glow gadget, test module B1214_X0GG", "20,230 File: H:// a/visio/x0gg.vsd"),
        Page(false, "20,30 Continued", "20,40 from sheet 1", "20,230 File: H:// a/visio/xOgg_vsd"),
        Page(false, "120,1 File: B1214 X0WW", "120,5 Whirl gadget", "125,20 Sheet 1/2"),
    ];

    BookFolder Folder()
    {
        foreach (string name in new[] { "a/e31/repinstr/12motore/rep_03.pdf", "a/98+/DIAG/ms42test.pdf", "a/98+/diag/table.PDF", "a/other.pdf" })
        {
            string path = Path.Combine(ista.Folder, "pdf", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        return BookFolder.Find(Path.Combine(ista.Folder, "pdf"))!;
    }

    [Fact]
    public void A_manual_is_split_by_its_page_numbers()
    {
        var sections = BookSections.Of(BookKind.Manual, Manual);
        Assert.Equal(["34:0:M60", "34:1:M70", "34:2:", "3411:3,4:M60", "3421:6,7:M60", "3431:8:", "3411:9:M70"], sections.Select(s => $"{s.Main}{s.Sub}:{string.Join(',', s.Pages)}:{string.Join(',', s.Engines)}"));
        Assert.Equal([0, 1], Enumerable.Range(0, sections.Count).Where(i => sections[i].IsContents));
        Assert.Equal(("34-11/1", "34-21/1"), (sections[3].First, sections[4].First));
    }

    [Fact]
    public void Plans_are_split_by_their_names()
    {
        var sections = BookSections.Of(BookKind.Plans, Plans);
        Assert.Equal(["Glow gadget:0,1", "Whirl gadget:2"], sections.Select(s => $"{s.Title}:{string.Join(',', s.Pages)}"));
    }

    [Fact]
    public void Of_a_job_only_its_own_pages_count()
    {
        BookPage[] pages = [Page(false, "1,1 34 11 001 Oiling the widget"), Page(false, "1,1 34 11 002 Turning the widget"), Page(false, "1,1 and on"), Page(false, "1,1 34 11 003 Selling the widget")];
        var section = Assert.Single(BookSections.Of(BookKind.Job, pages, "3411002"));
        Assert.Equal(("Turning the widget", "1,2"), (section.Title, string.Join(',', section.Pages)));
        Assert.Empty(BookSections.Of(BookKind.Job, pages, "3411009"));
    }

    [Fact]
    public void Books_are_added_as_pictures_that_can_be_searched()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        Assert.False(RepairLibrary.Open(ista.Library).HasBooks);
        var result = LibraryBuilder.AddBooks(ista.Library, Folder(), new MadeUpReader(new() { ["rep_03.pdf"] = Manual, ["ms42test.pdf"] = Plans }), null, default);
        // One book is damaged, the others are read all the same
        Assert.Equal("damaged", Assert.Single(result.Problems).Message);
        Assert.Equal((9, 12), (result.Documents, result.Pictures));

        var library = RepairLibrary.Open(ista.Library);
        Assert.True(library.HasBooks);
        var pads = library.Find("PDF-REP_03-4")!;
        Assert.Equal((DocumentSource.Book, DocumentKind.Repair, "34 11 ...", "3411"), (pads.Source, pads.Kind, pads.Number, pads.Group));
        Assert.Equal("E31 repair manual · M60 · 34-11/1", pads.Variant);
        Assert.Equal([PictureSize.Sheet, PictureSize.Sheet], PageReader.Read(library.ReadPage(pads.Id)).Blocks.OfType<Picture>().Select(p => p.Size));
        Assert.Equal(["P1", "P2"], library.Pictures(pads.Id).Select(p => p.Link).Order());
        // The number stood there without its spaces
        Assert.Contains(library.Search("34 11 777", _ => true, 10), h => h.Document.Key == pads.Key);

        Assert.True(For(pads, "E31", "M60", 1995, 1));
        Assert.True(For(pads, "E31", "M62", 1995, 1));
        Assert.False(For(pads, "E31", "M73", 1995, 1) || For(pads, "E46", "M54", 2001, 1));
        var plan = library.Find("PDF-MS42TEST-1")!;
        Assert.True(For(plan, "E46", "M52", 1998, 6) && For(plan, "E39", "M52", 1999, 1));
        Assert.False(For(plan, "E39", "M52", 1998, 3) || For(plan, "E46", "M54", 2001, 1));

        bool For(Document document, string chassis, string engine, int year, int month) =>
            library.FitOf(document.Fit)?.Applies(new VehicleFilter { Chassis = [chassis], Engine = engine, BuildMonth = new DateOnly(year, month, 1) }) != false;
    }

    [Fact]
    public void A_folder_without_the_books_is_told()
    {
        Assert.Null(BookFolder.Find(ista.Folder));
        Assert.Null(BookFolder.Find(Path.Combine(ista.Folder, "nothing")));
    }

    [Fact]
    public void Books_that_were_not_there_are_named()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        LibraryBuilder.AddBooks(ista.Library, Folder(), new MadeUpReader(new() { ["rep_03.pdf"] = Manual, ["ms42test.pdf"] = Plans }), null, default);
        var books = RepairLibrary.Open(ista.Library).Contents().Single(c => c.Source == DocumentSource.Book);
        Assert.False(books.IsComplete);
        Assert.Contains("table.pdf: damaged", books.Failed.Select(f => f.ToLowerInvariant()));
        Assert.Contains("e31/repinstr/23gtmec/rep_07.pdf", books.Failed);
        Assert.DoesNotContain(books.Failed, f => f.Contains("rep_03") || f.Contains("ms42test"));
    }
}
