using System.Windows.Documents;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;

namespace ESeriesRepair.Tests;

public sealed class AppTests
{
    /// <summary>WPF only works on such a thread.</summary>
    internal static T OnWindowThread<T>(Func<T> work)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failure == null ? result : throw new InvalidOperationException("Failed on the window thread", failure);
    }

    static string Show(params Core.Pages.Block[] blocks) => OnWindowThread(() =>
    {
        var document = new PageBuilder(new PageContext(_ => [], _ => [], _ => { }, _ => { }, _ => { }, () => { })).Build(new Page(blocks));
        return new TextRange(document.ContentStart, document.ContentEnd).Text;
    });

    [Fact]
    public void Every_text_has_both_languages()
    {
        Assert.All(Strings.Table, t => Assert.True(t.Value.En.Length > 0 && t.Value.Hu.Length > 0, t.Key));
        Assert.All(Enum.GetValues<DocumentKind>(), k => Assert.NotNull(Loc.TryT($"Kind.{k}")));
    }

    [Fact]
    public void An_unknown_condition_is_on_the_page() =>
        Assert.Contains("(BMW PKW AND E81)", Show(new Core.Pages.Paragraph([new Text("Undo it.")]) { Part = new PartMark(0, "(Marke=\"BMW PKW\" AND EBezeichnung=\"E81\")", new Verdict(PartState.Unknown)) }));

    [Fact]
    public void A_narrow_column_has_room_for_its_longest_word()
    {
        static Core.Pages.Cell Cell(string text) => new([new Core.Pages.Paragraph([new Text(text)])]);
        var widths = PageBuilder.ColumnWidths(new Core.Pages.Table([90, 5], [new Core.Pages.Row([Cell("A widget to be tightened"), Cell("Measurement")])]));
        Assert.Equal(2, widths.Sum(), 6);
        // Of the 340 that the narrowest page has
        Assert.True(widths[1] / 2 * 340 > "Measurement".Length * 7 && widths[0] > widths[1]);
    }

    /// <summary>Where the cells of the first row are on a page of a narrow panel.</summary>
    static double[] LeftsOf(Core.Pages.Block block) => OnWindowThread(() =>
    {
        var document = new PageBuilder(new PageContext(_ => [], _ => [], _ => { }, _ => { }, _ => { }, () => { })).Build(new Page([block]));
        document.PageWidth = 400;
        var viewer = new System.Windows.Controls.FlowDocumentScrollViewer { Document = document };
        viewer.Measure(new System.Windows.Size(420, 600));
        viewer.Arrange(new System.Windows.Rect(0, 0, 420, 600));
        viewer.UpdateLayout();
        return document.Blocks.OfType<System.Windows.Documents.Table>().Single().RowGroups[0].Rows[0].Cells
            .Select(c => c.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward).Left).ToArray();
    });

    [Fact]
    public void The_text_beside_a_label_has_the_room() =>
        Assert.InRange(LeftsOf(PageReader.Read("<PAGE><GENERALLIST><LISTELEMENT><LABEL>-</LABEL><PARAGRAPH>Keep the widget clean and do not lose the lid of it.</PARAGRAPH></LISTELEMENT></GENERALLIST></PAGE>").Blocks.Single())[1], 30, 80);

    [Fact]
    public void The_columns_are_shown_as_wide_as_asked()
    {
        static Core.Pages.Cell Cell(string text) => new([new Core.Pages.Paragraph([new Text(text)])]);
        double[] lefts = LeftsOf(new Core.Pages.Table([67, 28, 24, 44, 19], [new Core.Pages.Row([Cell("Widget to frame"), Cell("E81"), Cell("M12"), Cell("Replace screws"), Cell("110 Nm")])]));
        Assert.All(lefts.Zip(lefts.Skip(1)), p => Assert.InRange(p.Second - p.First, 35, 160));
        Assert.InRange(lefts[^1], 200, 360);
    }

    [Fact]
    public void A_missing_picture_is_told() => Assert.Contains("widget.png", Show(new Picture("G1", "widget.png", PictureSize.Medium)));

    [Fact]
    public void Cars_are_written_with_all_their_limits() =>
        Assert.Equal("E81 E82; E90 (N52, left-hand drive, built from 03/2007, SA 522 Xenon light)", PageBuilder.CarText([new CarGroup(["E81", "E82"], []),
            new CarGroup(["E90"], [new CarDetail(["N52"], Steering.Left, FitEntry.Months(200703), CarFit.Always, Need.Parse("S522"))])], new Dictionary<(NeedKind, string), string> { [(NeedKind.Option, "522")] = "Xenon light" }));
}
