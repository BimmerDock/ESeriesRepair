using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Search;

namespace ESeriesRepair.Tests;

public sealed class HungarianTests : IDisposable
{
    readonly MadeUpIsta ista = new();

    public void Dispose() => ista.Dispose();

    static string English(string text) => string.Join(" + ", HungarianWords.Translate(text).SelectMany(m => m.Parts.Count > 0 ? m.Parts.Select(p => p[0]) : [m.Own!]));

    [Theory]
    [InlineData("féktárcsa", "brake disc")]
    [InlineData("FEKTARCSAKAT", "brake disc")]
    [InlineData("a hátsó féktárcsák cseréje", "rear + brake disc + replac")]
    [InlineData("féktárcsacsere", "brake disc + replac")]
    [InlineData("olajszűrőt", "oil filter")]
    [InlineData("nem indul", "does not start")]
    [InlineData("olajfolyás", "oil leak")]
    [InlineData("vízpum", "coolant pump")]
    [InlineData("motor", "engine")]
    [InlineData("M54 olajszint", "M54 + oil level")]
    [InlineData("brake disc", "brake + disc")]
    [InlineData("34 11 220", "34 + 11 + 220")]
    [InlineData("a", "a")]
    public void Words_are_understood(string hungarian, string english) => Assert.Equal(english, English(hungarian));

    [Fact]
    public void Every_word_of_the_list_leads_to_its_own_meaning()
    {
        Assert.All(HungarianWords.All, w =>
        {
            Assert.All(w.English, e => Assert.Matches("^[A-Za-z][A-Za-z0-9 ]+$", e));
            // More than two words are only found together by the first two
            if (w.Hungarian.Length >= 3 && w.Hungarian.Count(c => c == ' ') < 2)
                Assert.Equal(w.English, HungarianWords.Translate(w.Hungarian).SelectMany(m => m.Parts).SelectMany(p => p));
        });
    }

    [Theory]
    [InlineData("hátsó", "front")]
    [InlineData("rear", "front")]
    [InlineData("belső", "outer,exterior,outside")]
    [InlineData("féktárcsa", "")]
    [InlineData("disc", "")]
    public void A_place_has_an_opposite(string word, string others) => Assert.Equal(others, string.Join(',', HungarianWords.Translate(word).Single().OtherPlaces));

    [Theory]
    [InlineData("Replacing both brake disks", true)]
    [InlineData("Replacing both front brake discs", false)]
    [InlineData("Replacing brake discs, front and rear", true)]
    public void A_title_need_not_tell_the_place_but_must_not_tell_another(string title, bool isFound)
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        int id = library.Find("REP-JOB-A")!.Id;
        using (var connection = LibraryFormat.Open(ista.Library, Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, pooled: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO document_search(document_search) VALUES ('delete-all'); INSERT INTO document_search(rowid, title) VALUES ($id, $title);";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$title", title);
            command.ExecuteNonQuery();
        }
        foreach (string text in new[] { "hátsó féktárcsa csere", "rear brake replacing" })
            Assert.Equal(isFound ? [new SearchHit(library.Find("REP-JOB-A")!, MatchKind.Title)] : [], library.Search(text, _ => true, 9, HungarianWords.Translate(text)));
    }

    [Fact]
    public void Documents_and_symptoms_are_found()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        var library = RepairLibrary.Open(ista.Library);
        Assert.Empty(library.Search("nyomaték", _ => true, 9));
        Assert.Contains(library.Search("nyomaték", _ => true, 9, HungarianWords.Translate("nyomaték")), h => h.Document.Kind == DocumentKind.Torque);

        Symptom[] symptoms = [new(1, 0, "Leakage"), new(2, 1, "Oil leak"), new(3, 1, "Water"), new(4, 0, "Engine"), new(5, 4, "Oil leak")];
        string[] Found(string text) => RepairLibrary.SearchSymptoms(symptoms, HungarianWords.Translate(text)).Select(s => $"{s.Id}").ToArray();
        Assert.Equal(["2", "5"], Found("olajfolyás"));
        Assert.Equal(["1", "5"], Found("szivárgás"));
        Assert.Equal(["5"], Found("motor olajfolyás"));
        Assert.Empty(Found("fék"));
    }
}
