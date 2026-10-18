using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Data;

public class DatabaseServiceTests
{
    [Fact]
    public async Task InitializeAsync_CreatesFileAndTables()
    {
        using var test = await TestDatabase.CreateAsync();

        Assert.True(File.Exists(test.FilePath));

        await using var db = test.Factory.CreateDbContext();
        var tables = await db.Database
            .SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'table'")
            .ToListAsync();

        Assert.Contains("Ingredients", tables);
        Assert.Contains("Inventory", tables);
        Assert.Contains("PurchaseHistory", tables);
        Assert.Contains("UserSettings", tables);
    }

    [Fact]
    public async Task InitializeAsync_AppliesAllMigrations()
    {
        using var test = await TestDatabase.CreateAsync();

        await using var db = test.Factory.CreateDbContext();

        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task InitializeAsync_IsSafeToCallTwice()
    {
        using var test = await TestDatabase.CreateAsync();
        var service = new DatabaseService(test.Factory);

        await service.InitializeAsync();

        Assert.True(service.IsInitialized);
    }

    [Fact]
    public void Model_HasNoChangesMissingFromMigrations()
    {
        // Fails if someone edits an entity or PantryDbContext but forgets `dotnet ef migrations add`.
        using var db = new DesignTimePantryDbContextFactory().CreateDbContext([]);

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
