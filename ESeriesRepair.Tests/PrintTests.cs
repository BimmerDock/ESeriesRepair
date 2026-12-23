using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.Services;
using ESeriesRepair.ViewModels;
using Page = ESeriesRepair.Core.Pages.Page;
using Row = ESeriesRepair.Core.Pages.Row;

namespace ESeriesRepair.Tests;

public sealed class PrintTests : IDisposable
{
    static readonly VehicleFilter E87 = new() { Chassis = ["E87"] };

    readonly MadeUpIsta ista = new();

    public void Dispose() => ista.Dispose();

    static LoadedPage Loaded(Page page) => new(page, Array.Empty<Document>().ToLookup(d => d.Key), Array.Empty<ImageSource>().ToLookup(_ => ""), new Dictionary<(NeedKind, string), string>());

    static string TextOf(FlowDocument document) => new TextRange(document.ContentStart, document.ContentEnd).Text;

    [Fact]
    public void Of_several_variants_only_the_opened_one_is_printed()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        var job = library.Find("REP-JOB-A")!;
        var (one, two) = (library.Find("AZD-ONE")!, library.Find("AZD-TWO")!);

        var undecided = PrintedJob.Read(library, job, E87, false, true, [], "E87");
        Assert.Equal(["AZD-ONE", "AZD-TWO"], undecided.Undecided.Single().Variants.Select(v => v.Key).Order());
        Assert.DoesNotContain(undecided.Data, d => d.Document.Kind == DocumentKind.Torque);
        Assert.Contains(undecided.Tools, t => t.Key == "SWZ-TOOL");
        // It is said on the paper, not left out in silence
        Assert.Contains(one.Title, AppTests.OnWindowThread(() => TextOf(Printer.Build(undecided))));

        // The last one counts
        var decided = PrintedJob.Read(library, job, E87, false, true, [one.Id, two.Id], "E87");
        Assert.Empty(decided.Undecided);
        Assert.Equal(["AZD-TWO"], decided.Data.Where(d => d.Document.Kind == DocumentKind.Torque).Select(d => d.Document.Key));

