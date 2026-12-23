namespace ESeriesRepair.Core.Tis;

/// <summary>Unpacks the files of the old TIS: they were packed with "compress" of Unix.</summary>
static class Lzw
{
    const int Reset = 256;

    /// <returns>The data as it is when it is not packed.</returns>
    /// <exception cref="InvalidDataException">It is damaged.</exception>
    public static byte[] Unpack(byte[] file)
    {
        if (file.Length < 3 || file[0] != 0x1F || file[1] != 0x9D)
            return file;
        int most = file[2] & 31;
        bool hasReset = (file[2] & 128) != 0;
        if (most is < 9 or > 16)
            throw new InvalidDataException("Unknown packing");
        // Each entry is the entry it continues, and one byte more
        var before = new int[1 << most];
        var last = new byte[1 << most];
        var length = new int[1 << most];
        for (int i = 0; i < 256; i++)
            (last[i], length[i]) = ((byte)i, 1);
        int first = hasReset ? 257 : 256, next = first, bits = 9, previous = -1;
        var result = new byte[Math.Max(file.Length * 4, 256)];
        int size = 0;
        // The codes stand in groups of eight; when their width changes, the rest of the group is left empty
        for (int at = 3; at < file.Length;)
        {
            int width = bits, count = Math.Min(8, (file.Length - at) * 8 / width);
            for (int i = 0; i < count && bits == width; i++)
            {
                int bit = i * width, place = at + (bit >> 3);
                int value = file[place] | (place + 1 < file.Length ? file[place + 1] << 8 : 0) | (place + 2 < file.Length ? file[place + 2] << 16 : 0);
                int code = value >> (bit & 7) & (1 << width) - 1;
                if (hasReset && code == Reset)
                {
                    (next, previous, bits) = (first, -1, 9);
                    break;
                }
                if (code > next || code == next && previous < 0)
                    throw new InvalidDataException("Damaged file");
                int from = code < next ? code : previous, added = length[from] + (code < next ? 0 : 1);
                if (size + added > result.Length)
                    Array.Resize(ref result, Math.Max(result.Length * 2, size + added));
                int end = size + length[from];
                for (int entry = from, to = end - 1; to >= size; entry = before[entry])
                    result[to--] = last[entry];
                if (code == next)
                    result[end] = result[size];
                if (previous >= 0 && next < 1 << most)
                {
                    (before[next], last[next], length[next]) = (previous, result[size], length[previous] + 1);
                    next++;
                }
                size += added;
                previous = code;
                if (next >= 1 << bits && bits < most)
                    bits++;
            }
            at += width;
        }
        return result[..size];
    }
}
