using System.Globalization;
using System.Xml.Linq;
using static ESeriesRepair.Core.Pages.TextStyle;

namespace ESeriesRepair.Core.Pages;

/// <summary>The tables: those of the pages, and those made of the torques, values, fluids and tools of the new format.</summary>
public sealed partial class PageReader
{
    void TableOf(XElement group, Flow flow)
    {
        var columns = Children(group, "COLSPEC").ToList();
        var widths = columns.Select(c => WidthOf((string?)c.Attribute("COLWIDTH"))).ToList();
        var names = columns.Select((c, i) => ((string?)c.Attribute("COLNAME") ?? (i + 1).ToString(CultureInfo.InvariantCulture), i)).DistinctBy(c => c.Item1).ToDictionary(c => c.Item1, c => c.i);
        bool isAligned = NameOf(group.Document!.Root!) is "TECHNICALDATA" or "TIGHTENINGTORQUES";
        var rows = new List<Row>();
        foreach (var part in new[] { "THEAD", "TBODY", "TFOOT" }.SelectMany(p => Children(group, p)))
        {
            // Until which row a cell from above reaches down, by column
            var taken = new Dictionary<int, int>();
            var source = Children(part, "ROW").ToList();
            TorqueRow? torque = null;
            for (int i = 0; i < source.Count; i++)
            {
                var cells = new List<Cell>();
                int column = 0;
                foreach (var entry in source[i].Elements())
                {
                    int start = names.TryGetValue((string?)entry.Attribute("NAMEST") ?? (string?)entry.Attribute("COLNAME") ?? "", out int named) ? named : -1;
                    while (column < start || taken.GetValueOrDefault(column) > i)
                    {
                        if (taken.GetValueOrDefault(column) <= i)
                            cells.Add(new Cell([]));
                        column++;
                    }
                    int span = names.TryGetValue((string?)entry.Attribute("NAMEEND") ?? "", out int end) ? Math.Max(1, end - column + 1) : 1;
                    int more = int.TryParse((string?)entry.Attribute("MOREROWS"), CultureInfo.InvariantCulture, out int m) ? Math.Clamp(m, 0, source.Count - 1 - i) : 0;
                    for (int c = column; c < column + span; c++)
                        taken[c] = i + more + 1;
                    cells.Add(new Cell(Inside(NameOf(entry) == "ENTRY" ? entry.Nodes() : [entry], keepBlank: true), span, more + 1, (string?)entry.Attribute("ALIGN") == "CENTER"));
                    column += span;
                }
                var row = new Row(cells, NameOf(part) == "THEAD", (string?)source[i].Attribute("ROWSEP") != "0");
                if (NameOf(group.Document.Root!) == "TIGHTENINGTORQUES" && !row.IsHeader)
                    row = row with { Torque = torque = TorqueOf(source[i], torque, isContinued: cells.Count > 0 && cells[0].Blocks.Count == 0) };
                if (row.Cells.Any(c => c.Blocks.Count > 0) || row.Cells.Any(c => c.RowSpan > 1) || taken.Values.Any(t => t > i + 1))
                    rows.AddRange(isAligned && rows.Concat([row]).All(r => r.Cells.All(c => c.RowSpan == 1)) ? Lines(row) : [row]);
                else if (rows.Count > 0 && row.Separated)
                    rows[^1] = rows[^1] with { Separated = true };
            }
        }
        if (rows.Count == 0)
            return;
        int count = Math.Max(widths.Count, rows.Max(r => r.Cells.Sum(c => c.ColumnSpan)));
        double usual = widths.Count(w => w > 0) is > 0 and var known ? widths.Where(w => w > 0).Sum() / known : 1;
        flow.Add(new Table(Enumerable.Range(0, count).Select(i => i < widths.Count && widths[i] > 0 ? widths[i] : usual).ToList(), rows));
    }

