using System.Buffers.Binary;
using System.Text;

namespace ESeriesRepair.Tests;

/// <summary>A tiny disc of the old TIS with made-up content: no BMW data belongs into the repository.</summary>
public sealed class MadeUpTis
{
    /// <summary>Four white pixels above four black ones.</summary>
    public static readonly byte[] Picture = PictureOf();

    public MadeUpTis(string folder)
    {
        Folder = Path.Combine(folder, "OLD", "TIS");
        foreach (string name in new[] { "DATA", "DOCS", Path.Combine("GRAFIK", "1", "02") })
            Directory.CreateDirectory(Path.Combine(Folder, name));
        File.WriteAllText(Path.Combine(Folder, "LABEL"), "VERSION=3.0\r\nDATE=12/2007\r\n");
        File.WriteAllBytes(Path.Combine(Folder, "GRAFIK", "1", "02", "03.itw"), Picture);

        // The first is in ISTA too, the second only here and only for one engine, the last for a car that is not ours
        Document(1, 200, "3411000", "Replacing the widget", @"\pard Old text.\par");
        Document(2, 200, "3411555", "Greasing the gadget", """
            \trowd\trleft0\cellx2000\cellx9000 \pard\intbl \b 34\plain  \b 11\plain  \b 555\cell \pard\intbl \b Greasing the gadget\cell \row
            \trowd\trleft0\cellx7000\cellx16000 \pard\intbl N:GRAFIK\\1\\02\\03.itw;11.005cm;8.324cm;TIFF;\cell \pard\intbl First \strike replace the widget\plain  and read \strike the rain\plain .\cell \row
            """);
        Document(3, 100, "340102003", "Stopping in the rain", @"\pard Brake\tabEarlier than in the sun.\par");
        Document(9, 1300, " ", "List of tools", @"\pard \b List of tools\plain\par\pard Hammer\par");
        Document(10, 1300, " ", "List of tools", @"\pard \b List of tools\plain\par\pard Tongs\par");
        Document(4, 1600, " ", "inspection I, AA11, valid from: 09 2004", Sheet);
        Document(5, 1600, " ", "inspection I, AA12, valid from: 03 2007", Sheet);
        Document(6, 200, "3411666", "Polishing the gadget", @"\pard Newer.\par");
        // The disc forgot the cars of these; ISTA knows the type of the first
        Document(7, 1600, " ", "inspection II, AA12, valid from: 03 2008", Sheet);
        Document(8, 1600, " ", "inspection II, 9999, valid from: 09 1987", Sheet);
        Car(1, 11, 21, 31, 0, 999999);
        Car(1, 11, 22, 32, 0, 999999);
        Car(2, 11, 21, 31, 0, 999999);
        Car(4, 11, 21, 31, 200409, 200508);
        Car(5, 11, 22, 32, 200703, 999999);
        Car(6, 12, 21, 31, 0, 999999);

        File.WriteAllBytes(Path.Combine(Folder, "DATA", "TIS.DMP"), Pack([.. "made up"u8,
            .. Table("TINFO_FILE", ["INFOOBJ_ID", "INFO_FILENAME"], files), .. Table("TINFO_OBJEKT", ["INFOOBJ_ID", "DOKART_ID", "INFOOBJ_KZ", "TITEL"], documents),
            .. Table("THOTSPOT", ["INFOOBJ_ID_V", "HOTSPOT_NR", "INFOOBJ_ID_N"], [[2, 1, 1], [2, 2, 3]]),
            // Two tops with negative numbers, a symptom below each, one for a car that is not ours, and a list of drawings
            .. Table("TZUWEGKNOTEN", ["ZUWEG_ID", "KNOTEN_ID", "VATER_ID", "KNOTEN_SORT", "KNOTEN_BEZ"], [[1, -1, 0, 100, "parts"], [1, -2, 0, 200, "noticed"], [1, 7, -2, 20, "squeaks . . ."], [1, 8, -2, 10, "too wet"],
                [1, 9, -2, 30, "too small"], [1, 104, -1, 10, "gadget"], [2, 7, 0, 10, "Drawing"]]),
            .. Table("TSYREFALL", ["KNOTEN_ID", "INFOOBJ_ID"], [[-2, 1], [-2, 2], [-2, 3], [-2, 6], [7, 1], [7, 2], [8, 3], [9, 6], [-1, 2], [-1, 9], [104, 2]]),
            .. Table("TBENENNUNG", ["KEY", "BENENNUNG"], [[11, "E87"], [12, "R56"], [21, "N52TU"], [22, "N43"], [31, "130i"], [32, "118i"], [41, "TOUR"], [42, "AUT"]]),
            .. Table("TFZGREFBR", ["INFOOBJ_ID", "BAUREIHE_ID", "MODELL_ID", "MOTOR_ID", "PRODDAT_AB", "PRODDAT_BIS", "KAROSSERIE_ID", "GETRIEBE_ID"], cars)]));
    }

