using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ESeriesRepair.Core.Tis;

/// <param name="Links">How many links the page has.</param>
/// <param name="Pictures">The pictures of the page by the LINKID they have in it.</param>
sealed partial record TisPage(XDocument Page, int Links, IReadOnlyDictionary<string, string> Pictures)
{
    /// <summary>Makes a page like those of ISTA of a document of the TIS, so that the reader needs to know only one kind.</summary>
    public static TisPage Of(string rtf, TisKind kind) => new Writer(kind).Write(TisText.Read(rtf));

    /// <summary>"Group 31", when the document has no title of its own; "" when there is none.</summary>
    public string FirstText => Texts.FirstOrDefault() ?? "";

    /// <summary>The titles, paragraphs and cells, one after the other.</summary>
    public IEnumerable<string> Texts => Page.Root!.Descendants().Where(e => !e.HasElements || e.Name.LocalName is "TITLE" or "HEADING" or "PARAGRAPH")
        .Select(e => string.Join(' ', e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(t => t.Length > 3);

    sealed partial class Writer(TisKind kind)
    {
        /// <summary>From here on, a picture gets the whole width of the page. Those beside the steps of a job have 11 cm.</summary>
        const double LargePicture = 12;

        readonly Dictionary<string, string> pictures = [];
        int links;

        public TisPage Write(IReadOnlyList<TisLine> lines)
        {
            var root = new XElement(kind switch { TisKind.TechnicalData => "TECHNICALDATA", TisKind.Torque => "TIGHTENINGTORQUES", _ => "TISPAGE" });
            for (int i = 0; i < lines.Count;)
            {
                int end = i + 1;
                if (lines[i].Paragraph != null)
                {
                    while (end < lines.Count && lines[end].Paragraph != null)
                        end++;
                    root.Add(Blocks(lines.Skip(i).Take(end - i).Select(l => l.Paragraph!).ToList(), isPage: true, hasTitle: i > 0));
                }
                else if (i == 0 && TitleOf(lines[i].Cells!) is { } title)
                {
                    root.Add(title);
                }
                else if (StepOf(lines[i].Cells!) is { } step)
                {
                    root.Add(step);
                }
                else
                {
                    while (end < lines.Count && lines[end].Cells is { } cells && StepOf(cells) == null)
                        end++;
                    if (TableOf(lines.Skip(i).Take(end - i).ToList()) is { } table)
                        root.Add(table);
                }
                i = end;
            }
            return new TisPage(new XDocument(root), links, pictures);
        }

        /// <summary>The number of the job and its name stand side by side.</summary>
        XElement? TitleOf(IReadOnlyList<TisCell> cells)
        {
            if (cells is not [{ HasBorder: false, Paragraphs: [var number] }, { Paragraphs: [var name] }] || !JobNumber().IsMatch(number.Text))
                return null;
            // Runs of digits, one for each part of the number
            return new XElement("TITLE", string.Join(' ', number.Runs.Select(r => r.Text.Trim()).Where(t => t.Length > 0)) + " ", Runs(name.Runs.Select(r => r with { Style = r.Style & ~TisStyle.Bold })));
        }

        /// <summary>Pictures on the left, what to do on the right; null when it is a real table.</summary>
        XElement? StepOf(IReadOnlyList<TisCell> cells)
        {
            if (cells.Any(c => c.HasBorder || c.Continues) || cells.Count > 2)
                return null;
            if (cells.Count == 2 && cells[0].Paragraphs.Count > 0 && !cells[0].Paragraphs.SelectMany(p => p.Runs).Any(r => r.Picture != null))
                return null;
            var beside = cells.Count == 2 ? cells[0].Paragraphs : [];
            var step = new XElement("OPERATINGSTEP");
            foreach (var picture in beside.SelectMany(p => p.Runs).Where(r => r.Picture != null))
                step.Add(PictureOf(picture));
            // A text below the picture
            step.Add(Blocks(beside.Select(p => p with { Runs = p.Runs.Where(r => r.Picture == null).ToList() }).Where(p => !p.IsEmpty).ToList()));
            step.Add(Blocks(cells[^1].Paragraphs));
            return step;
        }

        XElement PictureOf(TisRun run)
        {
            string link = pictures.FirstOrDefault(p => p.Value == run.Picture).Key ?? $"G{pictures.Count + 1}";
            pictures[link] = run.Picture!;
            return new XElement("ILLUSTRATION", new XAttribute("GRAPHICSIZE", run.Width >= LargePicture ? "LARGE" : run.Width < 5 ? "SMALL" : "MEDIUM"),
                new XElement("GRAPHIC", new XAttribute("SRC", run.Picture!), new XAttribute("LINKID", link)));
        }

        /// <param name="isPage">A text in bold is a heading there; in a cell it is only bold.</param>
        List<XElement> Blocks(IReadOnlyList<TisParagraph> paragraphs, bool isPage = false, bool hasTitle = true)
        {
            var result = new List<XElement>();
            for (int i = 0; i < paragraphs.Count;)
            {
                var paragraph = paragraphs[i];
                if (paragraph.Marker.Length > 0)
                {
                    result.Add(ListOf(paragraphs, ref i));
                    continue;
                }
                i++;
                bool isStrong = paragraph.Runs.Any(r => r.Text.Trim().Length > 0) && paragraph.Runs.All(r => r.Style.HasFlag(TisStyle.Bold) || r.Picture == null && string.IsNullOrWhiteSpace(r.Text));
                string text = paragraph.Text.Trim();
                if (isStrong && Signal().Match(text) is { Success: true } signal)
                {
                    // What is meant stands further to the right
                    int end = i;
                    while (end < paragraphs.Count && paragraphs[end].Start > paragraph.Start)
                        end++;
                    if (end > i)
                    {
                        result.Add(new XElement(signal.Value.ToUpperInvariant() switch { "WARNING" or "DANGER" => "WARNING", "CAUTION" or "ATTENTION" or "IMPORTANT" => "CAUTION", _ => "HINT" },
                            new XElement("TITLE", text), Blocks(paragraphs.Skip(i).Take(end - i).ToList())));
                        i = end;
                        continue;
                    }
                }
                if (isStrong && isPage && text.Length < 200)
                {
                    result.Add(new XElement(hasTitle ? "HEADING" : "TITLE", Runs(paragraph.Runs.Select(r => r with { Style = r.Style & ~TisStyle.Bold }))));
                    hasTitle = true;
                    continue;
                }
                result.AddRange(ParagraphOf(paragraph.Runs));
            }
            return result;
        }

        /// <summary>A paragraph, and its pictures after it.</summary>
        IEnumerable<XElement> ParagraphOf(IReadOnlyList<TisRun> runs)
        {
            if (runs.Any(r => r.Picture == null && !string.IsNullOrWhiteSpace(r.Text)))
                yield return new XElement("PARAGRAPH", Runs(runs));
            foreach (var picture in runs.Where(r => r.Picture != null))
                yield return PictureOf(picture);
        }

        /// <summary>The entries that start at the same place, each with what is below it further to the right.</summary>
        XElement ListOf(IReadOnlyList<TisParagraph> paragraphs, ref int at)
        {
            int start = paragraphs[at].Start;
            string style = StyleOf(paragraphs[at].Marker);
            var list = new XElement(style.Length > 0 ? "LIST" : "GENERALLIST", style.Length > 0 ? new XAttribute("TYPE", style) : null);
            while (at < paragraphs.Count && paragraphs[at].Marker.Length > 0 && paragraphs[at].Start == start && StyleOf(paragraphs[at].Marker) == style)
            {
                var entry = new XElement(style.Length > 0 ? "LISTENTRY" : "ENTRY");
                if (style.Length == 0)
                    entry.Add(new XElement("LABEL", paragraphs[at].Marker == "O" ? "☐" : paragraphs[at].Marker));
                entry.Add(ParagraphOf(paragraphs[at++].Runs));
                int end = at;
                while (end < paragraphs.Count && paragraphs[end].Start > start)
                    end++;
                entry.Add(Blocks(paragraphs.Skip(at).Take(end - at).ToList()));
                at = end;
                list.Add(entry);
            }
            return list;
        }

        static string StyleOf(string marker) => marker switch { "-" or "–" => "DASH", "•" or "*" or "·" => "BULLET", _ => "" };

        IEnumerable<object> Runs(IEnumerable<TisRun> runs)
        {
            foreach (var group in runs.Where(r => r.Picture == null).Aggregate(new List<List<TisRun>>(), Join))
            {
                var content = group.SelectMany(Styled).ToList();
                if (group[0].Link == 0)
                {
                    foreach (var node in content)
                        yield return node;
                    continue;
                }
                links = Math.Max(links, group[0].Link);
                yield return new XElement("REFERENCE", new XAttribute("LINKID", $"H{group[0].Link}"), content);
            }

            static List<List<TisRun>> Join(List<List<TisRun>> groups, TisRun run)
            {
                if (groups.Count > 0 && groups[^1][0].Link == run.Link)
                    groups[^1].Add(run);
                else
                    groups.Add([run]);
                return groups;
            }
        }

        static IEnumerable<object> Styled(TisRun run)
        {
            var nodes = new List<object>();
            string[] parts = run.Text.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                    nodes.Add(new XProcessingInstruction("linebreak", ""));
                if (parts[i].Length > 0)
                    nodes.Add(new XText(Clean(parts[i])));
            }
            if (run.Style.HasFlag(TisStyle.Above) || run.Style.HasFlag(TisStyle.Below))
                nodes = [new XElement(run.Style.HasFlag(TisStyle.Above) ? "SUPERSCRIPT" : "SUBSCRIPT", nodes)];
            return run.Style.HasFlag(TisStyle.Bold) && !string.IsNullOrWhiteSpace(run.Text) ? [new XElement("EMPHASIZE", nodes)] : nodes;
        }

        /// <summary>XML cannot hold control characters.</summary>
        static string Clean(string text) => text.Any(char.IsControl) ? string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)) : text;

