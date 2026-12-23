using System.Windows;
using BimmerDock.Ista;
using ESeriesRepair.Core.Books;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Tis;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace ESeriesRepair.ViewModels;

/// <summary>The library: what is in it, reading in, and taking it to another PC.</summary>
public sealed partial class MainViewModel
{
    RepairLibrary? library;
    string libraryPath = AppInfo.LibraryPath;
    string? message;
    bool isError;
    double fraction;
    string busyKey = "Library.Importing";
    CancellationTokenSource? work;

    /// <summary>Tests must not touch the library of the user.</summary>
    internal string HomePath { get; init; } = AppInfo.LibraryPath;

    public AsyncRelayCommand ImportCommand { get; }

    public AsyncRelayCommand AddTisCommand { get; }

    public AsyncRelayCommand AddBooksCommand { get; }

    public AsyncRelayCommand LoadCommand { get; }

    public AsyncRelayCommand SaveCommand { get; }

    public AsyncRelayCommand CheckCommand { get; }

    public AsyncRelayCommand MoveHomeCommand { get; }

    public RelayCommand CancelCommand { get; }

    public bool HasLibrary => library != null;

    public bool HasNoLibrary => library == null;

    public string LibraryPath => libraryPath;

    /// <summary>It was opened from somewhere else, where it can get lost.</summary>
    public bool IsElsewhere => library != null && !LibraryFile.IsSame(libraryPath, HomePath);

    /// <summary>ISTA, the TIS and the books, whether they are there or not.</summary>
    public IReadOnlyList<SourceRow> Sources { get; private set; } = [];

    /// <summary>How the last action ended; null: nothing to say.</summary>
    public string? Message
    {
        get => message;
        private set => SetProperty(ref message, value);
    }

    public bool IsError
    {
        get => isError;
        private set => SetProperty(ref isError, value);
    }

    /// <summary>Something is being read in, copied or checked.</summary>
    public bool IsBusy => work != null;

    public double Fraction => fraction;

    public string BusyText => Loc.T(busyKey, fraction);

    void Tell(string text, bool error)
    {
        IsError = error;
        Message = text;
    }

    /// <summary>Opens a library if there is one; otherwise the app offers to make it.</summary>
    public void Open(string path)
    {
        libraryPath = path;
        library = null;
        Message = null;
        if (File.Exists(path))
        {
            try
            {
                library = RepairLibrary.Open(path);
                Log.Info($"Library opened: {Describe(library.Sources)}");
            }
            catch (Exception ex) when (IsFileProblem(ex))
            {
                library = null;
                Log.Error($"Library {path} cannot be opened", ex);
                Tell(ex is LibraryFormatException ? Reason(ex) : Loc.T("Library.Error.Open", Reason(ex)), error: true);
            }
        }
        Workspace.Reset(library);
        Cars.Reset(library);
        Section = Section.Cars;
        foreach (string name in new[] { nameof(HasLibrary), nameof(HasNoLibrary), nameof(LibraryPath), nameof(IsElsewhere) })
            OnPropertyChanged(name);
        _ = ListSourcesAsync();
    }

    /// <summary>"ISTA 4.59.40 (05/2026), TIS 3.0 (12/2007)"</summary>
    static string Describe(IEnumerable<LibrarySource> sources) => string.Join(", ", sources.Select(s => s.Date.Length > 0 ? $"{s.Name} {s.Version} ({s.Date})" : $"{s.Name} {s.Version}"));

    internal async Task ListSourcesAsync()
    {
        var source = library;
        IReadOnlyList<SourceContents> contents = [];
        try
        {
            if (source != null)
                contents = await Task.Run(source.Contents);
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Log.Error("The contents of the library cannot be listed", ex);
        }
        if (source != library)
            return;
        var rows = contents.Select(c => SourceRow.Of(c, AddTisCommand)).ToList();
        if (contents.Count > 0)
        {
            if (contents.All(c => c.Source != DocumentSource.Tis))
                rows.Insert(1, new SourceRow(Loc.T("Source.Tis"), SourceState.None, Loc.T("Library.AddTis.Text"), [], Loc.T("Library.AddTis"), AddTisCommand));
            if (contents.All(c => c.Source != DocumentSource.Book))
                rows.Add(new SourceRow(Loc.T("Source.Book"), SourceState.None, Loc.T("Library.AddBooks.Text"), [], Loc.T("Library.AddBooks"), AddBooksCommand));
        }
        Sources = rows;
        OnPropertyChanged(nameof(Sources));
    }

