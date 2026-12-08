using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// COOK-06 / COOK-09: finishing cooking deducts from the pantry in one transaction, soonest expiration
/// first, and the same session can never be applied twice.
/// </summary>
public sealed class CookingConsumptionServiceTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    private static CookingConsumptionService CreateService(TestDatabase test) =>
        new(test.Factory, NullLogger<CookingConsumptionService>.Instance);

    private static CookingConsumptionConfirmation Confirmation(
        Guid? sessionId = null, params ConsumptionEntry[] entries) =>
        new(sessionId ?? Guid.NewGuid(), Guid.NewGuid(), entries, DateTimeOffset.UtcNow);

    private static async Task<int> SeedAsync(
        TestDatabase test, string name, MeasurementUnit unit, params (double Quantity, DateOnly? Expires)[] rows)
    {
        await using var db = test.Factory.CreateDbContext();
        var ingredient = new IngredientEntity { Name = name, DefaultUnit = unit };
        foreach (var (quantity, expires) in rows)
        {
            ingredient.InventoryItems.Add(new InventoryItemEntity { Quantity = quantity, Unit = unit, ExpirationDate = expires });
        }

        db.Ingredients.Add(ingredient);
        await db.SaveChangesAsync();
        return ingredient.Id;
    }

    private static async Task<List<double>> QuantitiesAsync(TestDatabase test, int ingredientId)
    {
        await using var db = test.Factory.CreateDbContext();
        return await db.InventoryItems
            .Where(x => x.IngredientId == ingredientId)
            .OrderBy(x => x.Id)
            .Select(x => x.Quantity)
            .ToListAsync();
    }

    private static async Task<int> LedgerCountAsync(TestDatabase test)
    {
        await using var db = test.Factory.CreateDbContext();
        return await db.CookedMealLedger.CountAsync();
    }

    [Fact]
    public async Task Applying_deducts_from_the_soonest_expiring_row_first_and_records_the_session()
    {
        using var test = await TestDatabase.CreateAsync();
        // Row 1 expires later than row 2, so row 2 is used up first.
        var chicken = await SeedAsync(test, "Chicken Breast", MeasurementUnit.Pound,
            (1.0, Today.AddDays(5)), (0.5, Today.AddDays(1)));

        var result = await CreateService(test).ApplyAsync(
            Confirmation(entries: [new ConsumptionEntry(1, "chicken breast ", MeasurementUnit.Pound, 0.8m)]));

        Assert.Equal(CookingConsumptionStatus.Applied, result.Status);
        var deduction = Assert.Single(result.Deductions);
        Assert.Equal(0.8m, deduction.QuantityDeducted);
        Assert.Equal(chicken, deduction.IngredientId);
        Assert.Empty(result.Issues);
        Assert.Equal(new[] { 0.7, 0.0 }, (await QuantitiesAsync(test, chicken)).Select(q => Math.Round(q, 6)));
        Assert.Equal(1, await LedgerCountAsync(test));
    }

    [Fact]
    public async Task Using_more_than_the_pantry_holds_takes_what_is_there()
    {
        using var test = await TestDatabase.CreateAsync();
        var spinach = await SeedAsync(test, "Spinach", MeasurementUnit.Ounce, (5.0, null));

        var result = await CreateService(test).ApplyAsync(
            Confirmation(entries: [new ConsumptionEntry(1, "Spinach", MeasurementUnit.Ounce, 10m)]));

        Assert.Equal(CookingConsumptionStatus.Applied, result.Status);
        var deduction = Assert.Single(result.Deductions);
        Assert.Equal(10m, deduction.QuantityRequested);
        Assert.Equal(5m, deduction.QuantityDeducted);
        Assert.Equal(new[] { 0.0 }, await QuantitiesAsync(test, spinach));
    }

    [Fact]
    public async Task Applying_deducts_inventory_with_a_legacy_timestamp_format()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));

        await using (var db = test.Factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Inventory SET UpdatedAt = '2026-12-06 12:00:00' WHERE IngredientId = {0}",
                eggs);
        }

        var result = await CreateService(test).ApplyAsync(
            Confirmation(entries: [new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 2m)]));

        Assert.Equal(CookingConsumptionStatus.Applied, result.Status);
        Assert.Equal(new[] { 10.0 }, await QuantitiesAsync(test, eggs));
    }

    [Fact]
    public async Task Ingredients_missing_from_the_pantry_or_in_another_unit_are_reported_not_deducted()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));

        var result = await CreateService(test).ApplyAsync(Confirmation(entries:
        [
            new ConsumptionEntry(1, "Saffron", MeasurementUnit.Gram, 1m),
            new ConsumptionEntry(2, "Eggs", MeasurementUnit.Pound, 1m),
        ]));

        Assert.Equal(CookingConsumptionStatus.Applied, result.Status);
        Assert.Equal(
            new[] { CookingIssueCodes.IngredientNotFound, CookingIssueCodes.NoMatchingStock },
            result.Issues.Select(i => i.Code));
        Assert.Equal(new[] { 12.0 }, await QuantitiesAsync(test, eggs));
    }

    [Fact]
    public async Task Applying_the_same_session_again_changes_nothing_and_replays_the_first_result()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));
        var service = CreateService(test);
        var confirmation = Confirmation(entries: [new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 2m)]);

        var first = await service.ApplyAsync(confirmation);
        var second = await service.ApplyAsync(confirmation with { ConfirmedAtUtc = DateTimeOffset.UtcNow.AddMinutes(1) });

        Assert.Equal(CookingConsumptionStatus.Applied, first.Status);
        Assert.Equal(CookingConsumptionStatus.AlreadyApplied, second.Status);
        Assert.Equal(2m, Assert.Single(second.Deductions).QuantityDeducted);
        Assert.Equal(new[] { 10.0 }, await QuantitiesAsync(test, eggs));
        Assert.Equal(1, await LedgerCountAsync(test));
    }

    [Fact]
    public async Task Applying_the_same_session_with_different_amounts_is_a_conflict_and_changes_nothing()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));
        var service = CreateService(test);
        var sessionId = Guid.NewGuid();
        var confirmation = Confirmation(sessionId, new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 2m));

        await service.ApplyAsync(confirmation);
        var conflict = await service.ApplyAsync(confirmation with
        {
            Entries = [new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 3m)]
        });

        Assert.Equal(CookingConsumptionStatus.IdempotencyConflict, conflict.Status);
        Assert.Equal(CookingIssueCodes.SessionConflict, Assert.Single(conflict.Issues).Code);
        Assert.Equal(new[] { 10.0 }, await QuantitiesAsync(test, eggs));
        Assert.Equal(1, await LedgerCountAsync(test));
    }

    /// <summary>
    /// A row that can't be read safely makes the whole apply fail. The deduction already made for the
    /// earlier line must be rolled back with it, and no ledger row written.
    /// </summary>
    [Fact]
    public async Task A_failure_part_way_through_rolls_everything_back()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));
        await SeedAsync(test, "Milk", MeasurementUnit.Cup, (double.PositiveInfinity, null));

        var result = await CreateService(test).ApplyAsync(Confirmation(entries:
        [
            new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 2m),
            new ConsumptionEntry(2, "Milk", MeasurementUnit.Cup, 1m),
        ]));

        Assert.Equal(CookingConsumptionStatus.Failed, result.Status);
        Assert.Equal(CookingIssueCodes.PersistenceFailed, Assert.Single(result.Issues).Code);
        Assert.Equal(new[] { 12.0 }, await QuantitiesAsync(test, eggs));
        Assert.Equal(0, await LedgerCountAsync(test));
    }

    [Fact]
    public async Task An_empty_confirmation_records_the_session_without_deducting()
    {
        using var test = await TestDatabase.CreateAsync();
        var service = CreateService(test);
        var confirmation = Confirmation();

        var first = await service.ApplyAsync(confirmation);
        var second = await service.ApplyAsync(confirmation);

        Assert.Equal(CookingConsumptionStatus.NothingToApply, first.Status);
        Assert.Equal(CookingConsumptionStatus.AlreadyApplied, second.Status);
        Assert.Equal(1, await LedgerCountAsync(test));
    }

    [Fact]
    public async Task An_invalid_confirmation_is_rejected_before_touching_the_database()
    {
        using var test = await TestDatabase.CreateAsync();
        var eggs = await SeedAsync(test, "Eggs", MeasurementUnit.Count, (12.0, null));

        var result = await CreateService(test).ApplyAsync(
            Confirmation(Guid.Empty, new ConsumptionEntry(1, "Eggs", MeasurementUnit.Count, 2m)));

        Assert.Equal(CookingConsumptionStatus.ValidationFailed, result.Status);
        Assert.Equal(new[] { 12.0 }, await QuantitiesAsync(test, eggs));
        Assert.Equal(0, await LedgerCountAsync(test));
    }
}
