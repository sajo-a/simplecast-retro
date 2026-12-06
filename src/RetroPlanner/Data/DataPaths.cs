namespace RetroPlanner.Data;

/// <summary>
/// Decides where the database lives.
/// Default: %LOCALAPPDATA%\RetroPlanner. The exe folder is not used by default because
/// it may be read-only (Program Files) or a temporary folder (exe opened inside a zip).
/// Portable mode: if a file named <see cref="PortableMarker"/> sits beside the exe,
/// data is kept in a "data" folder beside the exe instead.
/// </summary>
internal static class DataPaths
{
    public const string PortableMarker = "RetroPlanner.portable";
    public const string DatabaseFileName = "retroplanner.db";

    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarker));

    public static string DataFolder => IsPortable
        ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppInfo.ShortName);

    public static string DatabasePath => Path.Combine(DataFolder, DatabaseFileName);
}
