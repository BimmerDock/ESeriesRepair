using System.Text.RegularExpressions;
using BimmerDock.Ista;

namespace ESeriesRepair.Core.Pages;

/// <summary>A page of ISTA, reduced to what a screen or a printer has to know.</summary>
public sealed record Page(IReadOnlyList<Block> Blocks);

[Flags]
public enum TextStyle
{
    None = 0,
    Strong = 1,
    Superscript = 2,
    Subscript = 4,
    /// <summary>The number of something in the picture beside the text.</summary>
    PictureNumber = 8,
    Muted = 16,
    /// <summary>Not a text of BMW: <see cref="Text.Value"/> is the name of a text of the app ("Tool.Status").</summary>
    Caption = 32,
    /// <summary>Added by us: a separator, or the number of a tool where the page only has the link.</summary>
    Added = 64,
}

/// <param name="Value">"\n" is a line break.</param>
/// <param name="Link">For <see cref="Library.RepairLibrary.Links"/>.</param>
public sealed record Text(string Value, TextStyle Style = TextStyle.None, string? Link = null);

/// <summary>A part of a page that is not for every car.</summary>
/// <param name="Id">VALIDITYID, for <see cref="Library.RepairLibrary.Parts"/>; 0: the page has only the condition.</param>
/// <param name="Condition">The condition as ISTA writes it.</param>
/// <param name="Verdict">What <see cref="PageFilter"/> makes of it.</param>
public sealed record PartMark(long Id, string Condition, Verdict? Verdict = null);

public abstract record Block
{
    /// <summary>Null: for every car the page is for.</summary>
    public PartMark? Part { get; init; }
}

/// <param name="Level">1 (title of the page) to 3.</param>
public sealed record Heading(int Level, IReadOnlyList<Text> Texts) : Block;

/// <param name="Texts">Empty: a blank line, which keeps the lines of the cells of a table side by side.</param>
public sealed record Paragraph(IReadOnlyList<Text> Texts) : Block;

public enum ListMarker
{
    Bullet,
    Dash,
    Number,
    UpperLetter,
    LowerLetter,
    UpperRoman,
    LowerRoman,
    /// <summary>Each item brings its own.</summary>
    Label,
}

public sealed record ListItem(IReadOnlyList<Text> Label, IReadOnlyList<Block> Blocks);

public sealed record ListBlock(ListMarker Marker, IReadOnlyList<ListItem> Items) : Block;

/// <summary>One step of a job: what to do, beside its pictures.</summary>
public sealed record Step(IReadOnlyList<Block> Pictures, IReadOnlyList<Block> Content) : Block;

public enum PictureSize
{
    Small,
    Medium,
    Large,
    /// <summary>A whole page of a scanned book: to be read, not only looked at.</summary>
    Sheet,
    /// <summary>A sign ("caution", "tool"), not a picture of the car.</summary>
    Sign,
}

/// <param name="Link">For <see cref="Library.RepairLibrary.Pictures"/>.</param>
public sealed record Picture(string Link, string Name, PictureSize Size) : Block;

public sealed record Film(string Link, string Name) : Block;

public enum NoticeKind
{
    Note,
    Information,
    Preparation,
    Installation,
    Recycling,
    /// <summary>Something can break.</summary>
    Important,
    /// <summary>Someone can get hurt.</summary>
    Warning,
}

public sealed record Notice(NoticeKind Kind, IReadOnlyList<Text> Title, IReadOnlyList<Block> Blocks) : Block;

/// <summary>Blocks that belong together because they are for the same cars.</summary>
public sealed record Group(IReadOnlyList<Block> Blocks) : Block;

/// <param name="Separated">A line follows; without it the next row belongs to this one.</param>
public sealed record Row(IReadOnlyList<Cell> Cells, bool IsHeader = false, bool Separated = true, PartMark? Part = null)
{
    /// <summary>For the tightening torques of the old format; null otherwise.</summary>
    public TorqueRow? Torque { get; init; }
}

