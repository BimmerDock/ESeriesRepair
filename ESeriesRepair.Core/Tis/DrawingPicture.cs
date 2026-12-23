using System.Buffers.Binary;

namespace ESeriesRepair.Core.Tis;

/// <summary>
/// The packing of line drawings: a list of the grey values in use, then two Huffman-coded rows of numbers.
/// The first row says "one pixel of colour n" or "a run of colour n", the second how long each run is.
/// </summary>
static class DrawingPicture
{
    /// <summary>Numbers below this many (after the colours) name a run, all others a single pixel.</summary>
    const int RunNumbers = 8;

    public static byte[] Read(ReadOnlySpan<byte> data, int width, int height)
    {
        int colours = data[0];
        ReadOnlySpan<byte> grey = data.Slice(1, colours);
        int at = 1 + colours;
        byte[] steps = Unpack(Next(data, ref at)), lengths = Unpack(Next(data, ref at));

        // Runs come as "the colour, from 8 on" and singles as "the colour, from 8 + the number of colours on"
        var pixels = new byte[width * height];
        int done = 0, run = 0;
        foreach (byte step in steps)
        {
            if (done >= pixels.Length) break;
            if (step >= colours + RunNumbers)
            {
                pixels[done++] = grey[step - colours - RunNumbers];
                continue;
            }
            int length = Math.Min(1 << Math.Min((int)lengths[run++], 30), pixels.Length - done);
            pixels.AsSpan(done, length).Fill(grey[step - RunNumbers]);
            done += length;
        }
        return done == pixels.Length ? pixels : throw new InvalidDataException("The picture ends too early");
    }

    static ReadOnlySpan<byte> Next(ReadOnlySpan<byte> data, ref int at)
    {
        int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data[at..]));
        ReadOnlySpan<byte> block = data.Slice(at + 4, length);
        at += 4 + length;
        return block;
    }

    /// <summary>One Huffman-coded row: the values with their weights, the number of bits, then the bits.</summary>
    internal static byte[] Unpack(ReadOnlySpan<byte> block)
    {
        if (block.Length < 4) return [];
        int count = BinaryPrimitives.ReadInt32LittleEndian(block);
        if (count is <= 0 or > 256) return [];

        // Leaves first; the tree joins the two lightest until one is left, of equal ones the earlier first
        var value = new byte[2 * count];
        var left = new int[2 * count];
        var right = new int[2 * count];
        var open = new List<(int Node, float Weight)>(count);
        for (int i = 0; i < count; i++)
        {
            value[i] = block[4 + 8 * i];
            open.Add((i, BinaryPrimitives.ReadSingleLittleEndian(block[(8 + 8 * i)..])));
        }
        open = [.. open.OrderBy(n => n.Weight)];
        int nodes = count;
        while (open.Count > 1)
        {
            (left[nodes], right[nodes]) = (open[0].Node, open[1].Node);
            float weight = open[0].Weight + open[1].Weight;
            open.RemoveRange(0, 2);
            int place = open.FindIndex(n => n.Weight > weight);
            open.Insert(place < 0 ? open.Count : place, (nodes++, weight));
        }

        int start = 4 + 8 * count;
        int bits = BinaryPrimitives.ReadInt32LittleEndian(block[start..]);
        ReadOnlySpan<byte> coded = block[(start + 4)..];
        bits = Math.Min(bits, coded.Length * 8);
        var result = new List<byte>(Math.Max(bits, 0) / 2);
        int root = nodes - 1, node = root;
        for (int i = 0; i < bits; i++)
        {
            if (count > 1) node = (coded[i >> 3] >> (i & 7) & 1) == 0 ? left[node] : right[node];
            if (node >= count) continue;
            result.Add(value[node]);
            node = root;
        }
        return [.. result];
    }
}
