using System.Windows.Controls;
using System.Windows.Documents;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using ESeriesRepair.Views;

namespace ESeriesRepair.ViewModels;

/// <param name="Progress">"2/4", or "" when nothing is ticked yet.</param>
public sealed record SheetJobItem(Document Document, string Number, string Title, string Progress)
{
    public override string ToString() => $"{Number} {Title}".Trim();
}

/// <summary>A value with several variants, and the one for the car.</summary>
public sealed class SheetChoiceItem(SheetChoice choice, Action<SheetChoice, Document> take)
{
    public string Text => choice.Text;

    public IReadOnlyList<TargetItem> Variants { get; } = PageBuilder.Names(choice.Variants).Select(n => new TargetItem(n.Document, n.Name)).ToList();

    public TargetItem? Taken
    {
        get => Variants.FirstOrDefault(v => v.Document == choice.Target);
        set
        {
            if (value != null && value.Document != choice.Target)
                take(choice, value.Document);
        }
    }
}

/// <summary>The jobs to be done together on the chosen car, with the tools and values of all.</summary>
public sealed class WorksheetViewModel : ObservableObject
{
    readonly OwnNotes notes;
    readonly Dictionary<string, CheckBox> toolBoxes = [];
    RepairLibrary? library;
    VehicleFilter vehicle = new();
    string car = "", carText = "";
    SheetContents? contents;

    /// <summary>What the page was built from; the rest of the notes does not matter to it.</summary>
    Worksheet? shown;
    IReadOnlyList<SheetJobItem> jobs = [];
    IReadOnlyList<SheetChoiceItem> choices = [];
    FlowDocument? page;
    string message = "";
    int loading;

    public WorksheetViewModel(OwnNotes notes)
    {
        this.notes = notes;
        notes.Changed += OnChanged;
        OpenCommand = new RelayCommand(p => { if (p is SheetJobItem job) Opened?.Invoke(job.Document); });
        RemoveCommand = new RelayCommand(p => { if (p is SheetJobItem job) Toggle(job.Document, []); });
        UpCommand = new RelayCommand(p => { if (p is SheetJobItem job) MoveUp(job.Document.Key); });
        ClearCommand = new RelayCommand(() =>
        {
            if (Confirm(Loc.T("Sheet.Clear.Ask")))
                notes.Edit(car, s => new Worksheet(car, [], [], default));
        }, () => !Sheet.IsEmpty);
        PrintCommand = new RelayCommand(() => Print(withPages: false), () => IsReady);
        PrintAllCommand = new RelayCommand(() => Print(withPages: true), () => IsReady);
    }

    /// <summary>A job or a value of the sheet is to be read.</summary>
    public event Action<Document>? Opened;

    /// <summary>Asks before something is lost.</summary>
    internal Func<string, bool> Confirm { get; set; } = Ask.Confirm;

    public RelayCommand OpenCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand UpCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand PrintCommand { get; }

    public RelayCommand PrintAllCommand { get; }

    Worksheet Sheet => notes.Sheet(car);

    OwnCar? Own => notes.Car(car);

    /// <summary>The page belongs to the jobs of the sheet as it is now.</summary>
    bool IsReady => contents is { Jobs.Count: > 0 } && shown != null && IsSame(shown, Sheet);

    public string CarText => carText;

    public string Plate
    {
        get => Own?.Plate ?? Sheet.Plate;
        set
        {
            if (value == Plate)
                return;
            // The plate of a car of one's own stays with it for the next sheet
            if (Own is { } own)
                notes.Save(own with { Plate = value });
            else
                notes.Edit(car, s => s with { Plate = value });
        }
    }

    public string Mileage { get => Sheet.Mileage; set => Edit(value, Sheet.Mileage, s => s with { Mileage = value }); }

    public string Date { get => Sheet.Date; set => Edit(value, Sheet.Date, s => s with { Date = value }); }

    public string Text { get => Sheet.Text; set => Edit(value, Sheet.Text, s => s with { Text = value }); }

    void Edit(string value, string before, Func<Worksheet, Worksheet> change)
    {
        if (value != before)
            notes.Edit(car, change);
    }

    public IReadOnlyList<SheetJobItem> Jobs { get => jobs; private set => SetProperty(ref jobs, value); }

    public bool HasJobs => Sheet.Jobs.Count > 0;

    public bool HasNoJobs => !HasJobs;

    public IReadOnlyList<SheetChoiceItem> Choices
    {
        get => choices;
        private set
        {
            if (SetProperty(ref choices, value))
                OnPropertyChanged(nameof(HasChoices));
        }
    }

    public bool HasChoices => choices.Count > 0;

    public FlowDocument? Page { get => page; private set => SetProperty(ref page, value); }

