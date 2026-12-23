using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Documents;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesRepair.Controls;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>One of the documents that a link can lead to.</summary>
public sealed record TargetItem(Document Document, string Name);

/// <summary>The torques, data or tools of a job, to open them without looking for the step.</summary>
public sealed record LinkGroup(string Title, IReadOnlyList<LinkItem> Links);

/// <param name="IsMine">A special tool that the reader has.</param>
public sealed record LinkItem(string Text, string ToolTip, IReadOnlyList<Document> Targets, bool IsMine = false);

/// <summary>A document on the screen: the job in the middle, or what it refers to on the right.</summary>
public sealed class PaneViewModel : ObservableObject
{
    readonly Stack<FollowedLink> history = new();
    readonly Func<VehicleFilter> vehicle;
    readonly Action<FollowedLink> follow;
    readonly OwnNotes notes;
    readonly Func<OwnCar?> own;
    RepairLibrary? library;
    FollowedLink? open;
    FlowDocument? page;
    ImageSource? enlarged;
    string? note;
    IReadOnlyList<TargetItem> targets = [];
    IReadOnlyList<LinkGroup> links = [];

    /// <summary>What <see cref="Links"/> was made from.</summary>
    (IReadOnlyList<Text> Found, ILookup<string, Document> Targets)? linked;
    IReadOnlyDictionary<object, string> points = new Dictionary<object, string>();
    bool showOthers, isFilling, isWriting;
    int loading;

    /// <param name="follow">What to do with a link of the page.</param>
    /// <param name="own">Null, or gives null: the ticks and notes are for every car of the type.</param>
    public PaneViewModel(Func<VehicleFilter> vehicle, Action<FollowedLink> follow, OwnNotes notes, Func<OwnCar?>? own = null)
    {
        this.own = own ?? (() => null);
        this.vehicle = vehicle;
        this.follow = follow;
        this.notes = notes;
        notes.Changed += () =>
        {
            ToldOwn();
            // Only a tool that was marked makes a difference there
            if (linked != null && links.SelectMany(g => g.Links).Any(l => l.IsMine != IsMine(l.Targets)))
                Links = GroupsOf(linked.Value.Found, linked.Value.Targets);
        };
        WriteCommand = new RelayCommand(() =>
        {
            isWriting = !isWriting || (IsForOwnCar ? CarText : OwnText).Length > 0;
            ToldOwn();
            if (isWriting)
                Writing?.Invoke();
        });
        RestartCommand = new RelayCommand(() =>
        {
            if (Document is not { } document)
                return;
            notes.Restart(document.Key, Car);
            Refresh();
        });
        BackCommand = new RelayCommand(Back, () => history.Count > 0);
        CloseCommand = new RelayCommand(Close);
        CloseEnlargedCommand = new RelayCommand(() => Enlarged = null);
        FollowCommand = new RelayCommand(p => { if (p is LinkItem link) PageBuilder.Follow(link.Targets, link.Text, follow); });
    }

    /// <summary>A page was built; the row is the one the reader was sent to.</summary>
    public event Action<TableRow?>? Shown;

    /// <summary>The reader wants to write a note.</summary>
    public event Action? Writing;

    public RelayCommand BackCommand { get; }

    public RelayCommand CloseCommand { get; }

    public RelayCommand CloseEnlargedCommand { get; }

    public RelayCommand FollowCommand { get; }

    public RelayCommand WriteCommand { get; }

    public RelayCommand RestartCommand { get; }

    public Document? Document => open?.Target;

    // ---- What the reader added -----------------------------------------------------------------------------------

    /// <summary>The ticks are for one car: the same job can be under way on another.</summary>
    string Car => own()?.Id ?? vehicle().Chassis.FirstOrDefault() ?? "";

    public bool IsStarred
    {
        get => Document is { } document && notes[document.Key].IsStarred;
        set
        {
            if (Document is { } document && value != IsStarred)
                notes.Star(document.Key, value);
        }
    }

    public string OwnText
    {
        get => Document is { } document ? notes[document.Key].Text : "";
        set
        {
            if (Document is not { } document || value == OwnText)
                return;
            // The box stays while it is written in, even when all of it is deleted
            isWriting = true;
            notes.Write(document.Key, value);
        }
    }

    /// <summary>The note for the own car alone; <see cref="OwnText"/> is there for all.</summary>
    public string CarText
    {
        get => IsForOwnCar && Document is { } document ? notes.TextFor(document.Key, Car) : "";
        set
        {
            if (Document is not { } document || !IsForOwnCar || value == CarText)
                return;
            isWriting = true;
            notes.Write(document.Key, Car, value);
        }
    }

    public bool IsForOwnCar => own() != null;

    /// <summary>There is a note, or one is about to be written. With an own car, new ones are for it.</summary>
    public bool HasOwnText => IsOpen && (isWriting && !IsForOwnCar || OwnText.Length > 0);

