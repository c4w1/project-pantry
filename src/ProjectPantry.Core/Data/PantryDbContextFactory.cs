using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Core.Data;

/// <summary>
/// Creates <see cref="PantryDbContext"/> instances for a given SQLite file.
/// Use one context per operation (create, use, dispose); repositories already do this.
/// Once DI exists (APP-05), register this as the <see cref="IDbContextFactory{TContext}"/> singleton.
/// </summary>
public sealed class PantryDbContextFactory : IDbContextFactory<PantryDbContext>
{
    private readonly DbContextOptions<PantryDbContext> _options;

    public PantryDbContextFactory(string databasePath)
    {
        DatabasePath = databasePath;
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true,
        }.ToString();

        _options = new DbContextOptionsBuilder<PantryDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }

    /// <summary>Full path of the SQLite file this factory opens.</summary>
    public string DatabasePath { get; }

    /// <summary>Factory for the app's real database at <see cref="AppPaths.DatabasePath"/>.</summary>
    public static PantryDbContextFactory CreateDefault() => new(AppPaths.DatabasePath);

    public PantryDbContext CreateDbContext() => new(_options);
}

/// <summary>
/// Used only by the <c>dotnet ef</c> command-line tools when creating migrations.
/// The file path doesn't matter; migrations are generated from the model, not the file.
/// </summary>
public sealed class DesignTimePantryDbContextFactory : IDesignTimeDbContextFactory<PantryDbContext>
{
    public PantryDbContext CreateDbContext(string[] args) =>
        new PantryDbContextFactory("design-time.db").CreateDbContext();
}
