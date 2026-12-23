using System.Windows.Documents;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using Paragraph = ESeriesRepair.Core.Pages.Paragraph;
using Table = ESeriesRepair.Core.Pages.Table;

namespace ESeriesRepair.ViewModels;

/// <summary>What can go to the printer.</summary>
public abstract record Printed
{
    public abstract string Title { get; }

    /// <summary>At the bottom of every sheet.</summary>
    public abstract string Footer { get; }

    /// <summary>Dark on white; again for every size of paper.</summary>
    public abstract FlowDocument Build();
}

/// <summary>What a job refers to with one of its links.</summary>
/// <param name="Target">Null: there are several variants, and the reader opened none.</param>
public sealed record NamedLink(string Text, IReadOnlyList<Document> Targets, Document? Target)
{
    public bool IsTool => Targets[0].Kind == DocumentKind.SpecialTool;

    /// <summary>It names a row on a page of torques, not the whole page.</summary>
    public bool IsTorqueRow => Target?.Kind == DocumentKind.Torque && TorqueRow.NumberIn(Text) != null;
}

/// <summary>A row or several from a page of tightening torques.</summary>
/// <param name="Loaded">The page, with only these rows left in it.</param>
public sealed record PrintedTorque(LoadedPage Loaded, IReadOnlyList<TorqueChoice> Choices);

/// <summary>What goes to the printer: a page, and what a job refers to, so that it can be done with the paper alone.</summary>
/// <param name="Undecided">Links with several variants, of which the reader opened none.</param>
public sealed record PrintedJob(Document Document, string Car, LoadedPage Page, IReadOnlyList<Document> Tools, IReadOnlyList<PrintedTorque> Torques,
    IReadOnlyList<(Document Document, LoadedPage Page)> Data, IReadOnlyList<(string Text, IReadOnlyList<Document> Variants)> Undecided) : Printed
{
    public override string Title => $"{Labels.Number(Document.Number)} {Document.Title}".Trim();

    public override string Footer => string.Join("  ·  ", new[] { Title, Car, Document.Key, Document.Date }.Where(t => t.Length > 0));

    public override FlowDocument Build() => Printer.Build(this);

    /// <param name="opened">What the reader opened beside the job, the last one at the end.</param>
    public static PrintedJob Read(RepairLibrary library, Document document, VehicleFilter vehicle, bool showOthers, bool withValues, IReadOnlyList<int> opened, string car)
    {
        var page = LoadedPage.Read(library, document, vehicle, showOthers);
        var tools = new List<Document>();
        var torques = new List<(Document Document, string Text)>();
        var data = new List<Document>();
        var undecided = new List<(string Text, IReadOnlyList<Document> Variants)>();
        foreach (var link in withValues ? LinksOf(page, opened) : [])
        {
            if (link.IsTool)
                tools.AddRange(link.Targets);
            else if (link.Target == null)
                undecided.Add((link.Text, link.Targets));
            else if (link.IsTorqueRow)
                torques.Add((link.Target, link.Text));
            else
                data.Add(link.Target);
        }
        return new PrintedJob(document, car, page, tools.DistinctBy(t => t.Id).ToList(),
            torques.GroupBy(t => t.Document).Select(g => TorqueOf(LoadedPage.Read(library, g.Key, vehicle, showOthers), g.Key, g.Select(t => t.Text), vehicle)).ToList(),
            data.DistinctBy(d => d.Id).Select(d => (d, LoadedPage.Read(library, d, vehicle, showOthers))).ToList(),
            undecided.DistinctBy(u => string.Join(' ', u.Variants.Select(v => v.Id))).ToList());
    }

    /// <summary>The tools, torques, data and fluids that a job names.</summary>
    /// <param name="opened">Of several variants, the last one of these counts.</param>
    internal static IEnumerable<NamedLink> LinksOf(LoadedPage page, IReadOnlyList<int> opened)
    {
        foreach (var link in PageLinks.Of(page.Page))
        {
            var targets = page.Links[link.Link!].ToList();
            if (targets.FirstOrDefault()?.Kind is DocumentKind.SpecialTool or DocumentKind.Torque or DocumentKind.TechnicalData or DocumentKind.OperatingFluid)
                yield return new NamedLink(link.Value.Trim(), targets, targets.Count == 1 ? targets[0] : targets.Where(t => opened.Contains(t.Id)).MaxBy(t => opened.ToList().IndexOf(t.Id)));
        }
    }

    internal static PrintedTorque TorqueOf(LoadedPage loaded, Document document, IEnumerable<string> texts, VehicleFilter vehicle)
    {
        var choices = texts.Select(t => loaded.TorqueFor(document, t, vehicle)!).DistinctBy(c => c.Label.Replace('\u00A0', ' ')).ToList();
        bool IsNamed(Core.Pages.Row row) => row.Torque is { } torque && choices.Any(c => c.Names(torque));
        // The table without the rows of other screws. One with cells over several rows would fall apart: it stays whole, with the rows marked
        var blocks = loaded.Page.Blocks.Select(b => b is Table table && !table.Rows.Any(r => r.Cells.Any(c => c.RowSpan > 1))
            ? table with { Rows = table.Rows.Any(IsNamed) ? Named(table.Rows.Where(r => r.IsHeader || IsNamed(r))) : [] } : b)
            .Where(b => b is not Table { Rows.Count: 0 }).ToList();
        return new PrintedTorque(loaded with { Page = new Page(blocks) }, choices);

        // Only the first row of a screw has its name. When that one is for other cars and is left out, the next one gets it: a value alone says nothing
        static List<Core.Pages.Row> Named(IEnumerable<Core.Pages.Row> rows)
        {
            var result = new List<Core.Pages.Row>();
            string last = "";
            foreach (var row in rows)
            {
                result.Add(row.Torque is { } torque && torque.Number != last && row.Cells is [{ Blocks.Count: 0 } first, ..]
                    ? row with { Cells = [first with { Blocks = [new Paragraph([new Text($"{torque.Number}\n{torque.Name}".Trim())])] }, .. row.Cells.Skip(1)] } : row);
                last = row.Torque?.Number ?? "";
            }
            return result;
        }
    }
}