    public bool HasCarText => IsOpen && IsForOwnCar && (isWriting || CarText.Length > 0);

    public string CarTextTitle => own() is { } mine ? Loc.T("Own.ForCar", mine.Name) : "";

    /// <summary>The page is about a special tool.</summary>
    public bool IsTool => Document?.Kind == DocumentKind.SpecialTool;

    /// <summary>The reader has this tool.</summary>
    public bool HasTool
    {
        get => Document is { } document && notes.Tools.Contains(document.Key);
        set
        {
            if (Document is { } document && value != HasTool)
                notes.Have(document.Key, value);
        }
    }

    bool IsMine(IReadOnlyList<Document> tools) => tools.All(t => t.Kind == DocumentKind.SpecialTool && notes.Tools.Contains(t.Key));

    int Done => Document is { } document && notes.Job(document.Key, Car) is { } job ? points.Values.Count(job.Done.Contains) : 0;

    /// <summary><see cref="IsTicking"/> was turned here; it is one setting for all pages that are open.</summary>
    public event Action? TickingChanged;

    /// <summary>The page has steps or lines that could be ticked off.</summary>
    public bool HasPoints => points.Count > 0;

    /// <summary>Off: the page is as BMW made it, and as it is printed. The ticks are kept.</summary>
    public bool IsTicking
    {
        get => AppSettings.Current.HasTicks;
        set
        {
            if (value == IsTicking)
                return;
            AppSettings.Current.HasTicks = value;
            AppSettings.Save();
            ToldOwn();
            Refresh();
            TickingChanged?.Invoke();
        }
    }

    public bool IsStarted => IsTicking && Done > 0;

    public string DoneText => Done == points.Count ? Loc.T("Points.All", points.Count) : Loc.T("Points.Done", Done, points.Count);

    void ToldOwn()
    {
        foreach (string name in new[] { nameof(IsStarred), nameof(OwnText), nameof(HasOwnText), nameof(CarText), nameof(HasCarText), nameof(CarTextTitle), nameof(IsForOwnCar), nameof(IsTool), nameof(HasTool), nameof(HasPoints), nameof(IsTicking), nameof(IsStarted), nameof(DoneText) })
            OnPropertyChanged(name);
    }

    PointMarks? MarksOf(Document document, string car)
    {
        if (!IsTicking)
            return null;
        var done = notes.Job(document.Key, car)?.Done ?? [];
        return new PointMarks(points, done.Contains, (ticked, isDone) => notes.Tick(document.Key, car, ticked, isDone, points.Count));
    }

    // ---- The page ------------------------------------------------------------------------------------------------

    public FollowedLink? Current => open;

    public bool IsOpen => open != null;

    public bool IsEmpty => open == null;

    public string Title => open == null ? "" : PageBuilder.Describe(open.Target with { Number = Labels.Number(open.Target.Number) });

    public string Info => open == null ? "" : string.Join("  ·  ", new[]
    {
        Labels.Kind(open.Target.Kind), open.Target.Key, open.Target.Source switch { DocumentSource.Tis => Loc.T("Pane.Old"), DocumentSource.Book => Loc.T("Pane.Book"), _ => open.Target.Date },
    }.Where(t => t.Length > 0));

    public FlowDocument? Page
    {
        get => page;
        private set => SetProperty(ref page, value);
    }

    /// <summary>Tells something that went wrong with the page.</summary>
    public void Tell(string text) => Note = text;

    /// <summary>What the reader has to know about the row that a link named; null: nothing.</summary>
    public string? Note
    {
        get => note;
        private set
        {
            if (SetProperty(ref note, value))
                OnPropertyChanged(nameof(HasNote));
        }
    }

    public bool HasNote => note != null;

    /// <summary>All that the link could mean, to change between them; the app does not know which body the car has.</summary>
    public IReadOnlyList<TargetItem> Targets
    {
        get => targets;
        private set
        {
            if (SetProperty(ref targets, value))
                OnPropertyChanged(nameof(HasTargets));
        }
    }

    public bool HasTargets => targets.Count > 1;

    public TargetItem? Target
    {
        // A box that is told its choice while its list changes stays empty
        get => isFilling ? null : targets.FirstOrDefault(t => t.Document.Id == open?.Target.Id);
        set
        {
            if (value != null && open != null && value.Document.Id != open.Target.Id)
                Go(open with { Target = value.Document });
        }
    }

    public IReadOnlyList<LinkGroup> Links
    {
        get => links;
        private set
        {
            if (SetProperty(ref links, value))
                OnPropertyChanged(nameof(HasLinks));
        }
    }

    public bool HasLinks => links.Count > 0;

    /// <summary>Parts for other cars are shown too, in grey.</summary>
    public bool ShowOthers
    {
        get => showOthers;
        set
        {
            if (SetProperty(ref showOthers, value))
                Refresh();
        }
    }

    public ImageSource? Enlarged
    {
        get => enlarged;
        set
        {
            if (SetProperty(ref enlarged, value))
                OnPropertyChanged(nameof(IsEnlarged));
        }
    }

