using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Compares scaled recipe lines with pantry stock. Pure: no database, no writes, no side effects, and the
/// inputs are never changed. Everything the check "uses up" is a throwaway copy that exists only so that a
/// later line for the same ingredient sees what the earlier lines would have taken.
/// </summary>
public static class PantryAvailabilityCalculator
{
    /// <summary>Differences smaller than this are rounding noise from unit conversion, not a shortfall.</summary>
    public const decimal Tolerance = 0.001m;

    private sealed class Pool(string name, MeasurementUnit unit, decimal quantity)
    {
        public string Name { get; } = name;
        public MeasurementUnit Unit { get; } = unit;
        public decimal Original { get; } = quantity;
        public decimal Remaining { get; set; } = quantity;
    }

    public static PantryCheckResult Evaluate(
        IReadOnlyList<RecipeNeed> needs,
        IReadOnlyList<PantryStockItem> stock,
        PantryCheckOptions? options = null)
    {
        var pools = new Dictionary<string, List<Pool>>();
        var pantryNames = new List<string>();
        foreach (var item in stock)
        {
            var key = PantryNameMatcher.ExactKey(item.Name);
            if (key.Length == 0 || item.Quantity <= 0)
            {
                continue;
            }

            if (!pools.TryGetValue(key, out var list))
            {
                list = [];
                pools[key] = list;
                pantryNames.Add(item.Name.Trim());
            }

            list.Add(new Pool(item.Name.Trim(), item.Unit, item.Quantity));
        }

        var confirmed = options?.ConfirmedMatches ?? [];
        var rejected = new HashSet<(string Recipe, string Pantry)>(
            (options?.RejectedMatches ?? []).Select(r =>
                (PantryNameMatcher.ExactKey(r.RecipeName), PantryNameMatcher.ExactKey(r.PantryName))));

        var lines = new List<PantryCheckLine>();
        foreach (var need in needs.OrderBy(n => n.Index))
        {
            lines.Add(EvaluateLine(need, pools, pantryNames, confirmed, rejected));
        }

        return new PantryCheckResult(lines);
    }

