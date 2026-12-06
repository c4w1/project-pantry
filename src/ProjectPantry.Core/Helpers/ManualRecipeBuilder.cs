using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Helpers;

public sealed record ManualIngredientInput(
    string Name,
    decimal? Amount,
    string? Unit,
    string? Notes);

public sealed record ManualRecipeInput(
    string? Title,
    string? Description,
    int Servings,
    int PrepTimeMinutes,
    int CookTimeMinutes,
    MealType MealType,
    IReadOnlyList<ManualIngredientInput> Ingredients,
    IReadOnlyList<string> Instructions);

public sealed record ManualRecipeBuildResult(RecipeDto? Recipe, IReadOnlyList<string> Errors)
{
    public bool Success => Recipe is not null && Errors.Count == 0;
}

public static class ManualRecipeBuilder
{
    public static ManualRecipeBuildResult Build(
        ManualRecipeInput input, IReadOnlyDictionary<string, string>? pantryNames = null)
    {
        var errors = new List<string>();

        // Map structured ingredients, applying pantry name resolution if a match is found
        var ingredients = input.Ingredients
            .Where(i => !string.IsNullOrWhiteSpace(i.Name))
            .Select(i =>
            {
                var name = i.Name.Trim();
                var isFromPantry = false;
                
                if (pantryNames is not null && pantryNames.TryGetValue(name, out var pantrySpelling))
                {
                    name = pantrySpelling;
                    isFromPantry = true;
                }

                return new RecipeIngredientDto(name, i.Amount, i.Unit, isFromPantry, i.Notes?.Trim());
            })
            .ToList();

        // Map non-empty instructions
        var instructions = input.Instructions
            .Select(step => step.Trim())
            .Where(step => step.Length > 0)
            .ToList();

        var recipe = new RecipeDto(
            (input.Title ?? string.Empty).Trim(),
            (input.Description ?? string.Empty).Trim(),
            input.Servings,
            input.PrepTimeMinutes,
            input.CookTimeMinutes,
            input.MealType,
            ingredients,
            instructions);

        foreach (var problem in RecipeContractValidation.ValidateRecipe(recipe))
        {
            errors.Add(problem);
        }

        return errors.Count == 0 ? new(recipe, []) : new(null, errors);
    }
}