using BimmerDock.Ista;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Tests;

public sealed class LibraryTests : IDisposable
{
    readonly MadeUpIsta ista = new();

    public void Dispose() => ista.Dispose();

    RepairLibrary Import()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        return RepairLibrary.Open(ista.Library);
    }

    [Fact]
    public async Task A_library_that_is_being_read_can_be_replaced()
    {
        Import();
        RepairLibrary.ReleaseFiles();
        var reader = File.Open(ista.Library, FileMode.Open, FileAccess.Read, FileShare.Read);
        var closing = Task.Delay(700).ContinueWith(_ => reader.Dispose());
        Assert.NotEmpty(Import().Sources);
        await closing;
    }

    static VehicleFilter Car(string engine) => new() { Chassis = ["E87"], Engine = engine };

    [Fact]
    public void Takes_what_is_for_the_E_series()
    {
        var library = Import();
        Assert.Equal([new LibrarySource("ISTA", "4.10.10", "07/2020")], library.Sources);
        var keys = Enum.GetValues<DocumentKind>().SelectMany(library.Documents).Select(d => d.Key).Order();
        Assert.Equal(["AZD-ONE", "AZD-TWO", "COM-FLUIDS", "REP-JOB-A", "SWS-USED", "SWZ-NEWER", "SWZ-TOOL", "TED-RIDDLE"], keys);
        Assert.Equal(["E87"], library.Chassis.Keys);

        var job = library.Find("rep-job-a")!;
        Assert.Equal(("REP-JOB-A", DocumentKind.Repair, "3411000", "Replacing the widget", "2019-08-09"), (job.Key, job.Kind, job.Number, job.Title, job.Date));
        Assert.StartsWith("<PAGE><STEP>Undo", library.ReadPage(job.Id));
        // A key is no number, and the service information has one of its own
        Assert.Equal("", library.Find("AZD-ONE")!.Number);
        Assert.Equal("00 12 34 (567)", library.Find("SWS-USED")!.Number);
    }

    [Fact]
    public void What_cannot_be_read_is_reported_and_does_not_stop_the_import()
    {
        var problems = Import().Problems;
        Assert.Equal(["TED-BROKEN", "TED-EMPTY", "picture 813"], problems.Select(p => p.Item));
    }

    [Fact]
    public void A_document_knows_its_cars()
    {
        var library = Import();
        Assert.Null(library.FitOf(library.Find("REP-JOB-A")!.Fit));
        Assert.Null(library.FitOf(library.Find("TED-RIDDLE")!.Fit));
        var one = library.FitOf(library.Find("AZD-ONE")!.Fit)!;
        Assert.True(one.Applies(Car("N52")));
        Assert.False(one.Applies(Car("N43")));
        Assert.Equal("S522", library.FitOf(library.Find("AZD-TWO")!.Fit)!.NeedOf(Car("N43"))!.ToString());
    }

    [Fact]
    public void Parts_of_a_page_are_for_their_own_cars()
    {
        var library = Import();
        var parts = library.Parts(library.Find("REP-JOB-A")!.Id);
        // 9 is on the page, but nothing is known about it
        Assert.Equal([7, 8], parts.Keys.Order());
        Assert.True(parts[7]!.Applies(Car("N52")));
        Assert.False(parts[7]!.Applies(Car("N43")));
        // Only for a car that is not in the library: that is not the same as for all
        Assert.NotNull(parts[8]);
        Assert.False(parts[8]!.Applies(Car("N52")) || parts[8]!.Applies(Car("N43")));
    }

    [Fact]
    public void Links_lead_to_the_other_documents()
    {
        var library = Import();
        var links = library.Links(library.Find("REP-JOB-A")!.Id);
        // One for each engine; that of the F30 is not there
        Assert.Equal(["AZD-ONE", "AZD-TWO"], links["H1"].Select(d => d.Key));
        Assert.Equal(["SWS-USED"], links["H2"].Select(d => d.Key));
        Assert.Equal(["SWS-USED"], links["H3"].Select(d => d.Key));
        Assert.Empty(links["H4"]);
        Assert.Equal(["SWZ-TOOL"], links["SWZ-TOOL"].Select(d => d.Key));
        // By the number of the tool, when no table has the link
        Assert.Equal(["SWZ-TOOL"], links["H7"].Select(d => d.Key));
        Assert.Equal(["SWZ-TOOL"], links["SWZ-SWZ-SWZ34-1050"].Select(d => d.Key));
        Assert.Empty(links["H8"]);
        Assert.Null(library.FitOf(Assert.Single(links["SWZ-NEWER"]).Fit));
        Assert.Equal(["REP-JOB-A"], library.UsedBy(library.Find("SWZ-TOOL")!.Id).Select(d => d.Key));
        Assert.Equal(["REP-JOB-A"], library.UsedBy(library.Find("SWS-USED")!.Id).Select(d => d.Key));
    }

    [Fact]
    public void Documents_have_a_group()
    {
        var library = Import();
        Assert.Equal([("00", "Service"), ("34", "Stopping"), ("3411", "Front widgets")], library.Groups.Select(g => (g.Key, g.Value)).Order());
        string Group(string key) => library.Find(key)!.Group;
        Assert.Equal(("3411", "34", "34", ""), (Group("REP-JOB-A"), Group("AZD-ONE"), Group("SWZ-TOOL"), Group("SWS-USED")));
    }

    [Fact]
    public void Technical_data_tells_its_car() => Assert.Equal("E87 Wagon", Import().Find("TED-RIDDLE")!.Variant);

    [Fact]
    public void The_search_takes_numbers_first_then_titles_then_texts()
    {
        var library = Import();
        string[] Found(string text, int most = 50) => library.Search(text, _ => true, most).Select(h => $"{h.Match} {h.Document.Key}").ToArray();
        Assert.Equal("Number REP-JOB-A", Found("34 11")[0]);
        Assert.Equal(["Number SWZ-TOOL", "Text REP-JOB-A"], Found("34 1 050"));
        Assert.Equal(["Title REP-JOB-A"], Found("repl widg"));
        Assert.Equal(["Text REP-JOB-A"], Found("sprocket"));
        Assert.Equal(["Title TED-RIDDLE"], Found("wagon"));
        Assert.Empty(Found("\" * ("));
        Assert.Single(Found("the", 1));
        Assert.DoesNotContain(library.Search("torques", d => d.Key != "AZD-ONE", 50), h => h.Document.Key == "AZD-ONE");
    }

    [Theory]
    [InlineData("VA11500", "N43")]
    [InlineData("WBAAA12000VA11500", "N43")]
    [InlineData("WBAAA11000VA11500", null)]
    [InlineData("VB11500", null)]
    public void A_chassis_number_leads_to_the_car(string vin, string? engine)
    {
        var car = Import().FindCar(vin);
        Assert.Equal(engine, car?.Engine);
        if (car != null)
            Assert.Equal(("E87", new DateOnly(2007, 3, 1), true, Steering.Left), (car.Chassis, car.BuildMonth, car.IsAutomatic, car.Steering));
    }

    [Fact]
    public void Pictures_and_films_come_along()
    {
        var library = Import();
        var pictures = library.Pictures(library.Find("REP-JOB-A")!.Id);
        Assert.Equal([("G1", ""), ("G2", ""), ("G3", ".mp4")], pictures.Select(p => (p.Link, p.Film)).Order());
        Assert.Equal(MadeUpIsta.Picture, library.ReadPicture(pictures.Single(p => p.Link == "G2").Id));
        Assert.Equal(MadeUpIsta.Film, library.ReadPicture(pictures.Single(p => p.Link == "G3").Id));
        // The same picture under another number is stored once
        Assert.Equal(pictures.Single(p => p.Link == "G1").Id, library.Pictures(library.Find("SWZ-TOOL")!.Id).Single().Id);
    }

    [Fact]
    public void A_cancelled_import_leaves_the_old_library()
    {
        Import();
        byte[] before = File.ReadAllBytes(ista.Library);
        RepairLibrary.ReleaseFiles();
        using var cancel = new CancellationTokenSource();
        var progress = new Direct(p =>
        {
            if (p.Phase == BuildPhase.Pictures)
                cancel.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => LibraryBuilder.Build(ista.Library, ista.Source, progress, cancel.Token));
        Assert.Equal(before, File.ReadAllBytes(ista.Library));
        Assert.Equal([ista.Library], Directory.GetFiles(Path.GetDirectoryName(ista.Library)!));
    }

    [Fact]
    public void The_progress_never_goes_back()
    {
        var seen = new List<double>();
        LibraryBuilder.Build(ista.Library, ista.Source, new Direct(p => seen.Add(p.Fraction)), default);
        Assert.Equal(seen.Order(), seen);
        Assert.InRange(seen[^1], 0.9, 1);
    }

    [Fact]
    public void Importing_again_replaces_a_library_that_is_in_use()
    {
        var library = Import();
        Import();
        Assert.NotNull(library.Find("REP-JOB-A"));
    }

    [Fact]
    public void Other_files_are_refused()
    {
        string file = Path.Combine(ista.Folder, "other.replib");
        File.WriteAllText(file, new string('x', 5000));
        Assert.False(Assert.Throws<LibraryFormatException>(() => RepairLibrary.Open(file)).IsNewer);
        Import();
        using (var connection = LibraryFormat.Open(ista.Library, Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, pooled: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA user_version = {LibraryFormat.Version + 1}";
            command.ExecuteNonQuery();
        }
        Assert.True(Assert.Throws<LibraryFormatException>(() => RepairLibrary.Open(ista.Library)).IsNewer);
    }

    sealed class Direct(Action<BuildProgress> report) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => report(value);
    }
}
