using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Search;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using ESeriesRepair.Views;

namespace ESeriesRepair.ViewModels;

public sealed record HitItem(Document Document, string Title, string Detail)
{
    public override string ToString() => $"{Title}, {Detail}";
}

/// <summary>A symptom that the search found, with where it is in the tree.</summary>
public sealed record SymptomItem(Symptom Symptom, string Title, string Detail);

/// <summary>Where the tree on the left starts from.</summary>
enum Browse
{
    Groups,
    /// <summary>What is noticed at the car; from the old TIS only.</summary>
    Symptoms,
    /// <summary>What the reader marked, wrote to or began.</summary>
    Own,
}

/// <summary>The car, the tree of its documents, the search, the job in the middle and what it refers to on the right.</summary>
public sealed partial class WorkspaceViewModel : ObservableObject
{
    const int MostHits = 200, MostSymptoms = 4;

    readonly OwnNotes notes;
    readonly HashSet<string> expanded = [];
    readonly IReadOnlyList<KindItem> allKinds = Enum.GetValues<DocumentKind>().Select(k => new KindItem(k)).ToList();

    /// <summary>What was opened beside the job, the last one at the end: of several variants, the reader meant that one.</summary>
    readonly List<int> chosen = [];

    /// <summary>Their keys.</summary>
    readonly Dictionary<int, string> openedKeys = [];

    RepairLibrary? library;
    IReadOnlyList<Symptom> symptoms = [];
    ILookup<int, Document>? symptomDocuments;
    IReadOnlyList<SymptomItem> symptomHits = [];
    Browse browse;
    IReadOnlyDictionary<string, string> groups = new Dictionary<string, string>();
    CarChoice? car;
    KindItem kind;
    IReadOnlyList<TreeNode> tree = [];
    IReadOnlyList<HitItem> hits = [];
    IReadOnlyList<EngineItem> engines = [];
    IReadOnlyList<MonthItem> months = [];
    string search = "", countText = "", meaning = "";
    VinResult? vin;
    bool isFilling;
    int filling, searching;

