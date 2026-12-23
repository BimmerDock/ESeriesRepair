using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

/// <param name="Damaged">Texts and pictures that are no longer what was read in, and documents that lack theirs.</param>
public sealed record CheckResult(int Texts, int Pictures, int Damaged);

/// <summary>Reads everything in a library and compares it with the checksum that was stored when it was read in.</summary>
public static class LibraryCheck
{
    /// <summary>So many numbers at a time: small enough for a progress, large enough not to open the file all the time.</summary>
    const int Step = 500;

    /// <summary>SQLite: "database disk image is malformed".</summary>
    internal const int Malformed = 11;

    /// <param name="progress">0…1</param>
    public static CheckResult Run(string path, IProgress<double>? progress, CancellationToken cancel)
    {
        long lost;
        List<(bool IsText, long First)> parts;
        using (var connection = LibraryFormat.Open(path, SqliteOpenMode.ReadOnly, pooled: false))
        {
            lost = Number(connection, "SELECT COUNT(*) FROM document_text t LEFT JOIN content c ON c.id = t.content WHERE c.id IS NULL")
                + Number(connection, "SELECT COUNT(*) FROM document_picture u LEFT JOIN picture p ON p.id = u.picture WHERE p.id IS NULL")
                + Number(connection, "SELECT COUNT(*) FROM document d LEFT JOIN document_text t ON t.document = d.id WHERE t.document IS NULL");
            parts = [.. PartsOf(true, Number(connection, "SELECT COALESCE(MAX(id), 0) FROM content")), .. PartsOf(false, Number(connection, "SELECT COALESCE(MAX(id), 0) FROM picture"))];
        }
        int texts = 0, pictures = 0, damaged = 0, done = 0;
        try
        {
            Parallel.ForEach(parts, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8) }, part =>
            {
                try
                {
                    ReadPart(part.IsText, part.First);
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == Malformed)
                {
                    Interlocked.Increment(ref damaged);
                }
                progress?.Report((double)Interlocked.Increment(ref done) / parts.Count);
            });
        }
        catch (AggregateException ex)
        {
            // One cause is enough: the stick was pulled out, for example
            ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }
        return new CheckResult(texts, pictures, damaged + (int)lost);

        void ReadPart(bool isText, long first)
        {
            using var connection = LibraryFormat.Open(path, SqliteOpenMode.ReadOnly, pooled: false);
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT hash, data FROM {(isText ? "content" : "picture")} WHERE id BETWEEN {first} AND {first + Step - 1}";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                cancel.ThrowIfCancellationRequested();
                Interlocked.Increment(ref isText ? ref texts : ref pictures);
                if (!IsAsStored((byte[])reader[0], (byte[])reader[1], isText))
                    Interlocked.Increment(ref damaged);
            }
        }
    }

    static IEnumerable<(bool, long)> PartsOf(bool isText, long last)
    {
        for (long first = 1; first <= last; first += Step)
            yield return (isText, first);
    }

    static bool IsAsStored(byte[] hash, byte[] data, bool isText)
    {
        try
        {
            return SHA256.HashData(isText ? Encoding.UTF8.GetBytes(LibraryFormat.Unpack(data)) : data).AsSpan().SequenceEqual(hash);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException)
        {
            // It cannot even be unpacked
            return false;
        }
    }

    static long Number(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
