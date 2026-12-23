using System.Buffers.Binary;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

/// <summary>The file is one of ours, but a part of it is missing or damaged.</summary>
public sealed class LibraryDamagedException() : Exception("The library file is damaged or was not copied completely.");

/// <summary>Takes the library to another PC: it is one file, and what is copied is checked before it replaces anything.</summary>
public static class LibraryFile
{
    public const string Extension = LibraryFormat.Extension;

    const string TemporarySuffix = ".copying";

    /// <summary>What is in the file, after a quick look: ours, and as long as it should be.</summary>
    /// <exception cref="LibraryFormatException">It is not one of ours, or from a newer app.</exception>
    /// <exception cref="LibraryDamagedException">The end is missing.</exception>
    public static IReadOnlyList<LibrarySource> Inspect(string path)
    {
        if (!HasItsLength(path))
            throw new LibraryDamagedException();
        try
        {
            return RepairLibrary.Open(path).Sources;
        }
        finally
        {
            // Else the stick cannot be removed
            RepairLibrary.ReleaseFiles();
        }
    }

    /// <summary>SQLite writes into its header how many pages there are. What is no SQLite file at all is not judged here.</summary>
    static bool HasItsLength(string path)
    {
        Span<byte> header = stackalloc byte[32];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !header.StartsWith("SQLite format 3\0"u8))
            return true;
        int size = BinaryPrimitives.ReadUInt16BigEndian(header[16..]);
        return file.Length >= (size == 1 ? 65536L : size) * BinaryPrimitives.ReadUInt32BigEndian(header[28..]);
    }

    public static bool IsSame(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies a library. The target is only replaced when every text and picture of the copy is undamaged.</summary>
    /// <param name="progress">0…1</param>
    /// <exception cref="LibraryFormatException">It is not one of ours, or from a newer app.</exception>
    /// <exception cref="LibraryDamagedException">The source is damaged, or the copy.</exception>
    public static void Copy(string source, string target, IProgress<double>? progress, CancellationToken cancel)
    {
        const double forCopy = 0.7;
        if (IsSame(source, target))
            throw new ArgumentException("A library cannot be copied onto itself.", nameof(target));
        Inspect(source);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        string temporary = target + TemporarySuffix;
        try
        {
            using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1))
            using (var to = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1))
            {
                long total = from.Length;
                var buffer = new byte[4 << 20];
                for (int read; (read = from.Read(buffer)) > 0;)
                {
                    cancel.ThrowIfCancellationRequested();
                    to.Write(buffer, 0, read);
                    progress?.Report(forCopy * to.Position / total);
                }
                // A stick that is pulled out right afterwards has to have it all
                to.Flush(flushToDisk: true);
            }
            Inspect(temporary);
            if (LibraryCheck.Run(temporary, progress == null ? null : new Rest(progress, forCopy), cancel).Damaged > 0)
                throw new LibraryDamagedException();
            Replace(temporary, target);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == LibraryCheck.Malformed)
        {
            throw new LibraryDamagedException();
        }
        finally
        {
            RepairLibrary.ReleaseFiles();
            // The stick may be gone
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    sealed class Rest(IProgress<double> whole, double from) : IProgress<double>
    {
        public void Report(double value) => whole.Report(from + (1 - from) * value);
    }

    /// <summary>The reader goes on meanwhile: a page that is just being read holds the old library for a moment.</summary>
    internal static void Replace(string temporary, string target)
    {
        for (int attempt = 1; ; attempt++)
        {
            RepairLibrary.ReleaseFiles();
            try
            {
                File.Move(temporary, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 25)
            {
                Thread.Sleep(200);
            }
        }
    }
}
