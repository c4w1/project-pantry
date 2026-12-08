using System.Text.Json.Serialization;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Recipes;

/// <summary>Meal a recipe is meant for. Serialized by name ("Dinner"). Any means no preference.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MealType>))]
public enum MealType
{
    Any,
    Breakfast,
    Lunch,
    Dinner,
    Snack,
    Dessert
}

/// <summary>
/// Dietary guidance sent to the recipe model. This is a preference request, not an allergy-safety
/// guarantee; use <see cref="RecipeGenerationOptions.ExcludedIngredients"/> for explicit ingredient checks.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<DietaryPreference>))]
public enum DietaryPreference
{
    Any,
    Vegetarian,
    Vegan,
    GlutenFree
}

/// <summary>
/// One pantry ingredient the AI may use. Quantity and Unit are the stored amount as the user entered it
/// (no conversion); Quantity is always positive. Rows with the same name and unit are combined, keeping
/// the soonest ExpirationDate.
/// </summary>
public sealed record PantrySnapshotItem(
    string Name,
    decimal Quantity,
    MeasurementUnit Unit,
    DateOnly? ExpirationDate = null,
    StorageLocation? StorageLocation = null);

/// <summary>What the user asked for. Null Servings / MaxTotalTimeMinutes means no constraint.</summary>
public sealed record RecipeGenerationOptions(
    int? Servings = null,
    int? MaxTotalTimeMinutes = null,
    MealType MealType = MealType.Any,
    int RecipeCount = 3,
    DietaryPreference DietaryPreference = DietaryPreference.Any,
    IReadOnlyList<string>? ExcludedIngredients = null);

/// <summary>AI-01 input: the pantry snapshot (AI-05 output) plus the user's options.</summary>
public sealed record RecipeGenerationRequest(
    IReadOnlyList<PantrySnapshotItem> Pantry,
    RecipeGenerationOptions Options);

/// <summary>
/// One recipe ingredient. Unit is a <see cref="MeasurementUnit"/> name ("Gram", "Cup") whenever one fits,
/// so it compares directly with pantry rows; otherwise free text ("pinch"), or null for a plain count
/// ("2 eggs" may use "Count" or null). When IsFromPantry is true, Name is the pantry snapshot name exactly.
/// </summary>
public sealed record RecipeIngredientDto(
    string Name,
    decimal? Amount,
    string? Unit,
    bool IsFromPantry,
    string? Notes = null);

/// <summary>AI-04 output: one structured recipe. Instructions are ordered steps without numbering.</summary>
public sealed record RecipeDto(
    string Title,
    string Description,
    int Servings,
    int PrepTimeMinutes,
    int CookTimeMinutes,
    MealType MealType,
    IReadOnlyList<RecipeIngredientDto> Ingredients,
    IReadOnlyList<string> Instructions)
{
    [JsonIgnore]
    public int TotalTimeMinutes => PrepTimeMinutes + CookTimeMinutes;
}

/// <summary>Why recipe generation failed. Every value comes with a message safe to show the user.</summary>
public enum RecipeGenerationFailure
{
    /// <summary>No provider is selected, the provider is unsupported, or no API key is saved for it.</summary>
    MissingApiKey,
    /// <summary>The saved key has the wrong format, or the provider rejected it (401/403).</summary>
    InvalidApiKey,
    /// <summary>The provider returned 429.</summary>
    RateLimited,
    /// <summary>No connection, a timeout, or a provider-side error (5xx).</summary>
    Network,
    /// <summary>The provider answered but returned no text.</summary>
    EmptyResponse,
    /// <summary>The reply had no usable recipe after one retry.</summary>
    MalformedResponse,
    /// <summary>Every generated recipe named an explicitly excluded ingredient.</summary>
    ExcludedIngredientDetected,
    /// <summary>The pantry snapshot has nothing to cook with.</summary>
    NoUsablePantryData
}

/// <summary>
/// AI-01 result. On success Recipes holds at least one valid recipe and Failure is null; on failure
/// Recipes is empty and Message explains it to the user. Never contains the API key.
/// </summary>
public sealed record RecipeGenerationResult(
    IReadOnlyList<RecipeDto> Recipes,
    RecipeGenerationFailure? Failure = null,
    string? Message = null)
{
    public bool Success => Failure is null;

    public static RecipeGenerationResult Succeeded(IReadOnlyList<RecipeDto> recipes) => new(recipes);

    public static RecipeGenerationResult Failed(RecipeGenerationFailure failure, string message) =>
        new([], failure, message);
}

/// <summary>Reusable contract checks; these do not depend on a UI, AI provider, or database.</summary>
public static class RecipeContractValidation
{
    /// <summary>Max length of an ingredient name, matching IngredientEntity.Name.</summary>
    public const int MaxIngredientNameLength = 100;

    public const int MaxRecipeCount = 10;

    public static IReadOnlyList<string> ValidateRequest(RecipeGenerationRequest request)
    {
        var errors = new List<string>();
        if (request.Pantry is null) errors.Add("Pantry is required.");
        else
        {
            foreach (var item in request.Pantry)
            {
                if (string.IsNullOrWhiteSpace(item.Name)) errors.Add("Pantry item names are required.");
                if (item.Quantity <= 0) errors.Add($"Pantry item '{item.Name}': Quantity must be greater than zero.");
            }
        }

        if (request.Options is null) errors.Add("Options are required.");
        else
        {
            if (request.Options.Servings is <= 0) errors.Add("Servings must be positive when provided.");
            if (request.Options.MaxTotalTimeMinutes is <= 0) errors.Add("MaxTotalTimeMinutes must be positive when provided.");
            if (request.Options.RecipeCount is < 1 or > MaxRecipeCount)
                errors.Add($"RecipeCount must be between 1 and {MaxRecipeCount}.");
        }
        return errors;
    }

    public static IReadOnlyList<string> ValidateRecipe(RecipeDto recipe)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(recipe.Title)) errors.Add("Title is required.");
        if (recipe.Description is null) errors.Add("Description must not be null.");
        if (recipe.Servings <= 0) errors.Add("Servings must be positive.");
        if (recipe.PrepTimeMinutes < 0) errors.Add("PrepTimeMinutes must not be negative.");
        if (recipe.CookTimeMinutes < 0) errors.Add("CookTimeMinutes must not be negative.");
        if (recipe.Ingredients is null || recipe.Ingredients.Count == 0) errors.Add("At least one ingredient is required.");
        else
        {
            foreach (var ingredient in recipe.Ingredients)
                errors.AddRange(ValidateIngredient(ingredient).Select(error => $"Ingredient '{ingredient.Name}': {error}"));
        }
        if (recipe.Instructions is null || recipe.Instructions.Count == 0) errors.Add("At least one instruction is required.");
        else if (recipe.Instructions.Any(string.IsNullOrWhiteSpace)) errors.Add("Instructions must not contain blank steps.");
        return errors;
    }

    public static IReadOnlyList<string> ValidateIngredient(RecipeIngredientDto ingredient)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ingredient.Name)) errors.Add("Name is required.");
        else if (ingredient.Name.Length > MaxIngredientNameLength)
            errors.Add($"Name must not exceed {MaxIngredientNameLength} characters.");
        if (ingredient.Amount is <= 0) errors.Add("Amount must be greater than zero when provided.");
        if (ingredient.Unit is not null && string.IsNullOrWhiteSpace(ingredient.Unit)) errors.Add("Unit must not be blank when provided.");
        return errors;
    }
}
