using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>How the app writes numbers, cars and months.</summary>
static class Labels
{
    static readonly (string Series, string[] Chassis)[] AllSeries =
    [
        ("1", ["E81", "E82", "E87", "E88"]), ("3", ["E30", "E36", "E46", "E90", "E91", "E92", "E93"]), ("5", ["E34", "E39", "E60", "E61"]),
        ("6", ["E63", "E64"]), ("7", ["E32", "E38", "E65", "E66", "E67", "E68"]), ("8", ["E31"]), ("X1", ["E84"]), ("X3", ["E83"]),
        ("X5", ["E53", "E70"]), ("X6", ["E71", "E72"]), ("Z4", ["E85", "E86", "E89"]), ("Z8", ["E52"]),
    ];

    /// <summary>"3" or "X5"; "" for a chassis that we do not know.</summary>
    public static string SeriesOf(string chassis) => AllSeries.FirstOrDefault(s => s.Chassis.Contains(chassis)).Series ?? "";

    public static string Series(string chassis) => SeriesOf(chassis) is { Length: > 0 } series ? char.IsAsciiDigit(series[0]) ? Loc.T("Car.Series", series, Suffix(series)) : series : "";

    /// <summary>Hungarian only: 3-as, 5-ös.</summary>
    static string Suffix(string number) => number switch { "3" or "8" => "as", "5" => "ös", "6" => "os", _ => "es" };

    /// <summary>"3411220" → "34 11 220", "341280" → "34 1 280"; "3400..." (all of a group) → "34 00"; anything else as it is.</summary>
    public static string Number(string number) => number.EndsWith("...", StringComparison.Ordinal) ? Group(number[..^3]) : !number.All(char.IsAsciiDigit) ? number : number.Length switch
    {
        7 => $"{number[..2]} {number[2..4]} {number[4..]}",
        6 => $"{number[..2]} {number[2]} {number[3..]}",
        _ => number,
    };

    public static string Group(string code) => code.Length == 4 ? $"{code[..2]} {code[2..]}" : code;

    public static string Month(DateOnly month) => $"{month:MM}/{month:yyyy}";

    public static string Side(Steering steering) => steering == Steering.Unknown ? "" : Loc.T(steering == Steering.Left ? "Part.Left" : "Part.Right");

    /// <summary>"E46 · M54 · 03/2003"</summary>
    public static string Car(CarChoice? car) => car == null ? Loc.T("Car.All")
        : string.Join(" · ", new[] { car.Chassis, car.Engine ?? "", car.BuildMonth is { } month ? Month(month) : "", Side(car.Steering) }.Where(t => t.Length > 0));

    /// <summary>What is not told about the car, so that the pages show the variants.</summary>
    public static string Missing(CarChoice car) => string.Join(", ", new[]
    {
        car.Engine == null ? Loc.T("Car.Engine") : "", car.BuildMonth == null ? Loc.T("Car.Month") : "", car.Steering == Steering.Unknown ? Loc.T("Car.Steering") : "",
    }.Where(t => t.Length > 0)).ToLower(Loc.Instance.Culture);

    public static string Kind(DocumentKind kind) => Loc.T($"Kind.{kind}");
}

/// <summary>What a chassis number says; no car: it is not known.</summary>
public sealed record VinResult(CarChoice? Car, string Title, string Text)
{
    public bool IsFound => Car != null;

    /// <returns>Null when the text is no chassis number.</returns>
    public static VinResult? Of(RepairLibrary library, string text)
    {
        if (Vin.Parse(text) is not { } vin)
            return null;
        if (library.FindCar(vin) is not { } car)
            return new VinResult(null, Loc.T("Vin.Unknown"), Loc.T("Vin.Unknown.Text"));
        var details = new[]
        {
            Labels.Month(car.BuildMonth), Labels.Side(car.Steering), car.IsAutomatic is { } automatic ? Loc.T(automatic ? "Vin.Automatic" : "Vin.Manual") : "",
            // Seven characters are not checked against the type
            vin.Length < Vin.Length ? Loc.T("Vin.Short") : "",
        };
        return new VinResult(new CarChoice(car.Chassis, car.Engine.Length > 0 ? car.Engine : null, car.BuildMonth, car.Steering),
            string.Join(" · ", new[] { car.Chassis, car.Name, car.Engine }.Where(t => t.Length > 0)), string.Join(" · ", details.Where(d => d.Length > 0)));
    }
}
