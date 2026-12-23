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

public sealed record LinkItem(string Text, string ToolTip, IReadOnlyList<Document> Targets);

/// <summary>A document on the screen: the job in the middle, or what it refers to on the right.</summary>
public sealed class PaneViewModel : ObservableObject
{
    readonly Stack<FollowedLink> history = new();
    readonly Func<VehicleFilter> vehicle;
    readonly Action<FollowedLink> follow;
    RepairLibrary? library;
    FollowedLink? open;
    FlowDocument? page;
    ImageSource? enlarged;
    string? note;
    IReadOnlyList<TargetItem> targets = [];
    IReadOnlyList<LinkGroup> links = [];
    bool showOthers, isFilling;
    int loading;

    /// <param name="follow">What to do with a link of the page.</param>
    public PaneViewModel(Func<VehicleFilter> vehicle, Action<FollowedLink> follow)
    {
        this.vehicle = vehicle;
        this.follow = follow;
        BackCommand = new RelayCommand(Back, () => history.Count > 0);
        CloseCommand = new RelayCommand(Close);
        CloseEnlargedCommand = new RelayCommand(() => Enlarged = null);
        FollowCommand = new RelayCommand(p => { if (p is LinkItem link) PageBuilder.Follow(link.Targets, link.Text, follow); });
    }

    /// <summary>A page was built; the row is the one the reader was sent to.</summary>
    public event Action<TableRow?>? Shown;

    public RelayCommand BackCommand { get; }

    public RelayCommand CloseCommand { get; }

    public RelayCommand CloseEnlargedCommand { get; }

    public RelayCommand FollowCommand { get; }

    public Document? Document => open?.Target;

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
        Links = [];
        Targets = [];
        Told();
    }

    void Back()
    {
        if (history.TryPop(out var previous))
            Go(previous);
    }

    void Go(FollowedLink link)
    {
        open = link;
        Enlarged = null;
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
            var (loaded, found) = await Task.Run(() =>
            {
                var loaded = LoadedPage.Read(source, link.Target, car, others);
                return (loaded, PageLinks.Of(loaded.Page));
            });
            if (mine != loading)
                return;
            var torque = loaded.TorqueFor(link.Target, link.Text, car);
            Note = torque?.Note;
            var builder = new PageBuilder(loaded.Context(follow, p => Enlarged = p, Play, () => ShowOthers = true, torque == null ? null : torque.Names));
            Page = builder.Build(loaded.Page);
            Links = link.Target.Kind == DocumentKind.Repair ? GroupsOf(found, loaded.Links) : [];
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

    static List<LinkGroup> GroupsOf(IReadOnlyList<Text> found, ILookup<string, Document> targets)
    {
        var groups = new List<LinkGroup>();
        var all = found.Select(t => (Text: t.Value.Trim(), Targets: (IReadOnlyList<Document>)targets[t.Link!].ToList())).Where(l => l.Text.Length > 0 && l.Targets.Count > 0).ToList();
        foreach (var kind in new[] { DocumentKind.Repair, DocumentKind.SpecialTool, DocumentKind.Torque, DocumentKind.TechnicalData, DocumentKind.OperatingFluid })
        {
            var links = all.Where(l => l.Targets[0].Kind == kind)
                .DistinctBy(l => (l.Text.Replace('\u00A0', ' '), string.Join(' ', l.Targets.Select(t => t.Id))))
                .Select(l => new LinkItem(kind == DocumentKind.SpecialTool && l.Targets.Count == 1 ? $"{l.Text} {l.Targets[0].Title}" : l.Text,
                    string.Join('\n', PageBuilder.Names(l.Targets).Select(n => n.Name)), l.Targets)).ToList();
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
