using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ESeriesRepair.Core.Books;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ESeriesRepair.Services;

/// <summary>PDF files and their text, with what Windows brings along.</summary>
sealed class BookReader : IBookReader
{
    /// <summary>Pixels across a page, so that small print can still be read. The tables of contents are wide and have the smallest.</summary>
    const uint Tall = 1600, Wide = 2600;

    /// <summary>Text recognition comes with the languages of Windows.</summary>
    public static bool IsPossible => Engine() != null;

    static OcrEngine? Engine()
    {
        // The books are English; other Latin letters will do too
        var languages = OcrEngine.AvailableRecognizerLanguages;
        var best = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? languages.FirstOrDefault(l => l.Script == "Latn");
        return best == null ? null : OcrEngine.TryCreateFromLanguage(new Language(best.LanguageTag));
    }

    public IBook Open(string path)
    {
        try
        {
            var file = StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask().GetAwaiter().GetResult();
            return new Book(PdfDocument.LoadFromFileAsync(file).AsTask().GetAwaiter().GetResult(), Engine() ?? throw new InvalidDataException("no text recognition"));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    sealed class Book(PdfDocument document, OcrEngine engine) : IBook
    {
        public int PageCount => (int)document.PageCount;

        public BookPage Read(int page)
        {
            try
            {
                return ReadAsync(page).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is COMException or ArgumentException)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
        }

        async Task<BookPage> ReadAsync(int number)
        {
            using var page = document.GetPage((uint)number);
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = page.Size.Width > page.Size.Height ? Wide : Tall }).AsTask().ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
            using var colours = await decoder.GetSoftwareBitmapAsync().AsTask().ConfigureAwait(false);
            using var bitmap = SoftwareBitmap.Convert(colours, BitmapPixelFormat.Gray8);
            var grey = new byte[bitmap.PixelWidth * bitmap.PixelHeight];
            bitmap.CopyToBuffer(grey.AsBuffer());
            var text = await engine.RecognizeAsync(bitmap).AsTask().ConfigureAwait(false);
            return new BookPage(bitmap.PixelWidth, bitmap.PixelHeight, grey, text.Lines.Select(l => new BookLine(l.Text, (int)l.Words[0].BoundingRect.X, (int)l.Words[0].BoundingRect.Y)).ToList());
        }

        public void Dispose()
        {
        }
    }
}
