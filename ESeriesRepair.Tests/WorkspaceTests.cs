using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Services;
using ESeriesRepair.ViewModels;

namespace ESeriesRepair.Tests;

public sealed class WorkspaceTests : IDisposable
{
    readonly MadeUpIsta ista = new();

    public WorkspaceTests() => AppSettings.IsSaved = false;

    public void Dispose() => ista.Dispose();

    /// <summary>Runs with a made-up library, on a thread that can show pages and goes on after a wait.</summary>
    void With(Action<WorkspaceViewModel, RepairLibrary> work)
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        AppTests.OnWindowThread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var library = RepairLibrary.Open(ista.Library);
            var workspace = new WorkspaceViewModel();
            workspace.Reset(library);
            work(workspace, library);
            // What still reads would hold the file that is deleted next
            var idle = Stopwatch.StartNew();
            Until(() => idle.ElapsedMilliseconds > 400);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            return true;
        });
    }

    static void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed.TotalSeconds < 20, "It did not happen in time");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void The_job_stays_open_while_its_torque_is_read() => With((workspace, library) =>
    {
        workspace.Choose(new CarChoice("E87"));
        workspace.Open(library.Find("REP-JOB-A")!);
        Until(() => workspace.Main.Page != null && workspace.Main.HasLinks);

        var torque = library.Find("AZD-ONE")!;
        workspace.Main.FollowCommand.Execute(new LinkItem("one", "", [torque]));
        Until(() => workspace.Side.Page != null);
        Assert.Equal(("REP-JOB-A", "AZD-ONE"), (workspace.Main.Document!.Key, workspace.Side.Document!.Key));

        // It belongs to that job only
        workspace.Open(library.Find("SWS-USED")!);
        Assert.False(workspace.Side.IsOpen);
        workspace.Main.BackCommand.Execute(null);
        Assert.Equal("REP-JOB-A", workspace.Main.Document!.Key);
    });

    [Fact]
    public void The_tree_and_the_search_are_for_the_chosen_car() => With((workspace, library) =>
    {
        workspace.Choose(new CarChoice("E87", "N43"));
        workspace.Kind = workspace.Kinds.Single(k => k.Kind == DocumentKind.Torque);
        Until(() => workspace.Tree.Count > 0 && Leaves(workspace.Tree).All(d => d.Kind == DocumentKind.Torque));
        Assert.Equal(["AZD-TWO"], Leaves(workspace.Tree).Select(d => d.Key));

        workspace.Kind = workspace.Kinds[0];
        Until(() => Leaves(workspace.Tree).Any(d => d.Kind == DocumentKind.Repair));
        var main = Assert.Single(workspace.Tree);
        Assert.Equal(("34", "Stopping", "34 11", "Front widgets", "34 11 000"), (main.Code, main.Title, main.Children[0].Code, main.Children[0].Title, main.Children[0].Children[0].Code));

        workspace.Search = "torques";
        Until(() => workspace.Hits.Count > 0);
        Assert.Equal(["AZD-TWO"], workspace.Hits.Select(h => h.Document.Key));
    });

    [Fact]
    public void Inspection_sheets_are_offered_only_with_the_TIS() => With((workspace, _) =>
    {
        Assert.DoesNotContain(workspace.Kinds, k => k.Kind == DocumentKind.Inspection);
        LibraryBuilder.AddTis(ista.Library, Core.Tis.TisDisc.Find(new MadeUpTis(ista.Folder).Folder)!, null, default);
        var library = RepairLibrary.Open(ista.Library);
        workspace.Reset(library);
        workspace.Choose(new CarChoice("E87", "N43"));
        workspace.Kind = workspace.Kinds.Single(k => k.Kind == DocumentKind.Inspection);
        Until(() => Leaves(workspace.Tree).Any(d => d.Kind == DocumentKind.Inspection));
        workspace.Open(library.Find("TIS-4")!);
        Until(() => workspace.Main.Page != null);
        Assert.Contains(Localization.Loc.T("Pane.Old"), workspace.Main.Info);
        workspace.Reset(null);
        Assert.Equal(DocumentKind.Repair, workspace.Kind!.Kind);
    });

    [Fact]
    public void Symptoms_are_shown_for_the_chosen_car() => With((workspace, _) =>
    {
        Assert.False(workspace.HasSymptoms);
        LibraryBuilder.AddTis(ista.Library, Core.Tis.TisDisc.Find(new MadeUpTis(ista.Folder).Folder)!, null, default);
        workspace.Reset(RepairLibrary.Open(ista.Library));
        Assert.True(workspace.HasSymptoms && workspace.IsByGroup);
        workspace.Choose(new CarChoice("E87", "N43"));
        workspace.IsBySymptom = true;
        Until(() => workspace.Tree.Any(n => n.Title.StartsWith("Noticed", StringComparison.Ordinal)));
        // The gadget is only in the car with the other engine
        Assert.Equal(["Noticed (2)", "Parts (1)"], workspace.Tree.Select(n => n.Title));
        Assert.Equal(["Too wet (1)", "Squeaks (1)"], workspace.Tree[0].Children.Select(n => n.Title));
        Assert.True(workspace.Tree[0].IsExpanded);
        Assert.Equal(["TIS-3", "REP-JOB-A", "TIS-9"], Leaves(workspace.Tree).Select(d => d.Key));
        workspace.IsByGroup = true;
        Until(() => workspace.Tree.Any(n => n.Code == "34"));
    });

    [Fact]
    public void The_search_leads_to_the_symptoms() => With((workspace, _) =>
    {
        LibraryBuilder.AddTis(ista.Library, Core.Tis.TisDisc.Find(new MadeUpTis(ista.Folder).Folder)!, null, default);
        workspace.Reset(RepairLibrary.Open(ista.Library));
        workspace.Choose(new CarChoice("E87", "N43"));
        workspace.Search = "squeak";
        Until(() => workspace.HasSymptomHits);
        var hit = Assert.Single(workspace.SymptomHits);
        Assert.Equal(("Squeaks (1)", "Noticed"), (hit.Title, hit.Detail));
        workspace.ShowSymptomCommand.Execute(hit);
        Assert.True(workspace is { IsBySymptom: true, IsBrowsing: true, HasSymptomHits: false });
        Until(() => workspace.Tree.Any(n => n.Title.StartsWith("Noticed", StringComparison.Ordinal)));
        Assert.True(workspace.Tree[0].IsExpanded && workspace.Tree[0].Children[1].IsExpanded && !workspace.Tree[0].Children[0].IsExpanded);
    });

    [Fact]
    public void What_the_reader_added_is_listed_for_the_car() => With((_, library) =>
    {
        var notes = new OwnNotes();
        var workspace = new WorkspaceViewModel(notes);
        workspace.Reset(library);
        workspace.Choose(new CarChoice("E87", "N43"));
        workspace.IsOwn = true;
        Until(() => workspace.CountText == Localization.Loc.T("Own.None"));

        workspace.Open(library.Find("REP-JOB-A")!);
        Until(() => workspace.Main.Page != null);
        workspace.Main.IsStarred = true;
        workspace.Main.WriteCommand.Execute(null);
        Assert.True(workspace.Main.HasOwnText);
        workspace.Main.OwnText = "long socket";
        notes.Tick("REP-JOB-A", "E87", ["one"], true, 3);
        // On another car, and a document that is not in this library
        notes.Tick("REP-JOB-A", "E90", ["one"], true, 3);
        notes.Star("GONE", true);
        Until(() => workspace.Tree.Count == 3);
        Assert.All(workspace.Tree, n => Assert.Equal("REP-JOB-A", Assert.Single(n.Children).Document!.Key));
        Assert.Equal("1/3", workspace.Tree[0].Children[0].Code);
        Assert.True(workspace.Tree[0].IsExpanded);

        workspace.Main.OwnText = "";
        Assert.True(workspace.Main.HasOwnText);
        workspace.Main.IsStarred = false;
        workspace.Main.RestartCommand.Execute(null);
        Until(() => workspace.Tree.Count == 0);
        Assert.Single(notes.Jobs);
    });

    [Fact]
    public void An_own_car_has_its_own_notes_and_worksheet() => With((_, library) =>
    {
        var notes = new OwnNotes();
        var workspace = new WorkspaceViewModel(notes) { Confirm = _ => true };
        workspace.Reset(library);
        workspace.Choose(new CarChoice("E87"));
        workspace.Open(library.Find("REP-JOB-A")!);
        Until(() => workspace.Main.HasLinks);
        workspace.Main.OwnText = "for all";

        workspace.EditCarCommand.Execute(null);
        Assert.False(workspace.SaveCarCommand.CanExecute(null));
        (workspace.CarName, workspace.CarPlate) = (" Blue ", "ABC-123");
        workspace.SaveCarCommand.Execute(null);
        Assert.Equal(("Blue", false, "ABC-123"), (workspace.CarTitle, workspace.IsEditingCar, workspace.Sheet.Plate));
        // The engine is remembered with the car, which is not among the recent ones
        workspace.Engine = workspace.Engines.Single(e => e.Engine == "N52");
        var blue = Assert.Single(notes.Cars);
        Assert.Equal(new CarChoice("E87", "N52"), blue.Car);

        workspace.Main.WriteCommand.Execute(null);
        workspace.Main.CarText = "for the blue one";
        workspace.IsOnSheet = true;
        Assert.True(workspace is { IsOnSheet: true, Main: { HasOwnText: true, HasCarText: true, OwnText: "for all" } });

        // Any other E87
        workspace.Choose(new CarChoice("E87"));
        Assert.True(workspace is { IsOnSheet: false, HasOwnCar: false, Main: { HasOwnText: true, HasCarText: false } });
        workspace.Choose(blue);
        Assert.Equal(("for the blue one", true), (workspace.Main.CarText, workspace.IsOnSheet));
        workspace.Sheet.Plate = "XYZ-789";
        Assert.Contains("XYZ-789", workspace.CarDetail);

        workspace.RemoveCarCommand.Execute(null);
        Assert.Equal((false, "E87", 0), (workspace.HasOwnCar, workspace.Car!.Chassis, notes.Cars.Count));
        Assert.True(notes.Sheet(blue.Id).IsEmpty);
    });

    [Fact]
    public void The_worksheet_asks_for_the_variant_and_knows_the_tools() => With((_, library) =>
    {
        var notes = new OwnNotes();
        var workspace = new WorkspaceViewModel(notes);
        workspace.Reset(library);
        workspace.Choose(new CarChoice("E87"));
        workspace.Open(library.Find("REP-JOB-A")!);
        workspace.IsOnSheet = true;
        var sheet = workspace.Sheet;
        Until(() => sheet.HasChoices && workspace.Main.HasLinks);
        Assert.True(sheet.HasJobs && sheet.Date.Length > 0);
        Assert.Null(sheet.Choices.Single().Taken);
        string Text() => new System.Windows.Documents.TextRange(sheet.Page!.ContentStart, sheet.Page.ContentEnd).Text;
        Assert.DoesNotContain("one", Text().Split('\n', '\r'));
        sheet.Choices.Single().Taken = sheet.Choices.Single().Variants.Single(v => v.Document.Key == "AZD-ONE");
        Until(() => sheet.Choices.Single().Taken != null);
        Assert.Contains("one", Text().Split('\n', '\r'));

        // Marked on the page of the tool, it is known everywhere
        int count = SheetTools();
        Assert.Equal(Localization.Loc.T("Tools.Count", count), sheet.ToolText);
        workspace.Open(library.Find("SWZ-TOOL")!);
        Assert.False(workspace.CanBeOnSheet);
        Assert.True(workspace.Main.IsTool);
        workspace.Main.HasTool = true;
        Assert.Equal(Localization.Loc.T("Tools.All", count), sheet.ToolText);
        workspace.Main.BackCommand.Execute(null);
        Until(() => workspace.Main.HasLinks);
        Assert.Contains(workspace.Main.Links.SelectMany(g => g.Links), l => l.IsMine);
        notes.Have("SWZ-TOOL", false);
        Assert.DoesNotContain(workspace.Main.Links.SelectMany(g => g.Links), l => l.IsMine);

        Assert.NotNull(sheet.ForPrint(withPages: false));
        sheet.Confirm = _ => true;
        sheet.ClearCommand.Execute(null);
        Assert.True(sheet.HasNoJobs && sheet.Page == null && sheet.ForPrint(false) == null);

        int SheetTools() => sheet.ForPrint(false)!.Contents.Tools.Count;
    });

    static IEnumerable<Document> Leaves(IEnumerable<TreeNode> nodes) => nodes.SelectMany(n => n.Document is { } document ? [document] : Leaves(n.Children));

    [Fact]
    public void A_chassis_number_sets_the_car_and_is_not_kept() => With((workspace, _) =>
    {
        workspace.Search = "VA11500";
        Until(() => workspace.HasVin);
        workspace.TakeVinCommand.Execute(null);
        Assert.Equal(new CarChoice("E87", "N43", new DateOnly(2007, 3, 1), Steering.Left), workspace.Car);
        Assert.Equal(("", "N43", new DateOnly(2007, 3, 1)), (workspace.Search, workspace.Engine!.Engine, workspace.Month!.Month));
        Assert.DoesNotContain("VA11500", JsonSerializer.Serialize(AppSettings.Current));
    });

    [Fact]
    public void A_remembered_car_can_be_read_again()
    {
        var car = new CarChoice("E87", "N43", new DateOnly(2007, 3, 1), Steering.Left);
        Assert.Equal(car, JsonSerializer.Deserialize<CarChoice>(JsonSerializer.Serialize(car)));
    }

    [Theory]
    [InlineData("3411220", "34 11 220")]
    [InlineData("341280", "34 1 280")]
    [InlineData("3400...", "34 00")]
    [InlineData("00 12 34 (567)", "00 12 34 (567)")]
    public void Numbers_are_written_as_in_the_workshop(string number, string text) => Assert.Equal(text, Labels.Number(number));

    [Fact]
    public void The_cars_come_by_series_with_the_picture_of_the_newest_that_has_one()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var picture = new System.Windows.Media.DrawingImage();
        picture.Freeze();
        CarChoice? chosen = null;
        var cars = AppTests.OnWindowThread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var page = new CarsViewModel(c => chosen = c, () => new Dictionary<string, System.Windows.Media.ImageSource> { ["E87"] = picture });
            page.Reset(RepairLibrary.Open(ista.Library));
            Assert.True(page.Series.Single().HasNoPicture);
            Until(() => !page.Series.Single().HasNoPicture);
            page.ChooseCommand.Execute(page.Series.Single().Cars.Single());
            return page.Series;
        });
        Assert.Same(picture, cars.Single().Picture);
        Assert.Equal(new CarChoice("E87"), chosen);
    }
}
