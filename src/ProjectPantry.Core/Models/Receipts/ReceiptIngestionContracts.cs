using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Receipts;

/// <summary>
/// <see cref="Services.ReceiptLineFilter"/> output: one purchased product line. Amount and Unit are
/// what the receipt printed ("1.32 lb @ 2.99/lb" → 1.32 Pound), never converted or multiplied; both
/// are null when nothing was printed. NormalizedKey identifies the line text for alias lookup.
/// </summary>
public sealed record FilteredReceiptLine(
    int SequenceNumber,
    string RawText,
    string Description,
    string NormalizedKey,
    decimal? Price = null,
    decimal? Amount = null,
    MeasurementUnit? Unit = null,
    decimal? UnitPrice = null);

/// <summary>
/// One structured result from an <see cref="Services.IReceiptLineClassifier"/>. Raw echoes the line
/// it classifies, so results are paired by text, not position. Unit is free text as the model wrote
/// it ("lb", "oz"); <see cref="Services.ReceiptClassificationValidator"/> maps it to a unit.
/// </summary>
public sealed record ReceiptLineClassification(
    string Raw,
    string? IngredientName,
    bool IsFood,
    decimal? Amount,
    string? Unit,
    decimal Confidence);

/// <summary>Why <see cref="Services.ReceiptClassificationValidator"/> refused a classifier result.</summary>
public enum ClassificationRejection
{
    /// <summary>The classifier returned nothing for the line.</summary>
    Missing,
    /// <summary>The classifier returned more than one result for the line.</summary>
    Duplicate,
    /// <summary>Confidence is outside 0..1.</summary>
    ConfidenceOutOfRange,
    /// <summary>A food result has no ingredient name.</summary>
    MissingName,
    /// <summary>The ingredient name is longer than IngredientEntity.Name allows (100).</summary>
    NameTooLong,
    /// <summary>The amount is zero or negative.</summary>
    InvalidAmount,
    /// <summary>Only one of amount and unit is present.</summary>
    AmountUnitMismatch,
    /// <summary>The unit is not one <see cref="MeasurementUnit"/> can represent.</summary>
    UnknownUnit
}

public enum ClassificationOutcome
{
    Accepted,
    NonFood,
    Rejected
}

/// <summary>
/// Stage 4 output for one line. Accepted results carry a trimmed name, a mapped unit and the
/// classifier's confidence; Rejected ones carry the reason.
/// </summary>
public sealed record ValidatedClassification(
    ClassificationOutcome Outcome,
    string? IngredientName = null,
    decimal? Amount = null,
    MeasurementUnit? Unit = null,
    decimal Confidence = 0m,
    ClassificationRejection? Rejection = null);

/// <summary>Where a parsed item's ingredient came from.</summary>
public enum ParsedItemSource
{
    /// <summary>A line the user confirmed before; the classifier was not asked.</summary>
    Alias,
    /// <summary>The classifier's answer, validated and matched to existing ingredients.</summary>
    Classifier,
    /// <summary>No alias and no usable classifier answer. The user must name it.</summary>
    Unresolved
}

/// <summary>
/// <see cref="Services.IReceiptIngestor"/> output: one purchased line in receipt order. Confidence is
/// 1 for aliases, the classifier's value for classifier items and 0 for unresolved lines.
/// MatchesExistingIngredient is true when IngredientName is the spelling of an existing pantry ingredient.
/// </summary>
public sealed record ParsedReceiptItem(
    int SequenceNumber,
    string RawText,
    string NormalizedKey,
    string? IngredientName,
    decimal? Amount,
    MeasurementUnit? Unit,
    decimal? Price,
    ParsedItemSource Source,
    decimal Confidence,
    bool MatchesExistingIngredient = false);

/// <summary>A line the user confirmed or corrected in review; written back to the alias table.</summary>
public sealed record ConfirmedReceiptItem(string NormalizedKey, string IngredientName);
