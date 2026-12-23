using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Tis;

/// <summary>
/// Adds to a library what the old TIS has and ISTA lacks: the inspection sheets, and documents that were dropped later or are
/// no longer listed for some of the older cars. What both have is left out, since ISTA has the newer edition. The tree of
/// symptoms leads to both. A library that has the documents already only gets the tree.
/// </summary>
sealed partial class TisWriter(SqliteConnection connection, TisDisc disc, IProgress<BuildProgress>? progress, CancellationToken cancel) : LibraryWriter(connection, progress, cancel)
{
    protected override double[] Shares { get; } = [0.3, 0.3, 0.4, 0, 0];

    /// <param name="Wanted">The cars it is for; null: all of them.</param>
    sealed record Chosen(TisDocument Document, CarFit? Wanted);

    sealed record Prepared(Chosen Chosen, TisPage Page, string Xml, byte[] Hash)
    {
        public int Id { get; set; }
    }

    public BuildResult Run()
    {
        using var transaction = Connection.BeginTransaction();
        bool isThere = Read($"SELECT COUNT(*) FROM source WHERE id = {LibraryFormat.Tis}", r => r.GetInt32(0)).Single() > 0;
        if (!isThere)
        {
            using var source = Command("INSERT INTO source VALUES ($id, 'TIS', $version, $date, $imported)", "$id", "$version", "$date", "$imported");
            Run(source, LibraryFormat.Tis, disc.Version, disc.Date, DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture));
        }
        Report(BuildPhase.Cars, 0, 1);
        foreach (var (id, data) in Read("SELECT id, data FROM fit", r => (r.GetInt32(0), r.GetString(1))))
            Fits[data] = id;
        foreach (var (code, name) in Read("SELECT code, name FROM grp", r => (r.GetString(0), r.GetString(1))))
            groups[code] = name;

        foreach (var (code, car) in Read("SELECT code, chassis, engine, name FROM vin_type", r => (r.GetString(0), new TisCar(r.GetString(1), r.GetString(2), r.GetString(3), 0, 999999))))
            types.TryAdd(code, car);

        var index = disc.ReadIndex(Cancel);
        Report(BuildPhase.Cars, 1, 2);
        var existing = new Existing(Read($"SELECT d.id, d.key, d.kind, d.number, t.title, d.fit, d.grp, t.variant FROM document d JOIN document_text t ON t.document = d.id AND t.language = '{LibraryFormat.English}' WHERE d.source = {LibraryFormat.Ista}",
            r => new Known(r.GetInt32(0), r.GetString(1), (DocumentKind)r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetString(6), r.GetString(7))),
            Fits.ToDictionary(f => f.Value, f => CarFit.Read(f.Key)));
        var chosen = Choose(index, existing, out var known);

