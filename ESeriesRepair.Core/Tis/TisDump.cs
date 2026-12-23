using System.Text;

namespace ESeriesRepair.Core.Tis;

/// <summary>Reads tables out of an export file of an Oracle database (DATA\TIS.DMP), without a database.</summary>
sealed class TisDump(byte[] data)
{
    const int Null = 0xFFFE, End = 0xFFFF;

    /// <summary>A row; the next one uses the same object.</summary>
    public sealed class Row(byte[] data, int columns)
    {
        internal readonly int[] Start = new int[columns];
        internal readonly int[] Length = new int[columns];

        /// <summary>A whole number that is not negative; 0 when there is none.</summary>
        public int Number(int column)
        {
            var bytes = data.AsSpan(Start[column], Length[column]);
            if (bytes.Length == 0 || bytes[0] <= 0x80)
                return 0;
            // The first byte is the size in steps of 100, then come the digits in pairs, each one more than it is
            long value = 0;
            for (int i = 1; i <= bytes[0] - 0xC0; i++)
                value = value * 100 + (i < bytes.Length ? bytes[i] - 1 : 0);
            return value is >= 0 and <= int.MaxValue ? (int)value : 0;
        }

        /// <summary>A whole number that can be negative.</summary>
        public int Signed(int column)
        {
            var bytes = data.AsSpan(Start[column], Length[column]);
            if (bytes.Length == 0 || bytes[0] >= 0x80)
                return Number(column);
            // Everything the other way round, so that the database can sort the bytes
            long value = 0;
            for (int i = 1; i <= 0x3F - bytes[0]; i++)
                value = value * 100 + (i < bytes.Length && bytes[i] <= 101 ? 101 - bytes[i] : 0);
            return value <= int.MaxValue ? (int)-value : 0;
        }

        public string Text(int column) => Encoding.Latin1.GetString(data, Start[column], Length[column]).Trim();
    }

    /// <param name="columns">Those wanted; the numbers of the row are in this order.</param>
    /// <exception cref="InvalidDataException">The table is not there, or not as expected.</exception>
    public IEnumerable<Row> Rows(string table, params string[] columns)
    {
        int insert = data.AsSpan().IndexOf(Encoding.ASCII.GetBytes($"\nINSERT INTO \"{table}\" ("));
        if (insert < 0)
            throw new InvalidDataException($"The table {table} is missing");
        int end = data.AsSpan(insert + 1).IndexOf((byte)'\n') + insert + 1;
        string statement = Encoding.ASCII.GetString(data, insert, end - insert);
        var names = statement[(statement.IndexOf('(') + 1)..statement.IndexOf(')')].Split(',').Select(n => n.Trim(' ', '"')).ToList();
        int at = end + 1;
        if (Word(ref at) != names.Count)
            throw new InvalidDataException($"The table {table} is damaged");
        at += 4 * names.Count;
        if (data[at] == 0 && data[at + 1] == 0)
            at += 2;
        // Where each column of the file goes; -1: not wanted
        var places = names.Select(n => Array.IndexOf(columns, n)).ToArray();
        if (columns.Any(c => !names.Contains(c)))
            throw new InvalidDataException($"The table {table} has other columns");
        return Read(at, places, columns.Length);
    }

    IEnumerable<Row> Read(int at, int[] places, int count)
    {
        var row = new Row(data, count);
        while (true)
        {
            foreach (int place in places)
            {
                int length = Word(ref at);
                if (length == End)
                    yield break;
                if (length == Null)
                    length = 0;
                if (at + length > data.Length)
                    throw new InvalidDataException("The database ends too early");
                if (place >= 0)
                    (row.Start[place], row.Length[place]) = (at, length);
                at += length;
            }
            yield return row;
        }
    }

    int Word(ref int at)
    {
        if (at + 2 > data.Length)
            throw new InvalidDataException("The database ends too early");
        at += 2;
        return data[at - 2] | data[at - 1] << 8;
    }
}
