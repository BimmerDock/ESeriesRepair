using System.Globalization;
using System.Printing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using ESeriesRepair.Controls;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>A page in the preview.</summary>
public sealed record PreviewPage(DocumentPaginator Paginator, int Number)
{
    public string Label => $"{Number + 1}/{Paginator.PageCount}";
}

/// <summary>
/// The preview and the choices before printing. The dialog of Windows 11 can only show a preview of apps of another kind, so
/// the app has its own instead.
/// </summary>
public sealed class PrintViewModel : ObservableObject
{
    const int MostCopies = 99;

    readonly Printed printed;
    IReadOnlyList<PrinterInfo> printers = [];
    IReadOnlyList<Paper> papers = [Paper.A4];
    IReadOnlyList<PreviewPage> pages = [];
    PrinterInfo? printer;
    Paper paper = Paper.A4;
    bool canDuplex, isDuplex, isReady;
    string copies = "1", range = "";
    string? message;
    double zoom = 0.9;

    public PrintViewModel(Printed printed)
    {
        this.printed = printed;
        PrintCommand = new RelayCommand(Print, () => CanPrint);
        ZoomInCommand = new RelayCommand(() => Zoom *= 1.2);
        ZoomOutCommand = new RelayCommand(() => Zoom /= 1.2);
        LayOut();
    }

    /// <summary>The job is with the printer: the window can close.</summary>
    public event Action? Printed;

    public string Title => printed.Title;

    public RelayCommand PrintCommand { get; }

    public RelayCommand ZoomInCommand { get; }

    public RelayCommand ZoomOutCommand { get; }

    public IReadOnlyList<PrinterInfo> PrinterList { get => printers; private set => SetProperty(ref printers, value); }

    public IReadOnlyList<Paper> Papers { get => papers; private set => SetProperty(ref papers, value); }

    public IReadOnlyList<PreviewPage> Pages { get => pages; private set => SetProperty(ref pages, value); }

    public PrinterInfo? ChosenPrinter
    {
        get => printer;
        set
        {
            if (SetProperty(ref printer, value) && value != null)
                _ = ReadOptionsAsync(value);
        }
    }

    public Paper ChosenPaper
    {
        get => paper;
        set
        {
            // The list lets go of its choice for a moment when it is filled again
            if (value != null && SetProperty(ref paper, value))
                LayOut();
        }
    }

    public bool CanDuplex { get => canDuplex; private set => SetProperty(ref canDuplex, value); }

    public bool IsDuplex
    {
        get => isDuplex;
        set
        {
            if (SetProperty(ref isDuplex, value))
                Refresh();
        }
    }

    public string Copies
    {
        get => copies;
        set
        {
            if (SetProperty(ref copies, value))
                Refresh();
        }
    }

    /// <summary>"1-3, 5"; empty: all.</summary>
    public string Range
    {
        get => range;
        set
        {
            if (SetProperty(ref range, value))
                Refresh();
        }
    }

    public double Zoom
    {
        get => zoom;
        set
        {
            if (!SetProperty(ref zoom, Math.Clamp(value, 0.3, 2.5)))
                return;
            OnPropertyChanged(nameof(SheetWidth));
            OnPropertyChanged(nameof(SheetHeight));
        }
    }

    public double SheetWidth => paper.Width * zoom;

    public double SheetHeight => paper.Height * zoom;

    /// <summary>Why it cannot be printed, or what went wrong.</summary>
    public string? Message { get => message; private set => SetProperty(ref message, value); }

    IReadOnlyList<int>? Chosen => PagesIn(range, pages.Count);

