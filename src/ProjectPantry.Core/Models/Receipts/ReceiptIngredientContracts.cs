using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Receipts;

public enum ReceiptIngredientStatus
{
    Classified,
    Uncertain,
    Unresolved,
    NonFood,
    UserCorrected
}

/// <summary>
/// One purchased product/receipt line, distinct from its generalized pantry ingredient.
/// EntryId remains stable when the user reviews or corrects this line.
/// </summary>
public sealed record ReceiptIngredientEntry(
    Guid EntryId,
    string ReceiptDescription,
    ReceiptIngredientStatus Status,
    string? IngredientName = null,
    string? SuggestedIngredientName = null,
    decimal? Quantity = null,
    MeasurementUnit? Unit = null,
    string? ProductIdentifier = null,
    int? OcrLineSequenceNumber = null,
    decimal? ClassificationConfidence = null,
    bool IncludeInInventory = false,
    DateOnly? ExpirationDate = null,
    IngredientMatchKind? MatchKind = null);