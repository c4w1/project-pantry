using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Models.Cooking;

/// <summary>
/// One recipe line to check against the pantry, already scaled to the servings the user picked.
/// <see cref="Index"/> is the line's position in the recipe; lines are checked in that order, so a later
/// line only sees what earlier lines left (2 eggs, then 3 eggs, with 4 in the pantry: the second is short).
/// </summary>
public sealed record RecipeNeed(int Index, string Name, decimal? Quantity, string? Unit)
{
    /// <summary>
    /// The unit as a <see cref="MeasurementUnit"/>, or null when the line has no amount or its unit is free
    /// text ("pinch", "clove", "drizzle"). An amount with no unit means Count.
    /// </summary>
    public MeasurementUnit? ResolvedUnit
    {
        get
        {
            if (Quantity is null or <= 0)
            {
                return null;
            }

            var text = Unit?.Replace(" ", string.Empty).Trim();
            if (string.IsNullOrEmpty(text))
            {
                return MeasurementUnit.Count;
            }

            // Reject numeric strings: Enum.TryParse would accept "1" as a value.
            if (!char.IsLetter(text[0]))
            {
                return null;
            }

            return Enum.TryParse<MeasurementUnit>(text, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                ? parsed
                : null;
        }
    }

    /// <summary>"3", "250 g", "1 clove", or empty when there is no amount.</summary>
    public string NeedText
    {
        get
        {
            if (Quantity is null or <= 0)
            {
                return string.Empty;
            }

            if (ResolvedUnit is { } unit)
            {
                return QuantityFormatter.Format(Quantity.Value, unit);
            }

            return $"{QuantityFormatter.Number(Quantity.Value)} {Unit}".Trim();
        }
    }

    /// <summary>
    /// Builds a need from a recipe ingredient. <paramref name="scale"/> is target servings divided by the
    /// recipe's servings; the amount is rounded once to 3 places (away from zero), as the cooking lane does.
    /// An amount that rounds to nothing counts as no amount.
    /// </summary>
    public static RecipeNeed FromDto(int index, RecipeIngredientDto ingredient, decimal scale)
    {
        decimal? quantity = null;
        if (ingredient.Amount is { } amount && amount > 0)
        {
            var scaled = Math.Round(amount * scale, 3, MidpointRounding.AwayFromZero);
            quantity = scaled > 0 ? scaled : null;
        }

        return new RecipeNeed(index, ingredient.Name, quantity, ingredient.Unit);
    }
}

/// <summary>One pantry row, as the check sees it. Quantity is in <see cref="Unit"/>; no conversion applied.</summary>
public sealed record PantryStockItem(string Name, decimal Quantity, MeasurementUnit Unit);

/// <summary>A pairing of a recipe ingredient name with a pantry ingredient name, for a yes/no decision.</summary>
public sealed record PantryMatchChoice(string RecipeName, string PantryName);

/// <summary>Decisions the user made this visit about similar-looking names. Both are optional.</summary>
public sealed record PantryCheckOptions(
    IReadOnlyCollection<PantryMatchChoice>? ConfirmedMatches = null,
    IReadOnlyCollection<PantryMatchChoice>? RejectedMatches = null);

public enum PantryLineStatus
{
    /// <summary>The pantry covers this line, after the lines before it took their share.</summary>
    Enough,
    /// <summary>The pantry has some of it, but not enough.</summary>
    Short,
    /// <summary>Nothing matching in the pantry (or nothing left after earlier lines).</summary>
    NotInPantry,
    /// <summary>No exact match, but similar names exist. Nothing is counted until the user decides.</summary>
    NeedsConfirmation,
    /// <summary>In the pantry, but in a kind of unit that can't be converted (weight against volume).</summary>
    CannotCompare,
    /// <summary>The recipe gives no measurable amount ("a drizzle"), so the pantry stock is shown for reference.</summary>
    Unmeasured
}

/// <summary>The result for one recipe line.</summary>
/// <param name="Needed">Amount needed in <paramref name="Unit"/>, null when there is no measurable amount.</param>
/// <param name="Shortfall">How much is missing, in <paramref name="Unit"/>. Only set for <see cref="PantryLineStatus.Short"/>.</param>
/// <param name="AvailableBefore">What was left, in <paramref name="Unit"/>, when this line was checked.</param>
/// <param name="PantryTotal">What the pantry holds in total, in <paramref name="Unit"/>, before any recipe line.</param>
/// <param name="Candidates">Similar pantry names to ask the user about. Only set for <see cref="PantryLineStatus.NeedsConfirmation"/>.</param>
public sealed record PantryCheckLine(
    int Index,
    string RecipeName,
    string NeedText,
    decimal? Needed,
    MeasurementUnit? Unit,
    PantryLineStatus Status,
    decimal? Shortfall,
    decimal? AvailableBefore,
    decimal? PantryTotal,
    string? MatchedPantryName,
    bool MatchedByConfirmation,
    IReadOnlyList<string> Candidates,
    string Summary,
    string Detail)
{
    public bool IsShortage => Status is PantryLineStatus.Short or PantryLineStatus.NotInPantry;

    public bool IsNotice => Status is PantryLineStatus.NeedsConfirmation or PantryLineStatus.CannotCompare;
}

public sealed record PantryCheckResult(IReadOnlyList<PantryCheckLine> Lines)
{
    public static PantryCheckResult Empty { get; } = new([]);

    public int ShortageCount => Lines.Count(l => l.IsShortage);

    public int NoticeCount => Lines.Count(l => l.IsNotice);

    public bool HasShortages => ShortageCount > 0;

    public bool HasNotices => NoticeCount > 0;

    /// <summary>True when there is something to check and nothing is short or unresolved.</summary>
    public bool IsAllClear => Lines.Count > 0 && !HasShortages && !HasNotices;
}
