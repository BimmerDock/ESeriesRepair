using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using BimmerDock.Ista;
using ESeriesRepair.Core.Books;
using ESeriesRepair.Core.Tis;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

public enum BuildPhase
{
    Cars,
    Documents,
    Pictures,
    Films,
    ChassisNumbers,
}

/// <param name="Fraction">0…1 over the whole job.</param>
public sealed record BuildProgress(BuildPhase Phase, int Done, int Total, double Fraction);

/// <summary>Something that ISTA refers to but does not have, or that cannot be read; it never stops the import.</summary>
public sealed record BuildProblem(string Item, string Message);

public sealed record BuildResult(int Documents, int Pictures, IReadOnlyList<BuildProblem> Problems, TimeSpan Duration);

/// <summary>
/// Reads the E-series part of an ISTA into a library file. Works on a temporary file next to the target, which only
/// replaces the target when everything is done: a cancelled or failed import leaves the old library as it was. The
/// ISTA is only read.
/// </summary>
public static class LibraryBuilder
{
    const string TemporarySuffix = ".building";

    /// <summary>What <see cref="BuildProblem.Message"/> says when ISTA lists something that it does not have.</summary>
    internal const string NoText = "no text", NoPicture = "no picture";

    /// <summary>The cars of the library.</summary>
    public static readonly IReadOnlySet<string> Chassis = new HashSet<string>
    {
        "E30", "E31", "E32", "E34", "E36", "E38", "E39", "E46", "E52", "E53", "E60", "E61", "E63", "E64", "E65", "E66", "E67", "E68",
        "E70", "E71", "E72", "E81", "E82", "E83", "E84", "E85", "E86", "E87", "E88", "E89", "E90", "E91", "E92", "E93",
    };

    /// <param name="tis">What ISTA lacks comes from there; null: there is none.</param>
    /// <param name="books">What both lack; null: there are none.</param>
    public static BuildResult Build(string target, IstaSource ista, IProgress<BuildProgress>? progress, CancellationToken cancel, TisDisc? tis = null, (BookFolder Folder, IBookReader Reader)? books = null) => Make(target, isNew: true, connection =>
    {
        // Their shares in the time
        double forTis = tis == null ? 0 : 0.15, forBooks = books == null ? 0 : 0.2, forIsta = 1 - forTis - forBooks;
        var result = new Job(connection, ista, Part(progress, 0, forIsta), cancel).Run();
        if (tis != null)
            result = Sum(result, new TisWriter(connection, tis, Part(progress, forIsta, forTis), cancel).Run());
        if (books is { } known)
            result = Sum(result, new BookWriter(connection, known.Folder, known.Reader, Part(progress, forIsta + forTis, forBooks), cancel).Run());
        return result;

        static BuildResult Sum(BuildResult one, BuildResult other) =>
            new(one.Documents + other.Documents, one.Pictures + other.Pictures, [.. one.Problems, .. other.Problems], TimeSpan.Zero);
    });

    /// <summary>Adds what the old TIS has and the library lacks; when that is there already, only the symptoms. Needs room for a second library while it works.</summary>
    public static BuildResult AddTis(string target, TisDisc tis, IProgress<BuildProgress>? progress, CancellationToken cancel) =>
        Make(target, isNew: false, connection => new TisWriter(connection, tis, progress, cancel).Run());

    /// <summary>Adds the scanned books that neither ISTA nor the TIS has. Needs room for a second library while it works.</summary>
    public static BuildResult AddBooks(string target, BookFolder books, IBookReader reader, IProgress<BuildProgress>? progress, CancellationToken cancel) =>
        Make(target, isNew: false, connection => new BookWriter(connection, books, reader, progress, cancel).Run());

    static IProgress<BuildProgress>? Part(IProgress<BuildProgress>? progress, double from, double share) =>
        progress == null ? null : new PartOfWhole(p => progress.Report(p with { Fraction = from + share * p.Fraction }));

