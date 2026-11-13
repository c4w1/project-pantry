using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Loads the inventory through <see cref="IInventoryRepository.GetAllAsync"/> (the only repository member
/// this class calls, so it cannot change the pantry) and hands it to <see cref="PantryAvailabilityCalculator"/>.
/// </summary>
public sealed class PantryAvailabilityService : IPantryAvailabilityService
{
    private readonly IInventoryRepository _inventory;

    public PantryAvailabilityService(IInventoryRepository inventory)
    {
        _inventory = inventory;
    }

    public async Task<PantryCheckResult> CheckAsync(
        IReadOnlyList<RecipeNeed> needs,
        PantryCheckOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (needs.Count == 0)
        {
            return PantryCheckResult.Empty;
        }

        var rows = await _inventory.GetAllAsync(cancellationToken);
        var stock = rows.Select(ToStock).OfType<PantryStockItem>().ToList();
        return PantryAvailabilityCalculator.Evaluate(needs, stock, options);
    }

    /// <summary>
    /// ASSUMPTION: this is the one place that depends on <see cref="InventoryItemEntity"/>'s shape. It assumes
    /// <c>Ingredient.Name</c>, a <c>double Quantity</c>, and a <c>MeasurementUnit Unit</c> (the docs describe the
    /// quantity as double and the unit as a MeasurementUnit). Adjust the three property accesses if they differ.
    /// </summary>
    private static PantryStockItem? ToStock(InventoryItemEntity row)
    {
        var name = row.Ingredient?.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var quantity = row.Quantity;
        if (!double.IsFinite(quantity) || quantity <= 0 || quantity > 1e12)
        {
            return null;
        }

        return new PantryStockItem(name, decimal.Round((decimal)quantity, 4), row.Unit);
    }
}
