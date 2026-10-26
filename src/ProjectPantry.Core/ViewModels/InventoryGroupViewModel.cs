using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.ViewModels;

/// <summary>A display group for inventory rows with the same ingredient and unit.</summary>
public sealed class InventoryGroupViewModel
{
    public InventoryGroupViewModel(IEnumerable<InventoryItemEntity> entries)
    {
        Entries = entries
            .OrderBy(entry => entry.ExpirationDate is null)
            .ThenBy(entry => entry.ExpirationDate)
            .ThenBy(entry => entry.Id)
            .ToArray();

        var first = Entries.First();
        IngredientId = first.IngredientId;
        IngredientName = first.Ingredient?.Name ?? "Unknown ingredient";
        Unit = first.Unit;
        TotalQuantity = Entries.Sum(entry => entry.Quantity);
        EntryCount = Entries.Count;
        StorageSummary = Entries.Select(entry => entry.StorageLocation).Distinct().Count() == 1
            ? Entries[0].StorageLocation.ToString()
            : "Multiple locations";
    }

    public int IngredientId { get; }
    public string IngredientName { get; }
    public MeasurementUnit Unit { get; }
    public double TotalQuantity { get; }
    public int EntryCount { get; }
    public IReadOnlyList<InventoryItemEntity> Entries { get; }
    public string TotalQuantityText => $"{TotalQuantity:0.##} {Unit}";
    public string EntryCountText => $"{EntryCount} {(EntryCount == 1 ? "entry" : "entries")}";
    public string StorageSummary { get; }
}