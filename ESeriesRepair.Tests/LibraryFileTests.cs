using ESeriesRepair.Core.Library;
using ESeriesRepair.Services;
using ESeriesRepair.ViewModels;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Tests;

public sealed class LibraryFileTests : IDisposable
{
    readonly MadeUpIsta ista = new();

    public LibraryFileTests() => AppSettings.IsSaved = false;

    public void Dispose()
    {
        RepairLibrary.ReleaseFiles();
        ista.Dispose();
    }

    string Other => Path.Combine(ista.Folder, "stick", "copy.replib");

    string Import()
    {
        LibraryBuilder.Build(ista.Library, ista.Source, null, default);
        return ista.Library;
    }

    static void Change(string path, string sql)
    {
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            Assert.True(command.ExecuteNonQuery() > 0);
        }
    }

    [Fact]
    public void A_copy_is_the_same_library()
    {
        string library = Import();
        LibraryFile.Copy(library, Other, null, default);
        Assert.Equal(File.ReadAllBytes(library), File.ReadAllBytes(Other));
        Assert.Equal([Path.GetFileName(Other)], Directory.GetFiles(Path.GetDirectoryName(Other)!).Select(Path.GetFileName));
        Assert.Throws<ArgumentException>(() => LibraryFile.Copy(library, library.ToUpperInvariant(), null, default));
    }

    [Fact]
    public void A_good_library_passes_the_check()
    {
        var result = LibraryCheck.Run(Import(), null, default);
        Assert.Equal(0, result.Damaged);
        Assert.True(result is { Texts: > 0, Pictures: > 0 });
    }

    [Theory]
    [InlineData("UPDATE picture SET data = x'00' WHERE id = 1")]
    [InlineData("UPDATE content SET data = x'00' WHERE id = 1")]
    [InlineData("DELETE FROM picture WHERE id = 1")]
    [InlineData("DELETE FROM document_text WHERE document = 1")]
    public void Damage_is_found_and_not_taken_over(string damage)
    {
        string library = Import();
        LibraryFile.Copy(library, Other, null, default);
        byte[] good = File.ReadAllBytes(Other);
        Change(library, damage);
        Assert.True(LibraryCheck.Run(library, null, default).Damaged > 0);
        Assert.Throws<LibraryDamagedException>(() => LibraryFile.Copy(library, Other, null, default));
        Assert.Equal(good, File.ReadAllBytes(Other));
    }

    [Fact]
    public void A_file_without_its_end_is_not_taken_over()
    {
        string library = Import();
        byte[] all = File.ReadAllBytes(library);
        Directory.CreateDirectory(Path.GetDirectoryName(Other)!);
        File.WriteAllBytes(Other, all[..^5000]);
        Assert.Throws<LibraryDamagedException>(() => LibraryFile.Copy(Other, library, null, default));
        File.WriteAllText(Other, "a letter to the widget maker");
        Assert.Throws<LibraryFormatException>(() => LibraryFile.Copy(Other, library, null, default));
        Assert.Equal(all, File.ReadAllBytes(library));
    }

    [Fact]
    public void A_cancelled_copy_leaves_nothing()
    {
        Assert.ThrowsAny<OperationCanceledException>(() => LibraryFile.Copy(Import(), Other, null, new CancellationToken(true)));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Other)!));
    }

    [Fact]
    public void The_library_tells_what_is_complete()
    {
        string path = Import();
        var library = RepairLibrary.Open(path);
        var contents = Assert.Single(library.Contents());
        Assert.Equal((DocumentSource.Ista, "4.10.10", "07/2020"), (contents.Source, contents.Version, contents.Date));
        Assert.True(contents is { IsComplete: false, Documents: > 0, Pictures: > 0 });
        // ISTA itself has nothing for the first two; the third is there, but broken
        Assert.Equal(["TED-EMPTY", "picture 813"], contents.Lacking);
        Assert.StartsWith("TED-BROKEN: ", Assert.Single(contents.Failed));
        Change(path, "UPDATE problem SET item = 'TIS 1/02' WHERE item = 'TED-BROKEN'");
        Assert.True(Assert.Single(library.Contents()).IsComplete);
    }

    [Fact]
    public void The_app_takes_a_library_from_another_PC_and_gives_one_away() => AppTests.OnWindowThread(() =>
    {
        SynchronizationContext.SetSynchronizationContext(null);
        string source = Import(), home = Path.Combine(ista.Folder, "home", "repair.replib");
        var main = new MainViewModel { HomePath = home };
        main.Open(source);
        Assert.True(main.IsElsewhere);
        main.Section = Section.Settings;
        main.LoadAsync(source, ask: false).Wait();
        Assert.Equal((home, false, Section.Settings, false), (main.LibraryPath, main.IsElsewhere, main.Section, main.IsError));
        Assert.Contains(source, main.Message);

        main.SaveAsync(Other).Wait();
        Assert.False(main.IsError);
        Assert.Equal(File.ReadAllBytes(home), File.ReadAllBytes(Other));
        main.SaveAsync(home).Wait();
        Assert.True(main.IsError);
        main.CheckAsync().Wait();
        Assert.False(main.IsError);
        main.ListSourcesAsync().Wait();
        Assert.Equal([SourceState.Partial, SourceState.None, SourceState.None], main.Sources.Select(s => s.State));
        return true;
    });

    [Theory]
    [InlineData("", "0,1,2,3,4")]
    [InlineData("2", "1")]
    [InlineData(" 1-3, 5 ", "0,1,2,4")]
    [InlineData("4–5; 1,1", "0,3,4")]
    [InlineData("0", null)]
    [InlineData("3-2", null)]
    [InlineData("2-6", null)]
    [InlineData("1-2-3", null)]
    [InlineData("-", null)]
    [InlineData("two", null)]
    [InlineData(",", null)]
    public void Pages_to_print(string text, string? pages) =>
        Assert.Equal(pages, PrintViewModel.PagesIn(text, 5) is { } found ? string.Join(',', found) : null);
}
