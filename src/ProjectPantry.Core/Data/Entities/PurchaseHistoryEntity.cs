using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// One purchased receipt line preserved independently of current pantry stock.
/// Every imported receipt entry gets one purchase-history row.
/// </summary>
public sealed class PurchaseHistoryEntity
{
    public int Id { get; set; }

    public Guid ImportId { get; set; }

    public Guid ReceiptId { get; set; }

    public Guid EntryId { get; set; }

    public string ReceiptDescription { get; set; } = string.Empty;

    public string? IngredientName { get; set; }

    public ReceiptIngredientStatus ClassificationStatus { get; set; }

    public string? ProductIdentifier { get; set; }

    public decimal? Quantity { get; set; }

    public MeasurementUnit? Unit { get; set; }

    public DateOnly? PurchaseDate { get; set; }

    public string? RetailerName { get; set; }

    public int? IngredientId { get; set; }

    public IngredientEntity? Ingredient { get; set; }

    public int? InventoryItemId { get; set; }

    public InventoryItemEntity? InventoryItem { get; set; }

    public int? OcrLineSequenceNumber { get; set; }
}