        var alone = PrintedJob.Read(library, job, E87, false, false, [one.Id], "E87");
        Assert.Equal((0, 0, 0, 0), (alone.Tools.Count, alone.Torques.Count, alone.Data.Count, alone.Undecided.Count));
    }

    [Fact]
    public void Only_the_rows_of_the_job_are_printed_with_what_to_check()
    {
        static string Row(string number, string text, string series) => $"<ROW><ENTRY><ADDRESS>{number}</ADDRESS>{text}</ENTRY><ENTRY><VALIDITY><SERIES>{series}</SERIES></VALIDITY></ENTRY></ROW>";
        var page = PageReader.Read($"""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="2"><COLSPEC COLNAME="1"/><COLSPEC COLNAME="2"/><TBODY>
              {Row("1AZ", "Widget", "E87")}{Row("2AZ", "Lid", "E87")}{Row("2AZ", "Lid of another", "E30")}{Row("3AZ", "Sprocket", "E87")}{Row("3AZ", "Long sprocket", "E87")}{Row("4AZ", "Foreign", "E30")}
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """);
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        var document = library.Find("AZD-ONE")!;
        PrintedTorque Of(params string[] links) => PrintedJob.TorqueOf(Loaded(page), document, links, E87);
        static string Texts(PrintedTorque torque) => string.Join(" | ", torque.Loaded.Page.Blocks.OfType<Core.Pages.Table>().SelectMany(t => t.Rows).Select(r => r.Cells[0].Blocks.OfType<Core.Pages.Paragraph>().SelectMany(p => p.Texts).Last().Value));

        var clear = Of("34 11 2AZ", "34\u00A011\u00A02AZ");
        Assert.Equal("Lid", Texts(clear));
        Assert.Null(Assert.Single(clear.Choices).Note);

        // Both can be meant, so both are there, and it is said
        var several = Of("34 11 3AZ");
        Assert.Equal("Sprocket | Long sprocket", Texts(several));
        Assert.NotNull(several.Choices.Single().Note);

        var others = Of("34 11 4AZ");
        Assert.Equal("Foreign", Texts(others));
        Assert.NotNull(others.Choices.Single().Note);

        var none = Of("34 11 9AZ");
        Assert.Equal("", Texts(none));
        var job = new PrintedJob(document, "E87", Loaded(new Page([])), [], [none, several], [], []);
        string text = AppTests.OnWindowThread(() => TextOf(Printer.Build(job)));
        Assert.Contains(none.Choices.Single().Note!, text);
        Assert.Contains(several.Choices.Single().Note!, text);
    }

    [Fact]
    public void A_value_is_never_printed_without_its_name()
    {
        static string Row(string name, string series, string value) => $"<ROW><ENTRY>{name}</ENTRY><ENTRY><VALIDITY><SERIES>{series}</SERIES></VALIDITY></ENTRY><ENTRY>{value}</ENTRY></ROW>";
        var page = PageReader.Read($"""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="3"><COLSPEC COLNAME="1"/><COLSPEC COLNAME="2"/><COLSPEC COLNAME="3"/><TBODY>
              {Row("<ADDRESS>1AZ</ADDRESS><RELATION><PARAGRAPH>Lid to frame</PARAGRAPH></RELATION>", "E30", "10 Nm")}{Row("", "E87", "20 Nm")}{Row("", "E87", "90°")}
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """);
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var document = RepairLibrary.Open(ista.Library).Find("AZD-ONE")!;
        var torque = PrintedJob.TorqueOf(Loaded(page), document, ["34 11 1AZ"], E87);
        string text = AppTests.OnWindowThread(() => TextOf(Printer.Build(new PrintedJob(document, "E87", Loaded(new Page([])), [], [torque], [], []))));
        Assert.DoesNotContain("10 Nm", text);
        Assert.Contains("20 Nm", text);
        Assert.Equal(2, text.Split("Lid to frame").Length);
        Assert.Contains("1AZ", text);
    }

    [Fact]
    public void A_worksheet_has_each_tool_once_and_the_missing_ones_first()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        var job = library.Find("REP-JOB-A")!;
        var page = LoadedPage.Read(library, job, E87, false);
        SheetJob one = new(job, page), other = new(job with { Number = "3422000", Title = "Another" }, page);
        var contents = SheetContents.Of(library, [one, other], [library.Find("AZD-TWO")!.Id], E87, 0);
        var tool = Assert.Single(contents.Tools, t => t.Document.Key == "SWZ-TOOL");
        Assert.Equal([one, other], tool.Jobs);
        Assert.Equal(contents.Tools.Count, contents.Tools.Select(t => t.Document.Id).Distinct().Count());
        Assert.Equal([one, other], Assert.Single(contents.Data).Jobs);
        Assert.Equal("AZD-TWO", Assert.Single(contents.Choices).Target!.Key);

        contents = contents with { Tools = [tool, new SheetTool(tool.Document with { Id = 99, Key = "SWZ-2", Title = "Spreader" }, [one])] };
        var sheet = new Worksheet("E87", ["REP-JOB-A"], [], default) { Mileage = "210 000", Date = "today" };
        string TextFor(bool withPages, params string[] mine) => AppTests.OnWindowThread(() => TextOf(new PrintedSheet("Blue E87", "ABC-123", sheet, contents, mine.ToHashSet(), withPages).Build()));
        string plain = TextFor(false);
        Assert.All(["ABC-123", "210 000", "today", "34 22 000 Another", "Puller"], t => Assert.Contains(t, plain));
        Assert.DoesNotContain(Loc.T("Tools.Missing"), plain);
        Assert.DoesNotContain("Undo the", plain);
        string marked = TextFor(true, "SWZ-TOOL");
        Assert.True(marked.IndexOf("Spreader", StringComparison.Ordinal) < marked.IndexOf("Puller", StringComparison.Ordinal));
        Assert.Contains(Loc.T("Tools.Missing"), marked);
        Assert.Equal(3, marked.Split("Undo the").Length);
    }

    [Fact]
    public void Every_sheet_says_what_it_belongs_to_and_is_dark_on_white()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        var lines = Enumerable.Range(1, 200).Select(i => new Core.Pages.Paragraph([new Text($"Line {i}", TextStyle.None, "H1")])).ToList<Core.Pages.Block>();
        var job = new PrintedJob(library.Find("REP-JOB-A")!, "E87", Loaded(new Page(lines)), [], [], [], []);
        AppTests.OnWindowThread(() =>
        {
            var pages = Printer.Paginate(job, new Size(794, 1123));
            pages.ComputePageCount();
            Assert.True(pages.PageCount > 2);
            for (int i = 0; i < pages.PageCount; i++)
                Assert.Equal(2, VisualTreeHelper.GetChildrenCount(pages.GetPage(i).Visual));
            var document = Printer.Build(job);
            Assert.Same(Brushes.Black, document.FindResource("TextFillColorPrimaryBrush"));
            Assert.Same(Brushes.Black, document.Foreground);
            return true;
        });
    }

    /// <summary>With shared-out widths, WPF lost the text of a real table of 158 rows and printed 86 empty sheets.</summary>
    [Fact]
    public void On_paper_every_table_has_fixed_widths_that_fit()
    {
        static Cell Of(string text) => new([new Core.Pages.Paragraph([new Text(text)])]);
        var table = new Core.Pages.Table([3, 1, 2], Enumerable.Range(0, 80).Select(r => new Row([Of($"Widget {r}"), Of("mm"), Of("a longer sprocket")])).ToList());
        var labels = new ListBlock(ListMarker.Label, [new Core.Pages.ListItem([new Text("a)")], [table])]);
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var job = new PrintedJob(RepairLibrary.Open(ista.Library).Find("REP-JOB-A")!, "E87", Loaded(new Page([table, new Step([Of("picture").Blocks[0]], [labels])])), [], [], [], []);
        AppTests.OnWindowThread(() =>
        {
            var pages = Printer.Paginate(job, new Size(794, 1123));
            pages.ComputePageCount();
            Assert.InRange(pages.PageCount, 2, 10);
            var tables = Tables(((FlowDocument)pages.Source!).Blocks).ToList();
            Assert.Equal(4, tables.Count);
            Assert.All(tables.SelectMany(t => t.Columns), c => Assert.True(c.Width.IsAbsolute && c.Width.Value > 10));
            double[] widths = tables.Select(t => t.Columns.Sum(c => c.Width.Value)).ToArray();
            Assert.InRange(widths[0], 690, 698);
            Assert.InRange(widths[3], 200, 698 * 0.58);

            // A printer may ask twice
            Assert.NotNull(pages.GetPage(0).Visual);
            Assert.NotNull(pages.GetPage(0).Visual);
            Assert.Same(DocumentPage.Missing, pages.GetPage(pages.PageCount));
            return true;
        });

        static IEnumerable<System.Windows.Documents.Table> Tables(IEnumerable<System.Windows.Documents.Block> blocks) => blocks.OfType<System.Windows.Documents.Table>()
            .SelectMany(t => Tables(t.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Blocks)).Prepend(t));
    }

    [Fact]
    public void The_help_has_a_text_for_everything_it_names()
    {
        Assert.All(HelpViewModel.Contents, s => Assert.NotNull(Loc.TryT(s.Title)));
        Assert.All(HelpViewModel.Contents.SelectMany(s => s.Items), i => Assert.True(Loc.TryT(i) != null && Loc.TryT(i + ".Text") != null, i));
        Assert.All(new HelpViewModel().Keys, k => Assert.NotEmpty(k.Text));
    }
}
