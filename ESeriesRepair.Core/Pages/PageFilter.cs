using System.Text.RegularExpressions;
using BimmerDock.Ista;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Core.Pages;

public enum PartState
{
    /// <summary>For this car.</summary>
    Applies,
    /// <summary>For this car if it has <see cref="Verdict.Need"/>.</summary>
    Depends,
    /// <summary>No car was chosen, or not exactly enough: for some of the possible cars.</summary>
    Some,
    /// <summary>ISTA does not tell in a way that we can check. Must be shown, with the condition.</summary>
    Unknown,
    /// <summary>For other cars.</summary>
    Other,
}

/// <param name="Need">For <see cref="PartState.Depends"/>.</param>
/// <param name="Cars">The cars it is for, for <see cref="PartState.Some"/> and <see cref="PartState.Other"/>.</param>
public sealed record Verdict(PartState State, Need? Need = null, IReadOnlyList<CarGroup>? Cars = null);

/// <summary>Chassis with the same limits; no details: all of these cars.</summary>
public sealed record CarGroup(IReadOnlyList<string> Chassis, IReadOnlyList<CarDetail> Details);

/// <param name="Engines">Empty: all.</param>
/// <param name="From">Month as in <see cref="FitEntry"/>; 0: from the first car.</param>
/// <param name="To"><see cref="CarFit.Always"/>: to the last car.</param>
public sealed record CarDetail(IReadOnlyList<string> Engines, Steering Steering, int From, int To, Need? Need);

/// <summary>
/// Leaves out the parts of a page that are for other cars, and says how many. It never decides between variants: whatever
/// may be for the car stays, with a mark.
/// </summary>
/// <param name="parts">From <see cref="RepairLibrary.Parts"/>.</param>
/// <param name="page">The cars the page is for: a part for all of them needs no mark. Null: every car.</param>
/// <param name="showOthers">Leave out nothing; the marks are still set.</param>
public sealed partial class PageFilter(IReadOnlyDictionary<long, CarFit?> parts, VehicleFilter car, KnownCars known, CarFit? page = null, bool showOthers = false)
{
    IReadOnlyList<CarKind>? candidates;

    /// <summary>The kinds of cars that the reader may have in front of them.</summary>
    IReadOnlyList<CarKind> Candidates => candidates ??= FindCandidates();

    List<CarKind> FindCandidates()
    {
        var all = (car.Chassis.Count > 0 ? car.Chassis : known.Chassis)
            .SelectMany(c => known[c].Any() ? known[c] : Unknown(c))
            .Where(k => (car.Engine == null || k.Engine == car.Engine) && (car.Steering == Steering.Unknown || k.Steering == car.Steering)).ToList();
        // No document knows such a car: then it is taken as the reader says it is
        if (all.Count == 0)
            all = car.Chassis.SelectMany(Unknown).Where(k => car.Steering == Steering.Unknown || k.Steering == car.Steering).ToList();
        if (car.BuildMonth is { } built)
        {
            int month = FitEntry.Months(built);
            all = all.Select(k => k with { From = month, To = month }).ToList();
        }
        if (page == null)
            return all;
        var byChassis = page.Entries.ToLookup(e => e.Chassis);
        var ofPage = all.Where(k => byChassis[k.Chassis].Any(k.Fits)).ToList();
        // The page is for other cars altogether, so it says nothing about this one
        return ofPage.Count > 0 ? ofPage : all;
    }

    IEnumerable<CarKind> Unknown(string chassis) =>
        [new(chassis, car.Engine ?? "", Steering.Left, 0, CarFit.Always), new(chassis, car.Engine ?? "", Steering.Right, 0, CarFit.Always)];

    public Page Apply(Page page) => new(Blocks(page.Blocks));

    public Verdict Judge(PartMark part)
    {
        if (part.Id == 0 || !parts.TryGetValue(part.Id, out var fit))
            return new Verdict(PartState.Unknown);
        if (fit == null)
            return new Verdict(PartState.Applies);
        var entries = fit.Entries.ToLookup(e => e.Chassis);
        if (!fit.Applies(car))
            return new Verdict(PartState.Other, Cars: Groups(entries, entries.SelectMany(e => known[e.Key].Any() ? known[e.Key] : Unknown(e.Key))));
        var periods = Candidates.Select(k => Periods(entries[k.Chassis], k)).ToList();
        if (periods.All(p => p.Any(IsAlways)))
            return new Verdict(PartState.Applies);
        if (periods.All(p => p.Count == 1 && p[0] is { From: 0, To: CarFit.Always, Need: not null }) && periods.Select(p => p[0].Need!.ToString()).Distinct().Count() == 1)
            return new Verdict(PartState.Depends, periods[0][0].Need);
        return new Verdict(PartState.Some, Cars: Groups(entries, Candidates));
    }

    static bool IsAlways((int From, int To, Need? Need) period) => period is { From: 0, To: CarFit.Always, Need: null };

    /// <summary>When the cars of a kind have the part. From 0 or to Always: from the first of them, to the last.</summary>
    static List<(int From, int To, Need? Need)> Periods(IEnumerable<FitEntry> entries, CarKind kind)
    {
        var result = new List<(int From, int To, Need? Need)>();
        foreach (var same in entries.Where(e => kind.Fits(e) && e.To >= kind.From && e.From <= kind.To).GroupBy(e => e.Need?.ToString()))
        {
            foreach (var entry in same.OrderBy(e => e.From))
            {
                var (from, to) = (entry.From <= kind.From ? 0 : entry.From, entry.To >= kind.To ? CarFit.Always : entry.To);
                // One that follows without a gap goes on
                if (result.Count > 0 && result[^1].Need?.ToString() == same.Key && (from <= result[^1].To + 1 || kind.Breaks.Any(b => b.From <= result[^1].To + 1 && b.To >= from - 1)))
                    result[^1] = result[^1] with { To = Math.Max(result[^1].To, to) };
                else
                    result.Add((from, to, entry.Need));
            }
        }
        return result;
    }