    const string Sheet = @"\pard Chassis number \v --FGSTNR--\plain\par\pard\li500\fi-500 O\tab Check the widget\par";

    readonly List<object[]> files = [], documents = [], cars = [];

    public string Folder { get; }

    void Document(int id, int kind, string number, string title, string text)
    {
        files.Add([id, $"{id:00}"]);
        documents.Add([id, kind, number, title]);
        File.WriteAllBytes(Path.Combine(Folder, "DOCS", $"{id:00}.RTF"), Pack(Encoding.Latin1.GetBytes($@"{{\rtf1{{\fonttbl{{\f0 Arial;}}{{\f1 Symbol;}}}}\sectd {text}}}")));
    }

    void Car(int document, int chassis, int engine, int model, int from, int to) => cars.Add([document, chassis, model, engine, from, to, 41, 42]);

    // ---- The files of the disc -----------------------------------------------------------------------------------

    static byte[] Table(string name, string[] columns, IEnumerable<object[]> rows)
    {
        var file = new List<byte>(Encoding.ASCII.GetBytes($"\nINSERT INTO \"{name}\" ({string.Join(", ", columns.Select(c => $"\"{c}\""))}) VALUES (:1)\n"));
        file.AddRange(Word(columns.Length));
        file.AddRange(new byte[4 * columns.Length + 2]);
        foreach (object value in rows.SelectMany(r => r))
        {
            byte[] bytes = value is int number ? Number(number) : Encoding.Latin1.GetBytes((string)value);
            file.AddRange(Word(bytes.Length));
            file.AddRange(bytes);
        }
        file.AddRange(Word(0xFFFF));
        return [.. file];
    }

    static byte[] Word(int value) => [(byte)value, (byte)(value >> 8)];

    /// <summary>A number as Oracle stores it: how many pairs of digits, then the pairs without zeros at the end.</summary>
    static byte[] Number(int value)
    {
        if (value == 0)
            return [0x80];
        // Only small ones are needed
        if (value < 0)
            return [0x3E, (byte)(101 + value), 102];
        var pairs = new List<byte>();
        for (; value > 0; value /= 100)
            pairs.Insert(0, (byte)(value % 100 + 1));
        int size = pairs.Count;
        while (pairs[^1] == 1)
            pairs.RemoveAt(pairs.Count - 1);
        return [(byte)(0xC0 + size), .. pairs];
    }

    static byte[] PictureOf()
    {
        // The colours; a run (8) and four single pixels (11); how long the run is, as a power of two
        byte[] data = [2, 255, 0, .. Coded([(8, 1), (11, 4)], 5, 0b11110), .. Coded([(2, 1)], 1, 0)];
        return [.. "ITW_"u8, 0, 0, 0, 4, 0, 2, 0, 0, 4, 0, .. data];

        static byte[] Coded((byte Value, float Weight)[] values, int bits, byte code)
        {
            byte[] block = new byte[4 + 8 * values.Length + 4 + 1];
            BinaryPrimitives.WriteInt32LittleEndian(block, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                block[4 + 8 * i] = values[i].Value;
                BinaryPrimitives.WriteSingleLittleEndian(block.AsSpan(8 + 8 * i), values[i].Weight);
            }
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(block.Length - 5), bits);
            block[^1] = code;
            return [0, 0, 0, (byte)block.Length, .. block];
        }
    }

    /// <summary>Packs like "compress" of Unix.</summary>
    public static byte[] Pack(byte[] data)
    {
        const int Most = 12;
        var file = new List<byte> { 0x1F, 0x9D, 0x80 | Most };
        var known = new Dictionary<(int, byte), int>();
        var group = new List<int>();
        int bits = 9, next = 257, count = 0;
        for (int i = 0; i < data.Length;)
        {
            int code = data[i++];
            while (i < data.Length && known.TryGetValue((code, data[i]), out int longer))
                (code, i) = (longer, i + 1);
            if (i < data.Length && 257 + known.Count < 1 << Most)
                known[(code, data[i])] = 257 + known.Count;
            group.Add(code);
            // The reader knows an entry one code later
            if (count++ > 0 && next < 1 << Most)
                next++;
            bool isWider = next >= 1 << bits && bits < Most;
            if (group.Count == 8 || isWider)
                Flush(isWhole: true);
            if (isWider)
                bits++;
        }
        Flush(isWhole: false);
        return [.. file];

        void Flush(bool isWhole)
        {
            var bytes = new byte[isWhole && group.Count > 0 ? bits : (group.Count * bits + 7) / 8];
            for (int bit = 0; bit < group.Count * bits; bit++)
                bytes[bit / 8] |= (byte)((group[bit / bits] >> bit % bits & 1) << bit % 8);
            file.AddRange(bytes);
            group.Clear();
        }
    }
}