        var pages = new List<Prepared>();
        InParallel(BuildPhase.Documents, chosen, c => $"TIS {c.Document.File}", Prepare, pages.Add);
        // The order must not depend on which page is ready first
        pages = [.. pages.OrderBy(p => p.Chosen.Document.Id)];
        pages = WithoutReworded(pages, existing, known);
        var titles = pages.ToDictionary(p => p.Chosen.Document.Id, TitleOf);
        if (isThere)
        {
            FindStored(pages, titles);
            StoreSymptoms(pages, index, known);
            transaction.Commit();
            // What cannot be read was told when the documents were added
            return new BuildResult(0, 0, [], TimeSpan.Zero);
        }
        var stored = Store(pages, titles, DifferencesOf(pages, titles), index);
        StoreSymptoms(pages, index, known);
        StoreLinks(pages, index, known);
        int pictures = StorePictures(pages);
        StoreProblems();
        transaction.Commit();
        return new BuildResult(stored, pictures, Problems, TimeSpan.Zero);
    }

    readonly Dictionary<string, string> groups = [];
    readonly Dictionary<string, TisCar> types = [];

    List<T> Read<T>(string sql, Func<SqliteDataReader, T> read)
    {
        using var command = Command(sql);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(read(reader));
        return result;
    }

    // ---- What is missing -----------------------------------------------------------------------------------------

    static DocumentKind KindOf(TisDocument document) => document.Kind switch
    {
        TisKind.Repair => DocumentKind.Repair,
        TisKind.TechnicalData => DocumentKind.TechnicalData,
        TisKind.Torque => DocumentKind.Torque,
        TisKind.OperatingFluid => DocumentKind.OperatingFluid,
        TisKind.Training => DocumentKind.Training,
        TisKind.Workshop => DocumentKind.Workshop,
        TisKind.SpecialTool => DocumentKind.SpecialTool,
        TisKind.Inspection => DocumentKind.Inspection,
        _ => DocumentKind.ServiceInformation,
    };

    static bool IsInformation(TisKind kind) => kind is TisKind.ServiceInformation or TisKind.OperatingFluid or TisKind.Training or TisKind.Diagnosis or TisKind.Workshop;

    /// <summary>Null: it is for all of them. The TIS forgot the cars of some sheets, but ISTA knows the type in their title.</summary>
    IReadOnlyCollection<TisCar>? CarsOf(TisDocument document, TisIndex index)
    {
        if (index.Cars.GetValueOrDefault(document.Id) is { } cars)
            return cars;
        return document.Kind == TisKind.Inspection && OfSheet().Match(document.Title) is { Success: true } match && types.TryGetValue(match.Groups[1].Value, out var car)
            ? [car with { From = int.Parse(match.Groups[3].Value + match.Groups[2].Value, CultureInfo.InvariantCulture) }] : null;
    }

    /// <param name="known">The documents of the library that stand for those that are left out.</param>
    List<Chosen> Choose(TisIndex index, Existing existing, out Dictionary<int, IReadOnlyList<Known>> known)
    {
        known = [];
        var all = index.Cars.Values.SelectMany(c => c).Where(c => LibraryBuilder.Chassis.Contains(c.Chassis)).Select(c => (c.Chassis, c.Engine)).ToHashSet();
        // An enclosure has no number of its own: it belongs to what refers to it
        var byId = index.Documents.ToDictionary(d => d.Id);
        var parents = index.Links.SelectMany(l => l.Select(t => (From: l.Key, t.To))).Where(l => byId.TryGetValue(l.From, out var from) && IsInformation(from.Kind)).ToLookup(l => l.To, l => byId[l.From]);
        var result = new List<Chosen>();
        foreach (var document in index.Documents)
        {
            var cars = CarsOf(document, index)?.Where(c => LibraryBuilder.Chassis.Contains(c.Chassis) || c.Chassis.Length == 0).ToList();
            // A sheet for a type of car that nobody knows is of no use; the others are for newer or smaller cars only, or a page that BMW marked as "not relevant"
            if (cars is { Count: 0 } || cars == null && document.Kind == TisKind.Inspection || document.Title.Equals("Nicht relevant", StringComparison.OrdinalIgnoreCase))
                continue;
            bool isForAll = cars == null || cars.Any(c => c.Chassis.Length == 0) || cars.Select(c => (c.Chassis, c.Engine)).Distinct().Count() >= 0.95 * all.Count;
            var same = document.Kind == TisKind.Inspection ? [] : existing.Same(document, parents[document.Id]);
            known[document.Id] = same;
            if (same.Count > 0 && (IsInformation(document.Kind) || document.Kind == TisKind.SpecialTool || same.Any(s => s.Fit == 0)))
                continue;
            if (isForAll && same.Count == 0)
            {
                // "3 Series (E36) 318tds compact": listed for every car, but meant for one
                var named = Series().Match(document.Title);
                result.Add(new Chosen(document, named.Success && LibraryBuilder.Chassis.Contains(named.Groups[1].Value) ? new CarFit([new FitEntry(named.Groups[1].Value, "", Steering.Unknown, 0, CarFit.Always)]) : null));
                continue;
            }
            var entries = (cars ?? []).Where(c => c.Chassis.Length > 0).Select(c => (c.Chassis, c.Engine, c.From, c.To)).Distinct()
                .Where(c => !same.Any(s => existing.IsFor(s, c.Chassis, c.Engine)))
                .Select(c => new FitEntry(c.Chassis, c.Engine, Steering.Unknown, FitEntry.Months(c.From), c.To >= 999900 ? CarFit.Always : FitEntry.Months(c.To)))
                .OrderBy(e => e.Engine, StringComparer.Ordinal).ThenBy(e => e.From).ThenBy(e => e.To).ThenBy(e => e.Chassis, StringComparer.Ordinal).ToList();
            if (entries.Count > 0)
                result.Add(new Chosen(document, new CarFit(entries)));
        }
        return result;
    }

    sealed record Known(int Id, string Key, DocumentKind Kind, string Number, string Title, int Fit, string Group, string Variant);

    /// <summary>What the library has, by what tells a document again in another edition.</summary>
    sealed class Existing
    {
        readonly IReadOnlyDictionary<int, CarFit> fits;
        readonly ILookup<string, Known> byNumber, byTitle, byInformation;
        readonly ILookup<string, (Known Document, Likeness Likeness)> likely;

        public Existing(IReadOnlyList<Known> documents, IReadOnlyDictionary<int, CarFit> fits)
        {
            this.fits = fits;
            byNumber = documents.Where(d => d.Kind is DocumentKind.Repair or DocumentKind.RepairNote or DocumentKind.SpecialTool && IsWhole(d.Number))
                .ToLookup(d => $"{d.Kind == DocumentKind.SpecialTool} {PageText.Digits(d.Number)}");
            byTitle = documents.ToLookup(d => $"{FamilyOf(d.Kind)} {Plain(d.Title)}");
            likely = documents.Where(d => d.Group.Length >= 2 && FamilyOf(d.Kind) is "RA" or "TD" or "AZD").ToLookup(d => $"{FamilyOf(d.Kind)} {d.Group[..Math.Min(d.Group.Length, 2)]}", d => (d, new Likeness(d.Kind, $"{d.Title} {d.Variant}")));
            // "SBT2004-610504095": the number of the information is in the key, for its enclosures too
            byInformation = documents.Where(d => FamilyOf(d.Kind) == "SI").SelectMany(d => InformationNumber().Matches(d.Key).Select(m => (Number: m.Groups[1].Value, d))).ToLookup(d => d.Number, d => d.d);
        }

        static bool IsWhole(string number) => !number.Contains("...", StringComparison.Ordinal) && PageText.Digits(number).Length >= 6;

        static string FamilyOf(DocumentKind kind) => kind switch
        {
            DocumentKind.Repair or DocumentKind.RepairNote => "RA",
            DocumentKind.TechnicalData => "TD",
            DocumentKind.Torque => "AZD",
            DocumentKind.Overview => "COM",
            DocumentKind.SpecialTool => "SWZ",
            _ => "SI",
        };

        public bool IsFor(Known document, string chassis, string engine) =>
            document.Fit == 0 || fits[document.Fit].Entries.Any(e => e.Chassis == chassis && (e.Engine.Length == 0 || engine.Length == 0 || e.Engine == engine));

        public IReadOnlyList<Known> Same(TisDocument document, IEnumerable<TisDocument> parents)
        {
            string digits = PageText.Digits(document.Number);
            string family = FamilyOf(KindOf(document));
            switch (family)
            {
                case "SWZ":
                    return byNumber[$"True {digits}"].ToList();
                case "RA":
                    var byJob = IsWhole(document.Number) ? byNumber[$"False {digits}"] : [];
                    // The same job under another number of the same group
                    return byJob.Concat(byTitle[$"RA {Plain(document.Title)}"].Where(d => digits.Length < 2 || digits.StartsWith(d.Group, StringComparison.Ordinal) && d.Group.Length > 0)).Distinct().ToList();
                case "TD" or "AZD":
                    var size = Sizes(document.Title);
                    return byTitle[$"{family} {Plain(document.Title)}"].Where(d => Sizes($"{d.Title} {d.Variant}") is var own && (size.Count == 0 || own.Count == 0 || size.IsSubsetOf(own))).ToList();
            }
            if (digits.Length >= 8)
                return byInformation[digits].ToList();
            var withNumber = parents.Select(p => PageText.Digits(p.Number)).Where(n => n.Length >= 8).ToList();
            var enclosures = withNumber.SelectMany(n => byInformation[n]).ToList();
            string title = Plain(document.Title);
            var exact = enclosures.Where(e => Plain(e.Title) == title).ToList();
            return exact.Count > 0 ? exact : withNumber.Count > 0 ? enclosures : title.Length > 6 ? byTitle[$"SI {title}"].ToList() : [];
        }

        /// <summary>Those of the same group and for some of the same cars that could be the same document with another title.</summary>
        public (Likeness Likeness, IReadOnlyList<Known> Documents) Similar(TisDocument document, CarFit? wanted, string group)
        {
            var kind = KindOf(document);
            var own = new Likeness(kind, document.Title);
            if (group.Length < 2 || kind is not (DocumentKind.Repair or DocumentKind.TechnicalData or DocumentKind.Torque))
                return (own, []);
            var cars = wanted?.Entries.Select(e => (e.Chassis, e.Engine)).Distinct().ToList();
            return (own, likely[$"{FamilyOf(kind)} {group[..2]}"].Where(l => Likeness.MayBe(own, l.Likeness) && (cars == null || cars.Any(c => IsFor(l.Document, c.Chassis, c.Engine)))).Select(l => l.Document).ToList());
        }

        /// <summary>D25 and D30 are both an M57 to ISTA, but have values of their own.</summary>
        static HashSet<string> Sizes(string title) => Size().Matches(title).Select(m => m.Value).ToHashSet();

        /// <summary>Without the cars and engines, which the editions write differently.</summary>
        static string Plain(string title) => string.Concat(Cars().Replace(title.ToLowerInvariant(), " ").Where(char.IsAsciiLetterOrDigit));
    }

    // ---- Storing -------------------------------------------------------------------------------------------------

    Prepared Prepare(Chosen chosen)
    {
        var page = TisPage.Of(disc.ReadDocument(chosen.Document), chosen.Document.Kind);
        string xml = page.Page.ToString(SaveOptions.DisableFormatting);
        if (page.Page.Root!.IsEmpty)
            throw new InvalidDataException("no text");
        return new Prepared(chosen, page, xml, SHA256.HashData(Encoding.UTF8.GetBytes(xml)));
    }

    /// <summary>Leaves out what ISTA has under another title; for this the texts have to be compared.</summary>
    List<Prepared> WithoutReworded(List<Prepared> pages, Existing existing, Dictionary<int, IReadOnlyList<Known>> known)
    {
        var candidates = pages.AsParallel().AsOrdered().WithCancellation(Cancel)
            .Select(p => existing.Similar(p.Chosen.Document, p.Chosen.Wanted, GroupOf(p.Chosen.Document, p.Page))).ToList();
        var texts = new Dictionary<int, byte[]>();
        using (var read = Command($"SELECT c.data FROM document_text t JOIN content c ON c.id = t.content WHERE t.document = $id AND t.language = '{LibraryFormat.English}'", "$id"))
        {
            foreach (int id in candidates.SelectMany(c => c.Documents).Select(d => d.Id).Distinct())
                texts[id] = (byte[])Scalar(read, id)!;
        }
        var plain = texts.AsParallel().WithCancellation(Cancel).ToDictionary(t => t.Key, t => PageText.Plain(XDocument.Parse(LibraryFormat.Unpack(t.Value))));
        var result = new List<Prepared>();
        for (int i = 0; i < pages.Count; i++)
        {
            var (page, (likeness, documents)) = (pages[i], candidates[i]);
            string text = documents.Count == 0 ? "" : PageText.Plain(page.Page.Page);
            var same = documents.Where(d => likeness.IsSame(text, plain[d.Id])).ToList();
            if (same.Count > 0)
            {
                known[page.Chosen.Document.Id] = [.. known[page.Chosen.Document.Id], .. same];
                var left = same.Any(s => s.Fit == 0) ? [] : page.Chosen.Wanted?.Entries.Where(e => !same.Any(s => existing.IsFor(s, e.Chassis, e.Engine))).ToList();
                if (left is { Count: 0 })
                    continue;
                if (left != null)
                    page = page with { Chosen = page.Chosen with { Wanted = new CarFit(left) } };
            }
            result.Add(page);
        }
        return result;
    }

    static string TitleOf(Prepared page)
    {
        var document = page.Chosen.Document;
        string title = document.Title.Trim();
        if (document.Kind == TisKind.Inspection)
        {
            // "inspection II, EP31, valid from: 09 2001": the car is known better from the list
            title = title.Split(',')[0].Trim();
            return title.Length > 0 ? char.ToUpperInvariant(title[0]) + title[1..] : "Inspection";
        }
        if (title.Count(char.IsLetter) >= 3)
            return title;
        string first = page.Page.FirstText;
        return first.Length == 0 ? document.File : first.Length > 120 ? first[..120] + "…" : first;
    }

    /// <summary>Several documents are just called "List of special tools": the first text that the others do not have tells them apart.</summary>
    static Dictionary<int, string> DifferencesOf(List<Prepared> pages, Dictionary<int, string> titles)
    {
        var result = new Dictionary<int, string>();
        foreach (var alike in pages.Where(p => p.Chosen.Document.Kind != TisKind.Inspection).GroupBy(p => (p.Chosen.Document.Kind, p.Chosen.Document.Number, titles[p.Chosen.Document.Id], p.Chosen.Wanted?.Write())).Where(g => g.Count() > 1))
        {
            var texts = alike.ToDictionary(p => p, p => p.Page.Texts.ToHashSet());
            foreach (var page in alike)
            {
                if (page.Page.Texts.FirstOrDefault(t => t.Any(char.IsLetter) && texts.All(o => o.Key == page || !o.Value.Contains(t))) is { } own)
                    result[page.Chosen.Document.Id] = own.Length > 70 ? own[..70].TrimEnd() + "…" : own;
            }
        }
        return result;
    }

    /// <summary>Most types of cars have the same sheets as others; a few of the other documents are there twice.</summary>
    static IEnumerable<IGrouping<string, Prepared>> Alike(List<Prepared> pages, Dictionary<int, string> titles) =>
        pages.GroupBy(p => $"{p.Chosen.Document.Kind} {Convert.ToHexString(p.Hash)} {titles[p.Chosen.Document.Id]} {(p.Chosen.Document.Kind == TisKind.Inspection ? "" : $"{p.Chosen.Document.Number} {p.Chosen.Wanted?.Write()}")}");

    static string KeyOf(TisDocument document) => $"TIS-{document.Id}";

    /// <summary>The numbers that the documents got when they were added.</summary>
    void FindStored(List<Prepared> pages, Dictionary<int, string> titles)
    {
        var ids = Read($"SELECT key, id FROM document WHERE source = {LibraryFormat.Tis}", r => (Key: r.GetString(0), Id: r.GetInt32(1))).ToDictionary(d => d.Key, d => d.Id);
        foreach (var group in Alike(pages, titles))
        {
            int id = group.Select(p => ids.GetValueOrDefault(KeyOf(p.Chosen.Document))).FirstOrDefault(i => i > 0);
            foreach (var page in group)
                page.Id = id;
        }
    }

    int Store(List<Prepared> pages, Dictionary<int, string> titles, Dictionary<int, string> differences, TisIndex index)
    {
        using var findContent = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
        using var insertContent = Command("INSERT INTO content (hash, data) VALUES ($hash, $data) RETURNING id", "$hash", "$data");
        using var insertDocument = Command("INSERT INTO document VALUES ($id, $key, $source, $kind, $number, '', $fit, $group)", "$id", "$key", "$source", "$kind", "$number", "$fit", "$group");
        using var insertText = Command($"INSERT INTO document_text VALUES ($document, '{LibraryFormat.English}', $title, $variant, $content)", "$document", "$title", "$variant", "$content");
        using var insertSearch = Command("INSERT INTO document_search (rowid, number, title, body) VALUES ($id, $number, $title, $body)", "$id", "$number", "$title", "$body");
        int next = Read("SELECT COALESCE(MAX(id), 0) FROM document", r => r.GetInt32(0)).Single(), count = 0;
        foreach (var group in Alike(pages, titles))
        {
            var page = group.First();
            var document = page.Chosen.Document;
            int id = ++next;
            foreach (var same in group)
                same.Id = id;
            count++;
            string title = titles[document.Id], variant = differences.GetValueOrDefault(document.Id) ?? "", number = NumberOf(document);
            var fit = page.Chosen.Wanted;
            if (document.Kind == TisKind.Inspection)
            {
                fit = Join(group.Select(p => p.Chosen.Wanted));
                variant = VariantOf(group.SelectMany(p => CarsOf(p.Chosen.Document, index) ?? []));
            }
            long content = (long?)Scalar(findContent, page.Hash) ?? (long)Scalar(insertContent, page.Hash, LibraryFormat.Pack(page.Xml))!;
            Run(insertDocument, id, KeyOf(document), LibraryFormat.Tis, (int)KindOf(document), number, NumberOf(fit), GroupOf(document, page.Page));
            Run(insertText, id, title, variant, content);
            Run(insertSearch, id, number, $"{title} {variant}", PageText.Plain(page.Page.Page));
        }
        return count;
    }

    static CarFit? Join(IEnumerable<CarFit?> fits)
    {
        var all = fits.ToList();
        return all.Contains(null) ? null : new CarFit(all.SelectMany(f => f!.Entries).Distinct().OrderBy(e => e.Engine, StringComparer.Ordinal).ThenBy(e => e.From).ThenBy(e => e.To).ThenBy(e => e.Chassis, StringComparer.Ordinal).ToList());
    }

    static readonly Dictionary<string, string> Bodies = new()
    {
        ["SAL"] = "Saloon", ["TOUR"] = "Touring", ["COUPE"] = "Coupé", ["CONVER"] = "Convertible", ["COMP"] = "Compact", ["ROADST"] = "Roadster", ["OFFRD"] = "SAV",
    };

    /// <summary>"330i · Saloon · automatic · 09/2001 – 02/2003"</summary>
    static string VariantOf(IEnumerable<TisCar> cars)
    {
        var list = cars.Where(c => LibraryBuilder.Chassis.Contains(c.Chassis)).ToList();
        if (list.Count == 0)
            return "";
        // "316i touring", "318i convertible": what it is called is enough
        var models = list.Select(c => c.Model.Split(' ')[0]).Where(m => m.Length > 0).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        string names = models.Count > 6 ? string.Join(", ", models.Take(6)) + "…" : string.Join(", ", models);
        int from = list.Min(c => c.From), to = list.Max(c => c.To);
        string first = from == 0 ? "" : Month(from), last = to >= 999900 ? "" : Month(to);
        // Of many bodies or both gearboxes nothing needs to be said
        var bodies = list.Select(c => c.Body).Where(b => b.Length > 0).Distinct().Select(b => Bodies.GetValueOrDefault(b, b)).Order(StringComparer.Ordinal).ToList();
        string gearbox = list.All(c => c.Gearbox == "AUT") ? "automatic" : list.All(c => c.Gearbox == "MECH") ? "manual" : "";
        return string.Join(" · ", new[] { names, bodies.Count <= 2 ? string.Join(", ", bodies) : "", gearbox, first.Length + last.Length == 0 ? "" : $"{first} – {last}".Trim() }.Where(t => t.Length > 0));

        static string Month(int month) => $"{month % 100:00}/{month / 100}";
    }

    static string NumberOf(TisDocument document) => document.Kind switch
    {
        // "610504095": as ISTA writes it
        TisKind.Inspection => "",
        _ when IsInformation(document.Kind) && document.Number is { Length: 9 } n && n.All(char.IsAsciiDigit) => $"{n[..2]} {n[2..4]} {n[4..6]} ({n[6..]})",
        _ => document.Number,
    };

    string GroupOf(TisDocument document, TisPage page)
    {
        string digits = PageText.Digits(document.Number);
        string found = document.Kind switch
        {
            TisKind.Inspection => "",
            TisKind.Repair => digits,
            // "64 50 A/C system, oil quantity"
            TisKind.TechnicalData or TisKind.Torque => Group().Match(page.FirstText) is { Success: true } match ? match.Groups[1].Value + match.Groups[2].Value : "",
            _ => digits.Length >= 6 ? digits[..2] : "",
        };
        if (found.Length < 2 || !groups.ContainsKey(found[..2]))
            return "";
        return found.Length >= 4 && groups.ContainsKey(found[..4]) ? found[..4] : found[..2];
    }

    void StoreSymptoms(List<Prepared> pages, TisIndex index, Dictionary<int, IReadOnlyList<Known>> known)
    {
        var added = pages.Where(p => p.Id > 0).ToDictionary(p => p.Chosen.Document.Id, p => p.Id);
        var children = index.Symptoms.OrderBy(s => s.Order).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToLookup(s => s.Parent);
        Execute(LibraryFormat.SymptomSchema);
        using var insert = Command("INSERT INTO symptom VALUES ($id, $parent, $name)", "$id", "$parent", "$name");
        using var insertDocument = Command("INSERT INTO symptom_document VALUES ($symptom, $document)", "$symptom", "$document");
        using var linked = Command("SELECT COUNT(*) FROM link WHERE document = $document AND target = $target", "$document", "$target");
        var stored = index.OfSymptoms.SelectMany(s => s).Distinct().ToDictionary(d => d, Stored);
        int next = 0;
        // Only the tops are negative: first what is noticed, then the parts of the car
        foreach (var top in children[0].OrderBy(s => s.Id))
            Add(top, 0);

        // Gives back what was found below; a symptom without any document is of no use
        HashSet<int> Add(TisSymptom symptom, int parent)
        {
            int id = ++next;
            var below = new HashSet<int>();
            foreach (var child in children[symptom.Id])
                below.UnionWith(Add(child, id));
            var own = index.OfSymptoms[symptom.Id].SelectMany(d => stored[d]).Where(d => !below.Contains(d)).ToHashSet();
            if (own.Count + below.Count > 0)
                Run(insert, id, parent, symptom.Name.Length > 0 ? char.ToUpperInvariant(symptom.Name[0]) + symptom.Name[1..] : "…");
            foreach (int document in own)
                Run(insertDocument, id, document);
            below.UnionWith(own);
            return below;
        }

        // For some cars it is in ISTA, for others only in the TIS. The enclosures of an information open from its page
        List<int> Stored(int document)
        {
            var ids = (known.GetValueOrDefault(document) ?? []).Select(k => k.Id).Distinct().ToList();
            var main = ids.Where(i => !ids.Any(o => o != i && IsLinked(o, i) && !IsLinked(i, o))).ToList();
            return added.TryGetValue(document, out int own) ? [.. main, own] : main;
        }

        bool IsLinked(int from, int to) => (long)Scalar(linked, from, to)! > 0;
    }

    void StoreLinks(List<Prepared> pages, TisIndex index, Dictionary<int, IReadOnlyList<Known>> known)
    {
        var added = pages.ToDictionary(p => p.Chosen.Document.Id, p => p.Id);
        using var insert = Command("INSERT OR IGNORE INTO link VALUES ($document, $link, $target)", "$document", "$link", "$target");
        foreach (var page in pages)
        {
            foreach (var (number, to) in index.Links[page.Chosen.Document.Id].Where(l => l.Number <= page.Page.Links))
            {
                // For some cars the target is in ISTA, for others only in the TIS
                if (added.TryGetValue(to, out int own))
                    Run(insert, page.Id, $"H{number}", own);
                foreach (var target in known.GetValueOrDefault(to) ?? [])
                    Run(insert, page.Id, $"H{number}", target.Id);
            }
        }
    }

    int StorePictures(List<Prepared> pages)
    {
        var wanted = pages.SelectMany(p => p.Page.Pictures.Values).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        using var find = Command("SELECT id FROM picture WHERE hash = $hash", "$hash");
        using var insert = Command("INSERT INTO picture (hash, film, data) VALUES ($hash, '', $data) RETURNING id", "$hash", "$data");
        var stored = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        InParallel(BuildPhase.Pictures, wanted, name => $"TIS {name}", name =>
        {
            byte[] data = disc.ReadPicture(name);
            return (Name: name, Hash: SHA256.HashData(data), Data: data);
        }, p => stored[p.Name] = (long?)Scalar(find, p.Hash) ?? (long)Scalar(insert, p.Hash, p.Data)!);
        using var insertUse = Command("INSERT OR IGNORE INTO document_picture VALUES ($document, $link, $picture)", "$document", "$link", "$picture");
        foreach (var page in pages)
        {
            foreach (var (link, name) in page.Page.Pictures)
            {
                if (stored.TryGetValue(name, out long id))
                    Run(insertUse, page.Id, link, id);
            }
        }
        return stored.Values.Distinct().Count();
    }

    [GeneratedRegex(@"^[1-8X] Series \((E\d\d)")]
    private static partial Regex Series();

    // "inspection II, FB51, valid from: 10 2003"
    [GeneratedRegex(@", (\w{4}), valid from: (\d\d) (\d{4})")]
    private static partial Regex OfSheet();

    [GeneratedRegex(@"^(\d\d) (\d\d)\b")]
    private static partial Regex Group();

    [GeneratedRegex(@"\d{4}-(\d{9})(?!\d)")]
    private static partial Regex InformationNumber();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[BD]\s?\d\d(?!\d)")]
    private static partial Regex Size();

    [GeneratedRegex(@"(?<![a-z0-9])(?:[efr]\d\d(?:/\d)?|[mnsw]\d\d[a-z0-9]*(?:/\d)?|[bd] ?\d\d)(?![a-z0-9])|\bbmw\b")]
    private static partial Regex Cars();
}
