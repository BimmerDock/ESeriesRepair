using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.ViewModels;
using Paragraph = System.Windows.Documents.Paragraph;

namespace ESeriesRepair.Controls;

/// <summary>Puts a job on paper: always dark on white, whatever the screen looks like.</summary>
static class Printer
{
    const double Margin = 48;

    /// <summary>Taller ones would not fit on a sheet of A4 or Letter, and be cut off.</summary>
    public const double TallestPicture = 880;

    internal static DocumentPaginator Paginate(PrintedJob job, Size paper)
    {
        var document = Build(job);
        document.MinPageWidth = 0;
        document.PageWidth = paper.Width;
        document.PageHeight = paper.Height;
        document.PagePadding = new Thickness(Margin, Margin, Margin, Margin + 16);
        document.ColumnWidth = double.PositiveInfinity;
        FixColumns(document.Blocks, paper.Width - 2 * Margin);
        return new WithFooter(((IDocumentPaginatorSource)document).DocumentPaginator, paper, string.Join("  ·  ", new[] { TitleOf(job), job.Car, job.Document.Key, job.Document.Date }.Where(t => t.Length > 0)));
    }

    /// <summary>
    /// Gives the columns their widths in pixels. WPF loses shared-out widths where a table goes on to the next sheet: the text
    /// disappears there, and empty sheets follow.
    /// </summary>
    static void FixColumns(IEnumerable<System.Windows.Documents.Block> blocks, double width)
    {
        foreach (var block in blocks)
        {
            double inner = width - Sides(block.Margin) - Sides(block.Padding) - Sides(block.BorderThickness);
            switch (block)
            {
                case System.Windows.Documents.Section section:
                    FixColumns(section.Blocks, inner);
                    break;
                case List list:
                    foreach (var item in list.ListItems)
                        FixColumns(item.Blocks, inner - Sides(item.Margin) - Sides(item.Padding));
                    break;
                case System.Windows.Documents.Table table:
                    // A little less than there is: rounded up, the last column would not fit
                    double rest = inner - 1 - table.Columns.Where(c => c.Width.IsAbsolute).Sum(c => c.Width.Value);
                    double shares = table.Columns.Where(c => !c.Width.IsAbsolute).Sum(ShareOf);
                    foreach (var column in table.Columns.Where(c => !c.Width.IsAbsolute))
                        column.Width = new GridLength(rest * ShareOf(column) / shares);
                    foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
                    {
                        int first = 0;
                        foreach (var cell in row.Cells)
                        {
                            FixColumns(cell.Blocks, table.Columns.Skip(first).Take(cell.ColumnSpan).Sum(c => c.Width.Value) - Sides(cell.Padding) - Sides(cell.BorderThickness));
                            first += cell.ColumnSpan;
                        }
                    }
                    break;
            }
        }

        static double ShareOf(TableColumn column) => column.Width.IsStar ? column.Width.Value : 1;

        // Not set: the usual margin of a block has no left and right
        static double Sides(Thickness thickness) => (double.IsNaN(thickness.Left) ? 0 : thickness.Left) + (double.IsNaN(thickness.Right) ? 0 : thickness.Right);
    }

    internal static string TitleOf(PrintedJob job) => $"{Labels.Number(job.Document.Number)} {job.Document.Title}".Trim();

