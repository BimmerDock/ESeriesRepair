using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static ESeriesRepair.Core.Pages.TextStyle;

namespace ESeriesRepair.Core.Pages;

/// <summary>
/// Reads the pages of ISTA, in the format of the old TIS and in the one that came after it. An element that is not known is
/// shown as plain text, never dropped: see <see cref="Unknown"/>.
/// </summary>
public sealed partial class PageReader
{
    /// <summary>Codes for the software of BMW, page numbers of the printed edition, and signs that a notice shows by itself.</summary>
    internal static readonly IReadOnlySet<string> LeftOut = new HashSet<string> { "COLSPEC", "MINIMUMSET", "PAGE", "CATEGORY", "SYMBOL", "STATUS", "TYPE" };

    static readonly HashSet<string> Known =
    [
        .. ("PARAGRAPH SIMPLE_TEXTFRAGMENT TEXTFRAGMENT INSTRUCTION HINTS INCLUDE_HINT INCLUDE_DAMAGE INCLUDE_WARNING INCLUDE_CAUTION INCLUDE_DANGER INCLUDE_TECH_INFO "
            + "INFORMATION TYPE_OF_DANGER CONSEQUENCES PROTECTION PROCESS INCLUDE_PROCESS STEPS CHAPTERS SUBCHAPTERS INCLUDE_CHAPTER_RE CHAPTER_RE BLOCK ADDITIONALDATA CHECKSTEP "
            + "CHECKPROCESS ACTION OVERVIEW OVERVIEWGRAPHIC INCLUDE_OVERVIEW HINTTEXT RELATION ADDRESS SCREW SPECIFICATION INCLUDE_SPECIFICATION DESCRIPTION CONDITION TIPPS TIPP "
            + "TORQUEHEADER TYPEHEADER SCREWHEADER OPERATINGHEADER TEXTVALUE DOCINFO SI-TYPE1 SI-TYPE2 SI-TYPE3 SI-TYPE4 HLI-TYPE BMW-TECHNICALTYPE COMPLAINT CAUSE EFFECT SITUATION "
            + "REMEDY PROCEDURE AFFECTEDVEHICLES REIMBURSEMENT REIMBURSEMENTHEADER WARRANTY WARRANTYSTAGE WARRANTYEXPIRATION DEFECTCODEAPPENDIX WARRANTYSPEC ENCLOSUREREF TOPIC "
            + "HEADERTABLE RESTRICTION VEHICLEREFERENCE RESTRICADDITION RESTRICEXCLUSION SPLITTITLE SI-TITLE OILTABLE HEADER REMARK DESIGNATION COMMENT ORDERINFO SIZE "
            + "STANDARDTOOLDOCUMENT DEFINITION NAME PAGEHEADER TECHNICALDATA LEGEND ILLUSTRATION VIDEOFILE ORDERCONTAINER BMWSACHNUMMER "
            + "PARENTTOOLNUMBER STORAGELOCATION POSITIONNUMBER SUBTOOLREMARK SUBTOOLDESIGNATION SUBTOOLNUMBER REPLACEDBY CONNECTION PARTS INCONJUNCTIONWITH INCONJUNCTIONWITHTN "
            + "SUBTOOLREPLACEDBY SUBTOOLINCONJUNCTIONWITH").Split(' '),
    ];

    /// <summary>A label with its value in the element after it.</summary>
    static readonly HashSet<string> Labels = ["DEFECTCODETEXT", "JOBNUMBERTITLE", "FRUTITLE", "WARRANTYTYPETITLE", "WARRANTYSTAGETITLE", "WARRANTYSPECTITLE"];
    static readonly HashSet<string> LabelValues = ["DEFECTCODE", "JOBNUMBER", "FRU", "WARRANTYTYPE", "WARRANTYSTAGETEXT"];

    readonly HashSet<string> unknown = [];

    PageReader()
    {
    }

    public static Page Read(string xml) => Read(XDocument.Parse(xml, LoadOptions.PreserveWhitespace), out _);

