using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-08. Decides which classifications the user must confirm and builds the INT-02 entry.
///
/// | Classification | Status | IngredientName | SuggestedIngredientName | IncludeInInventory |
/// |---|---|---|---|---|
/// | Non-food | NonFood | null | null | false |
/// | No match | Unresolved | null | the cleaned product name | false |
/// | Ambiguous, or confidence below 0.70 | Uncertain | null | the best guess | false |
/// | Confidence 0.70 or more | Classified | the ingredient | the ingredient | true |
///
/// Uncertain and Unresolved entries can't add stock (INT-02) until the user confirms or corrects
/// them on the classification review page (UI-08), which makes them UserCorrected.
/// The 0.70 threshold matches the OCR lane's low-confidence threshold.
/// </summary>
public static class IngredientClassificationPolicy
{
    public const decimal ConfirmationThreshold = 0.70m;
    public const int MaxIngredientNameLength = 100;   // IngredientEntity.Name

    public static bool RequiresConfirmation(ReceiptIngredientStatus status)
        => status is ReceiptIngredientStatus.Uncertain or ReceiptIngredientStatus.Unresolved;

    /// <summary>
    /// True when the user decided which ingredient a printed line means: they renamed it, or confirmed
    /// a line the classifier was unsure about. Only these lines are learned; an untouched line or a
    /// quantity-only correction teaches nothing, and the dictionary already handles it next time.
    /// </summary>
    public static bool IsUserNameDecision(ReceiptIngredientEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.Status != ReceiptIngredientStatus.UserCorrected || string.IsNullOrWhiteSpace(entry.IngredientName))
            return false;

        var renamed = !string.Equals(entry.IngredientName.Trim(), entry.SuggestedIngredientName?.Trim(), StringComparison.OrdinalIgnoreCase);
        return renamed
               || entry.MatchKind is IngredientMatchKind.Ambiguous or IngredientMatchKind.None
               || entry.ClassificationConfidence is null or < ConfirmationThreshold;
    }

    public static ReceiptIngredientEntry CreateEntry(
        Guid entryId,
        ReceiptLineItem line,
        string productName,
        IngredientClassification classification,
        ParsedQuantity? quantity)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(classification);

        var entry = new ReceiptIngredientEntry(
            entryId,
            line.Description,
            ReceiptIngredientStatus.Unresolved,
            Quantity: quantity?.Quantity,
            Unit: quantity?.Unit,
            ProductIdentifier: line.ProductIdentifier,
            OcrLineSequenceNumber: line.SequenceNumber > 0 ? line.SequenceNumber : null,
            ClassificationConfidence: Math.Clamp(classification.Confidence, 0m, 1m),
            MatchKind: classification.MatchKind);

        if (classification.IsNonFood)
            return entry with { Status = ReceiptIngredientStatus.NonFood };

        var ingredient = Truncate(classification.IngredientName);
        if (classification.MatchKind == IngredientMatchKind.None || ingredient is null)
            return entry with { SuggestedIngredientName = Truncate(productName) };

        if (classification.MatchKind == IngredientMatchKind.Ambiguous || classification.Confidence < ConfirmationThreshold)
            return entry with { Status = ReceiptIngredientStatus.Uncertain, SuggestedIngredientName = ingredient };

        return entry with
        {
            Status = ReceiptIngredientStatus.Classified,
            IngredientName = ingredient,
            SuggestedIngredientName = ingredient,
            IncludeInInventory = true
        };
    }

    private static string? Truncate(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length <= MaxIngredientNameLength ? trimmed : trimmed[..MaxIngredientNameLength].TrimEnd();
    }
}
