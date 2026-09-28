using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// An amount of an ingredient the user currently has (table: Inventory, DB-04).
/// Deleting the ingredient deletes its inventory rows.
/// </summary>
public class InventoryItemEntity : ITimestamped
{
    public int Id { get; set; }

    public int IngredientId { get; set; }
    public IngredientEntity? Ingredient { get; set; }

    /// <summary>Amount as the user entered it, in <see cref="Unit"/>. Must be &gt;= 0.</summary>
    public double Quantity { get; set; }

    public MeasurementUnit Unit { get; set; } = MeasurementUnit.Count;

    public DateOnly? ExpirationDate { get; set; }

    public DateOnly? PurchaseDate { get; set; }

    /// <summary>Retailer it was bought from (e.g. "Kroger"). Max 100 characters.</summary>
    public string? Store { get; set; }

    public StorageLocation StorageLocation { get; set; } = StorageLocation.Pantry;

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
