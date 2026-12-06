namespace ProjectPantry.Core.Models.Cooking;

/// <summary>Deterministic, dependency-free checks on a <see cref="CookingConsumptionConfirmation"/>.</summary>
public static class CookingConsumptionValidation
{
    /// <summary>Upper bound on one entry, far above any real recipe. Stops a runaway number box value.</summary>
    public const decimal MaxQuantity = 1_000_000m;

    public static IReadOnlyList<CookingIssue> Validate(CookingConsumptionConfirmation confirmation)
    {
        var issues = new List<CookingIssue>();

        if (confirmation.SessionId == Guid.Empty)
        {
            issues.Add(Invalid("SessionId is required.", null));
        }

        if (confirmation.RecipeId == Guid.Empty)
        {
            issues.Add(Invalid("RecipeId is required.", null));
        }

        if (confirmation.Entries is null)
        {
            issues.Add(Invalid("Entries are required.", null));
            return issues;
        }

        var seen = new HashSet<int>();

        foreach (var entry in confirmation.Entries)
        {
            if (entry.SequenceNumber <= 0)
            {
                issues.Add(Invalid("SequenceNumber must be positive.", entry.SequenceNumber));
            }
            else if (!seen.Add(entry.SequenceNumber))
            {
                issues.Add(Invalid("SequenceNumber must be unique.", entry.SequenceNumber));
            }

            var name = entry.IngredientName?.Trim();

            if (string.IsNullOrEmpty(name))
            {
                issues.Add(Invalid("IngredientName is required.", entry.SequenceNumber));
            }
            else if (name.Length > CookingDefaults.MaxIngredientNameLength)
            {
                issues.Add(Invalid(
                    $"IngredientName must not exceed {CookingDefaults.MaxIngredientNameLength} characters.",
                    entry.SequenceNumber));
            }

            if (!Enum.IsDefined(entry.Unit))
            {
                issues.Add(Invalid("Unit is not a known measurement unit.", entry.SequenceNumber));
            }

            if (entry.QuantityUsed < CookingDefaults.MinimumDeductibleQuantity || entry.QuantityUsed > MaxQuantity)
            {
                issues.Add(Invalid(
                    $"QuantityUsed must be between {CookingDefaults.MinimumDeductibleQuantity} and {MaxQuantity}.",
                    entry.SequenceNumber));
            }
        }

        return issues;
    }

    private static CookingIssue Invalid(string message, int? sequenceNumber) =>
        new(CookingIssueCodes.InvalidRequest, message, sequenceNumber);
}
