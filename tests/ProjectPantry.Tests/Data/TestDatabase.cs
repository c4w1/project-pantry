using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>No file and no schema yet, for tests that migrate it themselves.</summary>
    public static TestDatabase CreateEmpty() => new();

    public static async Task<TestDatabase> CreateAsync()
    {
        var db = new TestDatabase();
        await new DatabaseService(db.Factory).InitializeAsync();
        return db;
    }

    /// <summary>
    /// Closes this database's pooled connections, as if the app had exited.
    /// Only this file's pool: ClearAllPools is process-wide and would dispose
    /// connections that tests running in parallel are opening at that moment.
    /// </summary>
    public void ReleaseConnections()
    {
        using var context = Factory.CreateDbContext();
        using var connection = new SqliteConnection(context.Database.GetConnectionString());
        SqliteConnection.ClearPool(connection);
    }

    public void Dispose()
    {
        // SQLite keeps pooled connections open, which locks the file on Windows.
        ReleaseConnections();
        foreach (var file in new[] { FilePath, FilePath + "-wal", FilePath + "-shm" })
        {
            if (File.Exists(file))
                File.Delete(file);
        }
    }
}
