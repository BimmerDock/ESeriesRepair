using System.Collections.Concurrent;
using BimmerDock.Ista;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Core.Library;

/// <summary>What all that write into a library have in common.</summary>
abstract class LibraryWriter(SqliteConnection connection, IProgress<BuildProgress>? progress, CancellationToken cancel)
{
    protected SqliteConnection Connection { get; } = connection;

    protected CancellationToken Cancel { get; } = cancel;

    protected List<BuildProblem> Problems { get; } = [];

    /// <summary>The numbers of the fits by what they say.</summary>
    protected Dictionary<string, int> Fits { get; } = [];

    protected void StoreProblems()
    {
        using var insert = Command("INSERT INTO problem VALUES ($item, $message)", "$item", "$message");
        foreach (var problem in Problems)
            Run(insert, problem.Item, problem.Message);
    }

    /// <summary>The number of a fit in the library; 0: every car.</summary>
    protected int NumberOf(CarFit? fit)
    {
        if (fit == null)
            return 0;
        string data = fit.Write();
        if (!Fits.TryGetValue(data, out int number))
        {
            Fits[data] = number = Fits.Count + 1;
            using var insert = Command("INSERT INTO fit VALUES ($id, $data)", "$id", "$data");
            Run(insert, number, data);
        }
        return number;
    }

    /// <summary>Reads and prepares on all cores; storing happens here, on the calling thread.</summary>
    protected void InParallel<T, TResult>(BuildPhase phase, IReadOnlyList<T> items, Func<T, string> nameOf, Func<T, TResult> prepare, Action<TResult> store, int threads = 0, int ahead = 128)
    {
        Report(phase, 0, items.Count);
        using var queue = new BlockingCollection<TResult>(ahead);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var failed = new ConcurrentBag<BuildProblem>();
        var reading = Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(items, new ParallelOptions { CancellationToken = stop.Token, MaxDegreeOfParallelism = threads > 0 ? threads : Environment.ProcessorCount }, item =>
                {
                    try
                    {
                        queue.Add(prepare(item), stop.Token);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or SqliteException)
                    {
                        failed.Add(new BuildProblem(nameOf(item), ex.Message));
                    }
                });
            }
            finally
            {
                queue.CompleteAdding();
            }
        }, CancellationToken.None);
        try
        {
            int done = 0;
            foreach (var item in queue.GetConsumingEnumerable(Cancel))
            {
                store(item);
                if (++done % 50 == 0)
                    Report(phase, done, items.Count);
            }
            reading.GetAwaiter().GetResult();
        }
        finally
        {
            stop.Cancel();
            try { reading.Wait(CancellationToken.None); } catch (AggregateException) { }
        }
        Problems.AddRange(failed.OrderBy(f => f.Item, StringComparer.Ordinal));
    }

    /// <summary>The share of each phase in the time.</summary>
    protected abstract double[] Shares { get; }

    double reached;

    protected void Report(BuildPhase phase, int done, int total)
    {
        // Never backwards: the documents come in two parts
        reached = Math.Max(reached, Shares.Take((int)phase).Sum() + Shares[(int)phase] * (total == 0 ? 1 : (double)done / total));
        progress?.Report(new BuildProgress(phase, done, total, reached));
    }

    protected void Execute(string sql)
    {
        using var command = Connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    protected SqliteCommand Command(string sql, params string[] parameters)
    {
        var command = Connection.CreateCommand();
        command.CommandText = sql;
        foreach (string name in parameters)
            command.Parameters.Add(new SqliteParameter { ParameterName = name });
        return command;
    }

    static void Bind(SqliteCommand command, object?[] values)
    {
        for (int i = 0; i < values.Length; i++)
            command.Parameters[i].Value = values[i] ?? DBNull.Value;
    }

    protected static void Run(SqliteCommand command, params object?[] values)
    {
        Bind(command, values);
        command.ExecuteNonQuery();
    }

    protected static object? Scalar(SqliteCommand command, params object?[] values)
    {
        Bind(command, values);
        return command.ExecuteScalar();
    }
}
