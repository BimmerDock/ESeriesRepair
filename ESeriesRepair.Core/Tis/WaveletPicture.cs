using System.Buffers.Binary;
using System.IO.Compression;

namespace ESeriesRepair.Core.Tis;

/// <summary>
/// The packing of shaded pictures: a wavelet picture of three or four steps. The numbers of a band stand in small
/// groups on every second row or column; each group is a point of a pyramid, stored as its place in the count of
/// all points with the same sum of amounts, together with that sum and a strength of 16 steps.
/// </summary>
static class WaveletPicture
{
    /// <summary>How many numbers belong to a group, band by band from the finest on.</summary>
    static readonly int[] GroupSizes = [8, 8, 4, 4, 4, 2, 2, 2, 1, 1, 1];

    const int MaxSum = 200;

    /// <summary>The number of points with <c>size</c> whole numbers whose amounts add up to <c>sum</c>.</summary>
    static readonly long[,] Points = CountPoints();

    /// <summary>Halves of the four filters, from the middle outwards; the second pair is scaled by the root of 2.</summary>
    static readonly float[][] Low =
    [
        [0.8167806f, 0.44030172f, -0.054836925f, -0.08674832f],
        [0.6f, 0.25f, -0.05f],
    ];

    static readonly float[][] High =
    [
        [0.7875138f, 0.38697186f, -0.09306926f, -0.033418473f, 0.05286577f],
        [0.60714287f, 0.2607143f, -0.053571429f, -0.010714286f],
    ];

    sealed record Band(int Width, int Height)
    {
        public float[] Values { get; } = new float[Width * Height];
    }

