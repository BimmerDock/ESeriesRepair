using System.Windows.Documents;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>A job of a worksheet.</summary>
public sealed record SheetJob(Document Document, LoadedPage Page)
{
    public string Title => $"{Labels.Number(Document.Number)} {Document.Title}".Trim();

    /// <summary>To name it in a line with others.</summary>
    public string Short => Document.Number.Length > 0 ? Labels.Number(Document.Number) : Document.Title;
}

/// <param name="Jobs">Those that need it.</param>
public sealed record SheetTool(Document Document, IReadOnlyList<SheetJob> Jobs);

/// <param name="Uses">Which job needs which row: "34 11 1AZ", and the jobs.</param>
public sealed record SheetTorque(PrintedTorque Torque, IReadOnlyList<(string Label, IReadOnlyList<SheetJob> Jobs)> Uses);

/// <summary>A link that leads to several variants, of which the reader has to take one.</summary>
/// <param name="Target">The one that was taken; null: none yet.</param>
public sealed record SheetChoice(string Text, IReadOnlyList<Document> Variants, Document? Target);

/// <summary>Several jobs with all they need, each tool and each value once.</summary>
/// <param name="Missing">How many jobs of the sheet are not in this library.</param>
public sealed record SheetContents(IReadOnlyList<SheetJob> Jobs, IReadOnlyList<SheetTool> Tools, IReadOnlyList<SheetTorque> Torques, IReadOnlyList<SheetJobData> Data, IReadOnlyList<SheetChoice> Choices, int Missing)
{
    public static SheetContents Read(RepairLibrary library, Worksheet sheet, VehicleFilter vehicle)
    {
        var documents = sheet.Jobs.Select(library.Find).OfType<Document>().ToList();
        var jobs = documents.Select(d => new SheetJob(d, LoadedPage.Read(library, d, vehicle, showOthers: false))).ToList();
        return Of(library, jobs, sheet.Chosen.Select(library.Find).OfType<Document>().Select(d => d.Id).ToList(), vehicle, sheet.Jobs.Count - documents.Count);
    }

    internal static SheetContents Of(RepairLibrary library, IReadOnlyList<SheetJob> jobs, IReadOnlyList<int> opened, VehicleFilter vehicle, int missing)
    {
        var links = jobs.SelectMany(j => PrintedJob.LinksOf(j.Page, opened).Select(l => (Job: j, Link: l))).ToList();
        var tools = links.Where(l => l.Link.IsTool).SelectMany(l => l.Link.Targets.Select(t => (l.Job, Tool: t))).GroupBy(l => l.Tool.Id)
            .Select(g => new SheetTool(g.First().Tool, g.Select(l => l.Job).Distinct().ToList()))
            .OrderBy(t => t.Document.Number, StringComparer.Ordinal).ToList();
        var values = links.Where(l => !l.Link.IsTool).ToList();
        var torques = values.Where(l => l.Link.IsTorqueRow).GroupBy(l => l.Link.Target!).Select(g =>
        {
            var page = LoadedPage.Read(library, g.Key, vehicle, showOthers: false);
            var uses = g.GroupBy(l => page.TorqueFor(g.Key, l.Link.Text, vehicle)!.Label.Replace('\u00A0', ' '))
                .Select(u => (u.Key, (IReadOnlyList<SheetJob>)u.Select(l => l.Job).Distinct().ToList())).ToList();
            return new SheetTorque(PrintedJob.TorqueOf(page, g.Key, g.Select(l => l.Link.Text), vehicle), uses);
        }).ToList();
        var data = values.Where(l => l.Link is { IsTorqueRow: false, Target: not null }).GroupBy(l => l.Link.Target!)
            .Select(g => new SheetJobData(g.Key, LoadedPage.Read(library, g.Key, vehicle, showOthers: false), g.Select(l => l.Job).Distinct().ToList())).ToList();
        var choices = values.Where(l => l.Link.Targets.Count > 1).DistinctBy(l => string.Join(' ', l.Link.Targets.Select(t => t.Id).Order()))
            .Select(l => new SheetChoice(l.Link.Text, l.Link.Targets, l.Link.Target)).ToList();
        return new SheetContents(jobs, tools, torques, data, choices, missing);
    }
}

public sealed record SheetJobData(Document Document, LoadedPage Page, IReadOnlyList<SheetJob> Jobs);

/// <summary>A worksheet for the printer.</summary>
/// <param name="Tools">The keys of those that the reader has.</param>
/// <param name="WithPages">The jobs themselves follow, each on a new sheet.</param>
public sealed record PrintedSheet(string Car, string Plate, Worksheet Sheet, SheetContents Contents, IReadOnlySet<string> Tools, bool WithPages) : Printed
{
    public override string Title => Loc.T("Sheet.Title");

    public override string Footer => string.Join("  ·  ", new[] { Title, Plate, Car, Sheet.Date }.Where(t => t.Length > 0));

    public override FlowDocument Build() => SheetPage.ForPaper(this);
}
