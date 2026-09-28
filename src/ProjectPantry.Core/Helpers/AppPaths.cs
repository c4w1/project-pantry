namespace ProjectPantry.Core.Helpers;

/// <summary>Where the app keeps its files on disk.</summary>
public static class AppPaths
{
    /// <summary>
    /// Per-user app data folder, created if missing.
    /// Windows: <c>%LOCALAPPDATA%\ProjectPantry</c>.
    /// </summary>
    public static string DataDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProjectPantry");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>The SQLite database file: <c>%LOCALAPPDATA%\ProjectPantry\pantry.db</c>.</summary>
    public static string DatabasePath => Path.Combine(DataDirectory, "pantry.db");
}
