using System.Buffers.Binary;
using System.IO.Compression;

namespace ESeriesRepair.Core.Tis;

/// <summary>Writes grey pictures as PNG, which every viewer can show.</summary>
static class GreyPng
{
    public static byte[] Write(TisPicture picture)
    {
        return File(picture.Width, picture.Height, 8, zlib =>
        {
            var line = new byte[picture.Width + 1];
            for (int y = 0; y < picture.Height; y++)
            {
                var row = picture.Pixels.AsSpan(y * picture.Width, picture.Width);
                // Each pixel as the difference to the one above (2), or as it is in the first row (0)
                line[0] = (byte)(y == 0 ? 0 : 2);
                for (int x = 0; x < row.Length; x++)
                    line[x + 1] = (byte)(row[x] - (y == 0 ? 0 : picture.Pixels[(y - 1) * picture.Width + x]));
                zlib.Write(line);
            }
        });
    }

    static byte[] File(int width, int height, byte bits, Action<Stream> write)
    {
        var target = new MemoryStream();
        target.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        // The type after it is 0: grey
        header[8] = bits;
        Part(target, "IHDR"u8, header);
        var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            write(zlib);
        Part(target, "IDAT"u8, packed.ToArray());
        Part(target, "IEND"u8, []);
        return target.ToArray();
    }

    /// <summary>With 16 greys, enough for a printed page: a scan takes a third of the room.</summary>
    public static byte[] WriteFew(int width, int height, byte[] pixels)
    {
        var lines = new byte[height * (1 + (width + 1) / 2)];
        int at = 0;
        for (int y = 0; y < height; y++)
        {
            // Each pixel as it is (0)
            at++;
            for (int x = 0; x < width; x++)
            {
                int grey = (pixels[y * width + x] + 8) / 17;
                lines[at + x / 2] |= (byte)(x % 2 == 0 ? grey << 4 : grey);
            }
            at += (width + 1) / 2;
        }
        return File(width, height, 4, zlib => zlib.Write(lines));
    }

    static void Part(Stream target, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        target.Write(number);
        target.Write(name);
        target.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Check(data, Check(name, uint.MaxValue)) ^ uint.MaxValue);
        target.Write(number);
    }

    static uint Check(ReadOnlySpan<byte> data, uint value)
    {
        foreach (byte b in data)
        {
            value ^= b;
            for (int i = 0; i < 8; i++)
                value = (value & 1) != 0 ? value >> 1 ^ 0xEDB88320 : value >> 1;
        }
        return value;
    }
}
