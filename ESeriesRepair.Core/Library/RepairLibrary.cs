using BimmerDock.Ista;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

/// <param name="Name">"ISTA"</param>
public sealed record LibrarySource(string Name, string Version, string Date);

/// <param name="Name">What it was sold as ("330d").</param>
/// <param name="Engine">"M57"; empty when it is not a known one.</param>
public sealed record CarModel(string Name, string Engine);

/// <summary>Reads a library. Safe to use from several threads: each call has its own connection.</summary>
public sealed partial class RepairLibrary
{
    const string DocumentColumns = "d.id, d.key, d.kind, d.number, t.title, d.date, d.fit, d.grp, t.variant, d.source";
    const string DocumentTables = "document d JOIN document_text t ON t.document = d.id AND t.language = 'en'";

    readonly string path;
    readonly Lazy<CarFit[]> fits;
    readonly Lazy<KnownCars> cars;

    RepairLibrary(string path)
    {
        this.path = path;
        fits = new Lazy<CarFit[]>(() => Query("SELECT data FROM fit ORDER BY id", r => CarFit.Read(r.GetString(0))).ToArray());
        cars = new Lazy<KnownCars>(() => KnownCars.Of(Query("SELECT DISTINCT fit FROM document WHERE fit > 0", r => r.GetInt32(0)).Select(f => FitOf(f)!), Chassis));
    }

