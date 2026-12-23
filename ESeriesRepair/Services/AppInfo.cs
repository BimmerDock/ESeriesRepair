namespace ESeriesRepair.Services;

public static class AppInfo
{
    public const string WebsiteUrl = "https://bimmerdock.com";

    public static string VersionText { get; } = (typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    /// <summary>Per-user data of the app: settings, logs, films that were played. %LOCALAPPDATA%\ESeriesRepair</summary>
    public static string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ESeriesRepair");

    /// <summary>Shared by all users of the PC, next to the data of the other BimmerDock apps.</summary>
    public static string LibraryPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BimmerDock", "Repair", "repair.replib");
}
