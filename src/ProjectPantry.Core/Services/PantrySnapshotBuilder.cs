using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>AI-05: what is in the pantry right now, in the shape the recipe prompt needs.</summary>
public interface IPantrySnapshotBuilder
{
    Task<IReadOnlyList<PantrySnapshotItem>> BuildAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads every inventory row and keeps only usable stock: rows with no ingredient name or a quantity
/// that isn't positive are skipped. Rows with the same name (case-insensitive) and unit are combined,
/// summing quantities and keeping the soonest expiry; different units stay separate because there is
/// no unit conversion. Ordered soonest-expiring first, then by name, so the prompt leads with what to use up.
/// </summary>
public sealed class PantrySnapshotBuilder(IInventoryRepository inventoryRepository) : IPantrySnapshotBuilder
{
    public async Task<IReadOnlyList<PantrySnapshotItem>> BuildAsync(CancellationToken cancellationToken = default)
    {
        var rows = await inventoryRepository.GetAllAsync(cancellationToken);

        return rows
            .Select(row => (Name: row.Ingredient?.Name?.Trim(), Quantity: ToDecimal(row.Quantity), Row: row))
            .Where(x => !string.IsNullOrEmpty(x.Name) && x.Quantity > 0)
            .GroupBy(x => (Name: x.Name!.ToUpperInvariant(), x.Row.Unit))
            .Select(group =>
            {
                var locations = group.Select(x => x.Row.StorageLocation).Distinct().ToList();
                return new PantrySnapshotItem(
                    group.First().Name!,
                    group.Sum(x => x.Quantity!.Value),
                    group.Key.Unit,
                    group.Min(x => x.Row.ExpirationDate),
                    locations.Count == 1 ? locations[0] : null);
            })
            .OrderBy(item => item.ExpirationDate is null)
            .ThenBy(item => item.ExpirationDate)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Unit)
            .ToList();
    }

    /// <summary>
    /// Inventory stores quantity as double; the contract uses decimal. NaN, infinities and values
    /// outside decimal's range are treated as unusable rather than throwing.
    /// </summary>
    private static decimal? ToDecimal(double quantity)
    {
        if (double.IsNaN(quantity) || double.IsInfinity(quantity) ||
            quantity > (double)decimal.MaxValue || quantity < (double)decimal.MinValue)
        {
            return null;
        }

        return Math.Round((decimal)quantity, 3);
    }
}