    public bool IsEnlarged => enlarged != null;

    public void Reset(RepairLibrary? library)
    {
        this.library = library;
        Close();
    }

    public void Open(FollowedLink link)
    {
        if (open != null && open.Target == link.Target && open.Text == link.Text)
            return;
        if (open != null)
            history.Push(open);
        Go(link);
    }

    public void Open(Document document) => Open(new FollowedLink(document, "", [document]));

    public void Close()
    {
        history.Clear();
        loading++;
        open = null;
        Page = null;
        Enlarged = null;
        Note = null;
        linked = null;
        Links = [];
        Targets = [];
        points = new Dictionary<object, string>();
        isWriting = false;
        Told();
    }

    void Back()
    {
        if (history.TryPop(out var previous))
            Go(previous);
    }

    void Go(FollowedLink link)
    {
        if (link.Target != open?.Target)
            isWriting = false;
        open = link;
        Enlarged = null;
        points = new Dictionary<object, string>();
        isFilling = true;
        Targets = PageBuilder.Names(link.Choices).Select(n => new TargetItem(n.Document, n.Name)).ToList();
        isFilling = false;
        Told();
        Refresh();
    }

    void Told()
    {
        foreach (string name in new[] { nameof(Document), nameof(IsOpen), nameof(IsEmpty), nameof(Title), nameof(Info), nameof(Target) })
            OnPropertyChanged(name);
        ToldOwn();
    }

    /// <summary>After a change of the car or the language.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Info));
        _ = ShowAsync();
    }

    /// <summary>Reads the open document on another thread and shows it, unless another one was opened meanwhile.</summary>
    async Task ShowAsync()
    {
        if (library is not { } source || open is not { } link)
            return;
        int mine = ++loading;
        var (car, others) = (vehicle(), showOthers);
        try
        {
            var (loaded, found, ticks) = await Task.Run(() =>
            {
                var loaded = LoadedPage.Read(source, link.Target, car, others);
                return (loaded, PageLinks.Of(loaded.Page), JobPoints.Of(loaded.Page, link.Target.Kind));
            });
            if (mine != loading)
                return;
            var torque = loaded.TorqueFor(link.Target, link.Text, car);
            Note = torque?.Note;
            points = ticks;
            ToldOwn();
            var builder = new PageBuilder(loaded.Context(follow, p => Enlarged = p, Play, () => ShowOthers = true, torque == null ? null : torque.Names) with { Points = MarksOf(link.Target, Car) });
            Page = builder.Build(loaded.Page);
            linked = link.Target.Kind == DocumentKind.Repair ? (found, loaded.Links) : null;
            Links = linked == null ? [] : GroupsOf(found, loaded.Links);
            Shown?.Invoke(builder.FirstWanted);
        }
        catch (Exception ex)
        {
            // Nobody waits for this task: whatever happens must be seen here, or the reader would look at an empty page
            Log.Error($"{link.Target.Key} cannot be shown", ex);
            if (mine == loading)
                Page = new FlowDocument(new System.Windows.Documents.Paragraph(new Run(Loc.T("Error.Page", ex.Message))));
        }
    }

    List<LinkGroup> GroupsOf(IReadOnlyList<Text> found, ILookup<string, Document> targets)
    {
        var groups = new List<LinkGroup>();
        var all = found.Select(t => (Text: t.Value.Trim(), Targets: (IReadOnlyList<Document>)targets[t.Link!].ToList())).Where(l => l.Text.Length > 0 && l.Targets.Count > 0).ToList();
        foreach (var kind in new[] { DocumentKind.Repair, DocumentKind.SpecialTool, DocumentKind.Torque, DocumentKind.TechnicalData, DocumentKind.OperatingFluid })
        {
            var links = all.Where(l => l.Targets[0].Kind == kind)
                .DistinctBy(l => (l.Text.Replace('\u00A0', ' '), string.Join(' ', l.Targets.Select(t => t.Id))))
                .Select(l => new LinkItem(kind == DocumentKind.SpecialTool && l.Targets.Count == 1 ? $"{l.Text} {l.Targets[0].Title}" : l.Text,
                    string.Join('\n', PageBuilder.Names(l.Targets).Select(n => n.Name)), l.Targets, IsMine(l.Targets))).ToList();
            if (links.Count > 0)
                groups.Add(new LinkGroup(Loc.T($"Links.{kind}"), links));
        }
        return groups;
    }

    /// <summary>Hands the film to the player of Windows.</summary>
    void Play(string link)
    {
        if (library == null || open == null || library.Pictures(open.Target.Id).FirstOrDefault(p => p.Film.Length > 0 && p.Link.Equals(link, StringComparison.OrdinalIgnoreCase)) is not { } film)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(Films.Unpack(film, library.ReadPicture(film.Id))) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Film {film.Id} cannot be played", ex);
            Note = ex.Message;
        }
    }
}