    int? CopyCount => int.TryParse(copies, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count is >= 1 and <= MostCopies ? count : null;

    bool CanPrint => isReady && printer != null && Chosen != null && CopyCount != null;

    /// <summary>Some jobs fill more than a hundred sheets, which the page on the screen does not show.</summary>
    public string CountText => Chosen is not { } chosen ? Loc.T("Print.Range.Wrong", pages.Count) : CopyCount is not { } count ? Loc.T("Print.Copies.Wrong", MostCopies)
        : Loc.T("Print.Count", chosen.Count, (canDuplex && isDuplex ? (chosen.Count + 1) / 2 : chosen.Count) * count);

    void Refresh()
    {
        OnPropertyChanged(nameof(CountText));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    void LayOut()
    {
        var paginator = Printer.Paginate(printed, new Size(paper.Width, paper.Height));
        paginator.ComputePageCount();
        Pages = Enumerable.Range(0, paginator.PageCount).Select(i => new PreviewPage(paginator, i)).ToList();
        OnPropertyChanged(nameof(SheetWidth));
        OnPropertyChanged(nameof(SheetHeight));
        Refresh();
    }

    public async Task FindPrintersAsync()
    {
        try
        {
            PrinterList = await Task.Run(Printers.List);
            if (printers.Count == 0)
                Message = Loc.T("Print.NoPrinter");
            ChosenPrinter = printers.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Fail("The printers cannot be listed", ex);
        }
    }

    async Task ReadOptionsAsync(PrinterInfo asked)
    {
        isReady = false;
        Message = null;
        Refresh();
        try
        {
            var options = await Task.Run(() => Printers.OptionsOf(asked));
            if (asked != printer)
                return;
            Papers = options.Papers;
            ChosenPaper = options.Standard;
            CanDuplex = options.CanDuplex;
            IsDuplex = options is { CanDuplex: true, IsDuplex: true };
            isReady = true;
        }
        catch (Exception ex)
        {
            // Drivers fail in many ways, and none may end the app
            if (asked == printer)
                Fail($"The printer {asked.Name} does not answer", ex);
        }
        Refresh();
    }

    void Print()
    {
        if (!CanPrint)
            return;
        Message = null;
        try
        {
            using var queue = Printers.Open(printer!);
            var ticket = Printers.TicketOf(queue).Clone();
            ticket.PageMediaSize = paper.Kind is { } kind ? new PageMediaSize(kind, paper.Width, paper.Height) : new PageMediaSize(paper.Width, paper.Height);
            ticket.PageOrientation = PageOrientation.Portrait;
            ticket.CopyCount = CopyCount;
            ticket.Collation = Collation.Collated;
            if (canDuplex)
                ticket.Duplexing = isDuplex ? Duplexing.TwoSidedLongEdge : Duplexing.OneSided;
            // Laid out again: the pages of the preview are on the screen
            var all = Printer.Paginate(printed, new Size(paper.Width, paper.Height));
            all.ComputePageCount();
            queue.CurrentJobSettings.Description = $"{Loc.T("App.Name")} {Title}";
            bool isCancelled = false;
            var writer = PrintQueue.CreateXpsDocumentWriter(queue);
            writer.WritingCancelled += (_, _) => isCancelled = true;
            writer.Write(new Printer.Some(all, Chosen!), ticket);
            if (isCancelled)
                return;
            Log.Info($"Sent to the printer: {Chosen!.Count} pages, {CopyCount} copies, {paper.Name}, on {printer!.Name}");
            Printed?.Invoke();
        }
        catch (Exception ex) when (IsCancelled(ex))
        {
            // "Print to PDF" asks for a file name, and there the user changed their mind
        }
        catch (Exception ex)
        {
            // No paper, no right to print: many kinds of errors, and none may end the app
            Fail("Printing failed", ex);
        }
    }

    static bool IsCancelled(Exception? ex)
    {
        const int cancelled = 1223, byResult = unchecked((int)0x800704C7);
        for (; ex != null; ex = ex.InnerException)
        {
            if (ex is PrintingCanceledException || ex.HResult == byResult || ex is ExternalException { ErrorCode: byResult } or System.ComponentModel.Win32Exception { NativeErrorCode: cancelled })
                return true;
        }
        return false;
    }

    void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Message = Loc.T("Print.Failed", ex.Message);
    }

    /// <summary>The pages of "1-3, 5", from 0 and each once; all of them for an empty text, null when it cannot be meant.</summary>
    internal static IReadOnlyList<int>? PagesIn(string text, int count)
    {
        if (text.Trim().Length == 0)
            return Enumerable.Range(0, count).ToList();
        var result = new SortedSet<int>();
        foreach (string part in text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split(['-', '–'], StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first) || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last)
                || first < 1 || last < first || last > count)
                return null;
            result.UnionWith(Enumerable.Range(first - 1, last - first + 1));
        }
        return result.Count == 0 ? null : [.. result];
    }
}
