using System.Windows.Media;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>A car on the start page.</summary>
public sealed record CarCard(CarChoice Car, string Title, string Subtitle, ImageSource? Picture)
{
    /// <summary>Null: any car of the type.</summary>
    public OwnCar? Own { get; init; }

    public bool HasNoPicture => Picture == null;

    // Screen readers read the card by this name
    public override string ToString() => $"{Title}, {Subtitle}";
}

/// <param name="Picture">Of its newest car that has one.</param>
public sealed record CarSeries(string Title, IReadOnlyList<CarCard> Cars, ImageSource? Picture)
{
    public bool HasNoPicture => Picture == null;
}

/// <summary>The start page: choose the car by its picture, or by its chassis number.</summary>
public sealed class CarsViewModel : ObservableObject
{
    readonly Action<CarChoice?> choose;
    readonly OwnNotes notes;
    readonly Func<IReadOnlyDictionary<string, ImageSource>> readPictures;
    IReadOnlyDictionary<string, ImageSource> pictures = new Dictionary<string, ImageSource>();
    RepairLibrary? library;
    string number = "";
    VinResult? vin;

    public CarsViewModel(Action<CarChoice?> choose, Func<IReadOnlyDictionary<string, ImageSource>>? readPictures = null, Action<OwnCar>? chooseOwn = null, OwnNotes? notes = null)
    {
        this.notes = notes ?? OwnNotes.Current;
        this.choose = choose;
        this.readPictures = readPictures ?? (() => CarPictures.Read(CarPictures.LibraryPath));
        ChooseCommand = new RelayCommand(p => { if (p is CarCard { Own: { } own }) chooseOwn?.Invoke(own); else if (p is CarCard card) choose(card.Car); });
        AllCommand = new RelayCommand(() => choose(null));
        TakeVinCommand = new RelayCommand(() =>
        {
            if (vin?.Car is not { } car)
                return;
            // The number stays nowhere
            Number = "";
            choose(car);
        });
    }

    public RelayCommand ChooseCommand { get; }

    public RelayCommand AllCommand { get; }

    public RelayCommand TakeVinCommand { get; }

    public IReadOnlyList<CarSeries> Series { get; private set; } = [];

    public IReadOnlyList<CarCard> Recent { get; private set; } = [];

    /// <summary>Those that the reader gave a name to.</summary>
    public IReadOnlyList<CarCard> Own { get; private set; } = [];

    public bool HasOwn => Own.Count > 0;

    public bool HasRecent => Recent.Count > 0;

    /// <summary>A chassis number, all of it or its last seven characters.</summary>
    public string Number
    {
        get => number;
        set
        {
            if (!SetProperty(ref number, value ?? ""))
                return;
            vin = library == null ? null : VinResult.Of(library, number);
            OnPropertyChanged(nameof(Vin));
            OnPropertyChanged(nameof(HasVin));
        }
    }

    public VinResult? Vin => vin;

    public bool HasVin => vin != null;

    public void Reset(RepairLibrary? library)
    {
        this.library = library;
        Number = "";
        Refresh();
        if (library != null && pictures.Count == 0)
            _ = LoadPicturesAsync();
    }

    async Task LoadPicturesAsync()
    {
        pictures = await Task.Run(readPictures);
        if (pictures.Count > 0)
            Refresh();
    }

    public void Refresh()
    {
        var chassis = library?.Chassis ?? new Dictionary<string, (int, int)>();
        Series = chassis.OrderBy(c => c.Key, StringComparer.Ordinal)
            .GroupBy(c => Labels.SeriesOf(c.Key)).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CarSeries(Labels.Series(g.First().Key), g.Select(c => new CarCard(new CarChoice(c.Key), c.Key, Period(c.Value), pictures.GetValueOrDefault(c.Key))).ToList(),
                g.OrderByDescending(c => c.Value.Item1).Select(c => pictures.GetValueOrDefault(c.Key)).FirstOrDefault(p => p != null))).ToList();
        Recent = AppSettings.Current.RecentCars.Where(c => c.Chassis != null && chassis.ContainsKey(c.Chassis))
            .Select(c => new CarCard(c, c.Chassis, c == new CarChoice(c.Chassis) ? Labels.Series(c.Chassis) : Labels.Car(c)[(c.Chassis.Length + 3)..], pictures.GetValueOrDefault(c.Chassis))).ToList();
        Own = notes.Cars.Where(c => chassis.ContainsKey(c.Car.Chassis))
            .Select(c => new CarCard(c.Car, c.Name, string.Join(" · ", new[] { c.Plate, Labels.Car(c.Car) }.Where(t => t.Length > 0)), pictures.GetValueOrDefault(c.Car.Chassis)) { Own = c }).ToList();
        OnPropertyChanged(nameof(Own));
        OnPropertyChanged(nameof(HasOwn));
        OnPropertyChanged(nameof(Series));
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(HasRecent));
        if (number.Length > 0 && library != null)
        {
            vin = VinResult.Of(library, number);
            OnPropertyChanged(nameof(Vin));
        }
    }

    /// <summary>"1998–2006"</summary>
    static string Period((int From, int To) months) => months.From == 0 ? "" : months.To == 0 ? $"{months.From / 100}–" : $"{months.From / 100}–{months.To / 100}";
}
