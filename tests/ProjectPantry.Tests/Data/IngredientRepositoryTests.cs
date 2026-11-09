using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Tests.Data;

public class IngredientRepositoryTests
{
    [Fact]
    public async Task AddAsync_AssignsIdAndTimestamps_AndTrimsName()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);

        var added = await repo.AddAsync(new IngredientEntity { Name = "  Milk ", Category = "Dairy", DefaultUnit = MeasurementUnit.Milliliter });

        Assert.True(added.Id > 0);
        Assert.Equal("Milk", added.Name);
        Assert.NotEqual(default, added.CreatedAt);
        Assert.Equal(added.CreatedAt, added.UpdatedAt);

        var loaded = await repo.GetByIdAsync(added.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Milk", loaded.Name);
        Assert.Equal("Dairy", loaded.Category);
        Assert.Equal(MeasurementUnit.Milliliter, loaded.DefaultUnit);
    }

    [Fact]
    public async Task AddWithFirstInventoryItemAsync_SavesBothRowsLinked_AndTrimsName()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);

        var added = await repo.AddWithFirstInventoryItemAsync(
            new IngredientEntity { Name = "  Milk ", DefaultUnit = MeasurementUnit.Milliliter },
            new InventoryItemEntity { Quantity = 500, Unit = MeasurementUnit.Milliliter, StorageLocation = StorageLocation.Fridge });

        Assert.True(added.Id > 0);
        Assert.Equal("Milk", added.Name);

        await using var db = test.Factory.CreateDbContext();
        var row = await db.InventoryItems.AsNoTracking().SingleAsync();
        Assert.Equal(added.Id, row.IngredientId);
        Assert.Equal(500, row.Quantity);
    }

    [Fact]
    public async Task AddWithFirstInventoryItemAsync_LeavesNothingBehind_WhenTheRowIsRejected()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);

        // The Quantity >= 0 check constraint rejects the second insert of the transaction.
        await Assert.ThrowsAsync<DbUpdateException>(() => repo.AddWithFirstInventoryItemAsync(
            new IngredientEntity { Name = "Milk" },
            new InventoryItemEntity { Quantity = -1, Unit = MeasurementUnit.Count }));

        await using var db = test.Factory.CreateDbContext();
        Assert.Empty(await db.Ingredients.AsNoTracking().ToListAsync());
        Assert.Empty(await db.InventoryItems.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task GetByNameAsync_IsCaseInsensitive()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);
        await repo.AddAsync(new IngredientEntity { Name = "Brown Rice" });

        var found = await repo.GetByNameAsync(" brown rice ");

        Assert.NotNull(found);
        Assert.Equal("Brown Rice", found.Name);
    }

    [Fact]
    public async Task AddAsync_DuplicateName_Throws()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);
        await repo.AddAsync(new IngredientEntity { Name = "Eggs" });

        await Assert.ThrowsAsync<DbUpdateException>(() => repo.AddAsync(new IngredientEntity { Name = "EGGS" }));
    }

    [Fact]
    public async Task GetAllAsync_ReturnsIngredientsOrderedByName()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);
        await repo.AddAsync(new IngredientEntity { Name = "Tomato" });
        await repo.AddAsync(new IngredientEntity { Name = "apple" });
        await repo.AddAsync(new IngredientEntity { Name = "Basil" });

        var all = await repo.GetAllAsync();

        Assert.Equal(new[] { "apple", "Basil", "Tomato" }, all.Select(i => i.Name));
    }

    [Fact]
    public async Task UpdateAsync_SavesChanges_AndKeepsCreatedAt()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);
        var added = await repo.AddAsync(new IngredientEntity { Name = "Cheese" });
        var createdAt = added.CreatedAt;

        await Task.Delay(20);
        added.Category = "Dairy";
        added.CreatedAt = default; // even if a caller clobbers it, the stored value must survive
        await repo.UpdateAsync(added);

        var loaded = await repo.GetByIdAsync(added.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Dairy", loaded.Category);
        Assert.Equal(createdAt, loaded.CreatedAt);
        Assert.True(loaded.UpdatedAt > createdAt);
    }

    [Fact]
    public async Task UpdateAsync_RejectsStaleSnapshot()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);
        var added = await repo.AddAsync(new IngredientEntity { Name = "Cheese" });
        var stale = await repo.GetByIdAsync(added.Id);
        var current = await repo.GetByIdAsync(added.Id);

        await Task.Delay(20);
        current!.Category = "Dairy";
        await repo.UpdateAsync(current);
        stale!.Category = "Cold foods";

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => repo.UpdateAsync(stale));
        Assert.Equal("Dairy", (await repo.GetByIdAsync(added.Id))!.Category);
    }

    [Fact]
    public async Task DeleteAsync_RemovesIngredientAndItsInventory()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var bread = await ingredients.AddAsync(new IngredientEntity { Name = "Bread" });
        var item = await inventory.AddAsync(new InventoryItemEntity { IngredientId = bread.Id, Quantity = 1 });

        Assert.True(await ingredients.DeleteAsync(bread.Id));

        Assert.Null(await ingredients.GetByIdAsync(bread.Id));
        Assert.Null(await inventory.GetByIdAsync(item.Id));
    }

    [Fact]
    public async Task DeleteAsync_MissingId_ReturnsFalse()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new IngredientRepository(test.Factory);

        Assert.False(await repo.DeleteAsync(12345));
    }
}
