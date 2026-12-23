using System.Text.Json;
using System.Text.Json.Serialization;

namespace ESeriesRepair.Services;

/// <summary>
/// Bookmarks, notes, ticked steps, own cars, tools and worksheets. They are the reader's own work, so they are not in the library, which can be replaced: they
/// have a file of their own. No text of BMW is in it, only the keys of the documents.
/// </summary>
/// <param name="path">Null: nothing is saved, for tests and tools.</param>
public sealed class OwnNotes(string? path = null)
{
    /// <summary>The lists that are no parameters are missing in the files of version 0.2.</summary>
    sealed record Contents(Dictionary<string, OwnNote> Notes, List<StartedJob> Jobs)
    {
        public List<OwnCar> Cars { get; init; } = [];

        public List<CarNote> CarNotes { get; init; } = [];

        public SortedSet<string> Tools { get; init; } = new(StringComparer.Ordinal);

        public List<Worksheet> Sheets { get; init; } = [];

        /// <summary>Nothing is missing in it, as it would be in any other JSON file.</summary>
        [JsonIgnore]
        public bool IsComplete => Notes != null && Jobs != null && Cars != null && CarNotes != null && Tools != null && Sheets != null
            && Notes.Values.All(n => n?.Text != null) && Jobs.All(j => j is { Key: not null, Car: not null, Done: not null })
            && Cars.All(c => c is { Id: not null, Name: not null, Plate: not null, Car.Chassis: not null }) && CarNotes.All(n => n is { Key: not null, Car: not null, Text: not null })
            && Tools.All(t => t != null) && Sheets.All(s => s is { Car: not null, Jobs: not null, Chosen: not null, Plate: not null, Mileage: not null, Date: not null, Text: not null });
    }

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() } };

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

    /// <summary>By name.</summary>
    public IReadOnlyList<OwnCar> Cars => contents.Cars;

    public IReadOnlyList<CarNote> CarNotes => contents.CarNotes;

    /// <summary>The keys of the special tools that the reader has.</summary>
    public IReadOnlySet<string> Tools => contents.Tools;

    public bool IsEmpty => contents.Notes.Count + contents.Jobs.Count + contents.Cars.Count + contents.CarNotes.Count + contents.Tools.Count + contents.Sheets.Count == 0;

    public OwnNote this[string key] => contents.Notes.GetValueOrDefault(key) ?? new OwnNote();

    public StartedJob? Job(string key, string car) => contents.Jobs.FirstOrDefault(j => j.Key == key && j.Car == car);

    public OwnCar? Car(string id) => contents.Cars.FirstOrDefault(c => c.Id == id);

    /// <summary>The note for this car alone; "" for none.</summary>
    public string TextFor(string key, string car) => contents.CarNotes.FirstOrDefault(n => n.Key == key && n.Car == car)?.Text ?? "";

    /// <summary>An empty one when there is none yet.</summary>
    public Worksheet Sheet(string car) => contents.Sheets.FirstOrDefault(s => s.Car == car) ?? new Worksheet(car, [], [], default);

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

    public void Write(string key, string car, string text) => Change(() => Put(new CarNote(key, car, text)));

    void Put(CarNote note)
    {
        contents.CarNotes.RemoveAll(n => n.Key == note.Key && n.Car == note.Car);
        if (note.Text.Length > 0)
            contents.CarNotes.Add(note);
    }

    // ---- Cars, tools and worksheets ------------------------------------------------------------------------------

    /// <summary>Adds a car or changes it.</summary>
    /// <param name="takeOver">What was ticked and put on the worksheet under this name goes to the car: until now, there was no other place for it.</param>
    public void Save(OwnCar car, string? takeOver = null) => Change(() =>
    {
        Put(car);
        if (takeOver == null)
            return;
        for (int i = 0; i < contents.Jobs.Count; i++)
        {
            if (contents.Jobs[i].Car == takeOver)
                contents.Jobs[i] = contents.Jobs[i] with { Car = car.Id };
        }
        if (Sheet(takeOver) is { IsEmpty: false } sheet)
        {
            contents.Sheets.Remove(sheet);
            Put(sheet with { Car = car.Id });
        }
    });

    void Put(OwnCar car)
    {
        contents.Cars.RemoveAll(c => c.Id == car.Id);
        contents.Cars.Add(car);
        contents.Cars.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>With its ticks, notes and worksheet.</summary>
    public void RemoveCar(string id) => Change(() =>
    {
        contents.Cars.RemoveAll(c => c.Id == id);
        contents.Jobs.RemoveAll(j => j.Car == id);
        contents.CarNotes.RemoveAll(n => n.Car == id);
        contents.Sheets.RemoveAll(s => s.Car == id);
    });

    public void Have(string tool, bool isMine) => Change(() =>
    {
        if (isMine)
            contents.Tools.Add(tool);
        else
            contents.Tools.Remove(tool);
    });

    public void Edit(string car, Func<Worksheet, Worksheet> change) => Change(() => Put(change(Sheet(car)) with { Car = car, Changed = DateTime.UtcNow }));

    void Put(Worksheet sheet)
    {
        contents.Sheets.RemoveAll(s => s.Car == sheet.Car);
        if (!sheet.IsEmpty)
            contents.Sheets.Add(sheet);
    }

    // ---- Ticks ---------------------------------------------------------------------------------------------------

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
    /// Adds what another PC has. Nothing of here is lost: where both have a note, both stay; of a job or a worksheet, the later state counts.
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
                    Text = Both(mine.Text, note.Text),
                };
            }
            foreach (var job in Enumerable.Reverse(other.Jobs))
            {
                if (Job(job.Key, job.Car) is not { } mine || mine.Changed < job.Changed)
                    Put(job);
            }
            foreach (var car in other.Cars.Where(c => Car(c.Id) == null))
                Put(car);
            foreach (var note in other.CarNotes)
                Put(note with { Text = Both(TextFor(note.Key, note.Car), note.Text) });
            contents.Tools.UnionWith(other.Tools);
            foreach (var sheet in other.Sheets.Where(s => Sheet(s.Car).Changed < s.Changed))
                Put(sheet);
        });

        static string Both(string mine, string other) => mine.Contains(other, StringComparison.Ordinal) ? mine : other.Contains(mine, StringComparison.Ordinal) ? other : $"{mine}\n\n{other}";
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
            if (read is not { IsComplete: true })
                throw new InvalidDataException("No notes of ESeries Repair");
            return read;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("No notes of ESeries Repair", ex);
        }
    }
}
