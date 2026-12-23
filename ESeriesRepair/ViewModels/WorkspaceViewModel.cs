using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using ESeriesRepair.Views;

namespace ESeriesRepair.ViewModels;

public sealed record HitItem(Document Document, string Title, string Detail)
{
    public override string ToString() => $"{Title}, {Detail}";
}

/// <summary>The car, the tree of its documents, the search, the job in the middle and what it refers to on the right.</summary>
public sealed class WorkspaceViewModel : ObservableObject
{
    const int MostHits = 200;

    readonly HashSet<string> expanded = [];
    readonly IReadOnlyList<KindItem> allKinds = Enum.GetValues<DocumentKind>().Select(k => new KindItem(k)).ToList();

    /// <summary>What was opened beside the job, the last one at the end: of several variants, the reader meant that one.</summary>
    readonly List<int> chosen = [];

    RepairLibrary? library;
    IReadOnlyDictionary<string, string> groups = new Dictionary<string, string>();
    CarChoice? car;
    KindItem kind;
    IReadOnlyList<TreeNode> tree = [];
    IReadOnlyList<HitItem> hits = [];
    IReadOnlyList<EngineItem> engines = [];
    IReadOnlyList<MonthItem> months = [];
    string search = "", countText = "";
    VinResult? vin;
    bool isFilling;
    int filling, searching;

