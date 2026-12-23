using System.Buffers.Binary;

namespace ESeriesRepair.Core.Tis;

/// <summary>
/// A grey picture of the old TIS (an .ITW file). There are two ways of packing in use: line drawings are stored
/// with a list of colours and run lengths, all others as a wavelet picture.
/// </summary>
public sealed record TisPicture(int Width, int Height, byte[] Pixels)
{
    const uint Magic = 0x4954575F; // "ITW_"
    const int HeaderLength = 14;
    const int Wavelet = 0x300, Drawing = 0x400;

    /// <summary>The largest side taken for real; the pictures of the disc are far below it.</summary>
    const int MaxSide = 8192;

    /// <summary>Unpacks a picture. Throws <see cref="InvalidDataException"/> when it is damaged or not known.</summary>
    public static TisPicture Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderLength || BinaryPrimitives.ReadUInt32BigEndian(file) != Magic)
            throw new InvalidDataException("Not a picture of the old TIS");
        int width = BinaryPrimitives.ReadUInt16BigEndian(file[6..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(file[8..]);
        int packing = BinaryPrimitives.ReadUInt16BigEndian(file[12..]);
        if (width is 0 or > MaxSide || height is 0 or > MaxSide) throw new InvalidDataException("Picture size out of range");

        try
        {
            byte[] pixels = packing switch
            {
                Wavelet => WaveletPicture.Read(file[HeaderLength..], width, height),
                Drawing => DrawingPicture.Read(file[HeaderLength..], width, height),
                _ => throw new InvalidDataException($"Unknown packing {packing:X}"),
            };
            return new TisPicture(width, height, pixels);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Damaged picture", e);
        }
    }
}
