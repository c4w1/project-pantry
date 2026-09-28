using System.ComponentModel.DataAnnotations;

namespace ProjectPantry.Core.Models;

/// <summary>
/// An amount of an ingredient currently held in the pantry.
/// </summary>
public sealed class InventoryItem
{
    /// <summary>Unique identifier for this inventory item.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>The ingredient this inventory item represents.</summary>
    [Required]
    public Ingredient? Ingredient { get; set; }

    /// <summary>Amount of the ingredient, expressed in <see cref="Unit"/>.</summary>
    [Range(typeof(decimal), "0.001", "1000000000")]
    public decimal Quantity { get; set; }

    /// <summary>Unit used to measure <see cref="Quantity"/>.</summary>
    [EnumDataType(typeof(MeasurementUnit))]
    public MeasurementUnit Unit { get; set; }

    /// <summary>Date the ingredient is expected to expire, if known.</summary>
    public DateOnly? ExpirationDate { get; set; }
}