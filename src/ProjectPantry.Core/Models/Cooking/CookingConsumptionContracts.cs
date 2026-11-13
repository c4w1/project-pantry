namespace ProjectPantry.Core.Models.Cooking;

/// <summary>One ingredient the user says they used, at the amount they used. The unit is the recipe's and is never changed.</summary>
public sealed record ConsumptionEntry(
    int SequenceNumber,
    string IngredientName,
    MeasurementUnit Unit,
    decimal QuantityUsed);

/// <summary>
/// What the user confirmed on the finish-cooking dialog. Only entries to deduct are sent: ingredients
/// the user unchecked, or set to zero, are left out. An empty list is valid and still records the
/// session as applied.
/// </summary>
public sealed record CookingConsumptionConfirmation(
    Guid SessionId,
    Guid RecipeId,
    IReadOnlyList<ConsumptionEntry> Entries,
    DateTimeOffset ConfirmedAtUtc);

public enum CookingConsumptionStatus
{
    /// <summary>Deductions committed together with the ledger row.</summary>
    Applied,

    /// <summary>Same session, same amounts: nothing written, the original deductions are returned.</summary>
    AlreadyApplied,

    /// <summary>No entries to deduct. The ledger row is still written so the session cannot be applied again.</summary>
    NothingToApply,

    ValidationFailed,

    /// <summary>The session was already applied with different amounts. Nothing written.</summary>
    IdempotencyConflict,

    /// <summary>Storage failed and everything was rolled back.</summary>
    Failed
}

/// <summary>Machine-readable note about one line. The UI maps <see cref="Code"/> to text; <see cref="Message"/> is for logs.</summary>
public sealed record CookingIssue(string Code, string Message, int? SequenceNumber = null);

public static class CookingIssueCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string IngredientNotFound = "INGREDIENT_NOT_FOUND";

    /// <summary>No pantry row of this ingredient in the recipe's unit had anything left to take.</summary>
    public const string NoMatchingStock = "NO_MATCHING_STOCK";

    public const string SessionConflict = "SESSION_CONFLICT";
    public const string PersistenceFailed = "PERSISTENCE_FAILED";
}

/// <summary>
/// What one entry did. <see cref="QuantityDeducted"/> can be less than <see cref="QuantityRequested"/>
/// when the pantry held less than the user reported using. That is accepted silently.
/// </summary>
public sealed record AppliedDeduction(
    int SequenceNumber,
    string IngredientName,
    int? IngredientId,
    MeasurementUnit Unit,
    decimal QuantityRequested,
    decimal QuantityDeducted);

public sealed record CookingConsumptionResult(
    CookingConsumptionStatus Status,
    Guid SessionId,
    IReadOnlyList<AppliedDeduction> Deductions,
    IReadOnlyList<CookingIssue> Issues,
    DateTimeOffset? AppliedAtUtc);
