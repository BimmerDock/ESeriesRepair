using BimmerDock.Ista;

namespace ESeriesRepair.Core.Library;

/// <summary>One kind of car, with the months it was built in (as in <see cref="FitEntry"/>).</summary>
public sealed record CarKind(string Chassis, string Engine, Steering Steering, int From, int To)
{
    /// <summary>Months in between without such cars: a condition that leaves them out limits nothing.</summary>
    public IReadOnlyList<(int From, int To)> Breaks { get; init; } = [];

    public bool Fits(FitEntry entry) => entry.Chassis == Chassis && (entry.Engine.Length == 0 || entry.Engine == Engine)
        && (entry.Steering == Steering.Unknown || entry.Steering == Steering);
}

/// <summary>
/// Which cars there are, as far as the documents name them. ISTA writes the time an engine was built in to every condition;
/// only this tells whether "E89 with N20 from 12/2010" is a limit or every E89 with that engine.
/// </summary>
public sealed class KnownCars(IEnumerable<CarKind> kinds)
{
    readonly ILookup<string, CarKind> byChassis = kinds.ToLookup(k => k.Chassis);

    public IEnumerable<string> Chassis => byChassis.Select(c => c.Key);

    public IEnumerable<CarKind> this[string chassis] => byChassis[chassis];

    /// <param name="fits">Those of the documents.</param>
    /// <param name="chassis">From <see cref="RepairLibrary.Chassis"/>: the limits where a document gives none.</param>
    public static KnownCars Of(IEnumerable<CarFit> fits, IReadOnlyDictionary<string, (int From, int To)> chassis)
    {
        var periods = new Dictionary<(string Chassis, string Engine, Steering Side), HashSet<(int From, int To)>>();
        foreach (var entry in fits.SelectMany(f => f.Entries).Where(e => e.Engine.Length > 0))
        {
            var (first, last) = chassis.GetValueOrDefault(entry.Chassis);
            var period = (Math.Max(entry.From, first == 0 ? 0 : FitEntry.Months(first)), Math.Min(entry.To, last == 0 ? CarFit.Always : FitEntry.Months(last)));
            foreach (var side in entry.Steering == Steering.Unknown ? [Steering.Left, Steering.Right] : new[] { entry.Steering })
            {
                var key = (entry.Chassis, entry.Engine, side);
                if (!periods.TryGetValue(key, out var known))
                    periods[key] = known = [];
                known.Add(period);
            }
        }
        return new KnownCars(periods.Select(p =>
        {
            var breaks = new List<(int From, int To)>();
            int from = p.Value.Min(x => x.From), to = from - 1;
            foreach (var period in p.Value.Where(x => x.From <= x.To).Order())
            {
                if (period.From > to + 1)
                    breaks.Add((to + 1, period.From - 1));
                to = Math.Max(to, period.To);
            }
            return new CarKind(p.Key.Chassis, p.Key.Engine, p.Key.Side, from, to) { Breaks = breaks };
        }).Where(k => k.From <= k.To));
    }
}
