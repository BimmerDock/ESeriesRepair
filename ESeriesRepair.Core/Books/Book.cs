namespace ESeriesRepair.Core.Books;

/// <summary>Shows and reads scanned books. Windows can do both, but only in the app.</summary>
public interface IBookReader
{
    IBook Open(string path);
}

public interface IBook : IDisposable
{
    int PageCount { get; }

    /// <param name="page">From 0.</param>
    BookPage Read(int page);
}

/// <param name="Grey">One byte for each pixel, row by row.</param>
/// <param name="Lines">The text that was recognised; scans have mistakes in it.</param>
public sealed record BookPage(int Width, int Height, byte[] Grey, IReadOnlyList<BookLine> Lines)
{
    /// <summary>The back of a sheet. Dust is on it all the same.</summary>
    public bool IsBlank => Lines.Count < 3 && Grey.LongCount(p => p < 128) <= Grey.LongLength / 1000;
}

public sealed record BookLine(string Text, int X, int Y);
