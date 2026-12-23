using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ESeriesRepair.Core.Tis;

[Flags]
enum TisStyle
{
    None = 0,
    Bold = 1,
    Above = 2,
    Below = 4,
}

/// <param name="Link">The number of the link on the page; 0: none.</param>
/// <param name="Picture">Below GRAFIK; null: a text.</param>
/// <param name="Width">Of the picture, in centimetres.</param>
sealed record TisRun(string Text, TisStyle Style = TisStyle.None, int Link = 0, string? Picture = null, double Width = 0);

/// <param name="Marker">What stands before the text of an entry of a list: "-", "O", "a)"; "" for none.</param>
/// <param name="Start">Where its first line starts, in twentieths of a point.</param>
sealed record TisParagraph(string Marker, int Start, IReadOnlyList<TisRun> Runs, bool IsCentered = false)
{
    public string Text => string.Concat(Runs.Select(r => r.Text));

    public bool IsEmpty => Marker.Length == 0 && Runs.All(r => r.Picture == null && string.IsNullOrWhiteSpace(r.Text));
}

/// <param name="End">The right edge, in twentieths of a point.</param>
/// <param name="Continues">It belongs to the cell above.</param>
sealed record TisCell(int End, bool HasBorder, bool Continues, IReadOnlyList<TisParagraph> Paragraphs);

/// <summary>A row of a table, or a paragraph outside of tables.</summary>
sealed record TisLine(TisParagraph? Paragraph, IReadOnlyList<TisCell>? Cells = null, int Left = 0, bool IsHeader = false);

/// <summary>
/// Reads the texts of the old TIS. They are RTF as one program wrote it: paragraphs, tables, links (struck out) and pictures
/// (named in the text), and nothing else of all that RTF could have.
/// </summary>
sealed partial class TisText
{
    readonly List<TisLine> lines = [];
    readonly List<TisRun> runs = [];
    readonly StringBuilder text = new();
    readonly List<TisCell> cells = [];
    readonly List<(int End, bool HasBorder, bool Continues)> edges = [];
    List<TisParagraph> content = [];
    string marker = "";
    bool isInTable, isHeader, hasBorder, continues, isCentered;
    int indent, first, start = -1, left, links;

    // Of the letters
    bool isBold, isHidden, isLink, isSymbol;
    int raised;

    public static IReadOnlyList<TisLine> Read(string rtf)
    {
        var reader = new TisText();
        reader.ReadAll(rtf);
        return reader.lines;
    }

    static readonly string[] WithoutValue = ["tab", "line", "par"];