        // ---- Tables ----------------------------------------------------------------------------------------------

        XElement? TableOf(IReadOnlyList<TisLine> rows)
        {
            // The rows do not all have the same columns: each edge that there is counts
            var edges = new List<int>();
            foreach (int edge in rows.SelectMany(r => r.Cells!.Select(c => c.End)).Distinct().Order())
            {
                if (edges.Count == 0 || edge - edges[^1] > 60)
                    edges.Add(edge);
            }
            int ColumnOf(int edge) => edges.FindLastIndex(e => e <= edge) is >= 0 and var c ? c : 0;
            int left = rows.Min(r => r.Left);
            var group = new XElement("TGROUP", edges.Select((edge, i) => new XElement("COLSPEC", new XAttribute("COLNAME", $"c{i}"),
                new XAttribute("COLWIDTH", string.Create(CultureInfo.InvariantCulture, $"{Math.Max(edge - (i == 0 ? left : edges[i - 1]), 1)}*")))));
            var head = new XElement("THEAD");
            var body = new XElement("TBODY");
            var above = new Dictionary<int, XElement>();
            foreach (var line in rows)
            {
                bool isHead = !body.HasElements && line.IsHeader && rows.Count > 1 && !line.Cells!.Any(c => c.Continues);
                bool isLined = line.Cells!.Any(c => c.HasBorder);
                var row = new XElement("ROW", isLined || isHead ? null : new XAttribute("ROWSEP", "0"));
                int column = 0;
                foreach (var cell in line.Cells!)
                {
                    int last = Math.Max(ColumnOf(cell.End), column);
                    if (cell.Continues && above.TryGetValue(column, out var upper))
                    {
                        upper.SetAttributeValue("MOREROWS", ((int?)upper.Attribute("MOREROWS") ?? 0) + 1);
                        column = last + 1;
                        continue;
                    }
                    var entry = new XElement("ENTRY", new XAttribute("NAMEST", $"c{column}"), new XAttribute("NAMEEND", $"c{last}"));
                    if (cell.Paragraphs.Count > 0 && cell.Paragraphs.All(p => p.IsCentered))
                        entry.Add(new XAttribute("ALIGN", "CENTER"));
                    entry.Add(kind == TisKind.Torque && !isHead ? TorqueCell(cell, column, group.Elements().Count()) : Blocks(cell.Paragraphs));
                    row.Add(entry);
                    above[column] = entry;
                    column = last + 1;
                }
                (isHead ? head : body).Add(row);
            }
            if (!head.HasElements && !body.HasElements || rows.All(r => r.Cells!.All(c => c.Paragraphs.Count == 0)))
                return null;
            group.Add(head.HasElements ? head : null, body.HasElements ? body : null);
            return new XElement("TABLE", group);
        }

