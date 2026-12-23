using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Services;
using ESeriesRepair.ViewModels;
using Block = ESeriesRepair.Core.Pages.Block;
using Page = ESeriesRepair.Core.Pages.Page;
using ListItem = ESeriesRepair.Core.Pages.ListItem;
using Table = System.Windows.Documents.Table;
using Section = System.Windows.Documents.Section;
using Paragraph = ESeriesRepair.Core.Pages.Paragraph;

namespace ESeriesRepair.Tests;

public sealed class OwnNotesTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("ESeriesRepairNotes").FullName;

    string Home => Path.Combine(folder, "notes.json");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    OwnNotes Open(string? path = null)
    {
        var notes = new OwnNotes(path ?? Home);
        notes.Load();
        return notes;
    }

    [Fact]
    public void Everything_is_there_after_a_restart()
    {
        var notes = Open();
        notes.Star("A", true);
        notes.Write("A", "hosszú 16-os dugókulcs");
        notes.Star("B", true);
        notes.Star("B", false);
        notes.Tick("A", "E46", ["one"], true, 4);
        notes.Tick("A", "E46", ["two"], true, 4);
        notes.Tick("A", "E46", ["one"], false, 4);

        var again = Open();
        Assert.Equal(new OwnNote { IsStarred = true, Text = "hosszú 16-os dugókulcs" }, Assert.Single(again.Notes).Value);
        Assert.Equal(["two"], again.Job("A", "E46")!.Done);
        Assert.Null(again.Job("A", "E90"));
        again.Restart("A", "E46");
        Assert.Empty(Open().Jobs);
    }

    [Fact]
    public void Two_windows_do_not_overwrite_each_other()
    {
        var (one, other) = (Open(), Open());
        one.Star("A", true);
        // The time of a file is not exact
        File.SetLastWriteTimeUtc(Home, DateTime.UtcNow.AddSeconds(-5));
        other.Star("B", true);
        Assert.Equal(["A", "B"], Open().Notes.Keys.Order());
    }

    [Fact]
    public void A_damaged_file_is_put_aside()
    {
        File.WriteAllText(Home, "{ \"Notes\": { \"A\"");
        var notes = Open();
        Assert.True(notes.IsEmpty);
        notes.Star("B", true);
        Assert.Contains("\"A\"", File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "*damaged*"))));
        Assert.Equal(["B"], Open().Notes.Keys);
    }

    [Fact]
    public void A_file_that_cannot_be_written_is_told()
    {
        var notes = Open();
        notes.Star("A", true);
        string? reason = null;
        notes.Failed += r => reason = r;
        using (new FileStream(Home, FileMode.Open, FileAccess.Read, FileShare.None))
            notes.Star("B", true);
        Assert.NotNull(reason);
        notes.Star("C", true);
        Assert.Contains("C", Open().Notes.Keys);
    }

    [Fact]
    public void An_import_adds_and_loses_nothing()
    {
        string other = Path.Combine(folder, "other.json"), file = Path.Combine(folder, "export.json");
        var laptop = Open(other);
        laptop.Write("A", "from the laptop");
        laptop.Write("B", "the same, and more");
        laptop.Tick("J", "E46", ["one"], true, 2);
        laptop.Tick("OLD", "E46", ["one"], true, 2);
        laptop.Export(file);

        var home = Open();
        home.Write("A", "from here");
        home.Star("A", true);
        home.Write("B", "the same");
        home.Tick("OLD", "E46", ["two"], true, 2);
        home.Import(file);
        home.Import(file);
        Assert.Equal(new OwnNote { IsStarred = true, Text = "from here\n\nfrom the laptop" }, home["A"]);
        Assert.Equal("the same, and more", home["B"].Text);
        Assert.Equal(["one"], home.Job("J", "E46")!.Done);
        Assert.Equal(["two"], home.Job("OLD", "E46")!.Done);

        File.WriteAllText(file, "{ \"Theme\": 1 }");
        Assert.Throws<InvalidDataException>(() => home.Import(file));
        Assert.Equal(2, home.Notes.Count);
    }

    static readonly OwnCar Blue = new("car-1", "Kék E46", new CarChoice("E46", "M54", new DateOnly(2003, 3, 1), BimmerDock.Ista.Steering.Left), "ABC-123");

    [Fact]
    public void Two_cars_of_a_type_are_kept_apart()
    {
        var notes = Open();
        notes.Tick("J", "E46", ["one"], true, 2);
        notes.Edit("E46", s => s with { Jobs = ["J"] });
        // What was done for the type was meant for the first one
        notes.Save(Blue, takeOver: "E46");
        notes.Save(new OwnCar("car-2", "Another", new CarChoice("E46")), takeOver: "E46");
        notes.Write("J", "car-1", "only the blue one");
        notes.Write("J", "for both");
        notes.Tick("J", "car-2", ["two"], true, 2);

        var again = Open();
        Assert.Equal(["Another", "Kék E46"], again.Cars.Select(c => c.Name));
        Assert.Equal(Blue, again.Car("car-1"));
        Assert.Equal(["one"], again.Job("J", "car-1")!.Done);
        Assert.Equal(["two"], again.Job("J", "car-2")!.Done);
        Assert.Null(again.Job("J", "E46"));
        Assert.Equal(("only the blue one", "", "for both"), (again.TextFor("J", "car-1"), again.TextFor("J", "car-2"), again["J"].Text));
        Assert.Equal(["J"], again.Sheet("car-1").Jobs);
        Assert.Equal((0, 0), (again.Sheet("car-2").Jobs.Count, again.Sheet("E46").Jobs.Count));

        again.RemoveCar("car-1");
        Assert.Equal((1, 1, 0), (Open().Cars.Count, Open().Jobs.Count, Open().CarNotes.Count));
        Assert.Equal("for both", Open()["J"].Text);
    }

    [Fact]
    public void Cars_tools_and_worksheets_go_to_another_PC()
    {
        string file = Path.Combine(folder, "export.json");
        var laptop = Open(Path.Combine(folder, "other.json"));
        laptop.Save(Blue);
        laptop.Write("A", "car-1", "from the laptop");
        laptop.Have("T1", true);
        laptop.Edit("E90", s => s with { Jobs = ["OLD"] });
        laptop.Edit("car-1", s => s with { Jobs = ["A"], Mileage = "210 000" });
        laptop.Export(file);

        var home = Open();
        home.Have("T2", true);
        home.Edit("E90", s => s with { Jobs = ["NEW"] });
        home.Import(file);
        home.Import(file);
        Assert.Equal(["T1", "T2"], home.Tools);
        Assert.Equal(Blue, Assert.Single(home.Cars));
        Assert.Equal("from the laptop", home.TextFor("A", "car-1"));
        Assert.Equal(["NEW"], home.Sheet("E90").Jobs);
        Assert.Equal("210 000", home.Sheet("car-1").Mileage);
        home.Have("T1", false);
        Assert.Equal(["T2"], Open().Tools);
    }

    [Fact]
    public void Notes_of_the_first_versions_can_be_read()
    {
        File.WriteAllText(Home, """{ "Notes": { "A": { "IsStarred": true, "Text": "old" } }, "Jobs": [ { "Key": "A", "Car": "E46", "Done": [ "one" ], "Total": 3, "Changed": "2026-12-23T08:00:00Z" } ] }""");
        var notes = Open();
        Assert.Equal(("old", 1, 0), (notes["A"].Text, notes.Jobs.Count, notes.Cars.Count));
        notes.Have("T", true);
        Assert.Equal("old", Open()["A"].Text);
        Assert.Empty(Directory.GetFiles(folder, "*damaged*"));
    }

    // ---- What can be ticked off ----------------------------------------------------------------------------------

    static Paragraph Line(string text, PartMark? part = null) => new([new Text(text)]) { Part = part };

    static Step Do(params Block[] blocks) => new([], blocks);

    static readonly PartMark Other = new(7, "other", new Verdict(PartState.Other)), Some = new(7, "other", new Verdict(PartState.Some));

    [Fact]
    public void Steps_keep_their_keys_on_the_page_of_another_car()
    {
        var warning = Do(new Notice(NoticeKind.Warning, [], [Line("hot")]));
        Step first = Do(Line("open")), again = Do(Line("open")), special = Do(Line("extra")) with { Part = Some }, mixed = Do(Line("close"), Line("twice", Some));
        var all = JobPoints.Of(new Page([warning, first, again, special, mixed]), DocumentKind.Repair);
        Assert.Equal(4, all.Values.Distinct().Count());
        Assert.False(all.ContainsKey(warning));

        var mixedAlone = Do(Line("close"));
        var grey = special with { Part = Other };
        var less = JobPoints.Of(new Page([new Heading(1, [new Text("Job")]), first, again, grey, mixedAlone]), DocumentKind.Repair);
        Assert.Equal([all[first], all[again], all[mixed]], [less[first], less[again], less[mixedAlone]]);
        Assert.Equal(3, less.Count);

        Assert.Empty(JobPoints.Of(new Page([first]), DocumentKind.Repair));
        Assert.Empty(JobPoints.Of(new Page([first, again]), DocumentKind.Workshop));
    }

    [Fact]
    public void A_printed_box_gives_its_place_to_the_one_to_tick() => AppTests.OnWindowThread(() =>
    {
        var page = new Page([new ListBlock(ListMarker.Label, [new ListItem([new Text("\u25A1")], [Line("look")]), new ListItem([new Text("a)")], [Line("test")])])]);
        var marks = new PointMarks(JobPoints.Of(page, DocumentKind.Inspection), _ => false, (_, _) => { });
        var table = (Table)new PageBuilder(new PageContext(_ => [], _ => [], _ => { }, _ => { }, _ => { }, () => { }) { Points = marks }).Build(page).Blocks.FirstBlock;
        var rows = table.RowGroups[0].Rows;
        Assert.Equal([1, 0, 0, 1], rows.SelectMany(r => r.Cells).Select(c => Boxes(c.Blocks).Count()));
        Assert.DoesNotContain("\u25A1", new TextRange(table.ContentStart, table.ContentEnd).Text);
        return true;
    });

    [Fact]
    public void Lines_below_a_line_are_ticked_too() => AppTests.OnWindowThread(() =>
    {
        ListItem Item(params Block[] blocks) => new([], blocks);
        var page = new Page([new ListBlock(ListMarker.Bullet, [Item(Line("battery"), new ListBlock(ListMarker.Dash, [Item(Line("acid")), Item(Line("charge"))])), Item(Line("horn"))])]);
        var keys = JobPoints.Of(page, DocumentKind.Inspection);
        Assert.Equal(4, keys.Values.Distinct().Count());
        var notes = new OwnNotes();
        var marks = new PointMarks(keys, _ => false, (points, isDone) => notes.Tick("J", "E46", points, isDone, 4));
        var context = new PageContext(_ => [], _ => [], _ => { }, _ => { }, _ => { }, () => { });
        // In the order of the page: battery, acid, charge, horn
        var boxes = Boxes(new PageBuilder(context with { Points = marks }).Build(page).Blocks).ToList();
        void Click(int box, bool isDone)
        {
            boxes[box].IsChecked = isDone;
            boxes[box].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        Click(0, true);
        Assert.Equal([true, true, true, false], boxes.Select(b => b.IsChecked));
        Assert.Equal(3, notes.Job("J", "E46")!.Done.Count);
        // One that is not done: then neither is the whole
        Click(2, false);
        Assert.Equal([false, true, false, false], boxes.Select(b => b.IsChecked));
        Assert.Single(notes.Job("J", "E46")!.Done);
        // The line itself can be more than what is below it, so the reader ticks it
        Click(2, true);
        Assert.Equal([false, true, true, false], boxes.Select(b => b.IsChecked));
        return true;
    });

    [Fact]
    public void A_print_has_the_empty_boxes_of_the_sheet() => AppTests.OnWindowThread(() =>
    {
        var page = new Page([new ListBlock(ListMarker.Label, [new ListItem([new Text("\u25A1")], [Line("look"), new ListBlock(ListMarker.Dash, [new ListItem([], [Line("closer")])])])])]);
        var none = Array.Empty<int>();
        var loaded = new LoadedPage(page, none.ToLookup(_ => "", _ => (Document)null!), none.ToLookup(_ => "", _ => (System.Windows.Media.ImageSource)null!), new Dictionary<(BimmerDock.Ista.NeedKind, string), string>());
        var sheet = new Document(1, "TIS-1", DocumentKind.Inspection, "", "Sheet", "", 0);
        var printed = Printer.Build(new PrintedJob(sheet, "E46", loaded, [], [], [], []));
        Assert.Empty(Boxes(printed.Blocks));
        Assert.Contains("\u25A1", new TextRange(printed.ContentStart, printed.ContentEnd).Text);
        var table = printed.Blocks.OfType<Table>().Single();
        Assert.Equal(TextMarkerStyle.Circle, table.RowGroups[0].Rows[0].Cells[1].Blocks.OfType<List>().Single().MarkerStyle);
        return true;
    });

    [Theory]
    [InlineData(DocumentKind.Repair)]
    [InlineData(DocumentKind.Inspection)]
    public void A_click_ticks_off_and_a_print_has_no_boxes(DocumentKind kind) => AppTests.OnWindowThread(() =>
    {
        var page = new Page(kind == DocumentKind.Repair ? [Do(Line("open")), Do(Line("close"))]
            : [new ListBlock(ListMarker.Dash, [new ListItem([], [Line("look")]), new ListItem([], [new Notice(NoticeKind.Note, [], [Line("test")])])])]);
        var keys = JobPoints.Of(page, kind);
        var ticked = new List<(string, bool)>();
        var context = new PageContext(_ => [], _ => [], _ => { }, _ => { }, _ => { }, () => { });
        Assert.Empty(Boxes(new PageBuilder(context).Build(page).Blocks));

        string second = keys.Values.ElementAt(1);
        var boxes = Boxes(new PageBuilder(context with { Points = new PointMarks(keys, k => k == second, (k, done) => ticked.Add((Assert.Single(k), done))) }).Build(page).Blocks).ToList();
        Assert.Equal([false, true], boxes.Select(b => b.IsChecked));
        boxes[0].IsChecked = true;
        boxes[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal([(keys.Values.First(), true)], ticked);
        return true;
    });

    static IEnumerable<CheckBox> Boxes(IEnumerable<System.Windows.Documents.Block> blocks) => blocks.SelectMany(b => b switch
    {
        BlockUIContainer { Child: CheckBox box } => [box],
        Section section => Boxes(section.Blocks),
        Table table => table.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => Boxes(c.Blocks)),
        List list => list.ListItems.SelectMany(i => Boxes(i.Blocks)),
        System.Windows.Documents.Paragraph paragraph => paragraph.Inlines.OfType<InlineUIContainer>().Select(i => i.Child).OfType<CheckBox>(),
        _ => Enumerable.Empty<CheckBox>(),
    });
}
