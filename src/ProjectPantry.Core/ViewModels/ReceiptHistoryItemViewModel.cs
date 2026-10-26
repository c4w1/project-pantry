using System.Globalization;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Display-ready details for one persisted purchased receipt line.</summary>
public sealed class ReceiptHistoryItemViewModel(PurchaseHistoryRecord record)
{
    public Guid EntryId { get; } = record.EntryId;
    public string ReceiptDescription { get; } = record.ReceiptDescription;
    public string IngredientDisplay { get; } = string.IsNullOrWhiteSpace(record.IngredientName)
        ? "Ingredient not identified"
        : record.IngredientName.Trim();
    public string QuantityDisplay { get; } = record.Quantity.HasValue && record.Unit.HasValue
        ? $"{record.Quantity.Value.ToString("0.############################", CultureInfo.CurrentCulture)} {record.Unit.Value}"
        : "Quantity unavailable";
    public int? OcrLineSequenceNumber { get; } = record.OcrLineSequenceNumber;
}