/// <summary>What a row of tightening torques is for, as its text says.</summary>
/// <param name="Number">"2AZ", what the jobs refer to as "34 11 2AZ". Several rows can have the same.</param>
/// <param name="Series">"E46"; empty: not told.</param>
/// <param name="Engines">"M52TU"; empty: not told.</param>
public sealed record TorqueRow(string Number, IReadOnlyList<string> Series, IReadOnlyList<string> Engines)
{
    /// <summary>What is tightened, "Increment wheel on crankshaft".</summary>
    public string Name { get; init; } = "";

    /// <summary>The number of the row in the text of a link: "34 11 2AZ" → "2AZ"; null when it has none.</summary>
    public static string? NumberIn(string link)
    {
        string last = link.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        return last.Length is > 2 and < 8 && last.EndsWith("AZ", StringComparison.Ordinal) && char.IsAsciiDigit(last[0]) ? last : null;
    }

    /// <summary>
    /// False only when the row surely names other cars. BMW wrote these texts by hand ("E60 / E61", "except S54", "alle"), so what
    /// is not clear counts as possible: the reader is to see one value too many rather than one too few.
    /// </summary>
    public bool MayBeFor(VehicleFilter car) =>
        (Series.Count == 0 || car.Chassis.Count == 0 || Series.Any(s => MayName(s, ChassisCode, car.Chassis)))
        && (Engines.Count == 0 || car.Engine == null || Engines.Any(e => MayName(e, EngineCode, [car.Engine])));

    /// <summary>What the row asks for beyond what is known of the car: "E46 Convertible", "S54". Empty: it is for the car as it is.</summary>
    public IReadOnlyList<string> LimitsFor(VehicleFilter car)
    {
        var series = Series.Where(s => car.Chassis.Count == 0 || MayName(s, ChassisCode, car.Chassis)).ToList();
        var engines = Engines.Where(e => car.Engine == null || MayName(e, EngineCode, [car.Engine])).ToList();
        return [.. series.Any(s => IsAll(s) || ChassisCode.Replace(s, "").Trim(' ', '\u00A0', '/', ',').Length == 0) ? [] : series,
            .. engines.Any(e => IsAll(e) || e.Equals(car.Engine, StringComparison.OrdinalIgnoreCase)) ? [] : engines];
    }

    // The first letters of BMW, MINI and Rolls-Royce; M57 and N54 are engines
    static readonly Regex ChassisCode = new(@"(?<![A-Za-z0-9])[EFGRU]\d{2}(?!\d)", RegexOptions.CultureInvariant);
    // M57T2, N47D20 and "S 54" by their family only: how the versions are written differs from page to page
    static readonly Regex EngineCode = new(@"(?<![A-Za-z0-9])[BMNSW]\s?\d{2}(?!\d)", RegexOptions.CultureInvariant);
    static readonly Regex Exception = new(@"except|without|\bnot\b|other", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static bool IsAll(string text) => text.Equals("All", StringComparison.OrdinalIgnoreCase) || text.Equals("alle", StringComparison.OrdinalIgnoreCase);

    static bool MayName(string text, Regex code, IReadOnlyCollection<string> wanted)
    {
        static string Plain(Match match) => string.Concat(match.Value.Where(c => !char.IsWhiteSpace(c)));
        var named = code.Matches(text).Select(Plain).ToList();
        var own = wanted.Select(w => code.Match(w)).Where(m => m.Success).Select(Plain).ToList();
        return named.Count == 0 || own.Count == 0 || named.Any(own.Contains) || Exception.IsMatch(text);
    }
}

public sealed record Cell(IReadOnlyList<Block> Blocks, int ColumnSpan = 1, int RowSpan = 1, bool IsCentered = false);

/// <param name="Widths">Relative.</param>
public sealed record Table(IReadOnlyList<double> Widths, IReadOnlyList<Row> Rows) : Block;

/// <summary>Stands where parts were left out because they are for other cars.</summary>
/// <param name="IsAll">Nothing of the table is left: there is no value for this car here.</param>
public sealed record Hidden(int Count, bool IsAll) : Block;
