using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

/// <summary>The file is not a library of ours, or one from a newer app.</summary>
public sealed class LibraryFormatException(bool isNewer) : Exception(isNewer ? "The library is from a newer version of the app." : "The file is not a library of ESeries Repair.")
{
    public bool IsNewer { get; } = isNewer;
}

/// <summary>The file format of a library: one SQLite file that holds everything read from ISTA.</summary>
static class LibraryFormat
{
    public const string Extension = ".replib";

    /// <summary>
    /// Raised when the tables change. An update of the app must not cost the user the library: add a step that converts
    /// the older one, since the ISTA may be gone by then.
    /// </summary>
    public const int Version = 1;

    /// <summary>"ESRP" as number: tells our files from other SQLite files.</summary>
    public const int ApplicationId = 0x45535250;

    /// <summary>The numbers of ISTA, the disc of the old TIS and the scanned books in the table "source".</summary>
    public const int Ista = 1, Tis = 2, Books = 3;

    /// <summary>The only language so far.</summary>
    public const string English = "en";

    public const string Schema = """
        CREATE TABLE source (id INTEGER PRIMARY KEY, name TEXT NOT NULL, version TEXT NOT NULL, date TEXT NOT NULL, imported TEXT NOT NULL);
        -- "from" and "to" as yyyyMM, 0 when not known
        CREATE TABLE chassis (code TEXT NOT NULL PRIMARY KEY, first INTEGER NOT NULL, last INTEGER NOT NULL) WITHOUT ROWID;
        CREATE TABLE document (id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE COLLATE NOCASE, source INTEGER NOT NULL, kind INTEGER NOT NULL, number TEXT NOT NULL,
            date TEXT NOT NULL, fit INTEGER NOT NULL, grp TEXT NOT NULL);
        -- Main groups (34) and subgroups (3411)
        CREATE TABLE grp (code TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL) WITHOUT ROWID;
        CREATE INDEX document_number ON document (number);
        -- A document in one language; identical ones share their content
        CREATE TABLE document_text (document INTEGER NOT NULL, language TEXT NOT NULL, title TEXT NOT NULL, variant TEXT NOT NULL, content INTEGER NOT NULL, PRIMARY KEY (document, language)) WITHOUT ROWID;
        CREATE TABLE content (id INTEGER PRIMARY KEY, hash BLOB NOT NULL UNIQUE, data BLOB NOT NULL);
        -- The cars a document or a part of it is for (see CarFit). Number 0 is not in it: every car. One without cars: none of ours
        CREATE TABLE fit (id INTEGER PRIMARY KEY, data TEXT NOT NULL UNIQUE);
        -- The part has the number in the attribute VALIDITYID of the page
        CREATE TABLE part (document INTEGER NOT NULL, part INTEGER NOT NULL, fit INTEGER NOT NULL, PRIMARY KEY (document, part)) WITHOUT ROWID;
        CREATE TABLE link (document INTEGER NOT NULL, link TEXT NOT NULL, target INTEGER NOT NULL, PRIMARY KEY (document, link, target)) WITHOUT ROWID;
        CREATE INDEX link_target ON link (target);
        CREATE TABLE picture (id INTEGER PRIMARY KEY, hash BLOB NOT NULL UNIQUE, film TEXT NOT NULL, data BLOB NOT NULL);
        CREATE TABLE document_picture (document INTEGER NOT NULL, link TEXT NOT NULL, picture INTEGER NOT NULL, PRIMARY KEY (document, link, picture)) WITHOUT ROWID;
        -- What the options and control units in the fits are called, and what each type could be ordered with
        CREATE TABLE equipment (kind INTEGER NOT NULL, code TEXT NOT NULL, name TEXT NOT NULL, PRIMARY KEY (kind, code)) WITHOUT ROWID;
        CREATE TABLE type_option (type TEXT NOT NULL PRIMARY KEY, month INTEGER NOT NULL, codes TEXT NOT NULL) WITHOUT ROWID;
        -- The last seven characters of the chassis numbers, from the first to the last car of each range
        CREATE TABLE vin_type (id INTEGER PRIMARY KEY, code TEXT NOT NULL, vin TEXT NOT NULL, gearbox TEXT NOT NULL, chassis TEXT NOT NULL, engine TEXT NOT NULL,
            steering INTEGER NOT NULL, name TEXT NOT NULL);
        CREATE TABLE vin (first TEXT NOT NULL PRIMARY KEY, last TEXT NOT NULL, type INTEGER NOT NULL, month INTEGER NOT NULL) WITHOUT ROWID;
        CREATE TABLE problem (item TEXT NOT NULL, message TEXT NOT NULL);
        -- The row is the document
        CREATE VIRTUAL TABLE document_search USING fts5 (number, title, body, content='', prefix='2 3', tokenize='unicode61');
        """;

    /// <summary>
    /// The tree of symptoms, only there when it was read from the old TIS. It came after version 1 of the format, but an
    /// app that does not know it can still use the library, so the version stayed.
    /// </summary>
    public const string SymptomSchema = """
        DROP TABLE IF EXISTS symptom_document;
        DROP TABLE IF EXISTS symptom;
        -- In the order they are shown in; parent 0: at the top
        CREATE TABLE symptom (id INTEGER PRIMARY KEY, parent INTEGER NOT NULL, name TEXT NOT NULL);
        CREATE TABLE symptom_document (symptom INTEGER NOT NULL, document INTEGER NOT NULL, PRIMARY KEY (symptom, document)) WITHOUT ROWID;
        """;

    public static SqliteConnection Open(string path, SqliteOpenMode mode, bool pooled = true)
    {
        SQLitePCL.Batteries_V2.Init();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = pooled }.ToString());
        connection.Open();
        return connection;
    }

    public static byte[] Pack(string text)
    {
        using var target = new MemoryStream();
        using (var brotli = new BrotliStream(target, CompressionLevel.Optimal))
            brotli.Write(Encoding.UTF8.GetBytes(text));
        return target.ToArray();
    }

    public static string Unpack(byte[] data)
    {
        using var brotli = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress);
        using var reader = new StreamReader(brotli, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
