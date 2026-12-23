using System.Text.Json;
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
/// <param name="Car">"E46"; empty: no car was chosen.</param>
/// <param name="Done">From <see cref="Core.Pages.JobPoints"/>.</param>
/// <param name="Total">How many points the page had.</param>
public sealed record StartedJob(string Key, string Car, IReadOnlyList<string> Done, int Total, DateTime Changed)
{
    [JsonIgnore]
    public bool IsFinished => Done.Count >= Total;
}

/// <summary>
/// Bookmarks, notes and ticked steps. They are the reader's own work, so they are not in the library, which can be replaced: they
/// have a file of their own. No text of BMW is in it, only the keys of the documents.
/// </summary>
/// <param name="path">Null: nothing is saved, for tests and tools.</param>
public sealed class OwnNotes(string? path = null)
{
    sealed record Contents(Dictionary<string, OwnNote> Notes, List<StartedJob> Jobs);

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string Extension = ".json";

    public static string FilePath { get; } = Path.Combine(AppInfo.DataFolder, "notes.json");

    /// <summary>Those of the user, once the app has started.</summary>
    public static OwnNotes Current { get; set; } = new();

    Contents contents = new([], []);

    /// <summary>The file as we know it; another window of the app may have written to it since.</summary>
    DateTime? known;

    public event Action? Changed;

    /// <summary>The change could not be saved.</summary>
    public event Action<string>? Failed;

    public IReadOnlyDictionary<string, OwnNote> Notes => contents.Notes;

    public IReadOnlyList<StartedJob> Jobs => contents.Jobs;

    public bool IsEmpty => contents.Notes.Count == 0 && contents.Jobs.Count == 0;

    public OwnNote this[string key] => contents.Notes.GetValueOrDefault(key) ?? new OwnNote();

    public StartedJob? Job(string key, string car) => contents.Jobs.FirstOrDefault(j => j.Key == key && j.Car == car);

    public void Load()
    {
        try
        {
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is read again before the first change, so nothing is overwritten
            Log.Error("The notes cannot be read", ex);
        }
    }

    public void Star(string key, bool isStarred) => Set(key, n => n with { IsStarred = isStarred });

    public void Write(string key, string text) => Set(key, n => n with { Text = text });

    void Set(string key, Func<OwnNote, OwnNote> change) => Change(() =>
    {
        var note = change(this[key]);
        if (note.IsEmpty)
            contents.Notes.Remove(key);
        else
            contents.Notes[key] = note;
    });

    /// <summary>Ticks steps off, or takes the ticks back.</summary>
    public void Tick(string key, string car, IReadOnlyList<string> points, bool isDone, int total) => Change(() =>
    {
        var done = (Job(key, car)?.Done ?? []).Except(points).ToList();
        if (isDone)
            done.AddRange(points);
        Put(new StartedJob(key, car, done, total, DateTime.UtcNow));
    });

    /// <summary>The job is done again from its first step.</summary>
    public void Restart(string key, string car) => Change(() => Put(new StartedJob(key, car, [], 0, DateTime.UtcNow)));

    void Put(StartedJob job)
    {
        contents.Jobs.RemoveAll(j => j.Key == job.Key && j.Car == job.Car);
        if (job.Done.Count > 0)
            contents.Jobs.Insert(0, job);
    }

    /// <summary>Everything, for another PC.</summary>
    public void Export(string target) => WriteFile(target, contents);

    /// <summary>
    /// Adds what another PC has. Nothing of here is lost: where both have a note, both stay; of a job, the later state counts.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no file of notes.</exception>
    public void Import(string source)
    {
        var other = ReadFile(source);
        Change(() =>
        {
            foreach (var (key, note) in other.Notes)
            {
                var mine = this[key];
                contents.Notes[key] = new OwnNote
                {
                    IsStarred = mine.IsStarred || note.IsStarred,
                    Text = mine.Text.Contains(note.Text, StringComparison.Ordinal) ? mine.Text : note.Text.Contains(mine.Text, StringComparison.Ordinal) ? note.Text : $"{mine.Text}\n\n{note.Text}",
                };
            }
            foreach (var job in Enumerable.Reverse(other.Jobs))
            {
                if (Job(job.Key, job.Car) is not { } mine || mine.Changed < job.Changed)
                    Put(job);
            }
        });
    }

    void Change(Action change)
    {
        try
        {
            Refresh();
            change();
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("The notes cannot be saved", ex);
            Failed?.Invoke(ex.Message);
        }
        Changed?.Invoke();
    }

    void Refresh()
    {
        if (path == null || !File.Exists(path) || File.GetLastWriteTimeUtc(path) is var written && written == known)
            return;
        try
        {
            contents = ReadFile(path);
        }
        catch (InvalidDataException ex)
        {
            // It is somebody's work: put aside, not overwritten
            string aside = Path.ChangeExtension(path, $".damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(path, aside);
            Log.Error($"The notes are damaged, they are now in {aside}", ex);
            return;
        }
        known = written;
    }

    void Save()
    {
        if (path == null)
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteFile(path, contents);
        known = File.GetLastWriteTimeUtc(path);
    }

    /// <summary>First beside it: a power cut must not leave half a file.</summary>
    static void WriteFile(string target, Contents contents)
    {
        string half = target + ".new";
        File.WriteAllText(half, JsonSerializer.Serialize(contents, JsonOptions));
        File.Move(half, target, overwrite: true);
    }

    static Contents ReadFile(string source)
    {
        try
        {
            var read = JsonSerializer.Deserialize<Contents>(File.ReadAllText(source), JsonOptions);
            // Any other JSON file would leave them out
            if (read?.Notes == null || read.Jobs == null || read.Notes.Values.Any(n => n?.Text == null) || read.Jobs.Any(j => j?.Key == null || j.Car == null || j.Done == null))
                throw new InvalidDataException("No notes of ESeries Repair");
            return read;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("No notes of ESeries Repair", ex);
        }
    }
}
