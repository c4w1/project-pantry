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
        // Creates the file and schema on first run, then upgrades it as new migrations are added.
        await db.Database.MigrateAsync(cancellationToken);
        IsInitialized = true;
    }
}