    void ReadAll(string rtf)
    {
        for (int i = 0; i < rtf.Length; i++)
        {
            char c = rtf[i];
            if (c == '\\' && i + 1 < rtf.Length)
            {
                char next = rtf[i + 1];
                if (char.IsAsciiLetter(next))
                {
                    int end = i + 1;
                    while (end < rtf.Length && char.IsAsciiLetter(rtf[end]))
                        end++;
                    string word = rtf[(i + 1)..end];
                    // "\tabOrder number", "\tab27C5": the text follows without a space
                    if (WithoutValue.FirstOrDefault(w => word.StartsWith(w, StringComparison.Ordinal)) is { } known && !word.StartsWith("pard", StringComparison.Ordinal))
                    {
                        Do(known, null);
                        i += known.Length;
                        if (i + 1 < rtf.Length && rtf[i + 1] == ' ')
                            i++;
                        continue;
                    }
                    int number = end;
                    if (number < rtf.Length && rtf[number] == '-')
                        number++;
                    while (number < rtf.Length && char.IsAsciiDigit(rtf[number]))
                        number++;
                    int? value = int.TryParse(rtf.AsSpan(end, number - end), CultureInfo.InvariantCulture, out int v) ? v : null;
                    // One space only ends the word
                    i = number < rtf.Length && rtf[number] == ' ' ? number : number - 1;
                    if (word is "fonttbl" or "colortbl" or "stylesheet")
                        i = EndOfGroup(rtf, i + 1) - 1;
                    else
                        Do(word, value);
                }
                else if (next == '\'' && i + 3 < rtf.Length && int.TryParse(rtf.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                {
                    Add(isSymbol ? Symbol((char)code) : (char)code);
                    i += 3;
                }
                else
                {
                    Add(next == '~' ? '\u00A0' : next);
                    i++;
                }
            }
            else if (c is not ('{' or '}' or '\r' or '\n'))
            {
                Add(isSymbol ? Symbol(c) : c);
            }
        }
        EndParagraph();
    }

    /// <summary>The brace that ends the group this place is in.</summary>
    static int EndOfGroup(string rtf, int at)
    {
        for (int depth = 0; at < rtf.Length; at++)
        {
            if (rtf[at] == '{')
                depth++;
            else if (rtf[at] == '}' && depth-- == 0)
                break;
        }
        return at;
    }

    void Do(string word, int? value)
    {
        switch (word)
        {
            case "par":
                EndParagraph();
                break;
            case "line":
                Add('\n');
                break;
            case "tab":
                Tab();
                break;
            case "pard":
                (indent, first, isCentered) = (0, 0, false);
                break;
            case "li":
                indent = value ?? 0;
                break;
            case "fi":
                first = value ?? 0;
                break;
            case "qc":
                isCentered = true;
                break;
            case "ql" or "qr":
                isCentered = false;
                break;

            case "plain":
                EndRun();
                (isBold, isHidden, isLink, isSymbol, raised) = (false, false, false, false, 0);
                break;
            case "b":
                Set(ref isBold, value != 0);
                break;
            case "v":
                Set(ref isHidden, value != 0);
                break;
            case "strike":
                if (value != 0 && !isLink)
                {
                    EndRun();
                    links++;
                }
                Set(ref isLink, value != 0);
                break;
            case "up":
                Set(ref raised, value ?? 0);
                break;
            case "dn":
                Set(ref raised, -(value ?? 0));
                break;
            case "f":
                isSymbol = value == 1;
                break;

            case "trowd":
                edges.Clear();
                (isInTable, isHeader, hasBorder, continues, left) = (true, false, false, false, 0);
                break;
            case "trleft":
                left = value ?? 0;
                break;
            case "trhdr":
                isHeader = true;
                break;
            case "clbrdrt" or "clbrdrb" or "clbrdrl" or "clbrdrr":
                hasBorder = true;
                break;
            case "clvmrg":
                continues = true;
                break;
            case "cellx":
                edges.Add((value ?? 0, hasBorder, continues));
                (hasBorder, continues) = (false, false);
                break;
            case "cell":
                EndParagraph();
                if (cells.Count < edges.Count)
                {
                    var edge = edges[cells.Count];
                    cells.Add(new TisCell(edge.End, edge.HasBorder, edge.Continues, content));
                }
                content = [];
                break;
            case "row":
                if (cells.Count > 0)
                    lines.Add(new TisLine(null, cells.ToList(), left, isHeader));
                cells.Clear();
                isInTable = false;
                break;
        }
    }

    void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        EndRun();
        field = value;
    }

    void Add(char c)
    {
        if (isHidden)
        {
            hidden.Append(c);
            return;
        }
        if (start < 0 && c != ' ')
            start = indent + first;
        text.Append(c);
    }

    readonly StringBuilder hidden = new();

    /// <summary>What stands before the first tab is the sign of an entry of a list.</summary>
    void Tab()
    {
        EndRun();
        string before = string.Concat(runs.Select(r => r.Text)).Trim();
        if (marker.Length == 0 && before.Length is > 0 and <= 5 && runs.All(r => r.Picture == null) && !before.Contains('\n'))
        {
            marker = before;
            runs.Clear();
        }
        else if (runs.Count > 0)
        {
            text.Append("\u2003");
        }
    }

    void EndRun()
    {
        if (hidden.Length > 0)
        {
            // The TIS filled in the car here
            if (hidden.ToString().Contains("--FGSTNR--", StringComparison.Ordinal) || hidden.ToString().Contains("--TYP--", StringComparison.Ordinal))
                runs.Add(new TisRun(new string('_', 24)));
            hidden.Clear();
        }
        if (text.Length == 0)
            return;
        string value = text.ToString();
        text.Clear();
        var style = (isBold ? TisStyle.Bold : 0) | (raised > 0 ? TisStyle.Above : raised < 0 ? TisStyle.Below : 0);
        int at = 0;
        foreach (Match match in Picture().Matches(value))
        {
            if (match.Index > at)
                runs.Add(new TisRun(value[at..match.Index], style, isLink ? links : 0));
            runs.Add(new TisRun("", Picture: match.Groups[1].Value.Replace('\\', '/'), Width: double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)));
            at = match.Index + match.Length;
        }
        if (at < value.Length)
            runs.Add(new TisRun(value[at..], style, isLink ? links : 0));
    }

    void EndParagraph()
    {
        EndRun();
        var paragraph = new TisParagraph(marker, Math.Max(start, 0), runs.ToList(), isCentered);
        runs.Clear();
        (marker, start) = ("", -1);
        if (paragraph.IsEmpty)
            return;
        if (isInTable)
            content.Add(paragraph);
        else
            lines.Add(new TisLine(paragraph));
    }

    /// <summary>The letters of the font "Symbol".</summary>
    static char Symbol(char c) => (int)c switch
    {
        0xB7 => '•',
        0xC6 => 'Ø',
        0xB3 => '≥',
        0xA3 => '≤',
        0xC4 => '⊗',
        0xD3 => '©',
        0xE2 => '®',
        0xAE => '→',
        0x57 => 'Ω',
        0x6D => 'µ',
        0x61 => 'α',
        0x44 => 'Δ',
        _ => c,
    };

    // N:GRAFIK\1\05\61\98.itw;11.005cm;8.324cm;TIFF;
    [GeneratedRegex(@"N:GRAFIK\\((?:\d+\\)+\d+\.itw);([\d.]+)cm;[\d.]+cm;\w+;", RegexOptions.IgnoreCase)]
    private static partial Regex Picture();
}