    /// <summary>The cars in as few words as possible, without leaving out a limit.</summary>
    static List<CarGroup> Groups(ILookup<string, FitEntry> entries, IEnumerable<CarKind> kinds) =>
        kinds.GroupBy(k => k.Chassis).Select(c => (Chassis: c.Key, Details: Details(entries[c.Key], c.ToList()))).Where(c => c.Details != null)
            .GroupBy(c => string.Join('|', c.Details!.Select(d => $"{string.Join(',', d.Engines)} {d.Steering} {d.From} {d.To} {d.Need}")))
            .Select(g => new CarGroup(g.Select(c => c.Chassis).Order(StringComparer.Ordinal).ToList(), g.First().Details!))
            .OrderBy(g => g.Chassis[0], StringComparer.Ordinal).ToList();

    /// <returns>Null: none of the kinds has the part.</returns>
    static List<CarDetail>? Details(IEnumerable<FitEntry> entries, IReadOnlyList<CarKind> kinds)
    {
        var periods = kinds.Select(k => (Kind: k, Periods: Periods(entries, k))).ToList();
        if (periods.All(p => p.Periods.Count == 0))
            return null;
        if (periods.All(p => p.Periods.Any(IsAlways)))
            return [];
        static string Text((int From, int To, Need? Need) p) => $"{p.From} {p.To} {p.Need}";
        var all = kinds.Select(k => k.Engine).ToHashSet();
        return periods
            // Left and right together are all; so is the only one there is
            .GroupBy(p => p.Kind.Engine)
            .SelectMany(e => e.Select(p => string.Join('|', p.Periods.Select(Text))).Distinct().Count() == 1
                ? [(Engine: e.Key, Steering: Steering.Unknown, e.First().Periods)]
                : e.Select(p => (Engine: e.Key, p.Kind.Steering, p.Periods)))
            .SelectMany(e => e.Periods.Select(p => (e.Engine, e.Steering, Period: p)))
            .GroupBy(e => (e.Steering, Text(e.Period)))
            .Select(g => new CarDetail(all.SetEquals(g.Select(e => e.Engine)) ? [] : g.Select(e => e.Engine).Distinct().Order(StringComparer.Ordinal).ToList(),
                g.Key.Steering, g.First().Period.From, g.First().Period.To, g.First().Period.Need))
            .OrderBy(d => d.From).ThenBy(d => d.To).ThenBy(d => d.Steering).ToList();
    }

    List<Block> Blocks(IReadOnlyList<Block> blocks)
    {
        var result = new List<Block>();
        int hidden = 0;
        foreach (var block in blocks)
        {
            var part = Judged(block.Part);
            if (IsLeftOut(part))
            {
                hidden++;
                continue;
            }
            Flush();
            switch (block)
            {
                case Table table:
                    result.AddRange(Filtered(table));
                    break;
                case ListBlock list:
                    result.Add(list with { Part = part, Items = list.Items.Select(i => i with { Blocks = Blocks(i.Blocks) }).ToList() });
                    break;
                case Step step:
                    result.Add(step with { Part = part, Pictures = Blocks(step.Pictures), Content = Blocks(step.Content) });
                    break;
                case Notice notice:
                    result.Add(notice with { Part = part, Blocks = Blocks(notice.Blocks) });
                    break;
                case Group group:
                    result.Add(group with { Part = part, Blocks = Blocks(group.Blocks) });
                    break;
                default:
                    result.Add(block with { Part = part });
                    break;
            }
        }
        Flush();
        return result;

        void Flush()
        {
            if (hidden > 0)
                result.Add(new Hidden(hidden, false));
            hidden = 0;
        }
    }

    IEnumerable<Block> Filtered(Table table)
    {
        var rows = new List<Row>();
        var hidden = new HashSet<PartMark>(ReferenceEqualityComparer.Instance);
        // The rows of a part share its mark, and are marked together
        var judged = new Dictionary<PartMark, PartMark>(ReferenceEqualityComparer.Instance);
        foreach (var row in table.Rows)
        {
            PartMark? part = null;
            if (row.Part != null && !judged.TryGetValue(row.Part, out part))
                judged[row.Part] = part = Judged(row.Part)!;
            if (IsLeftOut(part))
                hidden.Add(row.Part!);
            else
                rows.Add(row with { Part = part, Cells = row.Cells.Select(c => c with { Blocks = Blocks(c.Blocks) }).ToList() });
        }
        bool isAll = hidden.Count > 0 && rows.All(r => r.IsHeader);
        if (!isAll)
            yield return table with { Rows = rows };
        if (hidden.Count > 0)
            yield return new Hidden(hidden.Count, isAll);
    }

    PartMark? Judged(PartMark? part) => part == null ? null : part with { Verdict = Judge(part) };

    bool IsLeftOut(PartMark? part) => !showOthers && part?.Verdict?.State == PartState.Other;

    /// <summary>The condition of ISTA without its longest names: <c>(Marke="BMW PKW" AND EBezeichnung="E83")</c> → "(BMW PKW AND E83)".</summary>
    public static string Readable(string condition) => PlainValue().Replace(condition, "$1").Replace("\"", "");

    [GeneratedRegex("(?:Marke|EBezeichnung|MOTBaureihe)=\"([^\"]*)\"")]
    private static partial Regex PlainValue();
}
