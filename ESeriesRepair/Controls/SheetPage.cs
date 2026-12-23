using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.ViewModels;
using Paragraph = System.Windows.Documents.Paragraph;

namespace ESeriesRepair.Controls;

/// <summary>Everything that the jobs of a worksheet need, on one page.</summary>
static class SheetPage
{
    /// <summary>On the screen: what is named can be opened, and the tools that are there can be marked.</summary>
    /// <param name="boxes">The box of each tool by its key.</param>
    public static FlowDocument ForScreen(SheetContents contents, IReadOnlySet<string> mine, Action<Document> open, Action<string, bool> have, Dictionary<string, CheckBox> boxes)
    {
        var document = PageBuilder.Empty();
        Add(document, contents, isPaper: false, open, tool =>
        {
            var box = new CheckBox { IsChecked = mine.Contains(tool.Key), Content = Loc.T("Tools.Mine"), MinWidth = 0, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            box.Click += (_, _) => have(tool.Key, box.IsChecked == true);
            boxes[tool.Key] = box;
            return [new InlineUIContainer(box) { BaselineAlignment = BaselineAlignment.Center }];
        }, contents.Tools);
        return document;
    }

    public static FlowDocument ForPaper(PrintedSheet sheet)
    {
        var document = Printer.Paper();
        document.Blocks.Add(new Paragraph(new Run(sheet.Title)) { FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var (key, value) in new[] { ("Sheet.Car", sheet.Car), ("Sheet.Plate", sheet.Plate), ("Sheet.Mileage", sheet.Sheet.Mileage), ("Sheet.Date", sheet.Sheet.Date), ("Sheet.Text", sheet.Sheet.Text) })
        {
            if (value.Length > 0)
                document.Blocks.Add(new Paragraph { Margin = new Thickness(0, 0, 0, 2), Inlines = { new Run($"{Loc.T(key)}: ") { Foreground = Brushes.DimGray }, new Run(value) } });
        }
        document.Blocks.Add(Printer.Title("Sheet.Jobs"));
        foreach (var job in sheet.Contents.Jobs)
            document.Blocks.Add(new Paragraph(new Run($"\u25A1  {job.Title}")) { FontSize = 14, Margin = new Thickness(0, 0, 0, 4) });

        // What has to be found first comes first. Who never marked a tool is not told that all are missing
        bool isSorted = sheet.Contents.Tools.Any(t => sheet.Tools.Contains(t.Document.Key));
        Add(document, sheet.Contents, isPaper: true, null, tool => [new Run(!isSorted ? "\u25A1  " : sheet.Tools.Contains(tool.Key) ? $"\u25A1  {Loc.T("Tools.Mine")}:  " : $"\u25A1  {Loc.T("Tools.Missing")}:  ") { FontWeight = isSorted && !sheet.Tools.Contains(tool.Key) ? FontWeights.SemiBold : FontWeights.Normal }],
            sheet.Contents.Tools.OrderBy(t => sheet.Tools.Contains(t.Document.Key)));
        foreach (var job in sheet.WithPages ? sheet.Contents.Jobs : [])
        {
            var blocks = Content(job.Page, null, isPaper: true, null);
            if (blocks.Count > 0)
                blocks[0].BreakPageBefore = true;
            document.Blocks.AddRange(blocks);
        }
        return document;
    }

    static void Add(FlowDocument document, SheetContents contents, bool isPaper, Action<Document>? open, Func<Document, IEnumerable<Inline>> mark, IEnumerable<SheetTool> tools)
    {
        if (contents.Tools.Count > 0)
            document.Blocks.Add(Title("Links.SpecialTool"));
        foreach (var tool in tools)
        {
            var line = new Paragraph { Margin = new Thickness(0, 0, 0, isPaper ? 3 : 6) };
            line.Inlines.AddRange(mark(tool.Document));
            string name = PageBuilder.Describe(tool.Document with { Number = Labels.Number(tool.Document.Number) });
            line.Inlines.Add(open == null ? new Run(name) : Link(name, tool.Document));
            line.Inlines.Add(Grey($"   {For(tool.Jobs)}"));
            document.Blocks.Add(line);
        }

        if (contents.Torques.Count > 0)
            document.Blocks.Add(Title("Links.Torque"));
        foreach (var (torque, uses) in contents.Torques)
        {
            document.Blocks.Add(new Paragraph(Grey(string.Join("\n", uses.OrderBy(u => u.Label, StringComparer.Ordinal).Select(u => $"{u.Label}   {For(u.Jobs)}")))) { Margin = new Thickness(0, 4, 0, 6), KeepWithNext = true });
            foreach (var choice in torque.Choices.Where(c => c.Note != null))
                document.Blocks.Add(Check(choice.Note!));
            // Without its rows, the headings alone would say nothing
            if (torque.Loaded.Page.Blocks.OfType<Core.Pages.Table>().Any())
            {
                bool IsNamed(TorqueRow row) => torque.Choices.Any(c => c.Names(row));
                // Coloured only where others are left between them
                bool hasOthers = torque.Loaded.Page.Blocks.OfType<Core.Pages.Table>().SelectMany(t => t.Rows).Any(r => r.Torque is { } row && !IsNamed(row));
                document.Blocks.AddRange(Content(torque.Loaded, hasOthers ? IsNamed : null, isPaper, open));
            }
        }

        var undecided = contents.Choices.Where(c => c.Target == null).ToList();
        if (contents.Data.Count + undecided.Count > 0)
            document.Blocks.Add(Title("Links.TechnicalData"));
        foreach (var choice in undecided)
            document.Blocks.Add(Check(Loc.T("Sheet.Undecided", choice.Text, string.Join(", ", PageBuilder.Names(choice.Variants).Select(n => n.Name)))));
        foreach (var data in contents.Data)
        {
            document.Blocks.Add(new Paragraph(Grey(For(data.Jobs))) { Margin = new Thickness(0, 4, 0, 6), KeepWithNext = true });
            document.Blocks.AddRange(Content(data.Page, null, isPaper, open));
        }

        Paragraph Title(string key)
        {
            var title = Printer.Title(key);
            if (!isPaper)
                title.SetResourceReference(Paragraph.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
            return title;
        }

        Paragraph Check(string text)
        {
            var check = Printer.Check(text);
            if (!isPaper)
                check.SetResourceReference(Paragraph.BorderBrushProperty, "SystemFillColorCautionBrush");
            return check;
        }

        Hyperlink Link(string text, Document target)
        {
            var link = new Hyperlink(new Run(text)) { Focusable = false };
            link.Click += (_, _) => open!(target);
            return link;
        }

        static Run Grey(string text)
        {
            var run = new Run(text);
            run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
            return run;
        }
    }

    static string For(IEnumerable<SheetJob> jobs) => Loc.T("Sheet.For", string.Join(", ", jobs.Select(j => j.Short)));

    static List<System.Windows.Documents.Block> Content(LoadedPage page, Predicate<TorqueRow>? wanted, bool isPaper, Action<Document>? open) =>
        new PageBuilder(page.Context(l => open?.Invoke(l.Target), _ => { }, _ => { }, () => { }, wanted) with { IsPrint = isPaper }).Content(page.Page);
}
