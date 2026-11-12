using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Cooking;

public static class CookingContractValidation
{
    public static IReadOnlyList<string> ValidateDraft(
        CookingSessionDraft? draft,
        CookingSessionOrigin origin)
    {
        if (draft is null)
        {
            return ["Draft is required."];
        }

        var errors = new List<string>();

        if (draft.RecipeId == Guid.Empty)
        {
            errors.Add("RecipeId is required.");
        }

        if (string.IsNullOrWhiteSpace(draft.RecipeTitle))
        {
            errors.Add("RecipeTitle is required.");
        }
        else if (draft.RecipeTitle.Trim().Length > CookingDefaults.MaxRecipeTitleLength)
        {
            errors.Add($"RecipeTitle exceeds {CookingDefaults.MaxRecipeTitleLength} characters.");
        }

        if (draft.BaseServings is { } servings &&
            (servings < CookingDefaults.MinServings || servings > CookingDefaults.MaxServings))
        {
            errors.Add(
                $"BaseServings must be between {CookingDefaults.MinServings} and {CookingDefaults.MaxServings}.");
        }

        ValidateIngredients(draft.Ingredients, errors);
        ValidateSteps(draft.Steps, origin, errors);

        return errors;
    }

    public static IReadOnlyList<string> ValidateSession(CookingSessionRequest? session)
    {
        if (session is null)
        {
            return ["Session is required."];
        }

        var errors = new List<string>();

        if (session.SessionId == Guid.Empty)
        {
            errors.Add("SessionId is required.");
        }

        if (session.RecipeId == Guid.Empty)
        {
            errors.Add("RecipeId is required.");
        }

        if (string.IsNullOrWhiteSpace(session.RecipeTitle))
        {
            errors.Add("RecipeTitle is required.");
        }

        if (session.BaseServings < CookingDefaults.MinServings ||
            session.BaseServings > CookingDefaults.MaxServings)
        {
            errors.Add(
                $"BaseServings must be between {CookingDefaults.MinServings} and {CookingDefaults.MaxServings}.");
        }

        if (!session.ServingsScalingEnabled && session.BaseServings != CookingDefaults.MinServings)
        {
            errors.Add("A session with scaling disabled must have BaseServings = 1.");
        }

        ValidateIngredients(session.Ingredients, errors);
        ValidateSteps(session.Steps, session.Origin, errors);

        return errors;
    }

    public static bool IsValidSession(CookingSessionRequest? session) =>
        ValidateSession(session).Count == 0;

    private static void ValidateIngredients(
        IReadOnlyList<RecipeIngredientRequirement>? ingredients,
        List<string> errors)
    {
        if (ingredients is null || ingredients.Count == 0)
        {
            errors.Add("At least one ingredient is required.");
            return;
        }

        var seen = new HashSet<int>();

        foreach (var ingredient in ingredients)
        {
            var at = $"Ingredient {ingredient.SequenceNumber}";

            if (ingredient.SequenceNumber <= 0)
            {
                errors.Add($"{at}: SequenceNumber must be positive.");
            }
            else if (!seen.Add(ingredient.SequenceNumber))
            {
                errors.Add($"{at}: duplicate SequenceNumber.");
            }

            if (string.IsNullOrWhiteSpace(ingredient.IngredientName))
            {
                errors.Add($"{at}: IngredientName is required.");
            }
            else
            {
                var name = ingredient.IngredientName;

                if (name.Length != name.Trim().Length)
                {
                    // Matching is exact and trimmed everywhere else in this codebase; an untrimmed
                    // name here would quietly miss its IngredientEntity row at COOK-06.
                    errors.Add($"{at}: IngredientName must be trimmed.");
                }

                if (name.Trim().Length > CookingDefaults.MaxIngredientNameLength)
                {
                    errors.Add(
                        $"{at}: IngredientName exceeds {CookingDefaults.MaxIngredientNameLength} characters.");
                }
            }

            if (string.IsNullOrWhiteSpace(ingredient.DisplayText))
            {
                errors.Add($"{at}: DisplayText is required.");
            }

            var hasQuantity = ingredient.Quantity is not null;
            var hasUnit = ingredient.Unit is not null;

            if (hasQuantity != hasUnit)
            {
                errors.Add($"{at}: Quantity and Unit must both be present or both absent.");
            }

            if (ingredient.Quantity is { } quantity && quantity <= 0m)
            {
                errors.Add($"{at}: Quantity must be positive.");
            }

            if (ingredient.Unit is { } unit && !Enum.IsDefined(unit))
            {
                errors.Add($"{at}: Unit is not a defined MeasurementUnit.");
            }
        }
    }

    private static void ValidateSteps(
        IReadOnlyList<RecipeStep>? steps,
        CookingSessionOrigin origin,
        List<string> errors)
    {
        if (steps is null)
        {
            errors.Add("Steps is required (it may be empty only for a direct mark-as-cooked session).");
            return;
        }

        // Team answer #5: a direct "mark as cooked" never enters cooking mode, so it has nothing to
        // step through. Cooking mode without steps would be an empty screen.
        if (steps.Count == 0 && origin == CookingSessionOrigin.CookingMode)
        {
            errors.Add("A cooking-mode session requires at least one step.");
            return;
        }

        var seen = new HashSet<int>();

        foreach (var step in steps)
        {
            var at = $"Step {step.Number}";

            if (step.Number <= 0)
            {
                errors.Add($"{at}: Number must be positive.");
            }
            else if (!seen.Add(step.Number))
            {
                errors.Add($"{at}: duplicate Number.");
            }

            if (string.IsNullOrWhiteSpace(step.Text))
            {
                errors.Add($"{at}: Text is required.");
            }
        }
    }
}