    /// <summary>What went wrong, or is not complete; "" for nothing.</summary>
    public string Message
    {
        get => message;
        private set
        {
            if (SetProperty(ref message, value))
                OnPropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => message.Length > 0;

    /// <summary>"Tools: 7, of which 2 are missing"; who never marked a tool only reads how many there are.</summary>
    public string ToolText => contents is not { Tools.Count: > 0 } all ? "" : all.Tools.Count(t => !notes.Tools.Contains(t.Document.Key)) is var missing && missing == all.Tools.Count
        ? Loc.T("Tools.Count", missing) : missing == 0 ? Loc.T("Tools.All", all.Tools.Count) : Loc.T("Tools.Some", all.Tools.Count, missing);

    public static bool CanHave(Document? document) => document?.Kind is DocumentKind.Repair or DocumentKind.Inspection;

    public bool Has(Document? document) => document != null && Sheet.Jobs.Contains(document.Key);

    /// <summary>Puts a job on the sheet, or takes it off.</summary>
    /// <param name="chosen">The variants that the reader opened beside the job.</param>
    public void Toggle(Document document, IReadOnlyList<string> chosen) => notes.Edit(car, s => s.Jobs.Contains(document.Key)
        ? s with { Jobs = s.Jobs.Where(j => j != document.Key).ToList() }
        : s with { Jobs = [.. s.Jobs, document.Key], Chosen = [.. s.Chosen.Except(chosen), .. chosen], Date = s.Jobs.Count == 0 && s.Date.Length == 0 ? DateTime.Today.ToString("d", Loc.Instance.Culture) : s.Date });

    void MoveUp(string key) => notes.Edit(car, s =>
    {
        var order = s.Jobs.ToList();
        int at = order.IndexOf(key);
        if (at > 0)
            (order[at - 1], order[at]) = (order[at], order[at - 1]);
        return s with { Jobs = order };
    });

    void Take(SheetChoice choice, Document variant) => notes.Edit(car, s => s with { Chosen = [.. s.Chosen.Except(choice.Variants.Select(v => v.Key)), variant.Key] });

    /// <summary>For the car that was chosen, or changed.</summary>
    /// <param name="car">As in <see cref="Worksheet.Car"/>.</param>
    public void Show(RepairLibrary? library, string car, VehicleFilter vehicle, string carText)
    {
        (this.library, this.car, this.vehicle, this.carText) = (library, car, vehicle, carText);
        contents = null;
        Refresh();
    }

    /// <summary>After a change of the car or the language.</summary>
    public void Refresh()
    {
        Told();
        _ = ReadAsync();
    }

    void Told()
    {
        foreach (string name in new[] { nameof(CarText), nameof(Plate), nameof(Mileage), nameof(Date), nameof(Text), nameof(HasJobs), nameof(HasNoJobs), nameof(ToolText) })
            OnPropertyChanged(name);
        Jobs = library is not { } source ? [] : Sheet.Jobs.Select(source.Find).OfType<Document>().Select(d => new SheetJobItem(d, Labels.Number(d.Number), d.Title,
            notes.Job(d.Key, car) is { } job ? $"{job.Done.Count}/{job.Total}" : "")).ToList();
    }

    static bool IsSame(Worksheet one, Worksheet other) => one.Car == other.Car && one.Jobs.SequenceEqual(other.Jobs) && one.Chosen.SequenceEqual(other.Chosen);

    void OnChanged()
    {
        Told();
        foreach (var (key, box) in toolBoxes)
            box.IsChecked = notes.Tools.Contains(key);
        if (shown == null || !IsSame(shown, Sheet))
            _ = ReadAsync();
    }

    async Task ReadAsync()
    {
        int mine = ++loading;
        var sheet = shown = Sheet;
        if (library is not { } source || sheet.Jobs.Count == 0)
        {
            contents = null;
            toolBoxes.Clear();
            (Page, Choices, Message) = (null, [], "");
            OnPropertyChanged(nameof(ToolText));
            return;
        }
        var filter = vehicle;
        try
        {
            var read = await Task.Run(() => SheetContents.Read(source, sheet, filter));
            if (mine != loading)
                return;
            contents = read;
            toolBoxes.Clear();
            Page = SheetPage.ForScreen(read, notes.Tools, d => Opened?.Invoke(d), notes.Have, toolBoxes);
            Choices = read.Choices.Select(c => new SheetChoiceItem(c, Take)).ToList();
            Message = read.Missing > 0 ? Loc.T("Sheet.Missing", read.Missing) : "";
            OnPropertyChanged(nameof(ToolText));
        }
        catch (Exception ex)
        {
            // Nobody waits for this task: whatever happens must be seen here
            Log.Error("The worksheet cannot be shown", ex);
            if (mine != loading)
                return;
            contents = null;
            (Page, Choices, Message) = (null, [], Loc.T("Error.Page", ex.Message));
        }
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>What goes to the printer; null: there is nothing yet.</summary>
    internal PrintedSheet? ForPrint(bool withPages) => IsReady ? new PrintedSheet(carText, Plate, Sheet, contents!, notes.Tools.ToHashSet(), withPages) : null;

    void Print(bool withPages)
    {
        try
        {
            if (ForPrint(withPages) is { } sheet)
                PrintWindow.Show(sheet);
        }
        catch (Exception ex)
        {
            Log.Error("Printing failed", ex);
            Message = Loc.T("Print.Failed", ex.Message);
        }
    }
}