    /// <param name="notes">Null: those of the user.</param>
    public WorkspaceViewModel(OwnNotes? notes = null)
    {
        this.notes = notes ?? OwnNotes.Current;
        kind = allKinds[0];
        Main = new PaneViewModel(() => Vehicle, Follow, this.notes, () => own);
        Side = new PaneViewModel(() => Vehicle, Follow, this.notes, () => own);
        Sheet = new WorksheetViewModel(this.notes);
        // A job, tool or value of the sheet is read in the workspace
        Sheet.Opened += Open;
        EditCarCommand = new RelayCommand(EditCar);
        SaveCarCommand = new RelayCommand(SaveCar, () => carName.Trim().Length > 0);
        CancelCarCommand = new RelayCommand(() => IsEditingCar = false);
        RemoveCarCommand = new RelayCommand(RemoveCar);
        this.notes.Changed += () =>
        {
            OnOwnChanged();
            ToldSheet();
            if (IsOwn)
                _ = FillAsync();
        };
        this.notes.Failed += reason => Main.Tell(Loc.T("Own.Failed", reason));
        ShowSymptomCommand = new RelayCommand(p => { if (p is SymptomItem item) Show(item.Symptom); });
        // The torque of one job must not stand beside another one
        Main.TickingChanged += Side.Refresh;
        Main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PaneViewModel.Document))
                return;
            Side.Close();
            chosen.Clear();
            OnPropertyChanged(nameof(Hit));
            ToldSheet();
        };
        Side.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PaneViewModel.Document) || Side.Document is not { } beside)
                return;
            chosen.Remove(beside.Id);
            chosen.Add(beside.Id);
            openedKeys[beside.Id] = beside.Key;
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

    public RelayCommand ShowSymptomCommand { get; }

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

    public string CarTitle => own?.Name ?? (car == null ? Loc.T("Car.All") : $"{car.Chassis}  {Labels.Series(car.Chassis)}".TrimEnd());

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
        if (own != null)
        {
            own = own with { Car = after };
            notes.Save(own);
        }
        else
            AppSettings.Current.Remember(after, before);
        OnCarChanged();
    }

    /// <summary>Another car, from the start page or a chassis number.</summary>
    public void Choose(CarChoice? choice) => Choose(choice, null);

    public void Choose(OwnCar mine) => Choose(mine.Car, mine);

    void Choose(CarChoice? choice, OwnCar? mine)
    {
        if (library == null)
            return;
        bool isOther = car?.Chassis != choice?.Chassis;
        (car, own) = (choice, mine);
        IsEditingCar = false;
        FillCarLists();
        if (choice != null && mine == null)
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

    void ToldCar()
    {
        foreach (string name in new[] { nameof(Car), nameof(HasCar), nameof(CarTitle), nameof(CarDetail), nameof(HasOwnCar), nameof(CanEditCar), nameof(EditCarText), nameof(CarHint), nameof(HasCarHint), nameof(Engine), nameof(Month), nameof(Steering) })
            OnPropertyChanged(name);
    }

    void OnCarChanged()
    {
        ToldCar();
        Sheet.Show(library, CarKey, Vehicle, CarText);
        ToldSheet();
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

    /// <summary>They come from the old TIS only.</summary>
    public bool HasSymptoms => symptoms.Count > 0;

    // The button that is left tells it too: only the one that is pressed counts
    public bool IsByGroup { get => browse == Browse.Groups; set { if (value) BrowseBy(Browse.Groups); } }

    public bool IsBySymptom { get => browse == Browse.Symptoms; set { if (value) BrowseBy(Browse.Symptoms); } }

    public bool IsOwn { get => browse == Browse.Own; set { if (value) BrowseBy(Browse.Own); } }

    void BrowseBy(Browse value)
    {
        if (browse == value)
            return;
        browse = value;
        OnPropertyChanged(nameof(IsByGroup));
        OnPropertyChanged(nameof(IsBySymptom));
        OnPropertyChanged(nameof(IsOwn));
        _ = FillAsync();
    }

    /// <summary>Opens the tree at a symptom, with the others closed.</summary>
    void Show(Symptom symptom)
    {
        expanded.RemoveWhere(p => p.StartsWith(SymptomTree.PathStart, StringComparison.Ordinal));
        var byId = symptoms.ToDictionary(s => s.Id);
        for (var at = symptom; at != null; at = byId.GetValueOrDefault(at.Parent))
            expanded.Add(SymptomTree.PathOf(at));
        Search = "";
        BrowseBy(Browse.Symptoms);
        // It can be the same tree as before
        _ = FillAsync();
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

    /// <summary>What was searched for in English; empty: the words as they are.</summary>
    public string Meaning
    {
        get => meaning;
        private set
        {
            if (SetProperty(ref meaning, value))
                OnPropertyChanged(nameof(HasMeaning));
        }
    }

    public bool HasMeaning => meaning.Length > 0;

    public IReadOnlyList<SymptomItem> SymptomHits
    {
        get => symptomHits;
        private set
        {
            if (SetProperty(ref symptomHits, value))
                OnPropertyChanged(nameof(HasSymptomHits));
        }
    }

    public bool HasSymptomHits => symptomHits.Count > 0;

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
        var (vehicle, wanted, by, carName) = (Vehicle, kind.Kind, browse, CarKey);
        // The lists of the notes belong to this thread
        var own = by == Browse.Own ? OwnTree.Read(notes, carName) : null;
        try
        {
            var (nodes, count) = await Task.Run(() =>
            {
                if (own != null)
                    return (OwnTree.Of(own, source.Find, d => IsFor(source, d, vehicle), expanded, out int shown), shown);
                if (by == Browse.Symptoms)
                {
                    var found = SymptomTree.Of(symptoms, symptomDocuments ??= source.SymptomDocuments(), d => IsFor(source, d, vehicle), expanded, out int all);
                    return (found, all);
                }
                var mineOnly = source.Documents(wanted).Where(d => IsFor(source, d, vehicle)).ToList();
                return (DocumentTree.Of(mineOnly, groups, expanded), mineOnly.Count);
            });
            if (mine == filling)
                (Tree, CountText) = (nodes, count > 0 || by == Browse.Groups ? Loc.T("List.Count", count) : Loc.T(by == Browse.Own ? "Own.None" : "Symptoms.None"));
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
            (Hits, SymptomHits, Meaning) = ([], [], "");
            return;
        }
        var (text, vehicle, tree) = (search, Vehicle, symptoms);
        // "Motor" is something else in English
        bool isHungarian = Loc.Instance.Language == AppLanguage.Hungarian;
        try
        {
            // Wait for a pause in typing
            await Task.Delay(180);
            if (mine != searching)
                return;
            var (found, number, meanings, noticed) = await Task.Run(() =>
            {
                var meanings = isHungarian ? HungarianWords.Translate(text) : WordMeaning.AsTyped(text);
                var found = source.Search(text, d => IsFor(source, d, vehicle), MostHits, meanings);
                var noticed = tree.Count == 0 ? [] : SymptomTree.Items(tree, RepairLibrary.SearchSymptoms(tree, meanings), symptomDocuments ??= source.SymptomDocuments(), d => IsFor(source, d, vehicle), MostSymptoms);
                var number = VinResult.Of(source, text);
                // "3411220" is the number of a job, though it could be one of a chassis; and seven letters are often just a word
                return (found, number is { IsFound: true } ? found.Any(h => h.Match == MatchKind.Number) ? null : number : found.Count == 0 ? number : null, meanings, noticed);
            });
            if (mine != searching)
                return;
            Hits = found.Select(h => new HitItem(h.Document, h.Document.Variant.Length > 0 ? $"{h.Document.Title} · {h.Document.Variant}" : h.Document.Title,
                string.Join(" · ", new[] { Labels.Number(h.Document.Number), Labels.Kind(h.Document.Kind), h.Document.Source switch { DocumentSource.Tis => "TIS", DocumentSource.Book => "PDF", _ => "" }, h.Match == MatchKind.Text ? Loc.T("Search.InText") : "" }.Where(t => t.Length > 0)))).ToList();
            SymptomHits = noticed;
            Meaning = meanings.Any(m => m.Parts.Count > 0) ? Loc.T("Search.Meaning", string.Join(" + ", meanings.SelectMany(m => m.Parts.Count > 0 ? m.Parts.Select(p => string.Join('/', p.Take(3))) : [m.Own!]))) : "";
            Vin = number;
        }
        catch (Exception ex)
        {
            // Without the text: it can be a chassis number
            Log.Error("The search failed", ex);
            if (mine == searching)
                (Hits, SymptomHits, Meaning) = ([], [], "");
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
        var (vehicle, others, opened, carText) = (Vehicle, Main.ShowOthers, chosen.ToList(), CarText);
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
        symptoms = library?.Symptoms ?? [];
        symptomDocuments = null;
        (car, own) = (null, null);
        openedKeys.Clear();
        IsEditingCar = false;
        expanded.Clear();
        // What is noticed comes first in the tree, and is what most look for
        if (symptoms.Count > 0)
            expanded.Add(SymptomTree.PathOf(symptoms[0]));
        expanded.UnionWith(OwnTree.Paths);
        IsByGroup = true;
        OnPropertyChanged(nameof(HasSymptoms));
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
        ToldCar();
        Sheet.Show(library, CarKey, Vehicle, CarText);
        OnPropertyChanged(nameof(HitsText));
        _ = FillAsync();
        _ = SearchAsync();
        Main.Refresh();
        Side.Refresh();
    }
}
