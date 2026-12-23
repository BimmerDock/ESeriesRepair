using System.Text.RegularExpressions;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Core.Books;

/// <param name="Main">"12"; empty when it is not known.</param>
/// <param name="Sub">"14"; empty: about the whole main group.</param>
/// <param name="Title">What the page itself says; empty: the name of the group will do.</param>
/// <param name="Engines">Those that its table of contents names; empty: no word of them.</param>
sealed record BookSection(string Main, string Sub, string Title, bool IsContents, IReadOnlyList<string> Engines, List<int> Pages)
{
    /// <summary>"12-14/1", "12-14/3"</summary>
    public string First => Labels.FirstOrDefault() ?? "";

    public string Last => Labels.LastOrDefault() ?? "";

    /// <summary>The page numbers; those that a table of contents lists.</summary>
    public List<string> Labels { get; } = [];
}

/// <summary>Finds out what belongs together in a book, by the text that was recognised on its pages.</summary>
static partial class BookSections
{
    /// <param name="pages">In their order; blank ones have no lines.</param>
    public static List<BookSection> Of(BookKind kind, IReadOnlyList<BookPage> pages, string job = "") => kind switch
    {
        BookKind.Manual => Manual(pages),
        BookKind.Plans => Plans(pages),
        BookKind.Job => Job(pages, job),
        _ => [new BookSection("12", "14", pages.SelectMany(p => p.Lines).FirstOrDefault()?.Text ?? "", false, [], Enumerable.Range(0, pages.Count).Where(i => !pages[i].IsBlank).ToList())],
    };

    static List<BookSection> Manual(IReadOnlyList<BookPage> pages)
    {
        var result = new List<BookSection>();
        BookSection? current = null;
        // The number is only on the front of each sheet
        bool isFront = true;
        for (int i = 0; i < pages.Count; i++)
        {
            bool mayBeFront = isFront;
            isFront = true;
            if (pages[i].IsBlank)
                continue;
            var lines = pages[i].Lines;
            var labels = lines.Select(l => Label().Match(l.Text)).Where(m => m.Success).ToList();
            if (pages[i].Width > pages[i].Height && lines.Count(l => EndsWithLabel().IsMatch(l.Text)) > 1)
            {
                // Tables of contents that follow each other belong together
                var heading = lines.Select(l => Heading().Match(l.Text)).FirstOrDefault(m => m.Success);
                string main = heading?.Groups[1].Value ?? current?.Main ?? "";
                var engines = heading == null ? [] : Engine().Matches(heading.Value).Select(m => m.Value.Replace(" ", "")).Distinct().ToList();
                if (current is not { IsContents: true } || !current.Engines.SequenceEqual(engines))
                    result.Add(current = new BookSection(main, "", "", true, engines, []));
                current.Pages.Add(i);
                current.Labels.AddRange(lines.Select(l => EndsWithLabel().Match(l.Text)).Where(m => m.Success).Select(m => PageText.Digits(m.Value)));
                continue;
            }
            (string Main, string Sub)? found = null;
            if (labels.Count == 1)
            {
                found = (labels[0].Groups[1].Value, SubOf(labels[0].Groups[2].Value));
                isFront = false;
            }
            else if (current != null && mayBeFront)
                found = lines.Where(l => l.Y < pages[i].Height / 5).Select(l => JobNumber().Match(l.Text)).Where(m => m.Success && m.Groups[1].Value == current.Main).Select(m => ((string, string)?)(m.Groups[1].Value, SubOf(m.Groups[2].Value))).FirstOrDefault();
            if (current == null || current.IsContents || found is { } other && (other.Main, other.Sub) != (current.Main, current.Sub))
                result.Add(current = new BookSection(found?.Main ?? current?.Main ?? "", found?.Sub ?? "", "", false, [], []));
            current.Pages.Add(i);
            if (labels.Count == 1)
                current.Labels.Add($"{labels[0].Groups[1].Value}-{labels[0].Groups[2].Value}/{labels[0].Groups[3].Value}");
        }
        // Several tables can stand together at the front, one for each engine: the page numbers tell which one counts
        var tables = result.Where(s => s.IsContents).ToList();
        result = result.Select((section, i) =>
        {
            if (section.IsContents)
                return section.Main.Length > 0 || i + 1 == result.Count ? section : section with { Main = result[i + 1].Main };
            var table = tables.MaxBy(t => section.Labels.Count(l => t.Labels.Contains(PageText.Digits(l))));
            return table != null && section.Labels.Any(l => table.Labels.Contains(PageText.Digits(l))) ? section with { Engines = table.Engines } : section;
        }).ToList();
        // A page number that was misread in the table: what is before and after it tells the same
        for (int i = 1; i + 1 < result.Count; i++)
        {
            var (before, after) = (result[i - 1], result[i + 1]);
            if (result[i] is { IsContents: false, Engines.Count: 0 } && before is { IsContents: false, Engines.Count: > 0 } && !after.IsContents && before.Engines.SequenceEqual(after.Engines))
                result[i] = result[i] with { Engines = before.Engines };
        }
        return result;

        static string SubOf(string sub) => sub is "0" or "00" ? "" : sub;
    }