    /// <param name="above">The row above, which a row without a text of its own goes on.</param>
    /// <returns>The same object as above for a row that only goes on: both are one entry.</returns>
    static TorqueRow? TorqueOf(XElement row, TorqueRow? above, bool isContinued)
    {
        List<string> Values(string name) => row.Descendants().Where(e => NameOf(e) == name && e.Ancestors().Any(a => NameOf(a) == "VALIDITY")).Select(e => e.Value.Trim()).Where(v => v.Length > 0).Distinct().ToList();
        string number = row.Descendants().FirstOrDefault(e => NameOf(e) == "ADDRESS")?.Value.Trim() ?? "";
        string name = string.Join(' ', row.Descendants().Where(e => NameOf(e) == "PARAGRAPH" && e.Ancestors().Any(a => NameOf(a) == "RELATION")).Select(e => e.Value.Trim()));
        var (series, engines) = (Values("SERIES"), Values("ENGINE"));
        if (number.Length > 0)
            return new TorqueRow(number, series, engines) { Name = name };
        // The same screw again without a number: its values for the other cars
        if (!isContinued && above != null && name.Length > 0 && name == above.Name)
            return above with { Series = series, Engines = engines };
        return !isContinued || above == null ? null : series.Count + engines.Count > 0 ? above with { Series = series, Engines = engines } : above;
    }

    /// <summary>"75.01mm", "2*"</summary>
    static double WidthOf(string? text) =>
        text != null && double.TryParse(text.AsSpan().TrimEnd("*mcinptx% ".AsSpan()), NumberStyles.Float, CultureInfo.InvariantCulture, out double width) ? width : 0;

    /// <summary>
    /// The cells of a row of values often have several lines that belong together: "with / without catalytic converter" and two
    /// values. They become rows of their own, so that they stay side by side when a text needs more than one line.
    /// </summary>
    static IEnumerable<Row> Lines(Row row)
    {
        var lines = row.Cells.Select(c => LinesOf(c.Blocks)).ToList();
        var counts = lines.Where(l => l is not { Count: 0 }).Select(l => l?.Count ?? -1).Distinct().ToList();
        if (counts is not [> 1 and var count])
            return [row];
        return Enumerable.Range(0, count).Select(i => row with
        {
            Cells = row.Cells.Select((c, n) => c with { Blocks = lines[n] is { Count: > 0 } own && own[i].Count > 0 ? [new Paragraph(own[i])] : [] }).ToList(),
            Separated = row.Separated && i == count - 1,
        });
    }

