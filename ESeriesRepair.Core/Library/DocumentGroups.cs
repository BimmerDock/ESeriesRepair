using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ESeriesRepair.Core.Library;

/// <summary>
/// The main group (34, brakes) and subgroup (3411, front brakes) of a document. The pages of the workshop manual have them
/// in their title, the others in their number or their key.
/// </summary>
static partial class DocumentGroups
{
    /// <param name="names">The groups that ISTA has a name for, by their number of two or four digits.</param>
    /// <returns>"3411", "34" when only the main group is known, or "".</returns>
    public static string Of(DocumentKind kind, string key, string number, XDocument page, IReadOnlyDictionary<string, string> names)
    {
        string found = kind switch
        {
            DocumentKind.Repair or DocumentKind.Torque or DocumentKind.TechnicalData => OfPage(page) ?? OfJob(key, number),
            DocumentKind.RepairNote or DocumentKind.Overview => OfKey().Match(key).Groups[1].Value,
            DocumentKind.ServiceInformation or DocumentKind.Training or DocumentKind.OperatingFluid => OfInformation(key, number),
            // Tools of the old kind only (34 1 280): the new numbers have no group in them
            DocumentKind.SpecialTool => PageText.Digits(number) is { Length: 6 } old ? old[..2] : "",
            // Their numbers begin with the kind of equipment
            _ => "",
        };
        if (found.Length < 2 || !names.ContainsKey(found[..2]))
            return "";
        // "3400" is all of the brakes, unless ISTA has a subgroup of this number
        return found.Length < 4 || found.EndsWith("00", StringComparison.Ordinal) && !names.ContainsKey(found[..4]) ? found[..2] : found[..4];
    }

    static string? OfPage(XDocument page)
    {
        // The title of the subgroup repeats the main group; the numbers of a job come one after the other
        var main = page.Descendants().FirstOrDefault(e => e.Name.LocalName == "MAINGROUPNUMBER");
        var sub = page.Descendants().FirstOrDefault(e => e.Name.LocalName == "SUBGROUPNUMBER");
        // "11", but "11-30" and "28-1" for some
        string first = PageText.Digits(main?.Value ?? ""), second = PageText.Digits(sub?.Value ?? "");
        return first.Length < 2 ? null : second.Length < 2 ? first[..2] : first[..2] + second[..2];
    }

    static string OfJob(string key, string number)
    {
        string digits = PageText.Digits(number.Length > 0 ? number : key[(key.LastIndexOf('-') + 1)..]);
        if (digits.Length >= 4)
            return digits[..4];
        // REP-REP-RAE4634-…: the chassis, and the main group
        var match = OfManual().Match(key);
        return match.Success ? match.Groups[1].Value : digits;
    }

    /// <summary>"13 02 01 (745)": main group, month, year, number.</summary>
    static string OfInformation(string key, string number)
    {
        if (PageText.Digits(number) is { Length: >= 9 } digits)
            return digits[..2];
        var match = OfInformationKey().Match(key);
        return match.Groups[1].Value + match.Groups[2].Value;
    }

    [GeneratedRegex(@"-(\d{4}|\d{2})(?!\d)")]
    private static partial Regex OfKey();

    [GeneratedRegex(@"-RA(?:E\d\d|GRP)(\d\d)")]
    private static partial Regex OfManual();

    [GeneratedRegex(@"\d{4}-(?:(\d\d)\d{7}|HG(\d\d))(?!\d)")]
    private static partial Regex OfInformationKey();
}