    void Remember(string path)
    {
        AppSettings.Current.LibraryPath = LibraryFile.IsSame(path, HomePath) ? null : path;
        AppSettings.Save();
    }

    static bool IsFileProblem(Exception ex) => ex is LibraryFormatException or LibraryDamagedException or SqliteException or IOException or UnauthorizedAccessException;

    static string Reason(Exception ex) => ex switch
    {
        LibraryFormatException format => Loc.T(format.IsNewer ? "Library.Error.Newer" : "Library.Error.Format"),
        LibraryDamagedException => Loc.T("Library.Error.Damaged"),
        _ => ex.Message,
    };

    // ---- Reading in ----------------------------------------------------------------------------------------------

    async Task ImportAsync()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            await ImportAsync(dialog.FolderName, HomePath);
    }

    public Task ImportAsync(string folder, string target) => WriteAsync(target, "Library.NoIsta", (progress, cancel) =>
    {
        if (IstaSource.Best(IstaSource.Find(folder, 4)).FirstOrDefault() is not { } ista)
            return false;
        // The drive it is on may not be there today
        var tis = AppSettings.Current.TisFolder is { } known ? TisDisc.Find(known, 0) : null;
        var books = AppSettings.Current.BookFolder is { } folderOfBooks && BookReader.IsPossible ? BookFolder.Find(folderOfBooks) : null;
        LibraryBuilder.Build(target, ista, progress, cancel, tis, books == null ? null : (books, new BookReader()));
        return true;
    });

    async Task AddTisAsync()
    {
        // Only the symptoms are missing: the folder is known already, if the drive is there today
        if (library is { HasTis: true } && AppSettings.Current.TisFolder is { } known && await Task.Run(() => TisDisc.Find(known, 0)) != null)
        {
            await AddTisAsync(known);
            return;
        }
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            await AddTisAsync(dialog.FolderName);
    }

    public Task AddTisAsync(string folder) => WriteAsync(libraryPath, "Library.NoTis", (progress, cancel) =>
    {
        if (TisDisc.Find(folder) is not { } tis)
            return false;
        LibraryBuilder.AddTis(libraryPath, tis, progress, cancel);
        AppSettings.Current.TisFolder = tis.Folder;
        return true;
    });

    async Task AddBooksAsync()
    {
        if (!BookReader.IsPossible)
        {
            Tell(Loc.T("Library.NoReading"), error: true);
            return;
        }
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            await AddBooksAsync(dialog.FolderName);
    }

    public Task AddBooksAsync(string folder) => WriteAsync(libraryPath, "Library.NoBooks", (progress, cancel) =>
    {
        if (BookFolder.Find(folder) is not { } books)
            return false;
        LibraryBuilder.AddBooks(libraryPath, books, new BookReader(), progress, cancel);
        AppSettings.Current.BookFolder = books.Folder;
        return true;
    });

    /// <param name="missing">What to say when the folder is not the right one.</param>
    /// <param name="write">Works on another thread; false: the folder is not the right one.</param>
    Task WriteAsync(string target, string missing, Func<IProgress<BuildProgress>, CancellationToken, bool> write) => WorkAsync("Library.Importing", "Library.Failed", async (progress, cancel) =>
    {
        var phases = new Progress<BuildProgress>(p => progress.Report(p.Fraction));
        if (await Task.Run(() => write(phases, cancel), cancel))
            Take(target, Loc.T("Library.Imported"));
        else
            Tell(Loc.T(missing), error: true);
    });

    /// <summary>Opens what was put there. The first time that leads to the cars; later the settings stay, with the result.</summary>
    void Take(string path, string done)
    {
        var before = Section;
        bool isFirst = library == null;
        Open(path);
        Remember(path);
        if (library == null || isFirst)
            return;
        Section = before;
        Tell(done, error: false);
    }

    // ---- To and from another PC ----------------------------------------------------------------------------------

    static string FileFilter => $"{Loc.T("Library.Files")} (*{LibraryFile.Extension})|*{LibraryFile.Extension}";

    async Task SaveAsync()
    {
        var dialog = new SaveFileDialog { Title = Loc.T("Library.Save"), Filter = FileFilter, FileName = "ESeriesRepair" + LibraryFile.Extension };
        if (dialog.ShowDialog() == true)
            await SaveAsync(dialog.FileName);
    }

    internal async Task SaveAsync(string target)
    {
        if (LibraryFile.IsSame(target, libraryPath))
            Tell(Loc.T("Library.Load.Same"), error: true);
        else if (await CopyAsync(libraryPath, target))
            Tell(Loc.T("Library.Save.Done", target), error: false);
    }

    async Task LoadAsync()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Library.Load"), Filter = FileFilter };
        if (dialog.ShowDialog() == true)
            await LoadAsync(dialog.FileName);
    }

    /// <summary>Copies a library to the usual place and opens it there. One that is there is only replaced after asking.</summary>
    internal async Task LoadAsync(string source, bool ask = true)
    {
        Message = null;
        bool isOwn = library != null && LibraryFile.IsSame(source, libraryPath);
        if (LibraryFile.IsSame(source, HomePath))
        {
            if (isOwn)
                Tell(Loc.T("Library.Load.Same"), error: true);
            else
                Take(source, Loc.T("Library.Imported"));
            return;
        }
        if (ask && File.Exists(HomePath))
        {
            try
            {
                string there = await Task.Run(() => Nameable(HomePath)), other = await Task.Run(() => Describe(LibraryFile.Inspect(source)));
                if (MessageBox.Show(Loc.T("Library.Load.Replace", there, other), Loc.T("Library.Load"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
            }
            catch (Exception ex) when (IsFileProblem(ex))
            {
                Tell(Loc.T("Library.CopyFailed", Reason(ex)), error: true);
                return;
            }
        }
        if (await CopyAsync(source, HomePath))
            Take(HomePath, isOwn ? Loc.T("Library.Home.Done", source) : Loc.T("Library.Load.Done"));
    }

    /// <summary>A damaged library may be replaced too.</summary>
    static string Nameable(string path)
    {
        try
        {
            return Describe(LibraryFile.Inspect(path));
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            return path;
        }
    }

    async Task<bool> CopyAsync(string source, string target)
    {
        bool done = false;
        await WorkAsync("Library.Copying", "Library.CopyFailed", async (progress, cancel) =>
        {
            long needed = new FileInfo(source).Length;
            // Network folders have no drive to ask
            if (Path.GetPathRoot(Path.GetFullPath(target)) is { } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root) is { IsReady: true } drive && drive.AvailableFreeSpace < needed)
            {
                Tell(Loc.T("Library.NoSpace", drive.Name, needed / 1e9), error: true);
                return;
            }
            await Task.Run(() => LibraryFile.Copy(source, target, progress, cancel), cancel);
            Log.Info($"Library copied from {source} to {target}");
            done = true;
        });
        return done;
    }

    internal Task CheckAsync() => WorkAsync("Library.Checking", "Library.Check.Failed", async (progress, cancel) =>
    {
        var result = await Task.Run(() => LibraryCheck.Run(libraryPath, progress, cancel), cancel);
        Log.Info($"Library checked: {result}");
        Tell(result.Damaged == 0 ? Loc.T("Library.Check.Good", result.Texts, result.Pictures) : Loc.T("Library.Check.Bad", result.Damaged), error: result.Damaged > 0);
    });

    /// <summary>One long action at a time, with its progress and a way to stop it.</summary>
    /// <param name="busy">What to say meanwhile, with the progress.</param>
    /// <param name="failed">What to say when it fails, with the reason.</param>
    async Task WorkAsync(string busy, string failed, Func<IProgress<double>, CancellationToken, Task> act)
    {
        work = new CancellationTokenSource();
        (busyKey, fraction) = (busy, 0);
        Message = null;
        OnWorkChanged();
        try
        {
            // From several threads the reports can overtake each other
            var progress = new Progress<double>(f =>
            {
                fraction = Math.Max(fraction, f);
                OnPropertyChanged(nameof(Fraction));
                OnPropertyChanged(nameof(BusyText));
            });
            await act(progress, work.Token);
        }
        catch (OperationCanceledException)
        {
            Tell(Loc.T("Library.Cancelled"), error: false);
        }
        catch (Exception ex)
        {
            Log.Error($"{busy} failed", ex);
            Tell(Loc.T(failed, Reason(ex)), error: true);
        }
        finally
        {
            work.Dispose();
            work = null;
            OnWorkChanged();
        }
    }

    void OnWorkChanged()
    {
        foreach (string name in new[] { nameof(IsBusy), nameof(Fraction), nameof(BusyText) })
            OnPropertyChanged(name);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }
}
