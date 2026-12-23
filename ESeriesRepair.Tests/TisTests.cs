using System.Text;
using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Core.Tis;

namespace ESeriesRepair.Tests;

public sealed class TisTests : IDisposable
{
    readonly MadeUpIsta ista = new();
    readonly MadeUpTis tis;

    public TisTests() => tis = new MadeUpTis(ista.Folder);

    public void Dispose() => ista.Dispose();

    RepairLibrary Import()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        Assert.False(RepairLibrary.Open(ista.Library).HasTis);
        Assert.Empty(LibraryBuilder.AddTis(ista.Library, TisDisc.Find(ista.Folder)!, null, default).Problems);
        return RepairLibrary.Open(ista.Library);
    }

    static string[] Keys(RepairLibrary library) => Enum.GetValues<DocumentKind>().SelectMany(library.Documents).Where(d => d.Source == DocumentSource.Tis).Select(d => d.Key).Order().ToArray();

    [Fact]
    public void Only_what_ISTA_lacks_is_added()
    {
        var library = Import();
        Assert.True(library.HasTis);
        Assert.Contains(new LibrarySource("TIS", "3.0", "12/2007"), library.Sources);
        // The two sheets say the same
        Assert.Equal(["TIS-10", "TIS-2", "TIS-3", "TIS-4", "TIS-7", "TIS-9"], Keys(library));
        Assert.Equal(DocumentSource.Ista, library.Find("REP-JOB-A")!.Source);
        Assert.Equal(("Hammer", "Tongs"), (library.Find("TIS-9")!.Variant, library.Find("TIS-10")!.Variant));

        var job = library.Find("TIS-2")!;
        Assert.Equal((DocumentKind.Repair, "3411555", "Greasing the gadget", "3411"), (job.Kind, job.Number, job.Title, job.Group));
        Assert.Equal((DocumentKind.ServiceInformation, "34 01 02 (003)", "34"), (library.Find("TIS-3")!.Kind, library.Find("TIS-3")!.Number, library.Find("TIS-3")!.Group));
        Assert.Contains(library.Search("gadget", _ => true, 50), h => h.Document == job);
        Assert.Equal(MatchKind.Number, library.Search("34 11 555", _ => true, 50)[0].Match);
    }

    [Fact]
    public void An_import_from_ISTA_can_bring_the_TIS_along()
    {
        var seen = new List<double>();
        LibraryBuilder.Build(ista.Library, ista.Source, new Direct(p => seen.Add(p.Fraction)), default, TisDisc.Find(tis.Folder));
        Assert.Equal(["TIS-10", "TIS-2", "TIS-3", "TIS-4", "TIS-7", "TIS-9"], Keys(RepairLibrary.Open(ista.Library)));
        Assert.Equal(seen.Order(), seen);
    }

    [Fact]
    public void A_cancelled_addition_leaves_the_library_as_it_was()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        byte[] before = File.ReadAllBytes(ista.Library);
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => LibraryBuilder.AddTis(ista.Library, TisDisc.Find(tis.Folder)!, new Direct(p =>
        {
            if (p.Phase == BuildPhase.Documents)
                cancel.Cancel();
        }), cancel.Token));
        Assert.Equal(before, File.ReadAllBytes(ista.Library));
        Assert.Equal([ista.Library], Directory.GetFiles(Path.GetDirectoryName(ista.Library)!));
    }

    [Fact]
    public void Documents_of_the_TIS_know_their_cars()
    {
        var library = Import();
        bool For(string key, string engine, int year, int month) =>
            library.FitOf(library.Find(key)!.Fit)?.Applies(new VehicleFilter { Chassis = ["E87"], Engine = engine, BuildMonth = new DateOnly(year, month, 1) }) != false;
        Assert.True(For("TIS-2", "N52", 2005, 1));
        Assert.False(For("TIS-2", "N43", 2007, 5));
        Assert.Null(library.FitOf(library.Find("TIS-3")!.Fit));
        // Each engine has its own months
        Assert.Equal(("Inspection I", "118i, 130i · Touring · automatic · 09/2004 –"), (library.Find("TIS-4")!.Title, library.Find("TIS-4")!.Variant));
        Assert.True(For("TIS-4", "N52", 2005, 8) && For("TIS-4", "N43", 2007, 3));
        Assert.True(For("TIS-7", "N43", 2008, 3));
        Assert.False(For("TIS-7", "N43", 2008, 2) || For("TIS-7", "N52", 2008, 3));
        Assert.False(For("TIS-4", "N52", 2005, 9) || For("TIS-4", "N43", 2007, 2));
    }

    [Fact]
    public void Links_of_the_TIS_lead_to_the_newer_page_where_there_is_one()
    {
        var library = Import();
        var links = library.Links(library.Find("TIS-2")!.Id);
        Assert.Equal(["REP-JOB-A"], links["H1"].Select(d => d.Key));
        Assert.Equal(["TIS-3"], links["H2"].Select(d => d.Key));
        var picture = Assert.Single(library.Pictures(library.Find("TIS-2")!.Id));
        var shown = AppTests.OnWindowThread(() => System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(library.ReadPicture(picture.Id)), default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad) is var frame
            ? (frame.PixelWidth, frame.PixelHeight) : default);
        Assert.Equal((4, 2), shown);
    }

    static string[] SymptomsOf(RepairLibrary library)
    {
        var documents = library.SymptomDocuments();
        var names = library.Symptoms.ToDictionary(s => s.Id, s => s.Name);
        return library.Symptoms.Select(s => $"{names.GetValueOrDefault(s.Parent)}/{s.Name}: {string.Join(' ', documents[s.Id].Select(d => d.Key).Order())}").ToArray();
    }

    // What is noticed comes first; a document is only at the most exact symptom, and in the newer edition where there is one
    static readonly string[] Symptoms = ["/Noticed: ", "Noticed/Too wet: TIS-3", "Noticed/Squeaks: REP-JOB-A TIS-2", "/Parts: TIS-9", "Parts/Gadget: TIS-2"];

    [Fact]
    public void The_symptoms_lead_to_the_documents() => Assert.Equal(Symptoms, SymptomsOf(Import()));

    [Fact]
    public void A_library_that_has_the_TIS_already_gets_the_symptoms()
    {
        Import();
        RepairLibrary.ReleaseFiles();
        using (var connection = LibraryFormat.Open(ista.Library, Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, pooled: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "DROP TABLE symptom; DROP TABLE symptom_document;";
            command.ExecuteNonQuery();
        }
        var before = RepairLibrary.Open(ista.Library);
        Assert.False(before.HasSymptoms);
        Assert.Empty(before.Symptoms);
        Assert.Empty(before.SymptomDocuments());
        Assert.False(before.Contents().Single(c => c.Source == DocumentSource.Tis).IsComplete);
        string[] keys = Keys(before);

        LibraryBuilder.AddTis(ista.Library, TisDisc.Find(ista.Folder)!, null, default);
        var after = RepairLibrary.Open(ista.Library);
        Assert.Equal(Symptoms, SymptomsOf(after));
        Assert.Equal(keys, Keys(after));
        Assert.True(after.Contents().Single(c => c.Source == DocumentSource.Tis).IsComplete);
    }

    [Fact]
    public void Pictures_are_unpacked()
    {
        var picture = TisPicture.Read(MadeUpTis.Picture);
        Assert.Equal((4, 2), (picture.Width, picture.Height));
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 0 }, picture.Pixels);
        Assert.Throws<InvalidDataException>(() => TisPicture.Read(MadeUpTis.Picture.AsSpan(0, 20)));
        Assert.Throws<InvalidDataException>(() => TisPicture.Read("something else entirely"u8));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(700)]
    [InlineData(60_000)]
    public void Packed_files_are_unpacked(int length)
    {
        var random = new Random(5);
        byte[] data = Enumerable.Range(0, length).Select(i => (byte)(i % 50 < 20 ? 'a' : random.Next(97, 110))).ToArray();
        Assert.Equal(data, Lzw.Unpack(MadeUpTis.Pack(data)));
        Assert.Equal(data, Lzw.Unpack(data));
    }

    static Page PageOf(string text, TisKind kind = TisKind.Repair)
    {
        var page = PageReader.Read(TisPage.Of(@"{\rtf1\sectd " + text + "}", kind).Page, out var unknown);
        Assert.Empty(unknown);
        return page;
    }

    static string TextOf(string text) => PageText.Plain(TisPage.Of(@"{\rtf1\sectd " + text + "}", TisKind.Repair).Page);

    [Fact]
    public void Nothing_of_a_text_is_lost()
    {
        // The old program did not always leave a space after a tab
        Assert.Contains("Order number", TextOf(@"\pard Tool\tabOrder number\par"));
        Assert.Contains("27C5", TextOf(@"\pard Memory entries of the DME:\tab27C5\par"));
        Assert.Contains("8 Ω", TextOf(@"\pard Resistance 8 \f1 W\f0 \par"));
        Assert.Contains("Größe", TextOf(@"\pard Gr\'f6\'dfe\par"));
        Assert.Contains("________", TextOf(@"\pard Number: \v --FGSTNR--\plain\par"));
        Assert.DoesNotContain("secret", TextOf(@"\pard Seen\v secret\plain\par"));
    }

    [Fact]
    public void A_warning_takes_in_what_is_further_to_the_right()
    {
        var blocks = PageOf(@"\pard\li100 \b Caution:\plain\par\pard\li500 Hot.\par\pard\li500 Very hot.\par\pard\li100 Go on.\par").Blocks;
        Assert.Equal([typeof(Notice), typeof(Paragraph)], blocks.Select(b => b.GetType()));
        Assert.Equal(2, ((Notice)blocks[0]).Blocks.Count);
    }

    [Theory]
    [InlineData("Rear light unit E46 / TOUR", "Rear light cluster, BMW, E46, SPORTS WAGON", true)]
    [InlineData("Rear light unit E46 / TOUR", "Rear light cluster, BMW, E46, SEDAN", false)]
    [InlineData("Gears 260/5 / MECH", "Gears, BMW, 260/6, MANUAL", false)]
    [InlineData("Gears 260/5 / MECH", "Gears, BMW, 260/5, MANUAL", true)]
    [InlineData("Front brake", "Rear brake", false)]
    public void Another_wording_can_be_the_same_page_but_not_another_part(string older, string newer, bool may) =>
        Assert.Equal(may, Likeness.MayBe(new Likeness(DocumentKind.TechnicalData, older), new Likeness(DocumentKind.TechnicalData, newer)));

    [Fact]
    public void Only_with_the_same_values_is_it_the_same_page()
    {
        var data = new Likeness(DocumentKind.TechnicalData, "Lights");
        Assert.True(data.IsSame("Tail 21 W, brake 5 W, fog 10 W, turn 16 W", "Rear 21 W stop 5 W mist 10 W signal 16 W"));
        Assert.False(data.IsSame("Tail 21 W, brake 5 W, fog 10 W, turn 16 W", "Tail 24 W, brake 7 W, fog 10 W, turn 18 W"));
        Assert.False(data.IsSame("Tail 21 W", "Tail 21 W"));
    }

    [Fact]
    public void A_folder_without_a_TIS_is_told()
    {
        Assert.Null(TisDisc.Find(Path.Combine(ista.Folder, "ISTA")));
        Assert.Equal("12/2007", TisDisc.Find(ista.Folder)!.Date);
    }

    sealed class Direct(Action<BuildProgress> report) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => report(value);
    }
}