    public static byte[] Read(ReadOnlySpan<byte> data, int width, int height)
    {
        // Some large pictures name a length that is a little more than there is
        int length = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data), (uint)data.Length - 4);
        var input = new Input(data.Slice(4, length).ToArray());

        bool sameStrength = input.Byte() != 0;
        int steps = input.Byte();
        int filter = input.Byte();
        if (steps is not (3 or 4) || filter > 1) throw new InvalidDataException("Unknown kind of wavelet picture");

        // The bands of every step: across, down, both (left out in the finest step); what is left is the small picture
        var bands = new List<Band[]>();
        int w = width, h = height;
        for (int i = 0; i < steps; i++)
        {
            int wide = (w + 1) / 2, high = (h + 1) / 2;
            bands.Add([new Band(w / 2, high), new Band(wide, h / 2), new Band(w / 2, h / 2)]);
            (w, h) = (wide, high);
        }
        var small = new Band(w, h);
        Band[] coded = [.. bands.SelectMany((b, i) => i == 0 ? b.Take(2) : b)];

        var down = new bool[coded.Length];
        var bits = new BitInput(input.Data, input.At);
        for (int i = 0; i < down.Length; i++) down[i] = bits.Read(1) != 0;
        input.At = bits.End;

        var amount = new int[coded.Length];
        var range = new float[coded.Length];
        var scale = new float[coded.Length];
        for (int i = 0; i < coded.Length; i++)
        {
            amount[i] = input.Word();
            range[i] = (short)input.Word() / 32f;
            scale[i] = (short)input.Word() / 32f;
        }
        int upper = input.Word(), lower = input.Word() - upper;

        for (int i = 0; i < coded.Length; i++)
        {
            float step = amount[i] == 0 ? 0 : range[i] / amount[i] * scale[i];
            if (GroupSizes[i] == 1) ReadSingles(input, coded[i], amount[i], step, down[i]);
            else ReadGroups(input, coded[i], GroupSizes[i], step, down[i], sameStrength);
        }

        float middle = (upper + lower) / 2f, half = (upper - lower) / 2f;
        for (int x = 0; x < small.Width; x++)
            for (int y = 0; y < small.Height; y++)
                small.Values[y * small.Width + x] = Math.Min(Math.Max((input.Byte() - 127) * half / 127 + middle, lower), upper);

        for (int i = steps - 1; i >= 0; i--)
        {
            small = Join(small, bands[i], new Band(SizeAt(width, i), SizeAt(height, i)), filter);
        }
        return [.. small.Values.Select(v => (byte)Math.Clamp(v, 0f, 255f))];
    }

    static int SizeAt(int size, int step)
    {
        for (; step > 0; step--) size = (size + 1) / 2;
        return size;
    }

    /// <summary>How many groups a band has: two for every started block of two rows (or columns) of groups.</summary>
    static int GroupCount(Band band, int size, bool down) => down
        ? (band.Height + 2 * size - 1) / (2 * size) * band.Width * 2
        : (band.Width + 2 * size - 1) / (2 * size) * band.Height * 2;

    static void ReadGroups(Input input, Band band, int size, float step, bool down, bool sameStrength)
    {
        int count = GroupCount(band, size, down);
        byte[] sums = input.Unpack(count);
        var strengths = new int[count];
        if (!sameStrength)
        {
            var bits = new BitInput(input.Data, input.At);
            for (int i = 0; i < count; i++)
            {
                if ((sums[i] & 0x80) != 0) strengths[i] = (int)bits.Read(4);
                sums[i] &= 0x7F;
            }
            input.At = bits.End;
        }

        var places = new BitInput(input.Unpack(5 * count), 0);
        var group = new int[size];
        int number = 0;
        int along = down ? band.Width : band.Height, across = down ? band.Height : band.Width;
        for (int block = 0; block < across; block += 2 * size)
            for (int line = 0; line < along; line++)
                for (int second = 0; second < 2; second++, number++)
                {
                    int sum = sums[number];
                    ReadPoint(group, (long)places.Read(PlaceBits(size, sum)), sum);
                    float factor = step / ((16 - strengths[number]) / 16f);
                    for (int i = 0; i < size; i++)
                    {
                        int place = block + second + 2 * i;
                        if (place >= across) break;
                        band.Values[down ? place * band.Width + line : line * band.Width + place] = group[i] * factor;
                    }
                }
    }

    static void ReadSingles(Input input, Band band, int amount, float step, bool down)
    {
        int count = GroupCount(band, 1, down);
        int levels = 2 * amount + 1;
        int width = (BitsFor(levels) + 7) / 8 * 8;
        var numbers = new BitInput(input.Unpack(5 * count), 0);
        for (int x = 0; x < band.Width; x++)
            for (int y = 0; y < band.Height; y++)
                band.Values[y * band.Width + x] = ((long)numbers.Read(width) % levels - amount) * step;
    }

    static int PlaceBits(int size, int sum) => sum > MaxSum ? throw new InvalidDataException("Sum out of range") : BitsFor(Points[size, sum]);

    static int BitsFor(long count)
    {
        int bits = 0;
        while (1L << bits < count) bits++;
        return bits;
    }

    static long[,] CountPoints()
    {
        var points = new long[9, MaxSum + 1];
        for (int size = 0; size <= 8; size++) points[size, 0] = 1;
        for (int size = 1; size <= 8; size++)
            for (int sum = 1; sum <= MaxSum; sum++)
                points[size, sum] = points[size - 1, sum] + points[size - 1, sum - 1] + points[size, sum - 1];
        return points;
    }

    /// <summary>
    /// The point with this place in the count. For each number the points with a 0 come first, then those with
    /// 1, -1, 2, -2 and so on, each time as many as the numbers left over can still form.
    /// </summary>
    internal static void ReadPoint(Span<int> point, long place, int sum)
    {
        point.Clear();
        int left = sum;
        long before = 0;
        for (int i = 0; i < point.Length && left > 0 && place != before; i++)
        {
            int rest = point.Length - i - 1;
            long here = Points[rest, left];
            if (before + here > place) continue; // a 0
            before += here;
            int size = 1;
            while (size < left && before + 2 * Points[rest, left - size] <= place) before += 2 * Points[rest, left - size++];
            here = Points[rest, left - size];
            if (before + here > place) point[i] = size;
            else
            {
                point[i] = -size;
                before += here;
            }
            left -= size;
        }

        // What is left over belongs to the last number
        if (left > 0) point[^1] = left;
    }

    // Puts a step together again: first the rows, then the columns, the low part and the high part of each

    static Band Join(Band small, Band[] bands, Band target, int filter)
    {
        float scale = filter == 1 ? MathF.Sqrt(2) : 1;
        float[] low = [.. Low[filter].Select(v => v * scale)];
        float[] high = [.. High[filter].Select((v, i) => (i % 2 == 0 ? v : -v) * scale)];

        var left = new Band(small.Width, target.Height);
        var right = new Band(bands[0].Width, target.Height);
        Spread(small, left, low, false, true);
        Spread(bands[1], left, high, true, true);
        Spread(bands[0], right, low, false, true);
        Spread(bands[2], right, high, true, true);
        Spread(left, target, low, false, false);
        Spread(right, target, high, true, false);
        return target;
    }

    /// <summary>Adds a band, spread to every second place and filtered, to the target; the edges are mirrored.</summary>
    static void Spread(Band source, Band target, float[] half, bool odd, bool down)
    {
        int count = down ? source.Height : source.Width;
        int size = down ? target.Height : target.Width;
        int lines = down ? target.Width : target.Height;
        if (count == 0) return;
        int stepIn = down ? source.Width : 1, stepOut = down ? target.Width : 1;
        int lineIn = down ? 1 : source.Width, lineOut = down ? 1 : target.Width;
        int shift = odd ? 1 : 0;
        int reach = half.Length - 1;

        // Where the mirror stands: on the last value, or between it and the one that is not there
        bool evenSize = size % 2 == 0;
        int mirrorStart = odd ? -1 : 0;
        int mirrorEnd = odd == evenSize ? 2 * count - 2 : 2 * count - 1;

        for (int i = 0; i < size; i++)
            for (int near = -reach; near <= reach; near++)
            {
                int from = i - shift + near;
                if ((from & 1) != 0) continue;
                from >>= 1;
                if (from < 0) from = mirrorStart - from;
                else if (from >= count) from = mirrorEnd - from;
                from = Math.Clamp(from, 0, count - 1);
                float factor = half[Math.Abs(near)];
                for (int line = 0; line < lines; line++)
                    target.Values[line * lineOut + i * stepOut] += source.Values[line * lineIn + from * stepIn] * factor;
            }
    }

    sealed class Input(byte[] data)
    {
        public byte[] Data => data;
        public int At { get; set; }

        public int Byte() => data[At++];

        public int Word() => data[At++] << 8 | data[At++];

        /// <summary>The next zlib block, which gives at most <paramref name="length"/> bytes; what it lacks stays 0.</summary>
        public byte[] Unpack(int length)
        {
            int packed = Word();
            var result = new byte[length];
            using var zlib = new ZLibStream(new MemoryStream(data, At, packed), CompressionMode.Decompress);
            zlib.ReadAtLeast(result, length, throwOnEndOfStream: false);
            At += packed;
            return result;
        }
    }

    /// <summary>Reads bits, the lowest of each byte first.</summary>
    sealed class BitInput(byte[] data, int start)
    {
        long _at = 8L * start;

        /// <summary>The first byte not touched yet.</summary>
        public int End => (int)((_at + 7) / 8);

        public ulong Read(int count)
        {
            ulong value = 0;
            for (int i = 0; i < count; i++, _at++)
                value |= (ulong)(data[_at >> 3] >> (int)(_at & 7) & 1) << i;
            return value;
        }
    }
}
