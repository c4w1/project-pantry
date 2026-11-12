using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class PantrySnapshotBuilderTests
{
    private static int _nextId;

    private static InventoryItemEntity Row(string name, double quantity, MeasurementUnit unit,
        DateOnly? expires = null, StorageLocation location = StorageLocation.Pantry) => new()
    {
        Id = Interlocked.Increment(ref _nextId),
        Ingredient = new IngredientEntity { Name = name },
        Quantity = quantity,
        Unit = unit,
        ExpirationDate = expires,
        StorageLocation = location
    };

    private static Task<IReadOnlyList<ProjectPantry.Core.Models.Recipes.PantrySnapshotItem>> Build(params InventoryItemEntity[] rows)
        => new PantrySnapshotBuilder(new FakeInventoryRepository(rows)).BuildAsync();

    [Fact]
    public async Task Skips_zero_and_negative_quantities_and_rows_without_a_name()
    {
        var snapshot = await Build(
            Row("Rice", 0, MeasurementUnit.Cup),
            Row("Flour", -1, MeasurementUnit.Gram),
            Row("  ", 2, MeasurementUnit.Count),
            Row("Milk", double.NaN, MeasurementUnit.Liter),
            Row("Eggs", 6, MeasurementUnit.Count));

        var item = Assert.Single(snapshot);
        Assert.Equal("Eggs", item.Name);
    }

    [Fact]
    public async Task Keeps_amount_unit_expiry_and_location_as_entered()
    {
        var snapshot = await Build(Row("Chicken Breast", 1.5, MeasurementUnit.Pound, new DateOnly(2026, 11, 2), StorageLocation.Fridge));

        var item = Assert.Single(snapshot);
        Assert.Equal(1.5m, item.Quantity);
        Assert.Equal(MeasurementUnit.Pound, item.Unit);
        Assert.Equal(new DateOnly(2026, 11, 2), item.ExpirationDate);
        Assert.Equal(StorageLocation.Fridge, item.StorageLocation);
    }

    [Fact]
    public async Task Combines_same_name_and_unit_keeping_soonest_expiry_but_keeps_other_units_separate()
    {
        var snapshot = await Build(
            Row("Milk", 1, MeasurementUnit.Liter, new DateOnly(2026, 11, 5), StorageLocation.Fridge),
            Row("milk", 0.5, MeasurementUnit.Liter, new DateOnly(2026, 11, 1), StorageLocation.Freezer),
            Row("Milk", 16, MeasurementUnit.FluidOunce));

        Assert.Equal(2, snapshot.Count);
        var liters = snapshot.Single(item => item.Unit == MeasurementUnit.Liter);
        Assert.Equal(1.5m, liters.Quantity);
        Assert.Equal(new DateOnly(2026, 11, 1), liters.ExpirationDate);
        Assert.Null(liters.StorageLocation);   // rows disagree, so no single location
        Assert.Equal(16m, snapshot.Single(item => item.Unit == MeasurementUnit.FluidOunce).Quantity);
    }

    [Fact]
    public async Task Orders_soonest_expiring_first_and_undated_items_last()
    {
        var snapshot = await Build(
            Row("Apples", 4, MeasurementUnit.Count),
            Row("Yogurt", 500, MeasurementUnit.Gram, new DateOnly(2026, 11, 10)),
            Row("Spinach", 200, MeasurementUnit.Gram, new DateOnly(2026, 10, 29)),
            Row("Bread", 1, MeasurementUnit.Each));

        Assert.Equal(["Spinach", "Yogurt", "Apples", "Bread"], snapshot.Select(item => item.Name));
    }

    [Fact]
    public async Task Converts_double_quantities_without_float_noise()
    {
        var snapshot = await Build(Row("Oil", 0.1 + 0.2, MeasurementUnit.Cup));

        Assert.Equal(0.3m, Assert.Single(snapshot).Quantity);
    }

    private sealed class FakeInventoryRepository(IReadOnlyList<InventoryItemEntity> items) : IInventoryRepository
    {
        public Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(items);

        public Task<InventoryItemEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<InventoryItemEntity>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<InventoryItemEntity>> GetExpiringAsync(DateOnly onOrBefore, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InventoryItemEntity> AddAsync(InventoryItemEntity item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateAsync(InventoryItemEntity item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
