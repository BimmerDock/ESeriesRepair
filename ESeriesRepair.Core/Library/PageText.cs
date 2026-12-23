using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ESeriesRepair.Core.Library;

/// <summary>What the import has to know of a page.</summary>
static partial class PageText
{
    /// <summary>The words of a page, for the search.</summary>
    public static string Plain(XDocument page)
    {
        var text = new StringBuilder();
        foreach (var node in page.DescendantNodes().OfType<XText>())
        {
            string value = node.Value.Trim();
            if (value.Length > 0)
                text.Append(value).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>
    /// The car in the title of technical data: "E46 SEDAN", "M52TU B20". Several pages have the same title otherwise.
    /// </summary>
    public static string Variant(XDocument page)
    {
        var title = page.Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "SPLITTITLE");
        return title == null ? "" : string.Join(' ', title.Elements().Where(e => e.Name.LocalName == "VALIDITY").Descendants()
            .Where(e => !e.HasElements && e.Name.LocalName != "BRAND").SelectMany(e => e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Distinct());
    }

    /// <summary>The keys of other documents that the page refers to directly; "H1" and the like are in a table of ISTA.</summary>
    public static IEnumerable<string> Links(XDocument page) =>
        page.Descendants().Select(e => (string?)e.Attribute("LINKID")).OfType<string>().Where(l => l.Contains('-')).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The special tools that a page only names by their number: "00 9 120" with a link "H1" that is in no table, or an
    /// old key ("SWZ-SWZ-SWZ00-9120") that the tool no longer has.
    /// </summary>
    public static IEnumerable<(string Link, string Number)> Tools(XDocument page)
    {
        foreach (var element in page.Descendants())
        {
            if ((string?)element.Attribute("LINKID") is not { Length: > 0 } link)
                continue;
            if (OldToolKey().Match(link) is { Success: true } old)
                yield return (link, old.Groups[1].Value + old.Groups[2].Value);
            else if (element.Name.LocalName == "REFERENCE" && (string?)element.Attribute("TYPE") == "SWZ" && Digits(element.Value) is { Length: >= 6 } number)
                yield return (link, number);
        }
    }

    /// <summary>"00 9 120" → "009120"</summary>
    public static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    [GeneratedRegex(@"^SWZ-SWZ-SWZ(\d{2})-(\d{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex OldToolKey();
}
