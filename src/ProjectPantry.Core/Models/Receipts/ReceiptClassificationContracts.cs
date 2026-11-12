using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Receipts;

/// <summary>
/// ING-01 output: one candidate receipt entry, before non-product lines are removed.
/// Description is the printed text with price, tax flags and item codes taken off;
/// Detail holds a weight or multi-buy line printed under the item ("2.13 lb @ 0.59 /lb").
/// </summary>
public sealed record ReceiptLineItem(
    int SequenceNumber,
    string RawText,
    string Description,
    decimal? Price = null,
    string? ProductIdentifier = null,
    string? Detail = null,
    decimal? LineConfidence = null);

/// <summary>Why ING-02 decided a receipt line is not a purchased product.</summary>
public enum NonProductLineReason
{
    StoreHeader,
    StoreInfo,
    DepartmentHeader,
    Total,
    Tax,
    Payment,
    CardNumber,
    Loyalty,
    Discount,
    Footer
}

public sealed record RemovedReceiptLine(ReceiptLineItem Line, NonProductLineReason Reason);

/// <summary>ING-02 output: product lines in receipt order, plus every removed line and why.</summary>
public sealed record ReceiptLineFilterResult(
    IReadOnlyList<ReceiptLineItem> Products,
    IReadOnlyList<RemovedReceiptLine> Removed);

/// <summary>ING-04 output: a quantity printed on the receipt. Always positive; never inferred.</summary>
public sealed record ParsedQuantity(decimal Quantity, MeasurementUnit Unit);

/// <summary>How a product name was matched to a pantry ingredient; the starting point of its confidence (ING-09).</summary>
public enum IngredientMatchKind
{
    /// <summary>The whole product name is a dictionary phrase.</summary>
    Exact,
    /// <summary>A dictionary phrase appears inside the product name.</summary>
    Phrase,
    /// <summary>A misread word is a small number of edits away from a dictionary phrase.</summary>
    Fuzzy,
    /// <summary>The name matches several different ingredients equally well.</summary>
    Ambiguous,
    /// <summary>Nothing in the dictionary matches.</summary>
    None,
    /// <summary>The user confirmed or corrected this printed line on an earlier import.</summary>
    Learned,
    /// <summary>The AI receipt reader named this line from the photo, so the dictionary wasn't asked.</summary>
    AiReader
}

/// <summary>One purchased product to classify. ProductName is the ING-03 normalized name.</summary>
public sealed record ProductClassificationRequest(string ReceiptDescription, string ProductName, decimal? OcrLineConfidence = null);

/// <summary>
/// ING-06 output for one product. IngredientName is the best pantry ingredient (for an ambiguous
/// match, the best guess; null when nothing matched or the product is non-food). Candidates lists
/// every ingredient an ambiguous match could mean. Confidence is the ING-09 score.
/// </summary>
public sealed record IngredientClassification(
    IngredientMatchKind MatchKind,
    decimal Confidence,
    string? IngredientName = null,
    bool IsNonFood = false,
    IReadOnlyList<string>? Candidates = null);

/// <summary>A printed line the user named in review, saved as a learned alias. NormalizedKey is the AliasKey of the line.</summary>
public sealed record ConfirmedReceiptItem(string NormalizedKey, string IngredientName);

/// <summary>
/// UI-08 → import review handoff (navigation parameter): every reviewed INT-02 entry for one
/// receipt, in receipt order. Unconfirmed or excluded lines are included for purchase history
/// with IncludeInInventory = false.
/// </summary>
public sealed record ClassifiedReceipt(
    Guid ReceiptId,
    IReadOnlyList<ReceiptIngredientEntry> Entries,
    RetailerIdentificationResult? Retailer = null);
