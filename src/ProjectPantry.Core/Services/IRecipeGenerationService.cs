using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// AI-01: turns a pantry snapshot and options into structured recipes using the provider and API key
/// saved in Settings. Expected failures (missing key, rate limit, bad reply, ...) come back as a failed
/// <see cref="RecipeGenerationResult"/>, never as an exception. Cancelling the token still throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
public interface IRecipeGenerationService
{
    Task<RecipeGenerationResult> GenerateAsync(
        RecipeGenerationRequest request,
        CancellationToken cancellationToken = default);
}
