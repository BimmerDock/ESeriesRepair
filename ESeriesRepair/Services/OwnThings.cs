using System.Text.Json.Serialization;

namespace ESeriesRepair.Services;

/// <summary>What the reader added to a document.</summary>
public sealed record OwnNote
{
    public bool IsStarred { get; init; }

    public string Text { get; init; } = "";

    [JsonIgnore]
    public bool IsEmpty => !IsStarred && Text.Length == 0;
}

/// <summary>How far a job is on a car.</summary>
/// <param name="Key">Of the document.</param>
/// <param name="Car">The id of an <see cref="OwnCar"/>, or "E46" for any car of that type; empty: no car was chosen.</param>
/// <param name="Done">From <see cref="Core.Pages.JobPoints"/>.</param>
/// <param name="Total">How many points the page had.</param>
public sealed record StartedJob(string Key, string Car, IReadOnlyList<string> Done, int Total, DateTime Changed)
{
    [JsonIgnore]
    public bool IsFinished => Done.Count >= Total;
}

/// <summary>A car that the reader gave a name to: its ticks, notes and worksheet are kept apart from others of the same type.</summary>
/// <param name="Id">Never shown. No type of car is called like it.</param>
/// <param name="Plate">The licence plate, or "". There is no chassis number: that is not written anywhere.</param>
public sealed record OwnCar(string Id, string Name, CarChoice Car, string Plate = "")
{
    public static string NewId() => $"car-{Guid.NewGuid():N}";
}

/// <summary>A note to a document that is for one car only.</summary>
public sealed record CarNote(string Key, string Car, string Text);

/// <summary>Several jobs on a car, to be done together.</summary>
/// <param name="Car">As in <see cref="StartedJob.Car"/>; each has one sheet.</param>
/// <param name="Jobs">The keys of the documents, in the order of the reader.</param>
/// <param name="Chosen">Where a job refers to several variants of a page: the keys of those that the reader took.</param>
public sealed record Worksheet(string Car, IReadOnlyList<string> Jobs, IReadOnlyList<string> Chosen, DateTime Changed)
{
    /// <summary>Only for a car that is no <see cref="OwnCar"/>, which has its own.</summary>
    public string Plate { get; init; } = "";

    public string Mileage { get; init; } = "";

    public string Date { get; init; } = "";

    public string Text { get; init; } = "";

    [JsonIgnore]
    public bool IsEmpty => Jobs.Count == 0 && Plate.Length + Mileage.Length + Text.Length == 0;
}
