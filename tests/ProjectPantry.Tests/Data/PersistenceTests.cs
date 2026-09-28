using Microsoft.Data.Sqlite;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Data;

/// <summary>DB-08: data written in one "app session" is still there in the next.</summary>
public class PersistenceTests
{
    [Fact]
    public async Task Data_SurvivesReopeningTheDatabase()
    {
        using var test = await TestDatabase.CreateAsync();

        // Session 1: write everything, then drop all connections as if the app closed.
        var ingredient = await new IngredientRepository(test.Factory).AddAsync(new IngredientEntity { Name = "Rice" });
        await new InventoryRepository(test.Factory).AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id, Quantity = 500 });
        await new UserSettingsRepository(test.Factory).SetAsync("Theme", "Dark");
        SqliteConnection.ClearAllPools();

        // Session 2: brand-new factory and service pointed at the same file.
        var reopened = new PantryDbContextFactory(test.FilePath);
        await new DatabaseService(reopened).InitializeAsync();

        var rice = await new IngredientRepository(reopened).GetByNameAsync("rice");
        Assert.NotNull(rice);
        var stock = await new InventoryRepository(reopened).GetByIngredientIdAsync(rice.Id);
        Assert.Equal(500, Assert.Single(stock).Quantity);
        Assert.Equal("Dark", await new UserSettingsRepository(reopened).GetAsync("Theme"));
    }
}
