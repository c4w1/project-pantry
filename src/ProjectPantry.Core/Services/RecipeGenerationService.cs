using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// AI-01: config → pantry check → prompt → provider → parser. A reply with no usable recipe is retried
/// once before giving up with MalformedResponse; every other failure is returned straight away.
/// </summary>
public sealed class RecipeGenerationService(
    IAiProviderConfigLoader configLoader,
    IRecipePromptBuilder promptBuilder,
    IRecipeResponseParser responseParser,
    IEnumerable<IRecipeModelClient> clients,
    ILogger<RecipeGenerationService> logger)
    : IRecipeGenerationService
{
    /// <summary>The first call plus one retry on a malformed reply.</summary>
    public const int MaxAttempts = 2;

    private readonly IReadOnlyList<IRecipeModelClient> _clients = clients.ToList();

    public async Task<RecipeGenerationResult> GenerateAsync(
        RecipeGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var configResult = await configLoader.LoadAsync(cancellationToken);
        if (configResult.Config is not { } config)
        {
            return RecipeGenerationResult.Failed(
                configResult.Failure ?? RecipeGenerationFailure.MissingApiKey,
                configResult.Message ?? "Add your AI API key in Settings to generate recipes.");
        }

        var pantry = (request.Pantry ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.Name) && item.Quantity > 0)
            .ToList();
        if (pantry.Count == 0)
        {
            return RecipeGenerationResult.Failed(RecipeGenerationFailure.NoUsablePantryData,
                "Your pantry is empty. Add some ingredients first, then try again.");
        }

        var client = _clients.FirstOrDefault(c => string.Equals(c.Provider, config.Provider, StringComparison.Ordinal));
        if (client is null)
        {
            return RecipeGenerationResult.Failed(RecipeGenerationFailure.MissingApiKey,
                $"Recipe generation doesn't support {config.Provider} yet. Choose another provider in Settings.");
        }

        var cleaned = request with { Pantry = pantry, Options = Normalize(request.Options) };
        var prompt = promptBuilder.Build(cleaned);

        var excludedRecipeSeen = false;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var reply = await client.CompleteAsync(
                prompt, config.ApiKey, config.Model, cancellationToken, config.BaseUrl);
            if (reply.Failure is { } failure)
            {
                return RecipeGenerationResult.Failed(failure, reply.Message ?? "Recipe generation failed. Try again.");
            }

            var recipes = responseParser.Parse(reply.Text, cleaned);
            if (recipes.Count > 0)
            {
                var allowedRecipes = recipes
                    .Where(recipe => RecipeFilterRules.FindExcludedIngredients(recipe, cleaned.Options.ExcludedIngredients).Count == 0)
                    .ToList();

                if (allowedRecipes.Count > 0)
                {
                    if (allowedRecipes.Count != recipes.Count)
                        logger.LogWarning("Discarded {RejectedRecipeCount} generated recipe(s) that named excluded ingredients",
                            recipes.Count - allowedRecipes.Count);

                    logger.LogInformation("{Provider} {Model} returned {RecipeCount} recipes on attempt {Attempt}",
                        config.Provider, config.Model.Id, allowedRecipes.Count, attempt);
                    return RecipeGenerationResult.Succeeded(allowedRecipes);
                }

                excludedRecipeSeen = true;
                logger.LogWarning("Every generated recipe named an explicitly excluded ingredient (attempt {Attempt} of {MaxAttempts})",
                    attempt, MaxAttempts);
                continue;

            }

            logger.LogWarning("{Provider} reply had no usable recipe (attempt {Attempt} of {MaxAttempts})",
                config.Provider, attempt, MaxAttempts);
        }

        return excludedRecipeSeen
            ? RecipeGenerationResult.Failed(RecipeGenerationFailure.ExcludedIngredientDetected,
                "The AI included an explicitly excluded ingredient. No recipes were shown. Try again or revise the restrictions. AI recipes cannot guarantee allergen safety or prevent cross-contamination.")
            : RecipeGenerationResult.Failed(RecipeGenerationFailure.MalformedResponse,
                "The AI's reply couldn't be read as recipes. Try again, or change the options.");
    }

    /// <summary>Out-of-range options are repaired rather than rejected: a bad value means "no preference".</summary>
    private static RecipeGenerationOptions Normalize(RecipeGenerationOptions? options)
    {
        options ??= new RecipeGenerationOptions();
        return options with
        {
            Servings = options.Servings is > 0 ? options.Servings : null,
            MaxTotalTimeMinutes = options.MaxTotalTimeMinutes is > 0 ? options.MaxTotalTimeMinutes : null,
            MealType = Enum.IsDefined(options.MealType) ? options.MealType : MealType.Any,
            RecipeCount = Math.Clamp(options.RecipeCount, 1, RecipeContractValidation.MaxRecipeCount),
            DietaryPreference = Enum.IsDefined(options.DietaryPreference) ? options.DietaryPreference : DietaryPreference.Any,
            ExcludedIngredients = RecipeFilterRules.NormalizeExclusions(options.ExcludedIngredients)
        };
    }
}
