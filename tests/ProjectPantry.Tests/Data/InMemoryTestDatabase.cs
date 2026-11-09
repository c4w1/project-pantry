using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data;

namespace ProjectPantry.Tests.Data;

/// <summary>
/// A migrated in-memory SQLite database. One connection stays open for the database's lifetime
/// (closing it would delete the database), and every context shares it, so data survives across
/// the separate contexts repositories create. Migrations run for real, so new migrations are tested too.
/// </summary>
internal sealed class InMemoryTestDatabase : IDbContextFactory<PantryDbContext>, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PantryDbContext> _options;

    private InMemoryTestDatabase()
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = ":memory:",
            ForeignKeys = true,
        }.ToString());
        _connection.Open();
        _options = new DbContextOptionsBuilder<PantryDbContext>().UseSqlite(_connection).Options;
    }

    public static async Task<InMemoryTestDatabase> CreateAsync()
    {
        var db = new InMemoryTestDatabase();
        await using var context = db.CreateDbContext();
        await context.Database.MigrateAsync();
        return db;
    }

    public PantryDbContext CreateDbContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}

/// <summary>A clock tests can set and advance.</summary>
internal sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
