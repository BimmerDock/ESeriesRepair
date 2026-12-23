using System.Text;
using System.Text.RegularExpressions;

namespace ESeriesRepair.Core.Tis;

/// <summary>What the TIS calls its kinds of documents.</summary>
enum TisKind
{
    ServiceInformation = 100,
    Repair = 200,
    TechnicalData = 300,
    Torque = 400,
    OperatingFluid = 1000,
    Training = 1100,
    Diagnosis = 1200,
    Workshop = 1300,
    Inspection = 1600,
    SpecialTool = 2100,
}

/// <param name="File">Below DOCS, without its extension: "1/06/87/38".</param>
sealed record TisDocument(int Id, TisKind Kind, string Number, string Title, string File);

/// <param name="Engine">The family (M43 for the M43TU), or "".</param>
/// <param name="From">yyyyMM; 0: from the start.</param>
/// <param name="To">yyyyMM; 999999: until the end.</param>
/// <param name="Body">SAL, TOUR, COUPE, CONVER, COMP…</param>
/// <param name="Gearbox">AUT or MECH.</param>
sealed record TisCar(string Chassis, string Engine, string Model, int From, int To, string Body = "", string Gearbox = "");

/// <param name="Id">Negative at the top of the tree.</param>
/// <param name="Parent">0: none.</param>
sealed record TisSymptom(int Id, int Parent, int Order, string Name);

/// <summary>The disc of the old TIS, or a copy of it in a folder. It is only read.</summary>
public sealed partial class TisDisc
{
    /// <summary>The number of the tree of symptoms; the others are lists of drawings and groups.</summary>
    const int SymptomTree = 1;

    readonly string folder;

    TisDisc(string folder, string version, string date)
    {
        this.folder = folder;
        (Version, Date) = (version, date);
    }

    /// <summary>"3.0"</summary>
    public string Version { get; }

    /// <summary>"12/2007"</summary>
    public string Date { get; }

    public string Folder => folder;

    string Database => Path.Combine(folder, "DATA", "TIS.DMP");

