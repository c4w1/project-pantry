using System.ComponentModel.DataAnnotations;

namespace ProjectPantry.Core.Models;

public sealed class InventoryItem
{
    public Guid Id { get; init; } = Guid.NewGuid();

    [Required]
    public Ingredient? Ingredient { get; set; }

    [Range(typeof(decimal), "0.001", "1000000000")]
    public decimal Quantity { get; set; }

    [EnumDataType(typeof(MeasurementUnit))]
    public MeasurementUnit Unit { get; set; }

    public DateOnly? ExpirationDate { get; set; }
}