    static List<BookSection> Plans(IReadOnlyList<BookPage> pages)
    {
        var result = new List<BookSection>();
        string name = "", file = "";
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].IsBlank)
                continue;
            string title = PlanTitle(pages[i]), own = FileOf(pages[i]);
            bool isNew = result.Count == 0 || (title.Length > 0 ? Plain(title) != name : own.Length > 0 && file.Length > 0 && own != file);
            if (isNew)
            {
                if (title.Length == 0)
                    title = FirstText(pages[i]);
                result.Add(new BookSection("12", "14", title, false, [], []));
                name = Plain(title);
                file = own;
            }
            else if (file.Length == 0)
                file = own;
            result[^1].Pages.Add(i);
        }
        return result;
    }

    /// <summary>"DME in E46:" and below it "Ignition coil x, test module …", or a box "File: …" with the name in it.</summary>
    static string PlanTitle(BookPage page)
    {
        int top = page.Height / 8;
        if (page.Lines.FirstOrDefault(l => l.Y < top && l.Text.StartsWith("DME in", StringComparison.Ordinal)) is { } head)
        {
            int right = page.Lines.FirstOrDefault(l => l.Text.StartsWith("Compiler", StringComparison.Ordinal))?.X - 20 ?? page.Width * 3 / 5;
            // Two lines; parts of one line differ a little in height
            var below = page.Lines.Where(l => l.X < right && l.Y > head.Y + 12 && l.Y < head.Y + page.Height / 28).OrderBy(l => l.Y / 12).ThenBy(l => l.X);
            return Clean(string.Join(' ', below.Select(l => l.Text)));
        }
        if (page.Lines.FirstOrDefault(l => l.Y < top && BoxFile().IsMatch(l.Text)) is { } box)
            return Clean(string.Join(' ', page.Lines.Where(l => l.X > box.X - 30 && l.Y > box.Y + 12 && l.Y < box.Y + page.Height / 20 && !l.Text.StartsWith("Sheet", StringComparison.Ordinal)).OrderBy(l => l.Y).Select(l => l.Text)));
        return "";

        static string Clean(string text) => TestModule().Replace(text, "").Trim(' ', ',', '_', '-').Replace('_', ' ').Replace(" I ", " / ");
    }

    static string FirstText(BookPage page)
    {
        int right = page.Lines.FirstOrDefault(l => l.Text.StartsWith("Compiler", StringComparison.Ordinal))?.X - 20 ?? page.Width;
        return page.Lines.Where(l => l.X < right && l.Text.Length > 15 && !l.Text.StartsWith("File", StringComparison.Ordinal)).OrderBy(l => l.Y).FirstOrDefault()?.Text ?? "";
    }

    /// <summary>The name of the file below each plan; letters and digits that look the same become the same.</summary>
    static string FileOf(BookPage page) =>
        page.Lines.Where(l => l.Y > page.Height * 7 / 8).Select(l => DrawingFile().Match(l.Text)).Where(m => m.Success).Select(m => Plain(m.Groups[1].Value)).FirstOrDefault() ?? "";

    static string Plain(string text) => string.Concat(text.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)).Replace('o', '0').Replace('l', '1').Replace('i', '1');

    /// <summary>From the page with the number and name of the job to the one before the next job.</summary>
    static List<BookSection> Job(IReadOnlyList<BookPage> pages, string job)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            if (TitleOn(pages[i], job) is not { } title)
                continue;
            int end = i + 1;
            while (end < pages.Count && !pages[end].Lines.Any(l => JobTitle().IsMatch(l.Text)))
                end++;
            return [new BookSection(job[..2], job[2..4], title, false, [], Enumerable.Range(i, end - i).ToList())];
        }
        return [];
    }

    static string? TitleOn(BookPage page, string job) =>
        page.Lines.Select(l => JobTitle().Match(l.Text)).Where(m => m.Success && m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value == job).Select(m => m.Groups[4].Value.Trim()).FirstOrDefault();

    // "12-14/3"; the scan makes "12-3116", "13 - 62/1" and "61-31 1" of it
    [GeneratedRegex(@"^\W*(\d\d)\s?[-–—]\s?(\d\d?)\s?[/lI1| ]\s?(\d{1,2})\W*$")]
    private static partial Regex Label();

    [GeneratedRegex(@"\d\d\s?[-–—/.]\s?\d\d?\s?[-/lI1]?\s?\d{1,2}\W*$")]
    private static partial Regex EndsWithLabel();

    // "13 Fuel System M60"
    [GeneratedRegex(@"^(\d\d) [A-Z][a-z]+.*")]
    private static partial Regex Heading();

    [GeneratedRegex(@"\b[MS] ?\d\d\b")]
    private static partial Regex Engine();

    [GeneratedRegex(@"^(\d\d) ?(\d\d)(?:$| (?:\d\d\d|\.+) \p{L})")]
    private static partial Regex JobNumber();

    [GeneratedRegex(@"^(\d\d) ?(\d\d) ?(\d\d\d) (\p{L}.{4,})$")]
    private static partial Regex JobTitle();

    [GeneratedRegex(@"^File: ?[B83]1214")]
    private static partial Regex BoxFile();

    [GeneratedRegex(@",?\s*\b(?:test\s+module|module\s+[B83]1214|test module)\b.*$|,?\s*\b[B83]1214[ _].*$")]
    private static partial Regex TestModule();

    [GeneratedRegex(@"visio/ ?(\w+?)[._ ]*vsd")]
    private static partial Regex DrawingFile();
}