    /// <summary>The disc in this folder or a little below it; null when there is none.</summary>
    public static TisDisc? Find(string folder, int depth = 2)
    {
        if (TryOpen(folder) is { } disc)
            return disc;
        if (depth == 0)
            return null;
        try
        {
            return Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { IgnoreInaccessible = true }).Order(StringComparer.OrdinalIgnoreCase)
                .Select(f => Find(f, depth - 1)).FirstOrDefault(d => d != null);
        }
        catch (IOException)
        {
            return null;
        }
    }

    static TisDisc? TryOpen(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "DATA", "TIS.DMP")) || !Directory.Exists(Path.Combine(folder, "DOCS")) || !Directory.Exists(Path.Combine(folder, "GRAFIK")))
            return null;
        string label = Path.Combine(folder, "LABEL");
        var values = (File.Exists(label) ? File.ReadAllLines(label) : []).Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToLookup(l => l[0].Trim(), l => l[1].Trim());
        return new TisDisc(folder, values["VERSION"].FirstOrDefault() ?? "", values["DATE"].FirstOrDefault() ?? "");
    }

    /// <summary>The lists of the disc: about 230 MB in memory while this runs.</summary>
    internal TisIndex ReadIndex(CancellationToken cancel)
    {
        var dump = new TisDump(Lzw.Unpack(File.ReadAllBytes(Database)));
        var files = new Dictionary<int, string>();
        foreach (var row in dump.Rows("TINFO_FILE", "INFOOBJ_ID", "INFO_FILENAME"))
            files.TryAdd(row.Number(0), row.Text(1));
        var documents = new List<TisDocument>();
        foreach (var row in dump.Rows("TINFO_OBJEKT", "INFOOBJ_ID", "INFOOBJ_KZ", "DOKART_ID", "TITEL"))
        {
            if (Enum.IsDefined((TisKind)row.Number(2)) && files.TryGetValue(row.Number(0), out string? file))
                documents.Add(new TisDocument(row.Number(0), (TisKind)row.Number(2), row.Text(1), Spaces().Replace(row.Text(3), " ").Trim(), file));
        }
        cancel.ThrowIfCancellationRequested();
        var links = new List<(int From, int Number, int To)>();
        foreach (var row in dump.Rows("THOTSPOT", "INFOOBJ_ID_V", "HOTSPOT_NR", "INFOOBJ_ID_N"))
            links.Add((row.Number(0), row.Number(1), row.Number(2)));

        var symptoms = new List<TisSymptom>();
        foreach (var row in dump.Rows("TZUWEGKNOTEN", "ZUWEG_ID", "KNOTEN_ID", "VATER_ID", "KNOTEN_SORT", "KNOTEN_BEZ"))
        {
            if (row.Number(0) == SymptomTree)
                symptoms.Add(new TisSymptom(row.Signed(1), row.Signed(2), row.Number(3), Spaces().Replace(row.Text(4), " ").Trim(' ', '.')));
        }
        var ofSymptoms = new List<(int Symptom, int Document)>();
        foreach (var row in dump.Rows("TSYREFALL", "KNOTEN_ID", "INFOOBJ_ID"))
            ofSymptoms.Add((row.Signed(0), row.Number(1)));

        var names = new Dictionary<int, string> { [0] = "" };
        foreach (var row in dump.Rows("TBENENNUNG", "KEY", "BENENNUNG"))
            names[row.Number(0)] = row.Text(1);
        string NameOf(int key) => names.GetValueOrDefault(key) ?? "";
        // Two million rows, one per type of car, but few that differ in what counts here
        var known = new Dictionary<(int, int, int, int, int, int, int), TisCar>();
        var cars = new Dictionary<int, HashSet<TisCar>>();
        int done = 0;
        foreach (var row in dump.Rows("TFZGREFBR", "INFOOBJ_ID", "BAUREIHE_ID", "MODELL_ID", "MOTOR_ID", "PRODDAT_AB", "PRODDAT_BIS", "KAROSSERIE_ID", "GETRIEBE_ID"))
        {
            if (++done % 100_000 == 0)
                cancel.ThrowIfCancellationRequested();
            var key = (row.Number(1), row.Number(2), row.Number(3), row.Number(4), row.Number(5), row.Number(6), row.Number(7));
            if (!known.TryGetValue(key, out var car))
                known[key] = car = new TisCar(NameOf(key.Item1), Engine().Match(NameOf(key.Item3)).Value, NameOf(key.Item2), key.Item4, key.Item5, NameOf(key.Item6), NameOf(key.Item7));
            if (!cars.TryGetValue(row.Number(0), out var list))
                cars[row.Number(0)] = list = [];
            list.Add(car);
        }
        return new TisIndex(documents, links.ToLookup(l => l.From, l => (l.Number, l.To)), cars, symptoms, ofSymptoms.ToLookup(s => s.Symptom, s => s.Document));
    }

    internal string ReadDocument(TisDocument document) => Encoding.Latin1.GetString(Lzw.Unpack(File.ReadAllBytes(Path.Combine(folder, "DOCS", document.File + ".RTF"))));

    /// <param name="name">Below GRAFIK: "1/04/41/32.itw".</param>
    internal byte[] ReadPicture(string name) => GreyPng.Write(TisPicture.Read(File.ReadAllBytes(Path.Combine(folder, "GRAFIK", name))));

    // A line break of the text became the word "line": "530iA (EGS)line730iA"
    [GeneratedRegex(@"\s+|(?<=[a-z):])line(?=[A-Z0-9(])")]
    private static partial Regex Spaces();

    // M43TU, M47T2, N62/S, S50US: the library knows engines by their family, as ISTA does
    [GeneratedRegex(@"^[A-Z]\d\d")]
    private static partial Regex Engine();
}

/// <param name="Links">By the document they are in: the number of the link on the page, and where it leads to.</param>
/// <param name="Cars">By document; one without cars is for all of them.</param>
/// <param name="OfSymptoms">The documents by symptom; one is also listed at everything above its symptom.</param>
sealed record TisIndex(IReadOnlyList<TisDocument> Documents, ILookup<int, (int Number, int To)> Links, IReadOnlyDictionary<int, HashSet<TisCar>> Cars,
    IReadOnlyList<TisSymptom> Symptoms, ILookup<int, int> OfSymptoms);
