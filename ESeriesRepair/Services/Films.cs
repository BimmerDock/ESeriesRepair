using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Services;

/// <summary>The player of Windows needs a film as a file: it is unpacked into %LOCALAPPDATA%\ESeriesRepair\Films, and removed after a while.</summary>
static class Films
{
    static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    static string Folder { get; } = Path.Combine(AppInfo.DataFolder, "Films");

    /// <returns>The file.</returns>
    public static string Unpack(DocumentPicture film, byte[] data)
    {
        string file = Path.Combine(Directory.CreateDirectory(Folder).FullName, $"film{film.Id}{film.Film}");
        // Another library has other films under the same number
        if (!File.Exists(file) || new FileInfo(file).Length != data.Length)
            File.WriteAllBytes(file, data);
        return file;
    }

    public static void RemoveOld()
    {
        try
        {
            if (!Directory.Exists(Folder))
                return;
            foreach (var file in new DirectoryInfo(Folder).GetFiles("film*").Where(f => f.LastWriteTime < DateTime.Now - MaxAge))
                file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Old films could not be removed", ex);
        }
    }
}
