using System.Buffers.Binary;
using BimmerDock.Ista;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Tests;

/// <summary>A tiny ISTA on disk with made-up content: no BMW data belongs into the repository.</summary>
public sealed class MadeUpIsta : IDisposable
{
    const long Chassis = IstaCars.ChassisProperty, Engine = IstaCars.EngineProperty, Steer = IstaCars.SteeringProperty;
    const long E87 = 11, F30 = 13, N52 = 21, N43 = 22, Left = 31, Xenon = 51, Heater = 52;

    public static readonly byte[] Picture = "not really a picture"u8.ToArray(), Film = "not really a film"u8.ToArray();

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "eseriesrepair-" + Guid.NewGuid().ToString("N"));

    public string Library => Path.Combine(Folder, "library", "repair.replib");

    string Root => Path.Combine(Folder, "ISTA");

    public IstaSource Source => IstaSource.TryOpen(Root)!;

    public MadeUpIsta()
    {
        SQLitePCL.Batteries_V2.Init();
        Directory.CreateDirectory(Path.Combine(Root, "SQLiteDBs"));
        using var index = Create(IstaSource.Index, """
            CREATE TABLE RG_VERSION (SUBSYSTEM TEXT, VERSION TEXT, CREATIONDATE TEXT);
            CREATE TABLE XEP_CHARACTERISTICS (ID INTEGER, PARENTID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_VEHICLES (TYPEKEYID INTEGER, CHARACTERISTICID INTEGER);
            CREATE TABLE VINRANGES (VINBANDFROM TEXT, VINBANDTO TEXT, TYPSCHLUESSEL TEXT, PRODUCTIONDATEYEAR TEXT, PRODUCTIONDATEMONTH TEXT, GEARBOX_TYPE TEXT, VIN17_4_7 TEXT);
            CREATE TABLE XEP_SALAPAS (ID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE STD_TYPEKEY_SA_LINK (VEHICLETYPE_ID INTEGER, SALAPA_OID INTEGER, VERB TEXT, VBA_SOP TEXT, VBA_EOP TEXT);
            CREATE TABLE XEP_INFOOBJECTS (ID INTEGER, CONTROLID INTEGER, IDENTIFIER TEXT, INFOTYPE TEXT, SINUMMER TEXT, DOCNUMBER TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_IOCONTENTS (ID INTEGER, CONTROLID INTEGER, CONTENT_ENGB INTEGER, CHANGEDATE TEXT);
            CREATE TABLE XEP_RULES (ID INTEGER, RULE BLOB);
            CREATE TABLE XEP_RULES_INCLUDE (ID INTEGER NOT NULL, INCLUDED_VALIDITY INTEGER NOT NULL, RULE BLOB, PRIMARY KEY (ID, INCLUDED_VALIDITY));
            CREATE TABLE XEP_REFDOCUMENTS (ID INTEGER, LINKID TEXT, INFOOBJECTCONTROLID INTEGER);
            CREATE TABLE XEP_INFOSEGMENTS (ID INTEGER, CONTENT_ENGB INTEGER, INFORMATIONSFORMAT TEXT);
            CREATE TABLE XEP_REFINFOSEGMENTS (ID INTEGER, LINKID TEXT, BAUSTEINID INTEGER);
            CREATE TABLE XEP_DIAGNOSISOBJECTS (ID INTEGER, HG_NUMMER TEXT, HGUG_NUMMER TEXT, TITLE_ENGB TEXT);
            INSERT INTO XEP_DIAGNOSISOBJECTS VALUES (1, '0', '', 'Service'), (2, '34', NULL, 'Stopping'), (3, '', '3411', 'Front  widgets'), (4, NULL, NULL, 'Something else');
            INSERT INTO RG_VERSION VALUES ('DATABASE', '4.10.10', '2020-07-01');
            INSERT INTO XEP_CHARACTERISTICS VALUES (11, 53088651, 'E87', NULL), (13, 53088651, 'F30', NULL), (21, 53363595, 'N52', NULL), (22, 53363595, 'N43', NULL), (31, 53508235, 'LL', NULL),
                (100, 1, 'AA11', NULL), (101, 1, 'AA12', NULL), (102, 1, 'AA15', NULL);
            INSERT INTO XEP_VEHICLES VALUES (100, 11), (100, 21), (100, 31), (101, 11), (101, 22), (101, 31), (102, 13), (102, 22), (102, 31);
            INSERT INTO VINRANGES VALUES ('VA10000', 'VA10999', 'AA11', '2004', '09', 'M', 'AA11'), ('VA11000', 'VA11999', 'AA12', '2007', '03', 'A', 'AA12'), ('VF10000', 'VF10999', 'AA15', '2013', '01', 'A', 'AA15');
            INSERT INTO XEP_SALAPAS VALUES (51, '522', 'Xenon light'), (52, '536', 'Auxiliary heating');
            INSERT INTO STD_TYPEKEY_SA_LINK VALUES (100, 51, 'O', '2004-09-01 00:00:00', ''), (101, 52, 'O', '2007-03-01 00:00:00', '');
            INSERT INTO XEP_INFOSEGMENTS VALUES (801, 811, 'PIX-PIX-PNG-1'), (802, 812, 'GRA-MP4-MP4-1'), (803, 813, 'PIX-PIX-PNG-1'), (804, 814, 'PIX-PIX-PNG-1');
            """);
        using var texts = Create(IstaSource.Texts, "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        using var common = Create(IstaSource.CommonTexts, "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        using var streams = Create(IstaSource.Pictures, "CREATE TABLE streamdataprimitive (id INTEGER PRIMARY KEY, stream BLOB);");
        Run(streams, "INSERT INTO streamdataprimitive VALUES (811, $0), (812, $1), (814, $0)", Picture, Film);

        // A job for the E87, with a torque for each engine and a tool
        Add(1, "REP", "REP-JOB-A", "3411000", "Replacing the\nwidget", Is(Chassis, E87),
            """<PAGE><STEP>Undo the <HOTSPOT LINKID="H1">sprocket</HOTSPOT></STEP><TOOL LINKID="SWZ-TOOL"/><REFERENCE LINKID="H7" TYPE="SWZ">34&#160;1 050</REFERENCE><REFERENCE LINKID="H8" TYPE="SWZ">99 9 999</REFERENCE><REFERENCE LINKID="H1" TYPE="SWZ">34 1 050</REFERENCE><TOOL LINKID="SWZ-SWZ-SWZ34-1050"/><TOOL LINKID="SWZ-NEWER"/><GRAPHIC LINKID="G1"/><ROW VALIDITYID="7">10 Nm</ROW><ROW VALIDITYID="8">20 Nm</ROW><ROW VALIDITYID="9">30 Nm</ROW></PAGE>""");
        Add(2, "AZD", "AZD-ONE", "AZD-ONE", "Torques of the N52", All(Is(Chassis, E87), Is(Engine, N52)), "<PAGE><MAINGROUPNUMBER>34</MAINGROUPNUMBER><SUBGROUPNUMBER>00</SUBGROUPNUMBER>one</PAGE>");
        Add(3, "AZD", "AZD-TWO", "AZD-TWO", "Torques of the N43", All(Is(Chassis, E87), Is(Engine, N43), Option(Xenon)), "<PAGE>two</PAGE>");
        Add(4, "SWZ", "SWZ-TOOL", "341050", "Puller", All(), "<PAGE>tool</PAGE>");
        Add(5, "REP", "REP-NEWER", "3411000", "For the F30", Is(Chassis, F30), "<PAGE>newer</PAGE>");
        Add(13, "SWZ", "SWZ-NEWER", "342222", "For the F30, but the job needs it", Is(Chassis, F30), "<PAGE>newer tool</PAGE>");
        Add(14, "SWZ", "SWZ-OTHER", "343333", "Only for the F30", Is(Chassis, F30), "<PAGE>other tool</PAGE>");
        // Without a rule: an overview, one that is used, one that is not
        Add(6, "COM", "COM-FLUIDS", "COM-FLUIDS", "Fluids", null, "<PAGE>tool</PAGE>");
        Add(7, "SWS", "SWS-USED", "SWS-USED", "Used", null, "<PAGE>used</PAGE>", siNumber: "00 12 34 (567)");
        Add(8, "SWS", "SWS-UNUSED", "SWS-UNUSED", "Not used", null, "<PAGE>not used</PAGE>");
        // Damaged: no text, no XML, a rule that cannot be read
        Add(9, "TED", "TED-EMPTY", "TED-EMPTY", "Nothing there", All(), null);
        Add(10, "TED", "TED-BROKEN", "TED-BROKEN", "Broken", All(), "<PAGE>");
        Add(11, "TED", "TED-RIDDLE", "TED-RIDDLE", "Riddle", [1, 2], "<PAGE><SPLITTITLE><VALIDITY><BRAND>BMW</BRAND><SERIES>E87</SERIES><BODY>Wagon</BODY></VALIDITY></SPLITTITLE>riddle</PAGE>");
        // Something else that is not for repairs
        Add(12, "ABL", "ABL-TEST", "ABL-TEST", "A test", All(), "<PAGE>test</PAGE>");
        Run(index, "INSERT INTO XEP_REFDOCUMENTS VALUES (1, 'H1', 1002), (1, 'H1', 1003), (1, 'H2,H3', 1007), (1, 'H4', 1005)");
        Run(index, "INSERT INTO XEP_RULES_INCLUDE VALUES (1, 7, $0), (1, 8, $1), (5, 7, $0)", Is(Engine, N52), Is(Chassis, F30));
        Run(index, "INSERT INTO XEP_REFINFOSEGMENTS VALUES (2001, 'G1,G2', 801), (2001, 'G3', 802), (2001, 'G4', 803), (2004, 'G1', 804)");

        void Add(long id, string type, string key, string number, string title, byte[]? rule, string? page, string siNumber = "")
        {
            Run(index, "INSERT INTO XEP_INFOOBJECTS VALUES ($0, $1, $2, $3, $4, $5, $6)", id, 1000 + id, key, type, siNumber, number, title);
            Run(index, "INSERT INTO XEP_IOCONTENTS VALUES ($0, $1, $2, '2019-08-09 10:30:52')", 2000 + id, id, 3000 + id);
            if (rule != null)
                Run(index, "INSERT INTO XEP_RULES VALUES ($0, $1)", id, rule);
            if (page != null)
                Run(texts, "INSERT INTO xmlvalueprimitive VALUES ($0, $1)", $"{3000 + id}", page);
        }
    }

    public void Dispose()
    {
        // A list that the app fills in the background may still be reading
        for (int left = 50; ; left--)
        {
            Core.Library.RepairLibrary.ReleaseFiles();
            try
            {
                Directory.Delete(Folder, recursive: true);
                return;
            }
            catch (IOException) when (left > 0)
            {
                Thread.Sleep(100);
            }
        }
    }

    static byte[] Is(long property, long value) => [0x11, .. Number(property), .. Number(value)];

    static byte[] All(params byte[][] parts) => [1, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    static byte[] Option(long id) => [0x0E, .. Number(id)];

    static byte[] Number(long value)
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(data, value);
        return data;
    }

    SqliteConnection Create(string name, string schema)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Root, "SQLiteDBs", name + ".sqlite"), Pooling = false }.ToString());
        connection.Open();
        Run(connection, schema);
        return connection;
    }

    static void Run(SqliteConnection connection, string sql, params object[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"${i}", values[i]);
        command.ExecuteNonQuery();
    }
}
