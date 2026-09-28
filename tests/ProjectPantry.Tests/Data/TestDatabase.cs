using Microsoft.Data.Sqlite;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Data;

/// <summary>
/// A real, migrated SQLite database in a temp file, deleted on dispose.
/// Uses a file (not :memory:) so tests exercise the same code path as the app,
/// including data surviving across separate contexts.
/// </summary>
internal sealed class TestDatabase : IDisposable
{
    private TestDatabase()
    {
        FilePath = Path.Combine(Path.GetTempPath(), $"pantry-test-{Guid.NewGuid():N}.db");
        Factory = new PantryDbContextFactory(FilePath);
    }

    public string FilePath { get; }

    public PantryDbContextFactory Factory { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        var db = new TestDatabase();
        await new DatabaseService(db.Factory).InitializeAsync();
        return db;
    }

    public void Dispose()
    {
        // SQLite keeps pooled connections open, which locks the file on Windows.
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { FilePath, FilePath + "-wal", FilePath + "-shm" })
        {
            if (File.Exists(file))
                File.Delete(file);
        }
    }
}
