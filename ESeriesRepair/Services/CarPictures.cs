using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;

namespace ESeriesRepair.Services;

/// <summary>
/// The pictures of the cars from the library of ESeries Wiring, if this PC has one. It is only read. The app has no
/// pictures of its own: they belong to BMW.
/// </summary>
static class CarPictures
{
    public static string LibraryPath { get; } = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AppInfo.LibraryPath))!, "Wiring", "wds.wdslib");

    /// <returns>By chassis; empty when there is no library, or one that we do not understand.</returns>
    public static IReadOnlyDictionary<string, ImageSource> Read(string path)
    {
        var pictures = new Dictionary<string, ImageSource>();
        if (!File.Exists(path))
            return pictures;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT chassis, picture FROM model WHERE picture IS NOT NULL ORDER BY chassis";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (Decode((byte[])reader[1]) is not { } picture)
                    continue;
                foreach (string chassis in reader.GetString(0).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    // Several editions can have one, and some are tiny
                    if (!pictures.TryGetValue(chassis, out var known) || known.Width < picture.Width)
                        pictures[chassis] = picture;
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidCastException or UnauthorizedAccessException)
        {
            Log.Error("The pictures of ESeries Wiring cannot be read", ex);
        }
        return pictures;
    }

    static BitmapImage? Decode(byte[] data)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or OverflowException)
        {
            return null;
        }
    }
}
