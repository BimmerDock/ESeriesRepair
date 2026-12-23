using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;

namespace ESeriesRepair.ViewModels;

/// <summary>A row or several from a page of tightening torques.</summary>
/// <param name="Loaded">The page, with only these rows left in it.</param>
public sealed record PrintedTorque(LoadedPage Loaded, IReadOnlyList<TorqueChoice> Choices);

/// <summary>What goes to the printer: a page, and what a job refers to, so that it can be done with the paper alone.</summary>
/// <param name="Undecided">Links with several variants, of which the reader opened none.</param>
public sealed record PrintedJob(Document Document, string Car, LoadedPage Page, IReadOnlyList<Document> Tools, IReadOnlyList<PrintedTorque> Torques,
    IReadOnlyList<(Document Document, LoadedPage Page)> Data, IReadOnlyList<(string Text, IReadOnlyList<Document> Variants)> Undecided)
{
    /// <param name="opened">What the reader opened beside the job, the last one at the end.</param>
    public static PrintedJob Read(RepairLibrary library, Document document, VehicleFilter vehicle, bool showOthers, bool withValues, IReadOnlyList<int> opened, string car)
    {
        var page = LoadedPage.Read(library, document, vehicle, showOthers);
        var tools = new List<Document>();
        var torques = new List<(Document Document, string Text)>();
        var data = new List<Document>();
        var undecided = new List<(string Text, IReadOnlyList<Document> Variants)>();
        foreach (var link in withValues ? PageLinks.Of(page.Page) : [])
        {
            var targets = page.Links[link.Link!].ToList();
            if (targets.Count == 0)
                continue;
            if (targets[0].Kind == DocumentKind.SpecialTool)
            {
                tools.AddRange(targets);
                continue;
            }
            if (targets[0].Kind is not (DocumentKind.Torque or DocumentKind.TechnicalData or DocumentKind.OperatingFluid))
                continue;
            var target = targets.Count == 1 ? targets[0] : targets.Where(t => opened.Contains(t.Id)).MaxBy(t => opened.ToList().IndexOf(t.Id));
            if (target == null)
                undecided.Add((link.Value.Trim(), targets));
            else if (target.Kind == DocumentKind.Torque && TorqueRow.NumberIn(link.Value) != null)
                torques.Add((target, link.Value));
            else
                data.Add(target);
        }
        return new PrintedJob(document, car, page, tools.DistinctBy(t => t.Id).ToList(),
            torques.GroupBy(t => t.Document).Select(g => TorqueOf(LoadedPage.Read(library, g.Key, vehicle, showOthers), g.Key, g.Select(t => t.Text), vehicle)).ToList(),
            data.DistinctBy(d => d.Id).Select(d => (d, LoadedPage.Read(library, d, vehicle, showOthers))).ToList(),
            undecided.DistinctBy(u => string.Join(' ', u.Variants.Select(v => v.Id))).ToList());
    }

    internal static PrintedTorque TorqueOf(LoadedPage loaded, Document document, IEnumerable<string> texts, VehicleFilter vehicle)
    {
        var choices = texts.Select(t => loaded.TorqueFor(document, t, vehicle)!).DistinctBy(c => c.Label.Replace('\u00A0', ' ')).ToList();
        bool IsNamed(Core.Pages.Row row) => row.Torque is { } torque && choices.Any(c => c.Names(torque));
        // The table without the rows of other screws. One with cells over several rows would fall apart: it stays whole, with the rows marked
        var blocks = loaded.Page.Blocks.Select(b => b is Table table && !table.Rows.Any(r => r.Cells.Any(c => c.RowSpan > 1))
            ? table with { Rows = table.Rows.Any(IsNamed) ? table.Rows.Where(r => r.IsHeader || IsNamed(r)).ToList() : [] } : b)
            .Where(b => b is not Table { Rows.Count: 0 }).ToList();
        return new PrintedTorque(loaded with { Page = new Page(blocks) }, choices);
    }
}