    sealed class PartOfWhole(Action<BuildProgress> report) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => report(value);
    }

    static BuildResult Make(string target, bool isNew, Func<SqliteConnection, BuildResult> write)
    {
        var started = DateTime.UtcNow;
        string temporary = target + TemporarySuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        File.Delete(temporary);
        try
        {
            if (!isNew)
                File.Copy(target, temporary);
            BuildResult result;
            using (var connection = LibraryFormat.Open(temporary, isNew ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite, pooled: false))
                result = write(connection);
            LibraryFile.Replace(temporary, target);
            return result with { Duration = DateTime.UtcNow - started };
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>A document as ISTA lists it.</summary>
    /// <param name="Control">What the references of other documents lead to.</param>
    /// <param name="Page">What the pictures belong to.</param>
    sealed record Entry(long Ista, long Control, long Page, long? Text, string Key, DocumentKind Kind, string Number, string Title, string Date, string? Rule);

    sealed record Prepared(Entry Entry, byte[] Hash, byte[] Data, string Words, string Group, string Variant, string[] Links, (string Link, string Number)[] Tools);

    sealed record Stream(IstaPicture Picture, byte[] Hash, byte[] Data);

    sealed class Job(SqliteConnection connection, IstaSource ista, IProgress<BuildProgress>? progress, CancellationToken cancel) : LibraryWriter(connection, progress, cancel)
    {
        protected override double[] Shares { get; } = [0.3, 0.35, 0.25, 0.02, 0.08];

        public BuildResult Run()
        {
            Execute($"PRAGMA page_size = 8192; PRAGMA application_id = {LibraryFormat.ApplicationId}; PRAGMA user_version = {LibraryFormat.Version};");
            Execute("PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF; PRAGMA temp_store = MEMORY; PRAGMA cache_size = -200000;");
            using var transaction = Connection.BeginTransaction();
            Execute(LibraryFormat.Schema);
            using (var insert = Command("INSERT INTO source VALUES ($id, 'ISTA', $version, $date, $imported)", "$id", "$version", "$date", "$imported"))
                Run(insert, LibraryFormat.Ista, ista.Version, ista.Date, DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture));

            Report(BuildPhase.Cars, 0, 1);
            var entries = ReadEntries(out var references);
            var rules = entries.Select(e => e.Rule).OfType<string>().Distinct().Select(h => (Hex: h, Rule: IstaRule.Parse(Convert.FromHexString(h))))
                .Where(r => r.Rule != null).ToDictionary(r => r.Hex, r => r.Rule!);
            var cars = ReadCars(rules.Values, out var equipment);
            var fitOf = FitAll(cars, rules);
            var chosen = Choose(entries, fitOf, references);
            var otherTools = entries.Where(e => e.Kind == DocumentKind.SpecialTool).Except(chosen).ToList();
            entries = chosen;
            StoreCars(cars);
            StoreGroups();

            var ids = StoreDocuments(entries, otherTools, fitOf, references);
            StoreParts(entries, ids);
            int pictures = StorePictures(entries.Where(e => ids.ContainsKey(e.Key)).ToDictionary(e => e.Page, e => ids[e.Key]));
            Report(BuildPhase.ChassisNumbers, 0, 1);
            StoreVins();
            StoreEquipment(equipment);
            StoreProblems();
            transaction.Commit();
            Execute("PRAGMA optimize;");
            return new BuildResult(ids.Count, pictures, Problems, TimeSpan.Zero);
        }

        // ---- Which documents -------------------------------------------------------------------------------------

        /// <param name="references">Where the links "H1" of a document lead to, by its number in ISTA: the control numbers of the others.</param>
        List<Entry> ReadEntries(out ILookup<long, (string Link, long Control)> references)
        {
            using var index = ista.Open(IstaSource.Index);
            var entries = new List<Entry>();
            string kinds = string.Join(',', DocumentKinds.OfIsta.Keys.Select(k => $"'{k}'"));
            foreach (var row in index.Rows($"""
                SELECT i.ID, i.CONTROLID, x.ID, x.CONTENT_ENGB, i.IDENTIFIER, i.INFOTYPE, COALESCE(NULLIF(i.SINUMMER, ''), i.DOCNUMBER), i.TITLE_ENGB, x.CHANGEDATE, r.RULE
                FROM XEP_INFOOBJECTS i JOIN XEP_IOCONTENTS x ON x.CONTROLID = i.ID LEFT JOIN XEP_RULES r ON r.ID = i.ID WHERE i.INFOTYPE IN ({kinds})
                """))
            {
                string key = row.Text(4), number = Clean(row.Text(6)), date = row.Text(8);
                entries.Add(new Entry(row.Long(0), row.LongOrNull(1) ?? 0, row.Long(2), row.LongOrNull(3), key, DocumentKinds.OfIsta[row.Text(5)],
                    number == key ? "" : number, Clean(row.Text(7)), date.Length >= 10 ? date[..10] : date, row.Blob(9) is { } rule ? Convert.ToHexString(rule) : null));
            }
            Cancel.ThrowIfCancellationRequested();
            var own = entries.Select(e => e.Ista).ToHashSet();
            var found = new List<(long Document, string Link, long Control)>();
            foreach (var row in index.Rows("SELECT ID, LINKID, INFOOBJECTCONTROLID FROM XEP_REFDOCUMENTS"))
            {
                if (own.Contains(row.Long(0)))
                    // "H2,H3": the same document twice on the page
                    found.AddRange(row.Text(1).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => (row.Long(0), l, row.Long(2))));
            }
            references = found.ToLookup(f => f.Document, f => (f.Link, f.Control));
            // One ISTA has one text for a document, but a second row would stop the import
            return entries.DistinctBy(e => e.Key, StringComparer.OrdinalIgnoreCase).OrderBy(e => e.Key, StringComparer.Ordinal).ToList();
        }

        /// <summary>Without line breaks and the spaces of the typesetters.</summary>
        static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        IstaCars ReadCars(IReadOnlyCollection<IstaRule> rules, out IstaEquipment equipment)
        {
            using var index = ista.Open(IstaSource.Index);
            equipment = IstaEquipment.Read(index, rules);
            return IstaCars.Read(ista, Chassis, rules, equipment.Codes, Cancel);
        }

        Dictionary<string, CarFit?> FitAll(IstaCars cars, IReadOnlyDictionary<string, IstaRule> rules) =>
            rules.AsParallel().WithCancellation(Cancel).Select(r => (r.Key, Fit: cars.Fit(r.Value))).ToDictionary(r => r.Key, r => r.Fit);

        /// <summary>
        /// Those for one of our cars. Of the few without a rule, the overviews (fluids of a group) are for all cars; the
        /// others are about newer ones, unless one of our documents refers to them.
        /// </summary>
        List<Entry> Choose(List<Entry> entries, Dictionary<string, CarFit?> fitOf, ILookup<long, (string Link, long Control)> references)
        {
            // A rule that cannot be read must not hide anything
            var chosen = entries.Where(e => e.Rule == null ? e.Kind == DocumentKind.Overview : !fitOf.TryGetValue(e.Rule, out var fit) || fit is not { Entries.Count: 0 }).ToHashSet();
            var open = entries.Where(e => e.Rule == null && !chosen.Contains(e)).ToDictionary(e => e.Control);
            var from = chosen.ToList();
            while (from.Count > 0)
            {
                from = from.SelectMany(e => references[e.Ista]).Select(r => open.GetValueOrDefault(r.Control)).OfType<Entry>().Where(chosen.Add).ToList();
            }
            return entries.Where(chosen.Contains).ToList();
        }

        // ---- Documents -------------------------------------------------------------------------------------------

        /// <param name="entries">Gets those of the other tools that are needed.</param>
        /// <param name="otherTools">Tools that ISTA has for newer cars only; some of our jobs need them all the same.</param>
        /// <returns>The numbers of the documents that could be read, by key.</returns>
        Dictionary<string, int> StoreDocuments(List<Entry> entries, List<Entry> otherTools, Dictionary<string, CarFit?> fitOf, ILookup<long, (string Link, long Control)> references)
        {
            using var contents = new IstaContents(ista);
            using var findContent = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
            using var insertContent = Command("INSERT INTO content (hash, data) VALUES ($hash, $data) RETURNING id", "$hash", "$data");
            using var insertDocument = Command("INSERT INTO document VALUES ($id, $key, $source, $kind, $number, $date, $fit, $group)", "$id", "$key", "$source", "$kind", "$number", "$date", "$fit", "$group");
            using var insertText = Command("INSERT INTO document_text VALUES ($document, $language, $title, $variant, $content)", "$document", "$language", "$title", "$variant", "$content");
            using var insertSearch = Command("INSERT INTO document_search (rowid, number, title, body) VALUES ($id, $number, $title, $body)", "$id", "$number", "$title", "$body");
            var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var direct = new Dictionary<int, Prepared>();
            // The numbers do not depend on which page is ready first
            var numbers = entries.Select((e, i) => (e.Key, Id: i + 1)).ToDictionary(e => e.Key, e => e.Id);
            void Read(List<Entry> list) => InParallel(BuildPhase.Documents, list, e => e.Key, entry => Prepare(entry, contents), page =>
            {
                var e = page.Entry;
                int id = numbers[e.Key];
                long content = (long?)Scalar(findContent, page.Hash) ?? (long)Scalar(insertContent, page.Hash, page.Data)!;
                Run(insertDocument, id, e.Key, LibraryFormat.Ista, (int)e.Kind, e.Number, e.Date, e.Rule != null && fitOf.TryGetValue(e.Rule, out var fit) ? NumberOf(fit) : 0, page.Group);
                Run(insertText, id, LibraryFormat.English, e.Title, page.Variant, content);
                Run(insertSearch, id, e.Number, $"{e.Title} {page.Variant}", page.Words);
                ids[e.Key] = id;
                // The words are stored, and would only take up memory
                direct[id] = page with { Data = [], Words = "" };
            });
            Read(entries);
            var asked = direct.Values.SelectMany(p => p.Links.Concat(p.Tools.Select(t => t.Number))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // For every car: their own rule would hide them where they are needed
            var needed = otherTools.Where(t => asked.Contains(t.Key) || asked.Contains(PageText.Digits(t.Number)) || asked.Contains(PageText.Digits(t.Key))).Select(t => t with { Rule = null }).ToList();
            foreach (var tool in needed)
                numbers[tool.Key] = numbers.Count + 1;
            Read(needed);
            entries.AddRange(needed);

            var byControl = entries.Where(e => ids.ContainsKey(e.Key)).ToLookup(e => e.Control, e => ids[e.Key]);
            // Tools have a number of the old kind (00 9 120), which is the number of the document, and one of the new kind in their key (0 490 887)
            var tools = entries.Where(e => e.Kind == DocumentKind.SpecialTool && ids.ContainsKey(e.Key))
                .SelectMany(e => new[] { PageText.Digits(e.Number), PageText.Digits(e.Key) }.Distinct().Select(n => (Number: n, Id: ids[e.Key]))).ToLookup(t => t.Number, t => t.Id);
            using var insertLink = Command("INSERT OR IGNORE INTO link VALUES ($document, $link, $target)", "$document", "$link", "$target");
            foreach (var entry in entries.Where(e => ids.ContainsKey(e.Key)))
            {
                int id = ids[entry.Key];
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (link, control) in references[entry.Ista])
                {
                    foreach (int target in byControl[control])
                    {
                        known.Add(link);
                        Run(insertLink, id, link, target);
                    }
                }
                foreach (string link in direct[id].Links)
                {
                    if (ids.TryGetValue(link, out int target))
                    {
                        known.Add(link);
                        Run(insertLink, id, link, target);
                    }
                }
                foreach (var (link, number) in direct[id].Tools.Where(t => !known.Contains(t.Link)))
                {
                    foreach (int target in tools[number])
                        Run(insertLink, id, link, target);
                }
            }
            return ids;
        }

        Prepared Prepare(Entry entry, IstaContents contents)
        {
            string text = (entry.Text is { } id ? contents.ReadText(id) : null) ?? throw new InvalidDataException(NoText);
            try
            {
                var page = XDocument.Parse(text);
                return new Prepared(entry, SHA256.HashData(Encoding.UTF8.GetBytes(text)), LibraryFormat.Pack(text), PageText.Plain(page),
                    DocumentGroups.Of(entry.Kind, entry.Key, entry.Number, page, groups), PageText.Variant(page), PageText.Links(page).ToArray(), PageText.Tools(page).Distinct().ToArray());
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
        }

        void StoreParts(List<Entry> entries, Dictionary<string, int> ids)
        {
            var own = entries.Where(e => ids.ContainsKey(e.Key)).ToDictionary(e => e.Ista, e => ids[e.Key]);
            var parts = IstaParts.Read(ista, own.Keys, Cancel);
            var rules = parts.Values.SelectMany(p => p.Values).Distinct().ToList();
            if (rules.Count == 0)
                return;
            // The cars are told apart by what the rules ask for, and these ask for other things
            var cars = ReadCars(rules, out var equipment);
            names.Add(equipment);
            var fitOf = rules.AsParallel().WithCancellation(Cancel).Select(r => (Rule: r, Fit: cars.Fit(r))).ToDictionary(r => r.Rule, r => r.Fit);
            using var insert = Command("INSERT INTO part VALUES ($document, $part, $fit)", "$document", "$part", "$fit");
            foreach (var (document, list) in parts.OrderBy(p => own[p.Key]))
            {
                foreach (var (part, rule) in list.OrderBy(p => p.Key))
                    Run(insert, own[document], part, NumberOf(fitOf[rule]));
            }
        }

        // ---- Pictures --------------------------------------------------------------------------------------------

        /// <param name="pages">The documents by the number of their page in ISTA.</param>
        int StorePictures(Dictionary<long, int> pages)
        {
            var pictures = IstaPictures.Read(ista, pages.Keys.ToHashSet(), Cancel);
            var wanted = pictures.SelectMany(g => g).DistinctBy(p => p.Id).OrderBy(p => p.Id).ToList();
            using var contents = new IstaContents(ista);
            using var find = Command("SELECT id FROM picture WHERE hash = $hash", "$hash");
            using var insert = Command("INSERT INTO picture (hash, film, data) VALUES ($hash, $film, $data) RETURNING id", "$hash", "$film", "$data");
            var stored = new Dictionary<long, long>();
            Stream Read(IstaPicture picture)
            {
                byte[] data = contents.ReadStream(picture.Id) ?? throw new InvalidDataException(NoPicture);
                return new Stream(picture, SHA256.HashData(data), data);
            }
            void Store(Stream s) => stored[s.Picture.Id] = (long?)Scalar(find, s.Hash) ?? (long)Scalar(insert, s.Hash, s.Picture.Film, s.Data)!;
            string NameOf(IstaPicture picture) => $"{(picture.Film.Length == 0 ? "picture" : "film")} {picture.Id}";

            InParallel(BuildPhase.Pictures, wanted.Where(p => p.Film.Length == 0).ToList(), NameOf, Read, Store);
            // One after the other: a film can have 60 MB
            InParallel(BuildPhase.Films, wanted.Where(p => p.Film.Length > 0).ToList(), NameOf, Read, Store, threads: 1, ahead: 1);

            using var insertUse = Command("INSERT OR IGNORE INTO document_picture VALUES ($document, $link, $picture)", "$document", "$link", "$picture");
            foreach (var group in pictures.OrderBy(g => pages[g.Key]))
            {
                foreach (var picture in group)
                {
                    if (stored.TryGetValue(picture.Id, out long id))
                        Run(insertUse, pages[group.Key], picture.Link, id);
                }
            }
            return stored.Values.Distinct().Count();
        }

        // ---- Cars ------------------------------------------------------------------------------------------------

        /// <summary>The names of the main groups and subgroups, by number.</summary>
        readonly Dictionary<string, string> groups = [];

        void StoreGroups()
        {
            using var index = ista.Open(IstaSource.Index);
            foreach (var row in index.Rows("SELECT HG_NUMMER, HGUG_NUMMER, TITLE_ENGB FROM XEP_DIAGNOSISOBJECTS WHERE HG_NUMMER <> '' OR HGUG_NUMMER <> '' ORDER BY ID"))
            {
                // The first main group is just "0"
                string code = row.Text(1) is { Length: > 0 } sub ? sub.PadLeft(4, '0') : row.Text(0).PadLeft(2, '0');
                groups.TryAdd(code, Clean(row.Text(2)));
            }
            using var insert = Command("INSERT INTO grp VALUES ($code, $name)", "$code", "$name");
            foreach (var (code, name) in groups.OrderBy(g => g.Key, StringComparer.Ordinal))
                Run(insert, code, name);
        }

        void StoreCars(IstaCars cars)
        {
            using var insert = Command("INSERT INTO chassis VALUES ($code, $first, $last)", "$code", "$first", "$last");
            foreach (var (code, (first, last)) in cars.Chassis.OrderBy(c => c.Key, StringComparer.Ordinal))
                Run(insert, code, first, last);
        }

        void StoreVins()
        {
            var types = new Dictionary<IstaVins.CarType, int>();
            using var insertType = Command("INSERT INTO vin_type VALUES ($id, $code, $vin, $gearbox, $chassis, $engine, $steering, $name)",
                "$id", "$code", "$vin", "$gearbox", "$chassis", "$engine", "$steering", "$name");
            using var insert = Command("INSERT INTO vin VALUES ($first, $last, $type, $month)", "$first", "$last", "$type", "$month");
            foreach (var range in IstaVins.Read(ista, Cancel).Where(r => Chassis.Contains(r.Type.Chassis)))
            {
                if (!types.TryGetValue(range.Type, out int type))
                {
                    types[range.Type] = type = types.Count + 1;
                    var t = range.Type;
                    Run(insertType, type, t.Code, t.Vin, t.Gearbox, t.Chassis, t.Engine, (int)t.Steering, t.Name);
                }
                Run(insert, range.First, range.Last, type, range.Month);
            }
        }

        /// <summary>That of the parts comes on top of that of the documents.</summary>
        readonly List<IstaEquipment> names = [];

        void StoreEquipment(IstaEquipment equipment)
        {
            names.Insert(0, equipment);
            var used = Fits.Keys.SelectMany(d => CarFit.Read(d).Entries).Select(e => e.Need).OfType<Need>().Distinct().SelectMany(n => n.Flatten()).Select(o => (o.Kind, o.Code)).ToHashSet();
            using (var insert = Command("INSERT INTO equipment VALUES ($kind, $code, $name)", "$kind", "$code", "$name"))
            {
                foreach (var thing in used.Order())
                    Run(insert, (int)thing.Kind, thing.Code, names.Select(n => n.Names.GetValueOrDefault(thing)).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "");
            }
            var options = used.Where(n => n.Kind == NeedKind.Option).Select(n => n.Code).ToHashSet();
            // A type is in every list; each has only the options that its own rules ask for
            var types = names.SelectMany(n => n.ReadTypes(ista, Cancel)).ToLookup(t => t.Key, t => t.Value);
            using (var insert = Command("INSERT INTO type_option VALUES ($type, $month, $codes)", "$type", "$month", "$codes"))
            {
                foreach (var type in types.OrderBy(t => t.Key, StringComparer.Ordinal))
                    Run(insert, type.Key, type.Min(t => t.From), string.Join(' ', type.SelectMany(t => t.Codes).Where(options.Contains).Distinct().Order(StringComparer.Ordinal)));
            }
        }
    }
}
