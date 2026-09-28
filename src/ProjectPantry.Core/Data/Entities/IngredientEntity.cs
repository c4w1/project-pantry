using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// A kind of ingredient, e.g. "Milk" or "Brown rice" (table: Ingredients, DB-03).
/// One ingredient can have many inventory rows (different purchases, locations, expiry dates).
/// </summary>
public class IngredientEntity : ITimestamped
{
    public int Id { get; set; }

    /// <summary>Unique, case-insensitive. Max 100 characters.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Free-text category for filtering (e.g. "Dairy", "Produce"). Max 50 characters.</summary>
    public string? Category { get; set; }

    /// <summary>Unit suggested when adding this ingredient to the inventory.</summary>
    public MeasurementUnit DefaultUnit { get; set; } = MeasurementUnit.Count;

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<InventoryItemEntity> InventoryItems { get; set; } = [];
}
