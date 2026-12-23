using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using P = ESeriesRepair.Core.Pages;
using Page = ESeriesRepair.Core.Pages.Page;

namespace ESeriesRepair.Controls;

/// <summary>What a page needs besides its text.</summary>
/// <param name="Targets">The documents behind a link; more than one when it depends on the car.</param>
/// <param name="Pictures">Those behind a link of a picture; none: ISTA does not have it.</param>
public sealed record PageContext(
    Func<string, IReadOnlyList<Document>> Targets,
    Func<string, IReadOnlyList<ImageSource>> Pictures,
    Action<FollowedLink> Open,
    Action<ImageSource> Enlarge,
    Action<string> Play,
    Action ShowOthers)
{
    /// <summary>What optional equipment is called.</summary>
    public IReadOnlyDictionary<(NeedKind, string), string> Equipment { get; init; } = new Dictionary<(NeedKind, string), string>();

    /// <summary>Nothing can be clicked on paper.</summary>
    public bool IsPrint { get; init; }

    /// <summary>The rows that the reader was sent to; null: none.</summary>
    public Predicate<TorqueRow>? Wanted { get; init; }

    /// <summary>Null: nothing can be ticked off, as on paper.</summary>
    public PointMarks? Points { get; init; }
}

/// <summary>What can be ticked off on the page.</summary>
/// <param name="Keys">From <see cref="JobPoints"/>.</param>
/// <param name="Tick">One point, or several that belong together.</param>
public sealed record PointMarks(IReadOnlyDictionary<object, string> Keys, Func<string, bool> IsDone, Action<IReadOnlyList<string>, bool> Tick);

/// <param name="Text">The words that were clicked: "34 11 2AZ" names a row of the page.</param>
/// <param name="Choices">All that the link can lead to, with the target.</param>
public sealed record FollowedLink(Document Target, string Text, IReadOnlyList<Document> Choices);

/// <summary>Builds the WPF document of a page.</summary>
public sealed class PageBuilder(PageContext context)
{
    /// <summary>Wider, the lines of a scanned page would be larger than the text around them.</summary>
    const double SheetWidth = 900;

    const double SignWidth = 160;

    /// <summary>The part that the mark was written for last: the rows of a part have one mark together.</summary>
    PartMark? marked;

    /// <summary>The steps are counted as they are shown.</summary>
    int steps;

    /// <summary>A box to tick, with those of the lines below it.</summary>
    sealed record Tick(CheckBox Box, string Key, TextElement Whole, IReadOnlyList<Tick> Below)
    {
        public Tick? Above { get; set; }

        public IEnumerable<Tick> All => Below.SelectMany(b => b.All).Prepend(this);

        /// <summary>What is done goes grey.</summary>
        public void Show(bool isDone)
        {
            Box.IsChecked = isDone;
            if (isDone)
                Whole.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorTertiaryBrush");
            else
                Whole.ClearValue(TextElement.ForegroundProperty);
        }
    }

    /// <summary>The boxes of the lines that are being built, side by side.</summary>
    List<Tick> ticks = [];

    /// <summary>The first row that the reader was sent to.</summary>
    public TableRow? FirstWanted { get; private set; }

    public FlowDocument Build(Page page)
    {
        var document = Empty();
        document.Blocks.AddRange(Content(page));
        return document;
    }

    /// <summary>For a document that is put together from several pages.</summary>
    internal List<System.Windows.Documents.Block> Content(Page page) => Blocks(page.Blocks).ToList();