    internal static FlowDocument Build(PrintedJob job)
    {
        var document = PageBuilder.Empty();
        document.FontSize = 12.5;
        UsePaperColours(document.Resources);
        document.Blocks.Add(Small($"{job.Car}  ·  {Labels.Kind(job.Document.Kind)}"));
        Add(job.Page, null);

        if (job.Tools.Count > 0)
        {
            Title("Links.SpecialTool");
            foreach (var tool in job.Tools)
                document.Blocks.Add(new Paragraph(new Run(PageBuilder.Describe(tool with { Number = Labels.Number(tool.Number) }))) { Margin = new Thickness(0, 0, 0, 3) });
        }
        if (job.Torques.Count > 0)
            Title("Links.Torque");
        foreach (var torque in job.Torques)
        {
            foreach (var choice in torque.Choices.Where(c => c.Note != null))
                document.Blocks.Add(Check(choice.Note!));
            // Without its rows, the headings alone would say nothing
            if (torque.Loaded.Page.Blocks.OfType<Core.Pages.Table>().Any())
                Add(torque.Loaded, row => torque.Choices.Any(c => c.Names(row)));
        }
        if (job.Data.Count + job.Undecided.Count > 0)
            Title("Links.TechnicalData");
        foreach (var (text, variants) in job.Undecided)
            document.Blocks.Add(Check(Loc.T("Print.Variants", text, string.Join(", ", PageBuilder.Names(variants).Select(n => n.Name)))));
        foreach (var (_, page) in job.Data)
            Add(page, null);
        return document;

        void Add(LoadedPage page, Predicate<TorqueRow>? wanted) =>
            document.Blocks.AddRange(new PageBuilder(page.Context(_ => { }, _ => { }, _ => { }, () => { }, wanted) with { IsPrint = true }).Content(page.Page));

        void Title(string key) => document.Blocks.Add(new Paragraph(new Run(Loc.T(key)))
        {
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 20, 0, 8),
            Padding = new Thickness(0, 8, 0, 0),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0, 1, 0, 0),
            KeepWithNext = true,
        });
    }

    static Paragraph Small(string text) => new(new Run(text)) { FontSize = 11, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) };

    static Paragraph Check(string text) => new(new Run(text))
    {
        FontWeight = FontWeights.SemiBold,
        BorderBrush = Brushes.Black,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 4, 8, 4),
        Margin = new Thickness(0, 0, 0, 8),
    };

    /// <summary>The page asks for the colours by their names; here they are found before those of the theme.</summary>
    static void UsePaperColours(ResourceDictionary resources)
    {
        foreach (string text in new[] { "TextFillColorPrimaryBrush", "SystemFillColorCautionBrush", "SystemFillColorCriticalBrush", "AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush" })
            resources[text] = Brushes.Black;
        foreach (string text in new[] { "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush", "TextFillColorDisabledBrush" })
            resources[text] = Brushes.DimGray;
        foreach (string ground in new[] { "SubtleFillColorSecondaryBrush", "SystemFillColorCriticalBackgroundBrush", "SystemFillColorCautionBackgroundBrush" })
            resources[ground] = Brushes.WhiteSmoke;
        resources["WantedRowBrush"] = Brushes.Transparent;
        resources["DividerStrokeColorDefaultBrush"] = Brushes.LightGray;
    }

    /// <summary>Only some of the pages, which keep their numbers.</summary>
    internal sealed class Some(DocumentPaginator all, IReadOnlyList<int> chosen) : DocumentPaginator
    {
        public override bool IsPageCountValid => true;

        public override int PageCount => chosen.Count;

        public override Size PageSize { get => all.PageSize; set => all.PageSize = value; }

        public override IDocumentPaginatorSource? Source => all.Source;

        public override DocumentPage GetPage(int number) => number < chosen.Count ? all.GetPage(chosen[number]) : DocumentPage.Missing;
    }

    /// <summary>Loose sheets in a workshop: each says what it belongs to.</summary>
    sealed class WithFooter(DocumentPaginator inner, Size paper, string text) : DocumentPaginator
    {
        public override bool IsPageCountValid => inner.IsPageCountValid;

        public override int PageCount => inner.PageCount;

        public override Size PageSize
        {
            get => paper;
            // The paper was chosen before the text was laid out
            set { }
        }

        public override IDocumentPaginatorSource? Source => inner.Source;

        public override void ComputePageCount() => inner.ComputePageCount();

        public override DocumentPage GetPage(int number)
        {
            if (!inner.IsPageCountValid)
                inner.ComputePageCount();
            var page = inner.GetPage(number);
            if (page == DocumentPage.Missing)
                return page;
            var footer = new DrawingVisual();
            using (var dc = footer.RenderOpen())
            {
                var count = Line($"{number + 1}/{inner.PageCount}");
                double top = paper.Height - Margin;
                dc.DrawText(count, new Point(paper.Width - Margin - count.Width, top));
                var title = Line(text);
                title.MaxTextWidth = paper.Width - 2 * Margin - count.Width - 16;
                title.MaxLineCount = 1;
                title.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(title, new Point(Margin, top));
            }
            var both = new ContainerVisual();
            // A sheet can be asked for again, and the inner one may still be the same
            if (VisualTreeHelper.GetParent(page.Visual) is ContainerVisual before)
                before.Children.Remove(page.Visual);
            both.Children.Add(page.Visual);
            both.Children.Add(footer);
            return new DocumentPage(both, paper, new Rect(paper), new Rect(paper));
        }

        static FormattedText Line(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, Brushes.DimGray, 1);
    }
}
