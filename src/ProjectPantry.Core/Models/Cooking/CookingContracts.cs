using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Cooking;

/// <summary>Settled Sprint 2 team decisions that the cooking lane depends on. One place, not nine.</summary>
public static class CookingDefaults
{
    /// <summary>Max length of a generalized pantry name, matching <c>IngredientEntity.Name</c>.</summary>
    public const int MaxIngredientNameLength = 100;

    public const int MaxRecipeTitleLength = 200;

    public const int MinServings = 1;
    public const int MaxServings = 99;

    /// <summary>Decimal places a scaled quantity is rounded to (team answer #4).</summary>
    public const int QuantityPrecision = 3;

    /// <summary>Scaled results below this are treated as noise, not deductions (team answer #4).</summary>
    public const decimal MinimumDeductibleQuantity = 0.001m;

    /// <summary>Partial lines deduct what exists by default (team answer #2).</summary>
    public const bool IncludePartialLinesByDefault = true;

    /// <summary>Optional ingredients are excluded unless the user opts in (team answer #3).</summary>
    public const bool IncludeOptionalIngredientsByDefault = false;

    /// <summary>An inventory row reaching exactly zero is deleted, not kept (team answer #1).</summary>
    public const bool DeleteEmptyInventoryRows = true;
}

/// <summary>
/// How the session was entered. A direct session skips cooking mode and goes straight to the
/// COOK-08 confirmation, so it is allowed to carry no steps (team answer #5).
/// </summary>
public enum CookingSessionOrigin
{
    CookingMode,
    DirectMarkAsCooked
}

/// <summary>One recipe ingredient, already generalized to a pantry name by the recipe lane.</summary>
public sealed record RecipeIngredientRequirement(
    int SequenceNumber,
    string IngredientName,
    string DisplayText,
    decimal? Quantity = null,
    MeasurementUnit? Unit = null,
    bool IsOptional = false)
{
    /// <summary>True when this line can ever produce a deduction. No quantity is inferred.</summary>
    public bool HasQuantity => Quantity is not null && Unit is not null;

    /// <summary>Default <c>IncludeInConsumption</c> before the plan is built (team answer #3).</summary>
    public bool IsIncludedByDefault =>
        HasQuantity && (!IsOptional || CookingDefaults.IncludeOptionalIngredientsByDefault);
}

public sealed record RecipeStep(int Number, string Text);

/// <summary>
/// What the recipe lane hands to <see cref="Services.ICookingStarter"/>. It carries no
/// <c>SessionId</c> on purpose: the starter mints it exactly once, which is the whole of COOK-09's
/// guarantee.
/// </summary>
public sealed record CookingSessionDraft(
    Guid RecipeId,
    string RecipeTitle,
    IReadOnlyList<RecipeIngredientRequirement> Ingredients,
    IReadOnlyList<RecipeStep> Steps,
    int? BaseServings = null);

/// <summary>INT-05 session input. Immutable; the step cursor lives on the session store.</summary>
public sealed record CookingSessionRequest(
    Guid SessionId,
    Guid RecipeId,
    string RecipeTitle,
    int BaseServings,
    IReadOnlyList<RecipeIngredientRequirement> Ingredients,
    IReadOnlyList<RecipeStep> Steps,
    CookingSessionOrigin Origin = CookingSessionOrigin.CookingMode,
    bool ServingsScalingEnabled = true)
{
    public bool HasSteps => Steps.Count > 0;

    /// <summary>Steps in render order. COOK-03 never sorts this itself.</summary>
    public IReadOnlyList<RecipeStep> OrderedSteps =>
        Steps.OrderBy(static s => s.Number).ToList();

    /// <summary>
    /// Sequence numbers that start ticked for consumption, so COOK-08 doesn't re-derive the
    /// optional-ingredient rule.
    /// </summary>
    public IReadOnlyList<int> DefaultIncludedSequenceNumbers =>
        Ingredients.Where(static i => i.IsIncludedByDefault)
                   .Select(static i => i.SequenceNumber)
                   .OrderBy(static n => n)
                   .ToList();

    public static CookingSessionRequest FromDraft(
        Guid sessionId,
        CookingSessionDraft draft,
        CookingSessionOrigin origin) =>
        new(
            SessionId: sessionId,
            RecipeId: draft.RecipeId,
            RecipeTitle: draft.RecipeTitle?.Trim() ?? string.Empty,
            // A source without servings gets 1, and the servings control is hidden for that
            // session rather than silently scaling against a number nobody wrote down.
            BaseServings: draft.BaseServings ?? CookingDefaults.MinServings,
            Ingredients: draft.Ingredients,
            Steps: draft.Steps,
            Origin: origin,
            ServingsScalingEnabled: draft.BaseServings is not null);
}