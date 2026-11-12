using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Tests.Data;

public class InventoryRepositoryTests
{
    private static async Task<(
        InventoryRepository Inventory,
        IngredientEntity Milk)>
        SetUpAsync(
            TestDatabase test)
    {
        var milk =
            await new IngredientRepository(
                    test.Factory)
                .AddAsync(
                    new IngredientEntity
                    {
                        Name = "Milk"
                    });

        return (
            new InventoryRepository(
                test.Factory),
            milk);
    }

    [Fact]
    public async Task AddAsync_ThenGetById_RoundTripsAllFields_AndIncludesIngredient()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var added =
            await inventory.AddAsync(
                new InventoryItemEntity
                {
                    IngredientId = milk.Id,
                    Quantity = 1.5,
                    Unit = MeasurementUnit.Liter,
                    ExpirationDate =
                        new DateOnly(
                            2026,
                            10,
                            5),
                    PurchaseDate =
                        new DateOnly(
                            2026,
                            9,
                            28),
                    Store = "Kroger",
                    StorageLocation =
                        StorageLocation.Fridge,
                });

        var loaded =
            await inventory.GetByIdAsync(
                added.Id);

        Assert.NotNull(loaded);
        Assert.Equal(
            milk.Id,
            loaded.IngredientId);
        Assert.Equal(
            "Milk",
            loaded.Ingredient?.Name);
        Assert.Equal(
            1.5,
            loaded.Quantity);
        Assert.Equal(
            MeasurementUnit.Liter,
            loaded.Unit);
        Assert.Equal(
            new DateOnly(
                2026,
                10,
                5),
            loaded.ExpirationDate);
        Assert.Equal(
            new DateOnly(
                2026,
                9,
                28),
            loaded.PurchaseDate);
        Assert.Equal(
            "Kroger",
            loaded.Store);
        Assert.Equal(
            StorageLocation.Fridge,
            loaded.StorageLocation);
        Assert.NotEqual(
            default,
            loaded.CreatedAt);
    }

    [Fact]
    public async Task GetAllAsync_ConsolidatesMatchingInventoryRows_AndOrdersByIngredientName()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var ingredients =
            new IngredientRepository(
                test.Factory);

        var apples =
            await ingredients.AddAsync(
                new IngredientEntity
                {
                    Name = "apples"
                });

        var bread =
            await ingredients.AddAsync(
                new IngredientEntity
                {
                    Name = "Bread"
                });

        var firstMilkRow =
            await inventory.AddAsync(
                new InventoryItemEntity
                {
                    IngredientId = milk.Id,
                    Quantity = 1,
                    Unit = MeasurementUnit.Gallon,
                    StorageLocation =
                        StorageLocation.Pantry
                });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = bread.Id,
                Quantity = 1,
                Unit = MeasurementUnit.Count,
                StorageLocation =
                    StorageLocation.Pantry
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = apples.Id,
                Quantity = 1,
                Unit = MeasurementUnit.Count,
                StorageLocation =
                    StorageLocation.Pantry
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 2,
                Unit = MeasurementUnit.Gallon,
                StorageLocation =
                    StorageLocation.Pantry
            });

        var all =
            await inventory.GetAllAsync();

        Assert.Equal(
            ["apples", "Bread", "Milk"],
            all.Select(
                x =>
                    x.Ingredient?.Name));

        var milkRows =
            all
                .Where(x =>
                    x.IngredientId ==
                    milk.Id)
                .ToList();

        Assert.Single(
            milkRows);

        Assert.Equal(
            firstMilkRow.Id,
            milkRows[0].Id);

        Assert.Equal(
            3,
            milkRows[0].Quantity);

        Assert.Equal(
            MeasurementUnit.Gallon,
            milkRows[0].Unit);
    }

    [Fact]
    public async Task GetAllAsync_DoesNotCombineDifferentUnits()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 1,
                Unit =
                    MeasurementUnit.Gallon,
                StorageLocation =
                    StorageLocation.Pantry
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 2,
                Unit =
                    MeasurementUnit.Liter,
                StorageLocation =
                    StorageLocation.Pantry
            });

        var all =
            await inventory.GetAllAsync();

        Assert.Equal(
            2,
            all.Count);

        Assert.Contains(
            all,
            item =>
                item.Unit ==
                    MeasurementUnit.Gallon &&
                item.Quantity == 1);

        Assert.Contains(
            all,
            item =>
                item.Unit ==
                    MeasurementUnit.Liter &&
                item.Quantity == 2);
    }

    [Fact]
    public async Task GetAllAsync_DoesNotCombineDifferentExpirationDates()
    {
        // One row carries one expiration date, so combining these would lose a date.
        using var test = await TestDatabase.CreateAsync();
        var (inventory, milk) = await SetUpAsync(test);
        var soon = new DateOnly(2026, 12, 1);
        var later = new DateOnly(2026, 12, 8);

        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1, Unit = MeasurementUnit.Liter, ExpirationDate = soon });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, Unit = MeasurementUnit.Liter, ExpirationDate = later });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 4, Unit = MeasurementUnit.Liter });

        var all = await inventory.GetAllAsync();

        Assert.Equal(3, all.Count);
        Assert.Equal(1, all.Single(row => row.ExpirationDate == soon).Quantity);
        Assert.Equal(2, all.Single(row => row.ExpirationDate == later).Quantity);
        Assert.Equal(4, all.Single(row => row.ExpirationDate is null).Quantity);
    }

    [Fact]
    public async Task GetAllAsync_CombinesRowsThatShareAnExpirationDate()
    {
        using var test = await TestDatabase.CreateAsync();
        var (inventory, milk) = await SetUpAsync(test);
        var expires = new DateOnly(2026, 12, 1);

        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1, Unit = MeasurementUnit.Liter, ExpirationDate = expires });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, Unit = MeasurementUnit.Liter, ExpirationDate = expires });

        var row = Assert.Single(await inventory.GetAllAsync());

        Assert.Equal(3, row.Quantity);
        Assert.Equal(expires, row.ExpirationDate);
    }

    [Fact]
    public async Task GetAllAsync_DoesNotCombineDifferentStorageLocations()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 1,
                Unit =
                    MeasurementUnit.Liter,
                StorageLocation =
                    StorageLocation.Fridge
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 2,
                Unit =
                    MeasurementUnit.Liter,
                StorageLocation =
                    StorageLocation.Freezer
            });

        var all =
            await inventory.GetAllAsync();

        Assert.Equal(
            2,
            all.Count);
    }

    [Fact]
    public async Task AddAsync_WithIngredientNavigationSet_DoesNotDuplicateIngredient()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId =
                    milk.Id,
                Ingredient =
                    milk,
                Quantity =
                    2
            });

        var all =
            await new IngredientRepository(
                    test.Factory)
                .GetAllAsync();

        Assert.Single(all);
    }

    [Fact]
    public async Task AddAsync_UnknownIngredient_Throws()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, _) =
            await SetUpAsync(test);

        await Assert.ThrowsAsync<
            DbUpdateException>(
            () =>
                inventory.AddAsync(
                    new InventoryItemEntity
                    {
                        IngredientId =
                            999,
                        Quantity =
                            1
                    }));
    }

    [Fact]
    public async Task AddAsync_NegativeQuantity_Throws()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        await Assert.ThrowsAsync<
            DbUpdateException>(
            () =>
                inventory.AddAsync(
                    new InventoryItemEntity
                    {
                        IngredientId =
                            milk.Id,
                        Quantity =
                            -1
                    }));
    }

    [Fact]
    public async Task GetExpiringAsync_ReturnsOnlyItemsDueByDate_SoonestFirst()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 1,
                ExpirationDate =
                    new DateOnly(
                        2026,
                        10,
                        3)
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 2,
                ExpirationDate =
                    new DateOnly(
                        2026,
                        10,
                        1)
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 3,
                ExpirationDate =
                    new DateOnly(
                        2026,
                        10,
                        20)
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId = milk.Id,
                Quantity = 4
            });

        var expiring =
            await inventory.GetExpiringAsync(
                new DateOnly(
                    2026,
                    10,
                    3));

        Assert.Equal(
            new[] { 2.0, 1.0 },
            expiring.Select(
                i =>
                    i.Quantity));
    }

    [Fact]
    public async Task GetByIngredientIdAsync_ReturnsOnlyThatIngredient()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var eggs =
            await new IngredientRepository(
                    test.Factory)
                .AddAsync(
                    new IngredientEntity
                    {
                        Name = "Eggs"
                    });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId =
                    milk.Id,
                Quantity =
                    1
            });

        await inventory.AddAsync(
            new InventoryItemEntity
            {
                IngredientId =
                    eggs.Id,
                Quantity =
                    12
            });

        var milkRows =
            await inventory
                .GetByIngredientIdAsync(
                    milk.Id);

        Assert.Single(
            milkRows);

        Assert.Equal(
            milk.Id,
            milkRows[0]
                .IngredientId);
    }

    [Fact]
    public async Task UpdateAsync_ChangesQuantity()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var item =
            await inventory.AddAsync(
                new InventoryItemEntity
                {
                    IngredientId =
                        milk.Id,
                    Quantity =
                        4
                });

        item.Quantity =
            2.25;

        await inventory.UpdateAsync(
            item);

        Assert.Equal(
            2.25,
            (await inventory.GetByIdAsync(
                item.Id))!
            .Quantity);
    }

    [Fact]
    public async Task UpdateAsync_RejectsStaleSnapshot()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var added =
            await inventory.AddAsync(
                new InventoryItemEntity
                {
                    IngredientId =
                        milk.Id,
                    Quantity =
                        1
                });

        var stale =
            await inventory.GetByIdAsync(
                added.Id);

        var current =
            await inventory.GetByIdAsync(
                added.Id);

        await Task.Delay(20);

        current!.Quantity =
            2;

        await inventory.UpdateAsync(
            current);

        stale!.Quantity =
            3;

        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
            () =>
                inventory.UpdateAsync(
                    stale));

        Assert.Equal(
            2,
            (await inventory.GetByIdAsync(
                added.Id))!
            .Quantity);
    }

    [Fact]
    public async Task UpdateAsync_CanBeRetried_AfterASaveThatFailed()
    {
        using var test = await TestDatabase.CreateAsync();
        var (inventory, milk) = await SetUpAsync(test);
        var added = await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1 });
        var item = (await inventory.GetByIdAsync(added.Id))!;
        var loadedAt = item.UpdatedAt;

        await Task.Delay(20);
        item.Quantity = -1;   // breaks the non-negative check constraint, so the save fails
        await Assert.ThrowsAsync<DbUpdateException>(() => inventory.UpdateAsync(item));

        // Nothing changed in the database, so the corrected retry must not be reported as a conflict.
        item.Quantity = 5;
        await inventory.UpdateAsync(item);

        Assert.Equal(5, (await inventory.GetByIdAsync(added.Id))!.Quantity);
    }

    [Fact]
    public async Task UpdateAsync_LeavesTheCallersTimestampAlone_WhenTheSaveFails()
    {
        using var test = await TestDatabase.CreateAsync();
        var (inventory, milk) = await SetUpAsync(test);
        var added = await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1 });
        var item = (await inventory.GetByIdAsync(added.Id))!;
        var loadedAt = item.UpdatedAt;

        await Task.Delay(20);
        item.Quantity = -1;
        await Assert.ThrowsAsync<DbUpdateException>(() => inventory.UpdateAsync(item));

        Assert.Equal(loadedAt, item.UpdatedAt);
    }

    [Fact]
    public async Task AddAsync_LeavesTheTimestampsUnset_WhenTheSaveFails()
    {
        using var test = await TestDatabase.CreateAsync();
        var (inventory, milk) = await SetUpAsync(test);
        var item = new InventoryItemEntity { IngredientId = milk.Id, Quantity = -1 };

        await Assert.ThrowsAsync<DbUpdateException>(() => inventory.AddAsync(item));

        Assert.Equal(default, item.CreatedAt);
        Assert.Equal(default, item.UpdatedAt);
    }

    [Fact]
    public async Task DeleteAsync_RemovesRow_ButKeepsIngredient()
    {
        using var test =
            await TestDatabase.CreateAsync();

        var (inventory, milk) =
            await SetUpAsync(test);

        var item =
            await inventory.AddAsync(
                new InventoryItemEntity
                {
                    IngredientId =
                        milk.Id,
                    Quantity =
                        1
                });

        Assert.True(
            await inventory.DeleteAsync(
                item.Id));

        Assert.Null(
            await inventory.GetByIdAsync(
                item.Id));

        Assert.NotNull(
            await new IngredientRepository(
                    test.Factory)
                .GetByIdAsync(
                    milk.Id));
    }
}