    /// <param name="unknown">The elements that no rule is for; their text is on the page all the same.</param>
    internal static Page Read(XDocument page, out IReadOnlySet<string> unknown)
    {
        var reader = new PageReader();
        var flow = new Flow();
        if (page.Root!.Name.LocalName == "SPECIALTOOLDOCUMENT")
            reader.ToolPage(page.Root, flow);
        else
            reader.Walk(page.Root, flow);
        unknown = reader.unknown;
        return new Page(flow.End());
    }

    static string NameOf(XElement element) => element.Name.LocalName;

    static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => NameOf(e) == name);

    static IEnumerable<XElement> Children(XElement parent, string name) => parent.Elements().Where(e => NameOf(e) == name);

    static bool HasText(XElement? element) => element != null && !string.IsNullOrWhiteSpace(element.Value);

    static PartMark? MarkOf(XElement element)
    {
        string condition = (string?)element.Attribute("VALIDITYINFO") ?? "";
        if (long.TryParse((string?)element.Attribute("VALIDITYID"), NumberStyles.None, CultureInfo.InvariantCulture, out long id))
            return new PartMark(id, condition);
        return condition.Length > 0 ? new PartMark(0, condition) : null;
    }

    void Walk(XElement parent, Flow flow, TextStyle style = None, string? link = null) => Walk(parent.Nodes(), flow, style, link);

    void Walk(IEnumerable<XNode> nodes, Flow flow, TextStyle style = None, string? link = null)
    {
        var list = nodes.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            switch (list[i])
            {
                case XText text:
                    flow.Add(new Text(ValueOf(text), style, link));
                    break;
                case XProcessingInstruction { Target: "linebreak" }:
                    flow.Add(new Text(Flow.Break.ToString(), style, link));
                    break;
                case XElement element when TableOf(NameOf(element), element) is { } table:
                    // Neighbours of the same kind become one table
                    var rows = new List<XElement> { element };
                    int next = i + 1;
                    for (; next < list.Count; next++)
                    {
                        if (list[next] is XElement other && TableOf(NameOf(other), other) == table)
                            rows.Add(other);
                        else if (list[next] is not XText { Value: var between } || !string.IsNullOrWhiteSpace(between))
                            break;
                    }
                    i = next - 1;
                    flow.Add(table switch
                    {
                        "torque" => Torques(rows),
                        "data" => Data(rows),
                        "fluid" => Fluids(rows),
                        _ => ToolList(rows),
                    });
                    break;
                case XElement element:
                    Element(element, flow, style, link);
                    break;
            }
        }
    }

    static string? TableOf(string name, XElement element) => name switch
    {
        "INCLUDE_TIGHTENING" => "torque",
        "INCLUDE_TD_GENERAL" or "INCLUDE_TD_CAPACITY" or "INCLUDE_TD_STATE" => "data",
        "INCLUDE_RESOURCE" => "fluid",
        "INCLUDE_SPECIALTOOLDOCUMENT" when NameOf(element.Parent!) != "PARAGRAPH" => "tool",
        _ => null,
    };

    /// <summary>In the new format the line breaks of a text that says so are meant.</summary>
    static string ValueOf(XText text)
    {
        if (!text.Value.Contains('\n') || string.IsNullOrWhiteSpace(text.Value))
            return text.Value;
        bool isKept = text.Ancestors().Select(a => (string?)a.Attribute(XNamespace.Xml + "space")).FirstOrDefault(s => s != null) == "preserve";
        return isKept ? text.Value.Replace('\n', Flow.Break) : text.Value;
    }

    void Element(XElement e, Flow flow, TextStyle style, string? link)
    {
        string name = NameOf(e);
        if (LeftOut.Contains(name))
            return;
        switch (name)
        {
            case "EMPHASIZE" or "EMPHASIZE1" or "EMPHASIZE2" or "EMPHASIZE1_NOWRAP" or "EMPHASIZE2_NOWRAP":
                Walk(e, flow, style | Strong, link);
                return;
            case "SUPERSCRIPT":
                Walk(e, flow, style | Superscript, link);
                return;
            case "SUBSCRIPT":
                // The texts of the tools stand in this element without being small
                Walk(e, flow, NameOf(e.Parent!) is "PARAGRAPH" or "MEASURE" or "UNIT" or "EMPHASIZE" ? style | Subscript : style, link);
                return;
            case "IMAGENUMBER":
                Walk(e, flow, style | PictureNumber, link);
                return;
            case "NOWRAP" or "BMW_TERM" or "UPI":
                Walk(e, flow, style, link);
                return;
            case "KT":
                flow.Add(new Text(" "));
                Walk(e, flow, style, link);
                return;
            case "FOOTNOTE":
                flow.Add(new Text(" (", style | Muted | Added));
                Walk(e, flow, style | Muted, link);
                flow.Add(new Text(")", style | Muted | Added));
                return;
            case "REFERENCE" or "HOTSPOT":
                Link(e, flow, style);
                return;
            case "INCLUDE_SPECIALTOOLDOCUMENT" or "INCLUDE_STANDARDTOOLDOCUMENT":
                ToolInText(e, flow, style);
                return;
            case "DOCUMENTLIST":
                foreach (var spot in e.Elements())
                {
                    flow.EndLine();
                    if (NameOf(spot) == "HOTSPOT")
                        Link(spot, flow, style);
                    else
                        Element(spot, flow, style, link);
                    flow.EndLine();
                }
                return;
            case "PROCESSTITLE":
                HeadingOf(e, 1, flow);
                return;
            case "SUBGROUPTITLE":
                HeadingOf(e, NameOf(e.Parent!) == "SPLITTITLE" ? 1 : 2, flow);
                return;
            case "SUBJECT":
                HeadingOf(e, 1, flow);
                return;
            case "TITLE":
                HeadingOf(e, e.Parent == e.Document!.Root ? 1 : 2, flow);
                return;
            case "HEADING" or "SUBTITLE" or "TTITLE" or "OPERATINGHEADING":
                HeadingOf(e, 3, flow);
                return;
            case "HEADLINE" or "FOLDER" or "SI-NUMBER" or "CAPTION":
                flow.EndLine();
                Walk(e, flow, style | Muted, link);
                flow.EndLine();
                return;
            case "BMW-REGARDS":
                flow.EndLine();
                Joined(e.Elements(), " · ", flow, Muted);
                flow.EndLine();
                return;
            case "VALIDITIES":
                flow.EndLine();
                Joined(Children(e, "VALIDITY"), ", ", flow, style);
                flow.EndLine();
                return;
            case "VALIDITY" or "VEHICLEDATA":
                flow.EndLine();
                Joined(e.Elements(), name == "VALIDITY" ? " " : ", ", flow, style);
                flow.EndLine();
                return;
            case "LIST" when Child(e, "LISTENTRY") != null || !e.HasElements:
                List(e, flow);
                return;
            case "GENERALLIST":
                flow.Add(new ListBlock(ListMarker.Label, e.Elements().Select(item => new ListItem(
                    LineOf(Child(item, "LABEL")), Inside(item.Nodes().Where(n => n is not XElement { Name.LocalName: "LABEL" })))).ToList()));
                return;
            case "LEGEND" when Child(e, "COMPONENT") != null:
                flow.Add(new ListBlock(ListMarker.Label, Children(e, "COMPONENT").Select(c => new ListItem(
                    LineOf(Child(c, "NUMBER")), Inside(c.Nodes().Where(n => n is not XElement { Name.LocalName: "NUMBER" })))).ToList()));
                Walk(e.Elements().Where(x => NameOf(x) != "COMPONENT"), flow, style, link);
                return;
            case "PARTS" when Child(e, "PART") != null:
                CaptionLine("Page.Parts", flow);
                Walk(e.Elements().Where(x => NameOf(x) != "PART"), flow, style, link);
                flow.Add(new ListBlock(ListMarker.Bullet, Children(e, "PART").Select(p => new ListItem([], Inside(p.Nodes()))).ToList()));
                return;
            case "TABLE":
                Walk(e.Elements().Where(x => NameOf(x) != "TGROUP"), flow, style, link);
                foreach (var group in Children(e, "TGROUP"))
                    TableOf(group, flow);
                return;
            case "GRAPHIC":
                GraphicOf(e, flow);
                return;
            case "OPERATINGSTEP":
                StepOf(e, flow);
                return;
            case "HINT" or "TECH_INFO" or "DAMAGE" or "WARNING" or "CAUTION" or "DANGER":
                NoticeOf(e, flow);
                return;
            case "SWZLIST" or "REPLACEMENTSWZLIST" or "STANDARDTOOLLIST":
                if (!e.HasElements)
                    return;
                CaptionLine(name == "REPLACEMENTSWZLIST" ? "Page.ReplacementTools" : name == "SWZLIST" ? "Page.Tools" : "Page.StandardTools", flow);
                Walk(e, flow, style, link);
                return;
            case "PREPROCESSES" or "POSTPROCESSES" or "KEYPROCESS" or "PRECONDITION" or "PREREQUISITES" or "STANDARDVALUE" or "RESULT":
                if (HasText(e) || e.Descendants().Any(d => NameOf(d) == "GRAPHIC"))
                    CaptionLine(name switch
                    {
                        "PREPROCESSES" => "Page.Before",
                        "POSTPROCESSES" => "Page.After",
                        "KEYPROCESS" => "Page.Work",
                        "STANDARDVALUE" => "Page.Specified",
                        "RESULT" => "Page.Result",
                        _ => "Page.Requirement",
                    }, flow);
                Walk(e, flow, style, link);
                return;
            case "MEASURE" when NameOf(e.Parent!) == "ACTION":
                CaptionLine("Page.Action", flow);
                Walk(e, flow, style, link);
                return;
            case "TORQUE":
                Torque(e, flow, style);
                return;
            case "NUMERICVALUE" or "MULTINUMERICVALUE":
                Value(e, flow, style);
                return;
            case "MEASURE" or "UNIT" or "SERIES" or "MODEL" or "BODY":
                Walk(e, flow, style, link);
                return;
            case "SPECIFICATION" when Child(e, "BMW_OILS") != null || Child(e, "APPROVED_OILS") != null:
                Oils(e, flow);
                return;
        }
        if (Labels.Contains(name))
        {
            flow.EndLine();
            if (HasText(e))
            {
                Walk(e, flow, style | Strong, link);
                flow.Add(new Text(": ", style | Strong | Added));
            }
            return;
        }
        if (LabelValues.Contains(name))
        {
            Walk(e, flow, style, link);
            flow.EndLine();
            return;
        }
        if (!Known.Contains(name))
            unknown.Add(name);

        if (MarkOf(e) is { } mark)
        {
            var group = Inside(e.Nodes());
            if (group.Count > 0)
                flow.Add(new Group(group) { Part = mark });
            return;
        }
        // Everything else is a paragraph, or only holds others
        flow.EndLine();
        Walk(e, flow, style, link);
        flow.EndLine(isParagraph: name == "PARAGRAPH");
    }

    List<Block> Inside(IEnumerable<XNode> nodes, bool keepBlank = false)
    {
        var flow = new Flow(keepBlank);
        Walk(nodes, flow);
        return flow.End();
    }

    IReadOnlyList<Text> LineOf(XElement? element, TextStyle style = None)
    {
        var flow = new Flow();
        if (element != null)
            Walk(element, flow, style);
        return flow.TakeLine();
    }

    /// <summary>The texts of some elements in one line.</summary>
    void Joined(IEnumerable<XElement> elements, string separator, Flow flow, TextStyle style = None)
    {
        bool isFirst = true;
        foreach (var element in elements.Where(HasText))
        {
            if (!isFirst)
                flow.Add(new Text(separator, style | Added));
            isFirst = false;
            if (element.HasElements && element.Elements().All(e => !e.HasElements) && element.Nodes().OfType<XText>().All(t => string.IsNullOrWhiteSpace(t.Value))
                && NameOf(element) == "VALIDITY")
                Joined(element.Elements(), " ", flow, style);
            else
                Walk(element, flow, style);
        }
    }

    static void CaptionLine(string caption, Flow flow) => flow.Add(new Heading(3, [new Text(caption, Caption)]));

    void HeadingOf(XElement e, int level, Flow flow)
    {
        flow.EndLine();
        var line = new Flow();
        if (e.Elements().Any(c => NameOf(c) is "MAINGROUPNUMBER" or "SUBGROUPNUMBER"))
            Joined(e.Elements(), " ", line);
        else
            Walk(e, line);
        if (line.TakeLine() is { Count: > 0 } texts)
            flow.Add(new Heading(level, texts));
        // Whatever is no text
        flow.Add(line.End());
    }

    void Link(XElement e, Flow flow, TextStyle style)
    {
        string? id = (string?)e.Attribute("LINKID");
        if (Child(e, "TITLE") is { } title)
        {
            // The number is sometimes written as one word
            string number = Child(e, "AWNUMBER")?.Value.Trim() ?? "";
            if (number.Length > 0)
                flow.Add(new Text((number.Length == 7 && number.All(char.IsAsciiDigit) ? $"{number[..2]} {number[2..4]} {number[4..]}" : number) + " ", style, id));
            Walk(title, flow, style, id);
        }
        else if (HasText(e))
        {
            if (e.Value.Trim() is { Length: >= 7 } digits && digits.All(char.IsAsciiLetterOrDigit) && digits.Any(char.IsAsciiDigit) && !e.HasElements)
                flow.Add(new Text(ToolNumber(digits), style, id));
            else
                Walk(e, flow, style, id);
        }
        else if (id != null)
        {
            flow.Add(new Text(NumberOfKey(id), style | Added, id));
        }
    }

    /// <summary>"SWZ-SWZ-0493200" → "0 493 200", "SWZ-SWZ-SWZ00-9120" → "00 9 120"</summary>
    static string NumberOfKey(string key)
    {
        var match = ToolKey().Match(key);
        return match.Success ? ToolNumber(match.Groups[1].Value + match.Groups[2].Value) : key;
    }

    [GeneratedRegex(@"^SWZ-SWZ-(?:SWZ)?(\w+?)-?(\w{4})(?:_\w+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ToolKey();

    /// <summary>As printed on the tool: "0493200" → "0 493 200", "361323" → "36 1 323", "83300493200" → "83 30 0 493 200".</summary>
    internal static string ToolNumber(string number) => number.Trim() switch
    {
        { Length: 6 } n => $"{n[..2]} {n[2]} {n[3..]}",
        { Length: 7 } n => $"{n[0]} {n[1..4]} {n[4..]}",
        { Length: 11 } n => $"{n[..2]} {n[2..4]} {n[4]} {n[5..8]} {n[8..]}",
        var n => n,
    };

    /// <summary>"Remove special tool 0 493 200."</summary>
    void ToolInText(XElement e, Flow flow, TextStyle style)
    {
        string link = (string?)e.Attribute("LINKID") ?? "";
        if (Child(e, "SPECIALTOOLDOCUMENT") is { } tool)
        {
            flow.Add(new Text(ToolNumber(Child(tool, "TOOLNUMBER")?.Value ?? ""), style, link));
            if (HasText(Child(tool, "TOOLNUMBEROLD")))
                flow.Add(new Text($" ({ToolNumber(Child(tool, "TOOLNUMBEROLD")!.Value)})", style | Added, link));
        }
        else if (HasText(e))
        {
            Walk(e, flow, style, link);
        }
        else
        {
            flow.Add(new Text((string?)e.Attribute("LINKTEXT") is { Length: > 0 } text ? text : NumberOfKey(link), style | Added, link));
        }
    }

    void List(XElement e, Flow flow)
    {
        var marker = (string?)e.Attribute("TYPE") switch
        {
            "DASH" => ListMarker.Dash,
            "ARABIC" => ListMarker.Number,
            "UPPERALPHA" => ListMarker.UpperLetter,
            "LOWERALPHA" => ListMarker.LowerLetter,
            "UPPERROMAN" => ListMarker.UpperRoman,
            "LOWERROMAN" => ListMarker.LowerRoman,
            _ => ListMarker.Bullet,
        };
        var items = e.Elements().Select(item => new ListItem([], Inside(NameOf(item) == "LISTENTRY" ? item.Nodes() : [item]))).Where(i => i.Blocks.Count > 0).ToList();
        if (items.Count > 0)
            flow.Add(new ListBlock(marker, items));
    }

    static bool IsSign(string name) => name.Contains("GRCI0000", StringComparison.OrdinalIgnoreCase);

    static void GraphicOf(XElement e, Flow flow)
    {
        string name = (string?)e.Attribute("SRC") ?? "", link = (string?)e.Attribute("LINKID") ?? "";
        // The white picture that keeps the left column of a step free
        if (name.Contains("LEERBILD", StringComparison.OrdinalIgnoreCase) || name.Length == 0 && link.Length == 0)
            return;
        if (Path.GetExtension(name).ToLowerInvariant() is ".mp4" or ".wmv" or ".avi")
        {
            flow.Add(new Film(link, name));
            return;
        }
        // The heading above says "Special tools" already
        if (IsSign(name) && name.Contains("-SWZ.", StringComparison.OrdinalIgnoreCase) && e.Ancestors().Any(a => NameOf(a) == "SWZLIST"))
            return;
        var size = IsSign(name) || IsSign(link) ? PictureSize.Sign : (string?)e.Parent?.Attribute("GRAPHICSIZE") switch
        {
            "SMALL" => PictureSize.Small,
            "LARGE" or "PAGE" => PictureSize.Large,
            "SHEET" => PictureSize.Sheet,
            _ => PictureSize.Medium,
        };
        flow.Add(new Picture(link, name, size));
    }

    /// <summary>A step has its pictures at the side, except for those that need the whole width.</summary>
    void StepOf(XElement e, Flow flow)
    {
        var pictures = new Flow();
        var content = new Flow();
        bool isFirst = true;
        foreach (var node in e.Nodes())
        {
            bool isPicture = node is XElement { Name.LocalName: "ILLUSTRATION" or "GRAPHIC" };
            bool isLarge = node is XElement picture && (string?)picture.Attribute("GRAPHICSIZE") is "LARGE" or "PAGE";
            Walk([node], isPicture && isFirst && !isLarge ? pictures : content);
            // Only those before the text are beside it; a later one belongs where it stands
            if (!isPicture && node is XElement)
                isFirst = false;
        }
        var beside = pictures.End();
        var text = content.End();
        ReadSigns(beside, text);
        if (beside.Count > 0 || text.Count > 0)
            flow.Add(new Step(beside, text));
    }

    /// <summary>
    /// Many steps say only with a sign at the side that something is a warning: it becomes one. The other signs (static
    /// electricity, coding…) stay as pictures.
    /// </summary>
    static void ReadSigns(List<Block> beside, List<Block> text)
    {
        if (text.Count == 0)
            return;
        var kinds = beside.Select(KindOfSign).OfType<NoticeKind>().ToList();
        if (kinds.Count == 0)
            return;
        beside.RemoveAll(b => KindOfSign(b) != null);
        var kind = kinds.Max();
        if (text[0] is not Notice first)
        {
            var all = text.ToList();
            text.Clear();
            text.Add(new Notice(kind, [], all));
        }
        else if (kind >= NoticeKind.Important && kind > first.Kind)
        {
            text[0] = first with { Kind = kind };
        }
    }

    static NoticeKind? KindOfSign(Block block)
    {
        if (block is not Picture { Size: PictureSize.Sign, Name: var name })
            return null;
        bool Shows(string sign) => name.Contains($"-{sign}.", StringComparison.OrdinalIgnoreCase);
        return Shows("WARNUNG") || Shows("WARNING") ? NoticeKind.Warning : Shows("ACHTUNG") ? NoticeKind.Important
            : Shows("INFO") ? NoticeKind.Information : Shows("HINWEIS") || Shows("NOTICE") ? NoticeKind.Note : null;
    }

    void NoticeOf(XElement e, Flow flow)
    {
        var title = e.Elements().FirstOrDefault(c => NameOf(c) is "TITLE" or "SIGNALWORD");
        var texts = LineOf(title);
        // The sign before the word says the same as the look of the notice
        var rest = e.Nodes().Where(n => n != title && !(n is XElement { Name.LocalName: "GRAPHIC" } g && IsSign((string?)g.Attribute("SRC") ?? "")));
        var blocks = Inside(rest);
        if (blocks.Count > 0 || texts.Count > 0)
            flow.Add(new Notice(KindOf(NameOf(e), (string?)e.Attribute("TYPE") ?? "", title?.Value ?? ""), texts, blocks) { Part = MarkOf(e) });
    }

    /// <summary>The graver of what the element, its type and its title say: they do not always agree.</summary>
    internal static NoticeKind KindOf(string element, string type, string title)
    {
        var ofType = element switch
        {
            "DANGER" or "WARNING" => NoticeKind.Warning,
            "CAUTION" or "DAMAGE" => NoticeKind.Important,
            "TECH_INFO" => NoticeKind.Information,
            _ => type switch
            {
                "WARNING" => NoticeKind.Warning,
                "ATTENTION" => NoticeKind.Important,
                "INSTALL" => NoticeKind.Installation,
                "PRELIMINARIES" => NoticeKind.Preparation,
                "DISPOSAL" => NoticeKind.Recycling,
                _ => NoticeKind.Note,
            },
        };
        bool Says(params string[] words) => words.Any(w => title.Contains(w, StringComparison.OrdinalIgnoreCase));
        var ofTitle = Says("warning", "danger", "risk of injury") ? NoticeKind.Warning
            : Says("important", "caution", "attention", "risk of damage") ? NoticeKind.Important
            : Says("recycling", "disposal") ? NoticeKind.Recycling
            : Says("installation") ? NoticeKind.Installation
            : Says("preliminary") ? NoticeKind.Preparation
            : NoticeKind.Note;
        return ofType > ofTitle ? ofType : ofTitle;
    }

    void Torque(XElement e, Flow flow, TextStyle style)
    {
        var measure = Child(e, "MEASURE");
        if (!HasText(measure))
        {
            Joined(e.Elements(), " ", flow, style);
            return;
        }
        foreach (var block in Inside(measure!.Nodes()))
        {
            if (block is Paragraph { Texts: var texts })
            {
                flow.EndLine();
                foreach (var text in texts)
                    flow.Add(text);
            }
            else
            {
                flow.Add(block);
            }
        }
        if (HasText(Child(e, "UNIT")))
        {
            flow.Add(new Text(" "));
            Walk(Child(e, "UNIT")!, flow, style);
        }
        flow.EndLine();
    }

    /// <summary>"8 Nm", "min. 1.5 mm, max. 2.0 mm"; a unit without a value is left out.</summary>
    void Value(XElement e, Flow flow, TextStyle style)
    {
        flow.EndLine();
        bool isFirst = true;
        if (Child(e, "VALUE") != null)
        {
            One(e, null);
        }
        else
        {
            foreach (var limit in e.Elements())
            {
                foreach (var value in Child(limit, "VALUE") != null ? [limit] : limit.Elements())
                    One(value, NameOf(limit) switch { "MIN" or "MULTI_MIN" => "Value.Min", "MAX" or "MULTI_MAX" => "Value.Max", _ => null });
            }
        }
        flow.EndLine();

        void One(XElement value, string? caption)
        {
            if (!HasText(Child(value, "VALUE")))
                return;
            if (!isFirst)
                flow.Add(new Text(", ", style | Added));
            isFirst = false;
            if (caption != null)
            {
                flow.Add(new Text(caption, style | Caption));
                flow.Add(new Text(" "));
            }
            foreach (var part in value.Elements())
            {
                Walk(part, flow, style);
                flow.Add(new Text(" "));
            }
        }
    }
}