    public WorkspaceViewModel()
    {
        kind = allKinds[0];
        Main = new PaneViewModel(() => Vehicle, Follow);
        Side = new PaneViewModel(() => Vehicle, Follow);
        // The torque of one job must not stand beside another one
        Main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PaneViewModel.Document))
                return;
            Side.Close();
            chosen.Clear();
            OnPropertyChanged(nameof(Hit));
        };
        Side.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PaneViewModel.Document) || Side.Document is not { } beside)
                return;
            chosen.Remove(beside.Id);
            chosen.Add(beside.Id);
        };
        PrintCommand = new AsyncRelayCommand(() => PrintAsync(withValues: true), () => Main.IsOpen);
        PrintPageCommand = new AsyncRelayCommand(() => PrintAsync(withValues: false), () => Main.IsOpen);
        ClearSearchCommand = new RelayCommand(() => Search = "");
        TakeVinCommand = new RelayCommand(() => { if (Vin?.Car is { } found) { Search = ""; Choose(found); } });
        // What is on the right may need more room, or be printed
        MoveToMainCommand = new RelayCommand(() =>
        {
            if (Side.Current is not { } link)
                return;
            Side.Close();
            Main.Open(link);
        });
        EscapeCommand = new RelayCommand(Escape);
    }

    public PaneViewModel Main { get; }

    public PaneViewModel Side { get; }

    public RelayCommand ClearSearchCommand { get; }

    public RelayCommand TakeVinCommand { get; }

    public RelayCommand MoveToMainCommand { get; }

    public RelayCommand EscapeCommand { get; }

    /// <summary>The job with the torques, data and tools that it refers to.</summary>
    public AsyncRelayCommand PrintCommand { get; }

    public AsyncRelayCommand PrintPageCommand { get; }

    // ---- The car -------------------------------------------------------------------------------------------------

    /// <summary>Null: every car.</summary>
    public CarChoice? Car => car;

    VehicleFilter Vehicle => car?.Filter ?? new VehicleFilter();

    public bool HasCar => car != null;

    public string CarTitle => car == null ? Loc.T("Car.All") : $"{car.Chassis}  {Labels.Series(car.Chassis)}".TrimEnd();

    /// <summary>Which details would leave fewer variants.</summary>
    public string CarHint => car == null ? Loc.T("Car.All.Hint") : Labels.Missing(car) is { Length: > 0 } missing ? Loc.T("Car.Missing", missing) : "";

    public bool HasCarHint => CarHint.Length > 0;

    public IReadOnlyList<EngineItem> Engines => engines;

    public EngineItem? Engine
    {
        // A box that is told its choice while its list changes stays empty
        get => isFilling ? null : engines.FirstOrDefault(e => e.Engine == car?.Engine);
        set => Change(value, c => c with { Engine = value!.Engine });
    }

    public IReadOnlyList<MonthItem> Months => months;

    public MonthItem? Month
    {
        get => isFilling ? null : months.FirstOrDefault(m => m.Month == car?.BuildMonth);
        set => Change(value, c => c with { BuildMonth = value!.Month });
    }

    public IReadOnlyList<SteeringItem> Steerings { get; } = Enum.GetValues<Steering>().Select(s => new SteeringItem(s)).ToList();

    public SteeringItem? Steering
    {
        get => Steerings.FirstOrDefault(s => s.Steering == (car?.Steering ?? BimmerDock.Ista.Steering.Unknown));
        set => Change(value, c => c with { Steering = value!.Steering });
    }

    void Change(ChoiceItem? value, Func<CarChoice, CarChoice> change)
    {
        // A list that is being filled sets its choice to nothing
        if (value == null || isFilling || car is not { } before || change(before) is var after && after == before)
            return;
        car = after;
        AppSettings.Current.Remember(after, before);
        OnCarChanged();
    }

    /// <summary>Another car, from the start page or a chassis number.</summary>
    public void Choose(CarChoice? choice)
    {
        if (library == null)
            return;
        bool isOther = car?.Chassis != choice?.Chassis;
        car = choice;
        FillCarLists();
        if (choice != null)
            AppSettings.Current.Remember(choice, null);
        if (isOther)
        {
            Main.Close();
            Side.Close();
        }
        OnCarChanged();
    }

    void FillCarLists()
    {
        isFilling = true;
        engines = [];
        months = [];
        if (library != null && car != null)
        {
            var models = library.Models(car.Chassis);
            engines = library.Cars[car.Chassis].Select(k => k.Engine).Concat(models.Select(m => m.Engine)).Where(e => e.Length > 0).Distinct().Order(StringComparer.Ordinal)
                .Select(e => new EngineItem(e, string.Join(", ", models.Where(m => m.Engine == e).Select(m => m.Name)))).Prepend(new EngineItem(null, "")).ToList();
            var (first, last) = library.Chassis.GetValueOrDefault(car.Chassis);
            var list = new List<MonthItem> { new(null) };
            if (first > 0)
            {
                var end = last > 0 ? new DateOnly(last / 100, last % 100, 1) : new DateOnly(2017, 12, 1);
                for (var month = new DateOnly(first / 100, first % 100, 1); month <= end; month = month.AddMonths(1))
                    list.Add(new MonthItem(month));
            }
            // A chassis number can name a month outside the time that ISTA gives for the chassis
            if (car.BuildMonth is { } built && list.All(m => m.Month != built))
                list.Add(new MonthItem(built));
            months = list.OrderBy(m => m.Month).ToList();
        }
        OnPropertyChanged(nameof(Engines));
        OnPropertyChanged(nameof(Months));
        isFilling = false;
    }

    void OnCarChanged()
    {
        foreach (string name in new[] { nameof(Car), nameof(HasCar), nameof(CarTitle), nameof(CarHint), nameof(HasCarHint), nameof(Engine), nameof(Month), nameof(Steering) })
            OnPropertyChanged(name);
        _ = FillAsync();
        _ = SearchAsync();
        Main.Refresh();
        Side.Refresh();
    }

    // ---- Tree and search -----------------------------------------------------------------------------------------

    /// <summary>The inspection sheets come from the old TIS only.</summary>
    public IReadOnlyList<KindItem> Kinds => allKinds.Where(k => k.Kind != DocumentKind.Inspection || library is { HasTis: true }).ToList();

    public KindItem? Kind
    {
        // A box that is told its choice while its list changes stays empty
        get => isFilling ? null : kind;
        set
        {
            if (value != null && !isFilling && SetProperty(ref kind, value))
                _ = FillAsync();
        }
    }

    public IReadOnlyList<TreeNode> Tree
    {
        get => tree;
        private set => SetProperty(ref tree, value);
    }

    public string CountText
    {
        get => countText;
        private set => SetProperty(ref countText, value);
    }

    public string Search
    {
        get => search;
        set
        {
            if (!SetProperty(ref search, value ?? ""))
                return;
            OnPropertyChanged(nameof(IsSearching));
            OnPropertyChanged(nameof(IsBrowsing));
            _ = SearchAsync();
        }
    }

    public bool IsSearching => search.Trim().Length >= 2;

    public bool IsBrowsing => !IsSearching;

    public IReadOnlyList<HitItem> Hits
    {
        get => hits;
        private set
        {
            isFilling = true;
            SetProperty(ref hits, value);
            isFilling = false;
            OnPropertyChanged(nameof(HitsText));
            OnPropertyChanged(nameof(Hit));
        }
    }

    public string HitsText => hits.Count == 0 ? Loc.T("Search.None") : hits.Count >= MostHits ? Loc.T("Search.Many", MostHits) : Loc.T("Search.Count", hits.Count);

    public VinResult? Vin
    {
        get => vin;
        private set
        {
            if (SetProperty(ref vin, value))
                OnPropertyChanged(nameof(HasVin));
        }
    }

    public bool HasVin => vin != null;

    public HitItem? Hit
    {
        get => isFilling ? null : hits.FirstOrDefault(h => h.Document == Main.Document);
        set
        {
            if (value != null)
                Open(value.Document);
        }
    }

    async Task FillAsync()
    {
        int mine = ++filling;
        if (library is not { } source)
        {
            Tree = [];
            CountText = "";
            return;
        }
        var (vehicle, wanted) = (Vehicle, kind.Kind);
        try
        {
            var (nodes, count) = await Task.Run(() =>
            {
                var mineOnly = source.Documents(wanted).Where(d => IsFor(source, d, vehicle)).ToList();
                return (DocumentTree.Of(mineOnly, groups, expanded), mineOnly.Count);
            });
            if (mine == filling)
                (Tree, CountText) = (nodes, Loc.T("List.Count", count));
        }
        catch (Exception ex)
        {
            Log.Error("The documents cannot be listed", ex);
            if (mine == filling)
                (Tree, CountText) = ([], Loc.T("Error.List", ex.Message));
        }
    }

    async Task SearchAsync()
    {
        int mine = ++searching;
        // Until the new result is there: Enter must not take the car of another number
        Vin = null;
        if (library is not { } source || !IsSearching)
        {
            Hits = [];
            return;
        }
        var (text, vehicle) = (search, Vehicle);
        try
        {
            // Wait for a pause in typing
            await Task.Delay(180);
            if (mine != searching)
                return;
            var (found, number) = await Task.Run(() =>
            {
                var found = source.Search(text, d => IsFor(source, d, vehicle), MostHits);
                var number = VinResult.Of(source, text);
                // "3411220" is the number of a job, though it could be one of a chassis; and seven letters are often just a word
                return (found, number is { IsFound: true } ? found.Any(h => h.Match == MatchKind.Number) ? null : number : found.Count == 0 ? number : null);
            });
            if (mine != searching)
                return;
            Hits = found.Select(h => new HitItem(h.Document, h.Document.Variant.Length > 0 ? $"{h.Document.Title} · {h.Document.Variant}" : h.Document.Title,
                string.Join(" · ", new[] { Labels.Number(h.Document.Number), Labels.Kind(h.Document.Kind), h.Document.Source switch { DocumentSource.Tis => "TIS", DocumentSource.Book => "PDF", _ => "" }, h.Match == MatchKind.Text ? Loc.T("Search.InText") : "" }.Where(t => t.Length > 0)))).ToList();
            Vin = number;
        }
        catch (Exception ex)
        {
            // Without the text: it can be a chassis number
            Log.Error("The search failed", ex);
            if (mine == searching)
                Hits = [];
        }
    }

    static bool IsFor(RepairLibrary library, Document document, VehicleFilter vehicle) => vehicle.IsEmpty || library.FitOf(document.Fit)?.Applies(vehicle) != false;

    // ---- Documents -----------------------------------------------------------------------------------------------

    /// <summary>From the tree or the search.</summary>
    public void Open(Document document) => Main.Open(document);

    /// <summary>What a step refers to appears beside it, so that the job stays where it is; another job takes its place.</summary>
    void Follow(FollowedLink link)
    {
        if (link.Target.Kind is DocumentKind.Torque or DocumentKind.TechnicalData or DocumentKind.SpecialTool or DocumentKind.OperatingFluid or DocumentKind.Overview && Main.IsOpen)
            Side.Open(link);
        else
            Main.Open(link);
    }

    /// <summary>What goes to the printer; null: nothing is open.</summary>
    internal Task<PrintedJob>? ReadForPrint(bool withValues)
    {
        if (library is not { } source || Main.Document is not { } document)
            return null;
        var (vehicle, others, opened, carText) = (Vehicle, Main.ShowOthers, chosen.ToList(), Labels.Car(car));
        return Task.Run(() => PrintedJob.Read(source, document, vehicle, others, withValues && document.Kind == DocumentKind.Repair, opened, carText));
    }

    async Task PrintAsync(bool withValues)
    {
        try
        {
            if (ReadForPrint(withValues) is { } reading)
                PrintWindow.Show(await reading);
        }
        catch (Exception ex)
        {
            Log.Error("Printing failed", ex);
            Main.Tell(Loc.T("Print.Failed", ex.Message));
        }
    }

    void Escape()
    {
        if (Side.IsEnlarged)
            Side.Enlarged = null;
        else if (Main.IsEnlarged)
            Main.Enlarged = null;
        else if (Side.IsOpen)
            Side.Close();
        else
            Search = "";
    }

    public void Reset(RepairLibrary? library)
    {
        this.library = library;
        groups = library?.Groups ?? new Dictionary<string, string>();
        car = null;
        expanded.Clear();
        isFilling = true;
        OnPropertyChanged(nameof(Kinds));
        isFilling = false;
        kind = allKinds[0];
        OnPropertyChanged(nameof(Kind));
        Main.Reset(library);
        Side.Reset(library);
        FillCarLists();
        Search = "";
        OnCarChanged();
    }

    public void RefreshLanguage()
    {
        foreach (var item in allKinds.Cast<ChoiceItem>().Concat(engines).Concat(months).Concat(Steerings))
            item.RefreshLanguage();
        OnPropertyChanged(nameof(CarTitle));
        OnPropertyChanged(nameof(CarHint));
        OnPropertyChanged(nameof(HitsText));
        _ = FillAsync();
        _ = SearchAsync();
        Main.Refresh();
        Side.Refresh();
    }
}