    /// <exception cref="LibraryFormatException">It is not one of ours, or from a newer app.</exception>
    public static RepairLibrary Open(string path)
    {
        var library = new RepairLibrary(path);
        try
        {
            if (library.Query("PRAGMA application_id", r => r.GetInt64(0)).Single() != LibraryFormat.ApplicationId)
                throw new LibraryFormatException(isNewer: false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            // "File is not a database"
            throw new LibraryFormatException(isNewer: false);
        }
        if (library.Query("PRAGMA user_version", r => r.GetInt64(0)).Single() > LibraryFormat.Version)
            throw new LibraryFormatException(isNewer: true);
        return library;
    }

    /// <summary>Lets go of the library files, so that they can be replaced or a stick can be removed.</summary>
    public static void ReleaseFiles() => SqliteConnection.ClearAllPools();

    public IReadOnlyList<LibrarySource> Sources => Query("SELECT name, version, date FROM source ORDER BY id", r => new LibrarySource(r.GetString(0), r.GetString(1), r.GetString(2)));

    /// <summary>What the old TIS has and ISTA lacks is in it.</summary>
    public bool HasTis => Has(DocumentSource.Tis);

    /// <summary>The scanned books are in it.</summary>
    public bool HasBooks => Has(DocumentSource.Book);

    bool Has(DocumentSource source) => Query("SELECT COUNT(*) FROM source WHERE id = $0", r => r.GetInt32(0), (int)source).Single() > 0;

    /// <summary>The chassis with the months they were built in (yyyyMM; 0 when not known).</summary>
    public IReadOnlyDictionary<string, (int From, int To)> Chassis =>
        Query("SELECT code, first, last FROM chassis", r => (r.GetString(0), r.GetInt32(1), r.GetInt32(2))).ToDictionary(c => c.Item1, c => (c.Item2, c.Item3));

    public KnownCars Cars => cars.Value;

    /// <summary>The names of the main groups ("34") and subgroups ("3411").</summary>
    public IReadOnlyDictionary<string, string> Groups => Query("SELECT code, name FROM grp", r => (r.GetString(0), r.GetString(1))).ToDictionary(g => g.Item1, g => g.Item2);

    /// <summary>What optional equipment and control units are called, as far as a document asks for them.</summary>
    public IReadOnlyDictionary<(NeedKind Kind, string Code), string> Equipment =>
        Query("SELECT kind, code, name FROM equipment WHERE name <> ''", r => (Key: ((NeedKind)r.GetInt32(0), r.GetString(1)), Name: r.GetString(2))).ToDictionary(e => e.Key, e => e.Name);

    public IReadOnlyList<CarModel> Models(string chassis) =>
        Query("SELECT DISTINCT name, engine FROM vin_type WHERE chassis = $0 AND name <> '' ORDER BY name", r => new CarModel(r.GetString(0), r.GetString(1)), chassis);

    /// <summary>The car a chassis number belongs to; null when it is not of the E-series.</summary>
    /// <param name="vin">From <see cref="Vin.Parse"/>.</param>
    public VinCar? FindCar(string vin)
    {
        string last = vin[^Vin.ShortLength..];
        // The range that starts last before the number
        return Query("""
            SELECT t.code, t.chassis, t.engine, t.steering, t.name, r.month, t.gearbox, t.vin, r.last
            FROM (SELECT * FROM vin WHERE first <= $0 ORDER BY first DESC LIMIT 1) r JOIN vin_type t ON t.id = r.type
            """, r => (Car: new VinCar(r.GetString(0), r.GetString(1), r.GetString(2), (Steering)r.GetInt32(3), r.GetString(4), new DateOnly(r.GetInt32(5) / 100, r.GetInt32(5) % 100, 1),
                r.GetString(6) switch { "A" => true, "M" => false, _ => null }), Type: r.GetString(7), Last: r.GetString(8)), last)
            .Where(f => string.CompareOrdinal(last, f.Last) <= 0 && (vin.Length < Vin.Length || f.Type.Length == 0 || vin[3..7] == f.Type || vin[3..7] == f.Car.Type))
            .Select(f => f.Car).FirstOrDefault();
    }

    public IReadOnlyList<BuildProblem> Problems => Query("SELECT item, message FROM problem", r => new BuildProblem(r.GetString(0), r.GetString(1)));

    public IReadOnlyList<Document> Documents(DocumentKind kind) => Query($"SELECT {DocumentColumns} FROM {DocumentTables} WHERE d.kind = $0 ORDER BY d.id", ReadDocument, (int)kind);

    public Document? Find(string key) => Query($"SELECT {DocumentColumns} FROM {DocumentTables} WHERE d.key = $0", ReadDocument, key).SingleOrDefault();

    /// <summary>The page (XML) of a document.</summary>
    public string ReadPage(int document) =>
        LibraryFormat.Unpack(Query("SELECT c.data FROM document_text t JOIN content c ON c.id = t.content WHERE t.document = $0 AND t.language = 'en'", r => (byte[])r[0], document).Single());

    /// <summary>The cars a document or a part of it is for; null: every car.</summary>
    public CarFit? FitOf(int fit) => fit == 0 ? null : fits.Value[fit - 1];

    /// <summary>
    /// The cars that the parts of a page are for, by VALIDITYID. A part that has such a number but is not in here has a
    /// condition that is not known: it must be shown as such.
    /// </summary>
    public IReadOnlyDictionary<long, CarFit?> Parts(int document) =>
        Query("SELECT part, fit FROM part WHERE document = $0", r => (r.GetInt64(0), r.GetInt32(1)), document).ToDictionary(p => p.Item1, p => FitOf(p.Item2));

    public ILookup<string, Document> Links(int document) =>
        Query($"SELECT {DocumentColumns}, l.link FROM {DocumentTables} JOIN link l ON l.target = d.id WHERE l.document = $0 ORDER BY d.id", r => (r.GetString(10), ReadDocument(r)), document)
            .ToLookup(l => l.Item1, l => l.Item2, StringComparer.OrdinalIgnoreCase);

    /// <summary>The documents that refer to this one: the jobs that need a tool, for example.</summary>
    public IReadOnlyList<Document> UsedBy(int document) =>
        Query($"SELECT DISTINCT {DocumentColumns} FROM {DocumentTables} JOIN link l ON l.document = d.id WHERE l.target = $0 ORDER BY d.id", ReadDocument, document);

    public IReadOnlyList<DocumentPicture> Pictures(int document) =>
        Query("SELECT u.link, u.picture, p.film FROM document_picture u JOIN picture p ON p.id = u.picture WHERE u.document = $0", r => new DocumentPicture(r.GetString(0), r.GetInt32(1), r.GetString(2)), document);

    public byte[] ReadPicture(int id) => Query("SELECT data FROM picture WHERE id = $0", r => (byte[])r[0], id).Single();

    static Document ReadDocument(SqliteDataReader r) =>
        new(r.GetInt32(0), r.GetString(1), (DocumentKind)r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetString(7), r.GetString(8), (DocumentSource)r.GetInt32(9));

    List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params object[] values)
    {
        using var connection = LibraryFormat.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"${i}", values[i]);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(read(reader));
        return result;
    }
}