        /// <summary>
        /// "1AZ  Rear cabin monitor" in the first column is what the jobs refer to, and the second says for which cars. The
        /// reader finds the row by them.
        /// </summary>
        IEnumerable<XElement> TorqueCell(TisCell cell, int column, int columns)
        {
            var blocks = Blocks(cell.Paragraphs);
            if (column == 0 && cell.Paragraphs is [var first, ..] && TorqueNumber().Match(first.Marker + first.Text) is { Success: true } match)
            {
                string name = (first.Marker.Length > 0 ? first.Text : first.Text[Math.Min(match.Length, first.Text.Length)..]).Trim();
                return [new XElement("ADDRESS", match.Groups[1].Value), new XElement("RELATION", new XElement("PARAGRAPH", Clean(name))), .. Blocks(cell.Paragraphs.Skip(1).ToList())];
            }
            if (column != 1 || columns < 3)
                return blocks;
            return cell.Paragraphs.SelectMany(p => p.Text.Split('\n')).Select(t => Clean(t).Trim()).Where(t => t.Length > 0).Select(text =>
                new XElement("VALIDITY", new XElement(!ChassisCode().IsMatch(text) && EngineCode().IsMatch(text) ? "ENGINE" : "SERIES", text)));
        }

        [GeneratedRegex(@"^\s*(\d+[A-Z]?AZ)\b\s*")]
        private static partial Regex TorqueNumber();

        [GeneratedRegex(@"(?<![A-Za-z0-9])[EFR]\d\d(?!\d)")]
        private static partial Regex ChassisCode();

        [GeneratedRegex(@"(?<![A-Za-z0-9])[MNSW]\s?\d\d(?!\d)")]
        private static partial Regex EngineCode();

        // "86 21 ...", "34 11 220"
        [GeneratedRegex(@"^\s*\d\d\s*\d\d[\s.\d]*$")]
        private static partial Regex JobNumber();

        [GeneratedRegex(@"^(Warning|Danger|Caution|Attention|Important|Note|Installation|Installation note|Recycling)(?=\s*[:!]?$)", RegexOptions.IgnoreCase)]
        private static partial Regex Signal();
    }
}
