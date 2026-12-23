using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BimmerDock.Ista;
using ESeriesRepair.Localization;

namespace ESeriesRepair.Services;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>A car as the user described it. Never its chassis number: that is not written anywhere.</summary>
public sealed record CarChoice(string Chassis, string? Engine = null, DateOnly? BuildMonth = null, Steering Steering = Steering.Unknown)
{
    [JsonIgnore]
    public VehicleFilter Filter => new() { Chassis = [Chassis], Engine = Engine, BuildMonth = BuildMonth, Steering = Steering };
}

/// <summary>
/// User preferences, stored as JSON in %LOCALAPPDATA%\ESeriesRepair\settings.json.
/// A missing or damaged file simply gives the defaults.
/// </summary>
public sealed class AppSettings
{
    const int MostRecent = 4;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath { get; } = Path.Combine(AppInfo.DataFolder, "settings.json");

    public static AppSettings Current { get; private set; } = new();

    /// <summary>Tests and tools must not touch the settings of the user.</summary>
    public static bool IsSaved { get; set; } = true;

    public AppLanguage? Language { get; set; }

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>Steps can be ticked off on the screen. Without it the pages look as they are printed.</summary>
    public bool HasTicks { get; set; } = true;

    /// <summary>The library file; null: the default place.</summary>
    public string? LibraryPath { get; set; }

    /// <summary>The old TIS that was added, so that the next import from ISTA adds it again; null: none.</summary>
    public string? TisFolder { get; set; }

    /// <summary>The same for the scanned books.</summary>
    public string? BookFolder { get; set; }

    /// <summary>The last one first.</summary>
    public List<CarChoice> RecentCars { get; set; } = [];

    /// <summary>The saved language, or Hungarian on a Hungarian Windows and English everywhere else.</summary>
    [JsonIgnore]
    public AppLanguage EffectiveLanguage =>
        Language ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "hu" ? AppLanguage.Hungarian : AppLanguage.English);

    /// <param name="replaced">The same car before the user told more about it.</param>
    public void Remember(CarChoice car, CarChoice? replaced)
    {
        RecentCars = RecentCars.Where(c => c != car && c != replaced).Prepend(car).Take(MostRecent).ToList();
        Save();
    }

    /// <summary>It was saved as an own car, and is listed there.</summary>
    public void Forget(CarChoice car)
    {
        if (RecentCars.Remove(car))
            Save();
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Settings could not be read, using defaults", ex);
            Current = new AppSettings();
        }
    }

    public static void Save()
    {
        if (!IsSaved)
            return;
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Settings could not be saved", ex);
        }
    }
}
