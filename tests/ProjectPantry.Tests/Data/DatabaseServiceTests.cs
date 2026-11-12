using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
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
        Assert.Contains("SavedRecipes", tables);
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
    public async Task InitializeAsync_UpgradesADatabaseFromBeforeIngredientAliases()
    {
        using var test = TestDatabase.CreateEmpty();
        var receiptId = Guid.NewGuid();

        await using (var old = test.Factory.CreateDbContext())
        {
            await old.Database.GetService<IMigrator>().MigrateAsync("20261018180758_AddReceiptImportPersistence");

            var milk = new IngredientEntity { Name = "Milk" };
            old.Ingredients.Add(milk);
            old.InventoryItems.Add(new InventoryItemEntity { Ingredient = milk, Quantity = 2, Unit = MeasurementUnit.Gallon });
            old.ReceiptImportLedger.Add(new ReceiptImportLedgerEntity
            {
                ImportId = Guid.NewGuid(),
                ReceiptId = receiptId,
                Fingerprint = "from before the upgrade",
                ImportedAt = DateTime.UtcNow
            });
            await old.SaveChangesAsync();

            var pending = await old.Database.GetPendingMigrationsAsync();
            Assert.Contains(pending, migration => migration.EndsWith("_AddIngredientAliases", StringComparison.Ordinal));
        }

        await new DatabaseService(test.Factory).InitializeAsync();

        await using var upgraded = test.Factory.CreateDbContext();
        Assert.Empty(await upgraded.Database.GetPendingMigrationsAsync());
        Assert.Equal("Milk", (await upgraded.Ingredients.SingleAsync()).Name);
        Assert.Equal(2, (await upgraded.InventoryItems.SingleAsync()).Quantity);
        Assert.Equal(receiptId, (await upgraded.ReceiptImportLedger.SingleAsync()).ReceiptId);
        Assert.Empty(await upgraded.IngredientAliases.ToListAsync());

        var aliases = new AliasRepository(test.Factory);
        await aliases.UpsertAsync([new ConfirmedReceiptItem("GV WHL MLK", "Milk")], "Walmart");
        Assert.Equal("Milk", (await aliases.LookupAsync(["GV WHL MLK"], "Walmart"))["GV WHL MLK"].IngredientName);
    }

    [Fact]
    public async Task IngredientAliases_MigrationRunsAfterTheImportPersistenceMigration()
    {
        using var test = await TestDatabase.CreateAsync();
        await using var db = test.Factory.CreateDbContext();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();

        Assert.True(
            applied.FindIndex(migration => migration.EndsWith("_AddIngredientAliases", StringComparison.Ordinal))
            > applied.FindIndex(migration => migration.EndsWith("_AddReceiptImportPersistence", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task InitializeAsync_ReleasesTheFile_WhenItFails()
    {
        // The startup dialog offers Retry, which is only useful if a damaged file can be replaced
        // meanwhile. On Windows a connection left in SQLite's pool keeps the file locked.
        var path = Path.Combine(Path.GetTempPath(), $"pantry-test-{Guid.NewGuid():N}.db");
        await File.WriteAllTextAsync(path, string.Concat(Enumerable.Repeat("this is not a database ", 200)));
        try
        {
            var service = new DatabaseService(new PantryDbContextFactory(path));

            await Assert.ThrowsAnyAsync<Exception>(() => service.InitializeAsync());

            Assert.False(service.IsInitialized);
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                using var connection = new SqliteConnection($"Data Source={path}");
                SqliteConnection.ClearPool(connection);
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void Model_HasNoChangesMissingFromMigrations()
    {
        // Fails if someone edits an entity or PantryDbContext but forgets `dotnet ef migrations add`.
        using var db = new DesignTimePantryDbContextFactory().CreateDbContext([]);

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