    internal static FlowDocument Empty()
    {
        var document = new FlowDocument
        {
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = 14,
            PagePadding = new Thickness(20, 16, 20, 24),
            MinPageWidth = 380,
            TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false,
            IsHyphenationEnabled = false,
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        return document;
    }

    IEnumerable<System.Windows.Documents.Block> Blocks(IEnumerable<P.Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is not P.Table && MarkOf(block.Part) is { } mark)
                yield return mark;
            foreach (var built in Block(block))
            {
                if (block.Part?.Verdict?.State == PartState.Other)
                    built.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorDisabledBrush");
                yield return built;
            }
        }
    }

    IEnumerable<System.Windows.Documents.Block> Block(P.Block block) => block switch
    {
        P.Heading h => [Heading(h)],
        P.Paragraph p => [Line(p.Texts, new Thickness(0, 0, 0, 8))],
        P.ListBlock { Marker: ListMarker.Label } l => [Labelled(l)],
        P.ListBlock l => [List(l)],
        P.Step s => [Step(s)],
        P.Picture p => [Picture(p)],
        P.Film f => [Film(f)],
        P.Notice n => [Notice(n)],
        P.Group g => Blocks(g.Blocks),
        P.Table t => [Table(t)],
        P.Hidden h => [Hidden(h)],
        _ => throw new NotSupportedException(block.GetType().Name),
    };

    static string Caption(string key) => Loc.TryT(key) ?? throw new KeyNotFoundException(key);

    System.Windows.Documents.Paragraph Heading(P.Heading heading)
    {
        var paragraph = Line(heading.Texts, new Thickness(0, heading.Level == 1 ? 0 : 18, 0, 8));
        paragraph.FontSize = heading.Level switch { 1 => 22, 2 => 18, _ => 15 };
        paragraph.FontWeight = FontWeights.SemiBold;
        paragraph.KeepWithNext = true;
        return paragraph;
    }

    System.Windows.Documents.Paragraph Line(IReadOnlyList<Text> texts, Thickness margin)
    {
        var paragraph = new System.Windows.Documents.Paragraph { Margin = margin };
        foreach (var text in texts)
        {
            string[] lines = (text.Style.HasFlag(TextStyle.Caption) ? Caption(text.Value) : text.Value).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    paragraph.Inlines.Add(new LineBreak());
                if (lines[i].Length > 0)
                    paragraph.Inlines.Add(Inline(lines[i], text));
            }
        }
        // A blank line keeps its height
        if (texts.Count == 0)
            paragraph.Inlines.Add(new Run("\u00A0"));
        return paragraph;
    }

    Inline Inline(string value, Text text)
    {
        var run = new Run(value);
        if ((text.Style & (TextStyle.Strong | TextStyle.PictureNumber)) != 0)
            run.FontWeight = FontWeights.SemiBold;
        if (text.Style.HasFlag(TextStyle.Muted))
            run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
        if ((text.Style & (TextStyle.Superscript | TextStyle.Subscript)) != 0)
        {
            run.BaselineAlignment = text.Style.HasFlag(TextStyle.Superscript) ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
            run.FontSize = 10;
        }
        if (context.IsPrint || text.Link == null || context.Targets(text.Link) is not { Count: > 0 } targets)
            return run;
        var link = new Hyperlink(run) { Focusable = false, ToolTip = targets.Count == 1 ? Describe(targets[0]) : null };
        link.Click += (_, _) => Follow(targets, text.Value, context.Open);
        return link;
    }

    internal static string Describe(Document document) =>
        string.Join("  ", new[] { document.Number, document.Title, document.Variant }.Where(t => t.Length > 0));

    /// <summary>The documents by name, with the key where the name does not tell them apart.</summary>
    internal static IEnumerable<(Document Document, string Name)> Names(IReadOnlyList<Document> documents)
    {
        var same = documents.CountBy(Describe).ToDictionary();
        // One that has a variant is told by it alone, when they are all called the same
        bool isOneTitle = documents.All(d => d.Variant.Length > 0) && documents.Select(d => (d.Number, d.Title)).Distinct().Count() == 1;
        return documents.Select(d => (d, same[Describe(d)] > 1 ? $"{Describe(d)}  ({d.Key})" : isOneTitle ? d.Variant : Describe(d)));
    }

    /// <summary>With several targets the reader chooses: the app does not know which one is meant.</summary>
    internal static void Follow(IReadOnlyList<Document> targets, string text, Action<FollowedLink> open)
    {
        if (targets.Count == 1)
        {
            open(new FollowedLink(targets[0], text, targets));
            return;
        }
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        foreach (var (target, name) in Names(targets))
        {
            // Not as text directly: an underscore would become an access key
            var item = new MenuItem { Header = new TextBlock { Text = name } };
            item.Click += (_, _) => open(new FollowedLink(target, text, targets));
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    List List(ListBlock source)
    {
        var list = new List
        {
            MarkerStyle = source.Marker switch
            {
                ListMarker.Number => TextMarkerStyle.Decimal,
                ListMarker.UpperLetter => TextMarkerStyle.UpperLatin,
                ListMarker.LowerLetter => TextMarkerStyle.LowerLatin,
                ListMarker.UpperRoman => TextMarkerStyle.UpperRoman,
                ListMarker.LowerRoman => TextMarkerStyle.LowerRoman,
                ListMarker.Dash => TextMarkerStyle.Circle,
                _ => TextMarkerStyle.Disc,
            },
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(26, 0, 0, 0),
        };
        foreach (var item in source.Items)
        {
            var entry = new System.Windows.Documents.ListItem();
            var below = AddContent(item, entry.Blocks);
            if (AddTick(item, entry.Blocks, entry, below))
                list.MarkerStyle = TextMarkerStyle.None;
            list.ListItems.Add(entry);
        }
        return list;
    }

    /// <summary>Items that bring their own label: the numbers of a picture, "a)".</summary>
    System.Windows.Documents.Table Labelled(ListBlock source)
    {
        int longest = source.Items.Max(i => i.Label.Sum(t => t.Value.Length));
        var table = new System.Windows.Documents.Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 8) };
        table.Columns.Add(new TableColumn { Width = new GridLength(Math.Clamp(12 + longest * 9, source.Items.Any(IsTicked) ? 40 : 22, 150)) });
        // Not a star: beside a fixed column WPF would leave it only the width of one letter
        table.Columns.Add(new TableColumn { Width = GridLength.Auto });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        foreach (var item in source.Items)
        {
            var row = new TableRow();
            // An empty box to tick on paper gives its place to the one of the screen
            bool isBox = IsTicked(item) && !item.Label.Any(t => t.Value.Any(char.IsLetterOrDigit));
            var label = isBox ? new TableCell() : new TableCell(Line(item.Label, new Thickness(0, 0, 6, 3)));
            var text = new TableCell();
            var below = AddContent(item, text.Blocks);
            AddTick(item, isBox ? label.Blocks : text.Blocks, row, below);
            row.Cells.Add(label);
            row.Cells.Add(text);
            group.Rows.Add(row);
        }
        return table;
    }

    static List<System.Windows.Documents.Block> Close(IEnumerable<System.Windows.Documents.Block> blocks, double below)
    {
        var list = blocks.ToList();
        foreach (var paragraph in list.OfType<System.Windows.Documents.Paragraph>())
            paragraph.Margin = new Thickness(paragraph.Margin.Left, paragraph.Margin.Top, paragraph.Margin.Right, below);
        return list;
    }

    /// <summary>The pictures on the left, what to do on the right, as on the pages of the workshop manual.</summary>
    System.Windows.Documents.Block Step(Step step)
    {
        if (step.Pictures.Count == 0)
        {
            var section = new Section { Margin = new Thickness(0, 0, 0, 10) };
            section.Blocks.AddRange(Blocks(step.Content).ToList());
            AddStepTick(step, section.Blocks, section);
            return section;
        }
        var table = new System.Windows.Documents.Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 14) };
        table.Columns.Add(new TableColumn { Width = new GridLength(42, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(58, GridUnitType.Star) });
        var row = new TableRow();
        var pictures = new TableCell { Padding = new Thickness(0, 0, 16, 0) };
        pictures.Blocks.AddRange(Blocks(step.Pictures).ToList());
        var text = new TableCell();
        text.Blocks.AddRange(Blocks(step.Content).ToList());
        AddStepTick(step, text.Blocks, row);
        row.Cells.Add(pictures);
        row.Cells.Add(text);
        table.RowGroups.Add(new TableRowGroup { Rows = { row } });
        return table;
    }

    /// <returns>The boxes in it.</returns>
    List<Tick> AddContent(P.ListItem item, BlockCollection blocks)
    {
        var beside = ticks;
        ticks = [];
        blocks.AddRange(Close(Blocks(item.Blocks), 3));
        var below = ticks;
        ticks = beside;
        return below;
    }

    /// <summary>It can be ticked off.</summary>
    bool IsTicked(P.ListItem item) => context.Points?.Keys.ContainsKey(item) == true;

    /// <summary>"Step 3" above what is to do.</summary>
    void AddStepTick(Step step, BlockCollection blocks, TextElement whole)
    {
        if (TickOf(step, whole, []) is not { } tick)
            return;
        tick.Content = Loc.T("Points.Step", ++steps);
        var line = new BlockUIContainer(tick) { Margin = new Thickness(0, 0, 0, 4) };
        if (blocks.FirstBlock is { } first)
            blocks.InsertBefore(first, line);
        else
            blocks.Add(line);
    }

    /// <summary>In the line itself, before its first word.</summary>
    bool AddTick(P.ListItem item, BlockCollection blocks, TextElement whole, List<Tick> below)
    {
        if (TickOf(item, whole, below) is not { } tick)
            return false;
        if (blocks.FirstBlock is not System.Windows.Documents.Paragraph paragraph)
        {
            paragraph = new System.Windows.Documents.Paragraph { Margin = new Thickness(0) };
            if (blocks.FirstBlock is { } first)
                blocks.InsertBefore(first, paragraph);
            else
                blocks.Add(paragraph);
        }
        AutomationProperties.SetName(tick, string.Concat(item.Blocks.OfType<P.Paragraph>().Take(1).SelectMany(p => p.Texts).Select(t => t.Value)));
        tick.Margin = new Thickness(0, 0, 8, 0);
        var box = new InlineUIContainer(tick) { BaselineAlignment = BaselineAlignment.Center };
        if (paragraph.Inlines.FirstInline is { } word)
            paragraph.Inlines.InsertBefore(word, box);
        else
            paragraph.Inlines.Add(box);
        return true;
    }

    /// <summary>A line that is done is done with all below it; one of them that is not takes the tick of the line back.</summary>
    /// <param name="whole">Goes grey when it is done.</param>
    CheckBox? TickOf(object point, TextElement whole, List<Tick> below)
    {
        if (context.Points is not { } points || !points.Keys.TryGetValue(point, out string? key))
            return null;
        var box = new CheckBox { MinWidth = 0, MinHeight = 0, Padding = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand };
        var tick = new Tick(box, key, whole, below);
        foreach (var part in below)
            part.Above = tick;
        ticks.Add(tick);
        tick.Show(points.IsDone(key));
        box.Click += (_, _) =>
        {
            bool isDone = box.IsChecked == true;
            var changed = tick.All.ToList();
            for (var above = tick.Above; above != null && !isDone; above = above.Above)
                changed.Add(above);
            foreach (var one in changed)
                one.Show(isDone);
            points.Tick(changed.Select(c => c.Key).ToList(), isDone);
        };
        return box;
    }

    /// <summary>
    /// The widths of ISTA are made for a sheet of paper. In a narrow panel "Measure" would break within the word, so each column
    /// first gets the room of its longest word, and only the rest is shared out as ISTA does.
    /// </summary>
    internal static IReadOnlyList<double> ColumnWidths(P.Table source)
    {
        const double Narrow = 340, Letter = 7.6, Padding = 16, Longest = 90;
        double[] words = new double[source.Widths.Count];
        foreach (var row in source.Rows)
        {
            int column = 0;
            foreach (var cell in row.Cells)
            {
                // Below a cell of several rows the columns are not known; those rows are rare and count as they come
                if (cell.ColumnSpan == 1 && column < words.Length)
                    words[column] = Math.Max(words[column], cell.Blocks.OfType<P.Paragraph>().SelectMany(p => string.Concat(p.Texts.Select(t => t.Value)).Split([' ', '\n', '-', '/'])).Select(w => w.Length).DefaultIfEmpty().Max());
                column += cell.ColumnSpan;
            }
        }
        double total = source.Widths.Sum();
        var needs = words.Select(w => Math.Min(w * Letter, Longest) + Padding).ToList();
        double rest = Math.Max(Narrow - needs.Sum(), 0);
        var widths = needs.Select((need, i) => need + rest * source.Widths[i] / total).ToList();
        // About 1 each: WPF gives nearly everything to the first column when the shares are large numbers
        double usual = widths.Average();
        return widths.Select(w => w / usual).ToList();
    }

    System.Windows.Documents.Table Table(P.Table source)
    {
        var table = new System.Windows.Documents.Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 14) };
        foreach (double width in ColumnWidths(source))
            table.Columns.Add(new TableColumn { Width = new GridLength(width, GridUnitType.Star) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        foreach (var row in source.Rows)
        {
            // Over the whole width: it belongs to all the cells of the part
            if (MarkOf(row.Part) is { } mark)
            {
                mark.Margin = new Thickness(0);
                group.Rows.Add(new TableRow { Cells = { new TableCell(mark) { ColumnSpan = source.Widths.Count, Padding = new Thickness(8, 6, 8, 0) } } });
            }
            var target = new TableRow();
            if (row.IsHeader)
                target.SetResourceReference(TextElement.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            if (row.Part?.Verdict?.State == PartState.Other)
                target.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorDisabledBrush");
            else if (row.Torque != null && context.Wanted?.Invoke(row.Torque) == true)
            {
                target.SetResourceReference(TextElement.BackgroundProperty, "WantedRowBrush");
                FirstWanted ??= target;
            }
            foreach (var cell in row.Cells)
            {
                var element = new TableCell
                {
                    ColumnSpan = cell.ColumnSpan,
                    RowSpan = cell.RowSpan,
                    Padding = new Thickness(8, 4, 8, 4),
                    BorderThickness = new Thickness(0, 0, 0, row.Separated || cell.RowSpan > 1 ? 1 : 0),
                    FontWeight = row.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                    TextAlignment = cell.IsCentered ? TextAlignment.Center : TextAlignment.Left,
                };
                element.SetResourceReference(System.Windows.Documents.TableCell.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
                // Without space between them, the lines of neighbouring cells stay side by side
                element.Blocks.AddRange(Close(Blocks(cell.Blocks), 0));
                // On paper, a value and what it is for must not end up on two sheets
                foreach (var paragraph in context.IsPrint ? element.Blocks.OfType<System.Windows.Documents.Paragraph>() : [])
                {
                    paragraph.KeepTogether = true;
                    paragraph.KeepWithNext = paragraph.NextBlock != null;
                }
                target.Cells.Add(element);
            }
            group.Rows.Add(target);
        }
        return table;
    }

    /// <summary>Tells which cars a part is for, unless it certainly is for the chosen one.</summary>
    System.Windows.Documents.Paragraph? MarkOf(PartMark? part)
    {
        if (part?.Verdict is not { } verdict || part == marked)
            return null;
        marked = part;
        string? text = verdict.State switch
        {
            PartState.Some => Loc.T("Part.Some", CarText(verdict.Cars!, context.Equipment)),
            PartState.Depends => Loc.T("Part.Depends", NeedText(verdict.Need!, context.Equipment)),
            PartState.Other => verdict.Cars!.Count == 0 ? Loc.T("Part.OtherSeries") : Loc.T("Part.Other", CarText(verdict.Cars, context.Equipment)),
            PartState.Unknown => part.Condition.Length > 0 ? Loc.T("Part.Unknown", PageFilter.Readable(part.Condition)) : Loc.T("Part.UnknownBare"),
            _ => null,
        };
        if (text == null)
            return null;
        var paragraph = new System.Windows.Documents.Paragraph(new Run(text)) { FontSize = 12, Margin = new Thickness(0, 6, 0, 4), KeepWithNext = true };
        paragraph.SetResourceReference(TextElement.ForegroundProperty, verdict.State switch
        {
            PartState.Other => "TextFillColorTertiaryBrush",
            PartState.Unknown => "SystemFillColorCautionBrush",
            _ => "AccentTextFillColorPrimaryBrush",
        });
        if (verdict.State == PartState.Unknown)
            paragraph.FontWeight = FontWeights.SemiBold;
        return paragraph;
    }

    /// <summary>"E81 E82; E90 (N52, N53, from 03/2007)"</summary>
    internal static string CarText(IEnumerable<CarGroup> groups, IReadOnlyDictionary<(NeedKind, string), string> names) => string.Join("; ", groups.Select(g => string.Join(' ', g.Chassis)
        + (g.Details.Count == 0 ? "" : $" ({string.Join(" / ", g.Details.Select(d => DetailText(d, names)))})")));

    static string DetailText(CarDetail detail, IReadOnlyDictionary<(NeedKind, string), string> names)
    {
        var words = detail.Engines.ToList();
        if (detail.Steering != Steering.Unknown)
            words.Add(Loc.T(detail.Steering == Steering.Left ? "Part.Left" : "Part.Right"));
        if (detail.From > 0 && detail.To < CarFit.Always)
            words.Add(Loc.T("Part.Between", MonthText(detail.From), MonthText(detail.To)));
        else if (detail.From > 0)
            words.Add(Loc.T("Part.From", MonthText(detail.From)));
        else if (detail.To < CarFit.Always)
            words.Add(Loc.T("Part.To", MonthText(detail.To)));
        if (detail.Need != null)
            words.Add(NeedText(detail.Need, names));
        return string.Join(", ", words);
    }

    static string MonthText(int months) => $"{(months - 1) % 12 + 1:00}/{(months - 1) / 12}";

    static string NeedText(Need need, IReadOnlyDictionary<(NeedKind, string), string> names) => need switch
    {
        Need.One one => one.Without ? Loc.T("Part.Without", CodeText(one, names)) : CodeText(one, names),
        Need.All all => string.Join(Loc.T("Part.And"), all.Parts.Select(p => Inner(p, names))),
        Need.Any any => string.Join(Loc.T("Part.Or"), any.Parts.Select(p => Inner(p, names))),
        _ => need.ToString()!,
    };

    /// <summary>"SA 522 Xenon light": the code is on the sticker of the car, the name is for the reader.</summary>
    static string CodeText(Need.One one, IReadOnlyDictionary<(NeedKind, string), string> names)
    {
        string code = one.Kind switch
        {
            NeedKind.Option => $"SA {one.Code}",
            NeedKind.ControlUnit => Loc.T("Part.ControlUnit", one.Code),
            _ => one.Code,
        };
        return names.TryGetValue((one.Kind, one.Code), out string? name) ? $"{code} {name}" : code;
    }

    static string Inner(Need need, IReadOnlyDictionary<(NeedKind, string), string> names) => need is Need.One ? NeedText(need, names) : $"({NeedText(need, names)})";

    System.Windows.Documents.Paragraph Hidden(Hidden hidden)
    {
        var paragraph = new System.Windows.Documents.Paragraph(new Run(Loc.T(hidden.IsAll ? "Hidden.All" : "Hidden.Some", hidden.Count) + "  ")) { FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
        paragraph.SetResourceReference(TextElement.ForegroundProperty, hidden.IsAll ? "SystemFillColorCautionBrush" : "TextFillColorTertiaryBrush");
        if (context.IsPrint)
            return paragraph;
        var show = new Hyperlink(new Run(Loc.T("Hidden.Show"))) { Focusable = false };
        show.Click += (_, _) => context.ShowOthers();
        paragraph.Inlines.Add(show);
        return paragraph;
    }

    Section Notice(Notice notice)
    {
        var section = new Section
        {
            Margin = new Thickness(0, 2, 0, 10),
            Padding = new Thickness(12, 8, 12, 2),
            BorderThickness = new Thickness(3, 0, 0, 0),
        };
        var (background, border) = notice.Kind switch
        {
            NoticeKind.Warning => ("SystemFillColorCriticalBackgroundBrush", "SystemFillColorCriticalBrush"),
            NoticeKind.Important => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush"),
            _ => ("SubtleFillColorSecondaryBrush", "AccentFillColorDefaultBrush"),
        };
        section.SetResourceReference(TextElement.BackgroundProperty, background);
        section.SetResourceReference(System.Windows.Documents.Block.BorderBrushProperty, border);
        if (notice.Title.Count > 0)
        {
            var title = Line(notice.Title, new Thickness(0, 0, 0, 4));
            title.FontWeight = FontWeights.SemiBold;
            title.KeepWithNext = true;
            section.Blocks.Add(title);
        }
        section.Blocks.AddRange(Close(Blocks(notice.Blocks), 6));
        return section;
    }

    System.Windows.Documents.Block Picture(Picture source)
    {
        var pictures = context.Pictures(source.Link);
        if (pictures.Count == 0)
        {
            var missing = new System.Windows.Documents.Paragraph(new Run($"[{Loc.T("Picture.Missing")}: {source.Name}]")) { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            missing.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorTertiaryBrush");
            return missing;
        }
        var panel = new StackPanel();
        foreach (var picture in pictures)
            panel.Children.Add(source.Size == PictureSize.Sign ? Sign(picture) : Framed(picture, source.Size == PictureSize.Sheet));
        return new BlockUIContainer(panel) { Margin = new Thickness(0, 2, 0, 8) };
    }

    static Image Sign(ImageSource picture) => new()
    {
        Source = picture,
        MaxWidth = SignWidth,
        HorizontalAlignment = HorizontalAlignment.Left,
        StretchDirection = StretchDirection.DownOnly,
    };

    Border Framed(ImageSource picture, bool isSheet)
    {
        var image = new Image { Source = picture, StretchDirection = StretchDirection.DownOnly, MaxHeight = context.IsPrint ? (isSheet ? Printer.TallestPicture : 700) : isSheet ? double.PositiveInfinity : 700, MaxWidth = isSheet ? SheetWidth : double.PositiveInfinity };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = Cursors.Hand,
            ToolTip = Loc.T("Picture.Enlarge"),
            Child = image,
        };
        // Otherwise the page would begin to select text
        frame.MouseLeftButtonDown += (_, e) => e.Handled = true;
        frame.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            context.Enlarge(picture);
        };
        return frame;
    }

    System.Windows.Documents.Block Film(Film film)
    {
        if (context.IsPrint)
        {
            var note = new System.Windows.Documents.Paragraph(new Run($"[{Loc.T("Film.OnScreen")}]")) { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            note.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorTertiaryBrush");
            return note;
        }
        var glyph = new TextBlock { Text = "\uE768", Margin = new Thickness(0, 0, 10, 0) };
        glyph.SetResourceReference(FrameworkElement.StyleProperty, "GlyphStyle");
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, new TextBlock { Text = Loc.T("Film.Play") } } },
        };
        AutomationProperties.SetName(button, Loc.T("Film.Play"));
        button.Click += (_, _) => context.Play(film.Link);
        return new BlockUIContainer(button) { Margin = new Thickness(0, 2, 0, 10) };
    }
}
