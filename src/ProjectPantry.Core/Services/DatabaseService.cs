using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data;

namespace ProjectPantry.Core.Services;

/// <inheritdoc cref="IDatabaseService"/>
public sealed class DatabaseService(IDbContextFactory<PantryDbContext> contextFactory) : IDatabaseService
{
    public bool IsInitialized { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        try
        {
            // Creates the file and schema on first run, then upgrades it as new migrations are added.
            await db.Database.MigrateAsync(cancellationToken);
        }
        catch
        {
            // A connection left in SQLite's pool keeps the file locked on Windows, so a damaged
            // database couldn't be repaired or replaced while the app offers Retry.
            using var connection = new SqliteConnection(db.Database.GetConnectionString());
            SqliteConnection.ClearPool(connection);
            throw;
        }

        IsInitialized = true;
    }
}