    private static PantryCheckLine EvaluateLine(
        RecipeNeed need,
        Dictionary<string, List<Pool>> pools,
        List<string> pantryNames,
        IReadOnlyCollection<PantryMatchChoice> confirmed,
        HashSet<(string Recipe, string Pantry)> rejected)
    {
        var recipeKey = PantryNameMatcher.ExactKey(need.Name);
        var needText = need.NeedText;
        var unit = need.ResolvedUnit;

        string? poolKey = null;
        var matchedByConfirmation = false;

        if (recipeKey.Length > 0 && pools.ContainsKey(recipeKey))
        {
            poolKey = recipeKey;
        }
        else
        {
            var choice = confirmed.FirstOrDefault(c =>
                PantryNameMatcher.ExactKey(c.RecipeName) == recipeKey
                && pools.ContainsKey(PantryNameMatcher.ExactKey(c.PantryName)));
            if (choice is not null)
            {
                poolKey = PantryNameMatcher.ExactKey(choice.PantryName);
                matchedByConfirmation = true;
            }
        }

        if (poolKey is null)
        {
            var candidates = PantryNameMatcher.FindCandidates(
                need.Name,
                pantryNames,
                exclude: name => rejected.Contains((recipeKey, PantryNameMatcher.ExactKey(name))));

            if (candidates.Count > 0)
            {
                var detail = candidates.Count == 1
                    ? $"Not in your pantry under this exact name, but you have \"{candidates[0]}\". Is that the same thing?"
                    : "Not in your pantry under this exact name, but you have similar items. Is one of them the same thing?";
                return Line(need, needText, unit, PantryLineStatus.NeedsConfirmation, "Confirm match",
                    detail, candidates: candidates);
            }

            return Line(need, needText, unit, PantryLineStatus.NotInPantry, "Not in pantry",
                need.Quantity is null ? "Not in your pantry." : $"Not in your pantry. You need {needText}.");
        }

        var entries = pools[poolKey];
        var matchedName = entries[0].Name;
        var suffix = matchedByConfirmation ? $" (using \"{matchedName}\", as you confirmed)" : string.Empty;

        // No measurable amount ("a drizzle of oil", "1 clove"): show what the pantry has, nothing to compare.
        if (unit is null)
        {
            if (entries.All(e => e.Remaining <= 0))
            {
                return Line(need, needText, unit, PantryLineStatus.NotInPantry, "None left",
                    "None left: earlier lines of this recipe already use all of it." + suffix,
                    matchedName: matchedName, byConfirmation: matchedByConfirmation);
            }

            return Line(need, needText, unit, PantryLineStatus.Unmeasured, "In pantry",
                $"Your pantry has {Describe(entries)}." + suffix,
                matchedName: matchedName, byConfirmation: matchedByConfirmation);
        }

        var recipeUnit = unit.Value;
        var compatible = entries.Where(e => UnitConversion.AreConvertible(e.Unit, recipeUnit)).ToList();
        var incompatible = entries.Where(e => !UnitConversion.AreConvertible(e.Unit, recipeUnit) && e.Remaining > 0).ToList();

        if (compatible.Count == 0)
        {
            UnitConversion.TryGetFamily(recipeUnit, out var recipeFamily);
            return Line(need, needText, unit, PantryLineStatus.CannotCompare, "Can't compare units",
                $"Your pantry has {Describe(incompatible)}, but the recipe measures this by {UnitConversion.FamilyWord(recipeFamily)}, and units of different kinds can't be converted." + suffix,
                matchedName: matchedName, byConfirmation: matchedByConfirmation);
        }

        var availableBefore = compatible.Sum(e => Convert(e.Remaining, e.Unit, recipeUnit));
        var pantryTotal = compatible.Sum(e => Convert(e.Original, e.Unit, recipeUnit));
        var needed = need.Quantity!.Value;

        // Take from rows already in the recipe's unit first, then from convertible ones, in pantry order.
        var remainingNeed = needed;
        foreach (var entry in compatible.OrderBy(e => e.Unit == recipeUnit ? 0 : 1))
        {
            if (remainingNeed <= 0)
            {
                break;
            }

            var available = Convert(entry.Remaining, entry.Unit, recipeUnit);
            if (available <= 0)
            {
                continue;
            }

            var take = Math.Min(remainingNeed, available);
            entry.Remaining = take >= available ? 0m : entry.Remaining - Convert(take, recipeUnit, entry.Unit);
            remainingNeed -= take;
        }

        var shortfall = remainingNeed <= Tolerance ? 0m : remainingNeed;
        var reducedByEarlierLines = pantryTotal - availableBefore > Tolerance;

        if (shortfall == 0m)
        {
            var detail = $"You have {QuantityFormatter.Format(availableBefore, recipeUnit)}"
                         + (reducedByEarlierLines
                             ? $" left after earlier lines use {QuantityFormatter.Format(pantryTotal - availableBefore, recipeUnit)} of your {QuantityFormatter.Format(pantryTotal, recipeUnit)}"
                             : string.Empty)
                         + "." + suffix;
            return Line(need, needText, unit, PantryLineStatus.Enough, "Enough", detail,
                availableBefore: availableBefore, pantryTotal: pantryTotal,
                matchedName: matchedName, byConfirmation: matchedByConfirmation);
        }

        var shortBy = QuantityFormatter.Format(shortfall, recipeUnit, roundUp: true);
        string shortDetail;
        if (availableBefore <= Tolerance)
        {
            shortDetail = $"None left: earlier lines of this recipe already use all {QuantityFormatter.Format(pantryTotal, recipeUnit)} you have. You need {needText}.";
        }
        else
        {
            shortDetail = $"You need {needText} but have {QuantityFormatter.Format(availableBefore, recipeUnit)}"
                          + (reducedByEarlierLines
                              ? $" left, because earlier lines use {QuantityFormatter.Format(pantryTotal - availableBefore, recipeUnit)} of your {QuantityFormatter.Format(pantryTotal, recipeUnit)}"
                              : string.Empty)
                          + ".";
        }

        if (incompatible.Count > 0)
        {
            shortDetail += $" You also have {Describe(incompatible)}, which can't be converted.";
        }

        return Line(need, needText, unit, PantryLineStatus.Short, $"Short by {shortBy}", shortDetail + suffix,
            shortfall: shortfall, availableBefore: availableBefore, pantryTotal: pantryTotal,
            matchedName: matchedName, byConfirmation: matchedByConfirmation);
    }

    private static decimal Convert(decimal quantity, MeasurementUnit from, MeasurementUnit to) =>
        UnitConversion.TryConvert(quantity, from, to, out var result) ? result : 0m;

    /// <summary>"4", "250 g", or "2 cups + 8 fl oz" for a mix of units. Only rows with something left.</summary>
    private static string Describe(IEnumerable<Pool> entries)
    {
        var parts = entries
            .Where(e => e.Remaining > 0)
            .GroupBy(e => e.Unit)
            .Select(g => QuantityFormatter.Format(g.Sum(e => e.Remaining), g.Key))
            .ToList();
        return parts.Count == 0 ? "none" : string.Join(" + ", parts);
    }

    private static PantryCheckLine Line(
        RecipeNeed need,
        string needText,
        MeasurementUnit? unit,
        PantryLineStatus status,
        string summary,
        string detail,
        decimal? shortfall = null,
        decimal? availableBefore = null,
        decimal? pantryTotal = null,
        string? matchedName = null,
        bool byConfirmation = false,
        IReadOnlyList<string>? candidates = null) =>
        new(need.Index,
            need.Name.Trim(),
            needText,
            unit is null ? null : need.Quantity,
            unit,
            status,
            shortfall,
            availableBefore,
            pantryTotal,
            matchedName,
            byConfirmation,
            candidates ?? [],
            summary,
            detail);
}