    /// <summary>Null when there is more than lines of text.</summary>
    static List<List<Text>>? LinesOf(IReadOnlyList<Block> blocks)
    {
        var result = new List<List<Text>>();
        foreach (var block in blocks)
        {
            if (block is not Paragraph paragraph)
                return null;
            var line = new List<Text>();
            result.Add(line);
            foreach (var text in paragraph.Texts)
            {
                string[] parts = text.Value.Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                        result.Add(line = []);
                    if (parts[i].Length > 0)
                        line.Add(text with { Value = parts[i] });
                }
            }
        }
        return result;
    }

    static Row Header(params string[] captions) => new(captions.Select(c => new Cell(c.Length == 0 ? [] : [new Paragraph([new Text(c, Caption)])])).ToList(), IsHeader: true);

    Table Torques(List<XElement> includes)
    {
        var rows = new List<Row> { Header("Torque.Connection", "Torque.Screw", "Torque.Step", "Torque.Value") };
        foreach (var tightening in includes.SelectMany(i => i.Elements()))
        {
            var part = MarkOf(tightening);
            var screws = Children(tightening, "SCREW").ToList();
            var steps = screws.Select(s => Children(s, "TIGHTENING_DATA").DefaultIfEmpty(null).ToList()).ToList();
            var connection = new Cell(Inside(tightening.Nodes().Where(n => n is not XElement { Name.LocalName: "SCREW" })), RowSpan: Math.Max(1, steps.Sum(s => s.Count)));
            if (screws.Count == 0)
                rows.Add(new Row([connection, new Cell([]), new Cell([]), new Cell([])], Part: part));
            for (int s = 0; s < screws.Count; s++)
            {
                for (int i = 0; i < steps[s].Count; i++)
                {
                    var cells = new List<Cell>();
                    if (s == 0 && i == 0)
                        cells.Add(connection);
                    if (i == 0)
                        cells.Add(new Cell(ScrewOf(screws[s]), RowSpan: steps[s].Count));
                    var step = steps[s][i];
                    cells.Add(new Cell(step == null ? [] : Inside(step.Nodes().Where(n => n is not XElement { Name.LocalName: "PROPERTY" }))));
                    cells.Add(new Cell(step == null ? [] : Inside(Children(step, "PROPERTY").SelectMany(p => p.Nodes()))));
                    rows.Add(new Row(cells, Separated: s == screws.Count - 1 && i == steps[s].Count - 1, Part: part));
                }
            }
        }
        return new Table([34, 26, 24, 16], rows);
    }

    List<Block> ScrewOf(XElement screw)
    {
        var flow = new Flow();
        foreach (var element in screw.Elements().Where(e => NameOf(e) != "TIGHTENING_DATA"))
        {
            flow.EndLine();
            if (NameOf(element) is "NUMBER" or "DIMENSION" or "TIGHTENING_SEQUENCE")
                Walk(element, flow, NameOf(element) == "DIMENSION" ? Strong : None);
            else
                Element(element, flow, None, null);
        }
        return flow.End();
    }

    Table Data(List<XElement> includes)
    {
        var rows = new List<Row> { Header("Data.What", "Data.Condition", "Data.Value") };
        foreach (var data in includes.SelectMany(i => i.Elements()))
        {
            var part = MarkOf(data);
            var conditions = Children(data, "CONDITION").DefaultIfEmpty(null).ToList();
            for (int i = 0; i < conditions.Count; i++)
            {
                var cells = new List<Cell>();
                if (i == 0)
                    cells.Add(new Cell(Inside(data.Nodes().Where(n => n is not XElement { Name.LocalName: "CONDITION" })), RowSpan: conditions.Count));
                cells.Add(new Cell(conditions[i] == null ? [] : Inside(conditions[i]!.Nodes().Where(n => n is not XElement { Name.LocalName: "TECHNICALDATA" }))));
                cells.Add(new Cell(conditions[i] == null ? [] : Inside(Children(conditions[i]!, "TECHNICALDATA").SelectMany(t => t.Nodes()))));
                rows.Add(new Row(cells, Separated: i == conditions.Count - 1, Part: part));
            }
        }
        return new Table([42, 36, 22], rows);
    }

    Table Fluids(List<XElement> includes)
    {
        var rows = new List<Row> { Header("Fluid.Name", "Fluid.Number", "Fluid.Size") };
        foreach (var fluid in includes.SelectMany(i => i.Elements()))
        {
            var part = MarkOf(fluid);
            var orders = Children(fluid, "ORDERINFORMATION").DefaultIfEmpty(null).ToList();
            for (int i = 0; i < orders.Count; i++)
            {
                var cells = new List<Cell>();
                if (i == 0)
                    cells.Add(new Cell(Inside(fluid.Nodes().Where(n => n is not XElement { Name.LocalName: "ORDERINFORMATION" })), RowSpan: orders.Count));
                cells.Add(new Cell(orders[i] == null ? [] : Inside(orders[i]!.Nodes().Where(n => n is not XElement { Name.LocalName: "ORDERCONTAINER" or "WERT" }))));
                var size = new Flow();
                foreach (var element in orders[i]?.Elements() ?? [])
                {
                    if (NameOf(element) == "ORDERCONTAINER")
                        Element(element, size, None, null);
                    else if (NameOf(element) == "WERT")
                        Value(element, size, None);
                }
                cells.Add(new Cell(size.End()));
                rows.Add(new Row(cells, Separated: i == orders.Count - 1, Part: part));
            }
        }
        return new Table([50, 25, 25], rows);
    }

    /// <summary>The tools a job needs. What belongs to a tool is on its own page.</summary>
    Table ToolList(List<XElement> includes)
    {
        var rows = new List<Row> { Header("", "Tool.Number", "Tool.Name") };
        foreach (var include in includes)
        {
            string link = (string?)include.Attribute("LINKID") ?? "";
            if (Child(include, "SPECIALTOOLDOCUMENT") is not { } tool)
            {
                rows.Add(new Row([new Cell([]), new Cell([new Paragraph([new Text(NumberOfKey(link), Added, link)])]), new Cell(Inside(include.Nodes()))]));
                continue;
            }
            var number = new List<Block> { new Paragraph([new Text(ToolNumber(Child(tool, "TOOLNUMBER")?.Value ?? ""), Strong, link)]) };
            if (HasText(Child(tool, "TOOLNUMBEROLD")))
                number.Add(new Paragraph([new Text(ToolNumber(Child(tool, "TOOLNUMBEROLD")!.Value), Muted)]));
            rows.Add(new Row(
            [
                new Cell(Inside(Children(tool, "GRAPHIC"))),
                new Cell(number),
                new Cell(Inside(tool.Elements().Where(e => NameOf(e) is "DESIGNATION" or "REMARK" or "REPLACEDBY" or "INCONJUNCTIONWITH"))),
            ], Part: MarkOf(tool)));
        }
        return new Table([30, 20, 50], rows);
    }

    static readonly Dictionary<string, string> ToolStates = new()
    {
        ["freigegeben"] = "Tool.State.Available",
        ["entfallen"] = "Tool.State.Discontinued",
        ["ersetzt"] = "Tool.State.Replaced",
        ["nicht einzeln bestellbar"] = "Tool.State.NotAlone",
        ["geplant"] = "Tool.State.Planned",
        ["Werkzeug"] = "Tool.Type.Tool",
        ["Komponente"] = "Tool.Type.Part",
        ["Werkzeugsatz"] = "Tool.Type.Set",
    };

    static IReadOnlyList<Text> StateOf(XElement? element) => !HasText(element) ? []
        : [ToolStates.TryGetValue(element!.Value.Trim(), out string? caption) ? new Text(caption, Caption) : new Text(element.Value.Trim(), Added)];

    /// <summary>The page of a special tool.</summary>
    void ToolPage(XElement tool, Flow flow)
    {
        HeadingOf(Child(tool, "DESIGNATION") ?? new XElement("DESIGNATION"), 1, flow);
        foreach (var picture in Children(tool, "GRAPHIC"))
            GraphicOf(picture, flow);

        var facts = new List<Row>();
        void Fact(string caption, List<Block> value)
        {
            if (value.Count > 0)
                facts.Add(new Row([new Cell([new Paragraph([new Text(caption, Caption | Muted)])]), new Cell(value)]));
        }
        List<Block> Number(XElement? element) => HasText(element) ? [new Paragraph([new Text(ToolNumber(element!.Value), Strong)])] : [];
        List<Block> State(XElement? element) => StateOf(element) is { Count: > 0 } texts ? [new Paragraph(texts)] : [];
        List<Block> All(string name) => Inside(Children(tool, name));

        Fact("Tool.Number", Number(Child(tool, "TOOLNUMBER")));
        Fact("Tool.OldNumber", Number(Child(tool, "TOOLNUMBEROLD")));
        Fact("Tool.Type", State(Child(tool, "TYPE")));
        Fact("Tool.State", State(Child(tool, "STATUS")));
        Fact("Tool.ReplacedBy", All("REPLACEDBY"));
        Fact("Tool.Note", All("REMARK"));
        Fact("Tool.With", All("INCONJUNCTIONWITH").Concat(All("INCONJUNCTIONWITHTN")).ToList());
        Fact("Tool.PartOf", All("PARENTTOOLNUMBER"));
        Fact("Tool.Storage", All("STORAGELOCATION"));
        Fact("Tool.ServiceInformation", All("SI-NUMBER"));
        flow.Add(new Table([28, 72], facts));

        var parts = tool.Elements().Where(e => NameOf(e) is "SUBTOOL" or "TOOLBOXCONSTITUENT").ToList();
        if (parts.Count > 0)
        {
            CaptionLine("Tool.Parts", flow);
            var rows = new List<Row> { Header("Tool.Position", "Tool.Number", "Tool.OldNumber", "Tool.Name") };
            foreach (var part in parts)
            {
                Cell Of(params string[] names) => new(Inside(part.Elements().Where(e => names.Contains(NameOf(e)))));
                Cell NumberOf(string name) => new(Child(part, name) is { } n && HasText(n) ? n.HasElements ? Inside([n]) : Number(n) : []);
                bool isSub = NameOf(part) == "SUBTOOL";
                var text = part.Elements().Where(e => NameOf(e) is not ("POSITIONNUMBER" or "SUBTOOLNUMBER" or "TOOLNUMBER" or "SUBTOOLNUMBEROLD" or "TOOLNUMBEROLD"));
                rows.Add(new Row([Of("POSITIONNUMBER"), NumberOf(isSub ? "SUBTOOLNUMBER" : "TOOLNUMBER"), NumberOf(isSub ? "SUBTOOLNUMBEROLD" : "TOOLNUMBEROLD"), new Cell(Inside(text))]));
            }
            flow.Add(new Table([10, 18, 17, 55], rows));
        }
        // Anything a newer ISTA may add
        Walk(tool.Elements().Where(e => !ToolElements.Contains(NameOf(e))), flow);
    }

    static readonly HashSet<string> ToolElements =
        [.. "TOOLNUMBER TOOLNUMBEROLD STATUS TYPE DESIGNATION MINIMUMSET GRAPHIC REMARK CATEGORY REPLACEDBY INCONJUNCTIONWITH INCONJUNCTIONWITHTN PARENTTOOLNUMBER STORAGELOCATION SI-NUMBER SUBTOOL TOOLBOXCONSTITUENT".Split(' ')];

    /// <summary>The oils of a specification of BMW: its own, and those of others that BMW has approved.</summary>
    void Oils(XElement e, Flow flow)
    {
        flow.Add(new Heading(3, LineOf(Child(e, "NAME"))));
        List<Block> Of(XElement parent, string name) => Child(parent, name) is { } child ? Inside(child.Nodes()) : [];
        var own = Children(e, "BMW_OILS").SelectMany(o => o.Elements()).ToList();
        if (own.Count > 0)
        {
            var rows = new List<Row> { Header("Oil.Name", "Oil.Viscosity", "Oil.Size", "Oil.Number") };
            foreach (var oil in own)
            {
                var items = Children(oil, "LIST").SelectMany(l => l.Elements()).DefaultIfEmpty(null).ToList();
                for (int i = 0; i < items.Count; i++)
                {
                    var cells = new List<Cell>();
                    if (i == 0)
                    {
                        cells.Add(new Cell(Of(oil, "NAME"), RowSpan: items.Count));
                        cells.Add(new Cell([.. Of(oil, "VISCOSITY"), .. Of(oil, "TRADE_UNIT")], RowSpan: items.Count));
                    }
                    cells.Add(new Cell(items[i] == null ? [] : [.. Of(items[i]!, "TRADENAME"), .. Of(items[i]!, "CONTAINER")]));
                    var numbers = new Flow();
                    foreach (var number in items[i]?.Elements().Where(x => NameOf(x) == "BMW_NUMBERS").SelectMany(n => n.Elements()) ?? [])
                    {
                        Joined(number.Elements(), " · ", numbers);
                        numbers.EndLine();
                    }
                    cells.Add(new Cell(numbers.End()));
                    rows.Add(new Row(cells, Separated: i == items.Count - 1));
                }
            }
            flow.Add(new Table([26, 18, 24, 32], rows));
        }
        var approved = Children(e, "APPROVED_OILS").SelectMany(o => o.Elements()).ToList();
        if (approved.Count > 0)
        {
            CaptionLine("Oil.Approved", flow);
            var rows = new List<Row> { Header("Oil.Name", "Oil.Viscosity", "Oil.Maker") };
            rows.AddRange(approved.Select(o => new Row([new Cell(Of(o, "NAME")), new Cell(Of(o, "VISCOSITY")), new Cell(Of(o, "PRODUCER"))])));
            flow.Add(new Table([40, 20, 40], rows));
        }
        foreach (var note in Children(e, "FOOTNOTES").SelectMany(f => f.Elements()))
        {
            flow.EndLine();
            flow.Add(new Text((string?)note.Attribute("id") + " ", Muted | Added));
            Walk(note, flow, Muted);
            flow.EndLine();
        }
    }
}
