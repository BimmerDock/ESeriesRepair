using System.Printing;

namespace ESeriesRepair.Services;

/// <param name="FullName">With the PC it belongs to, if that is another one.</param>
public sealed record PrinterInfo(string Name, string FullName);

/// <param name="Width">In 1/96 inch, like everything in WPF.</param>
public sealed record Paper(string Name, PageMediaSizeName? Kind, double Width, double Height)
{
    public static readonly Paper A4 = new("A4", PageMediaSizeName.ISOA4, 793.7, 1122.5);
}

/// <summary>What a printer can do.</summary>
public sealed record PrinterOptions(IReadOnlyList<Paper> Papers, Paper Standard, bool CanDuplex, bool IsDuplex);

/// <summary>The printers of Windows. These calls can take seconds when a printer in the network is asleep: not for the window thread.</summary>
static class Printers
{
    /// <summary>A driver often lists dozens of papers and envelopes; these are the ones a job goes on.</summary>
    static readonly (PageMediaSizeName Kind, string Name)[] Usual =
        [(PageMediaSizeName.ISOA4, "A4"), (PageMediaSizeName.ISOA3, "A3"), (PageMediaSizeName.ISOA5, "A5"), (PageMediaSizeName.NorthAmericaLetter, "Letter"), (PageMediaSizeName.NorthAmericaLegal, "Legal")];

    /// <summary>The usual one of Windows first.</summary>
    public static IReadOnlyList<PrinterInfo> List()
    {
        using var server = new LocalPrintServer();
        string? standard = null;
        try
        {
            standard = server.DefaultPrintQueue?.FullName;
        }
        catch (PrintSystemException)
        {
            // None is set
        }
        return Queues(server).Select(q => new PrinterInfo(q.Name, q.FullName)).OrderByDescending(p => p.FullName == standard).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static IEnumerable<PrintQueue> Queues(LocalPrintServer server) => server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);

    /// <summary>Only to be used by the thread that asked for it.</summary>
    public static PrintQueue Open(PrinterInfo printer) =>
        Queues(new LocalPrintServer()).FirstOrDefault(q => q.FullName == printer.FullName) ?? throw new IOException(printer.Name);

    public static PrintTicket TicketOf(PrintQueue queue) => queue.UserPrintTicket ?? queue.DefaultPrintTicket ?? new PrintTicket();

    public static PrinterOptions OptionsOf(PrinterInfo printer)
    {
        using var queue = Open(printer);
        var ticket = TicketOf(queue);
        var able = queue.GetPrintCapabilities(ticket);
        var papers = able.PageMediaSizeCapability.Where(s => s is { PageMediaSizeName: not null, Width: > 0, Height: > 0 })
            .Join(Usual, s => s.PageMediaSizeName!.Value, u => u.Kind, (s, u) => new Paper(u.Name, u.Kind, s.Width!.Value, s.Height!.Value))
            .DistinctBy(p => p.Name).OrderBy(p => Array.FindIndex(Usual, u => u.Name == p.Name)).ToList();
        var standard = papers.FirstOrDefault(p => p.Kind == ticket.PageMediaSize?.PageMediaSizeName);
        if (standard == null)
        {
            // Not a usual one, a roll of labels for example: shown by its size
            standard = ticket.PageMediaSize is { Width: > 0, Height: > 0 } own
                ? new Paper($"{own.Width / 96 * 25.4:0} × {own.Height / 96 * 25.4:0} mm", own.PageMediaSizeName, own.Width!.Value, own.Height!.Value) : papers.FirstOrDefault() ?? Paper.A4;
            if (!papers.Contains(standard))
                papers.Insert(0, standard);
        }
        return new PrinterOptions(papers, standard, able.DuplexingCapability.Contains(Duplexing.TwoSidedLongEdge), ticket.Duplexing is Duplexing.TwoSidedLongEdge or Duplexing.TwoSidedShortEdge);
    }
}
