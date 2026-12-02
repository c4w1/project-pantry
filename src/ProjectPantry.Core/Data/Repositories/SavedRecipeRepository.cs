using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="ISavedRecipeRepository"/>
public sealed class SavedRecipeRepository(IDbContextFactory<PantryDbContext> contextFactory) : ISavedRecipeRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Saving a recipe that is already saved, field for field, returns the existing save instead of adding
    /// a copy. The recipes page keeps its results when the user goes back, so the same generated recipe
    /// can be opened and saved more than once.
    /// </summary>
    public async Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var validationErrors = RecipeContractValidation.ValidateRecipe(recipe);
        if (validationErrors.Count > 0)
            throw new ArgumentException(string.Join(" ", validationErrors), nameof(recipe));

        var json = Serialize(recipe);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var existing = await db.SavedRecipes.AsNoTracking()
            .FirstOrDefaultAsync(saved => saved.RecipeJson == json, cancellationToken);
        if (existing is not null && ToModel(existing) is { } alreadySaved)
            return alreadySaved;

        var savedRecipe = new SavedRecipe(Guid.NewGuid(), recipe, DateTime.UtcNow);
        db.SavedRecipes.Add(new SavedRecipeEntity
        {
            Id = savedRecipe.Id,
            Title = recipe.Title.Trim(),
            RecipeJson = json,
            SavedAt = savedRecipe.SavedAt
        });
        await db.SaveChangesAsync(cancellationToken);
        return savedRecipe;
    }

    /// <summary>Rows that can no longer be read are left out, so one damaged save doesn't hide the rest.</summary>
    public async Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var entities = await db.SavedRecipes.AsNoTracking()
            .OrderByDescending(recipe => recipe.SavedAt)
            .ThenBy(recipe => recipe.Title)
            .ToListAsync(cancellationToken);

        return entities.Select(ToModel).OfType<SavedRecipe>().ToArray();
    }

    /// <summary>Null when no save has this id, or when that save can no longer be read.</summary>
    public async Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            return null;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await db.SavedRecipes.AsNoTracking()
            .SingleOrDefaultAsync(recipe => recipe.Id == id, cancellationToken);
        return entity is null ? null : ToModel(entity);
    }

    private static string Serialize(RecipeDto recipe) => JsonSerializer.Serialize(recipe, SerializerOptions);

    /// <summary>
    /// Null when the stored JSON can't be parsed or no longer passes the recipe contract, for example after
    /// a manual edit of the database or a change to <see cref="RecipeDto"/> that old rows don't satisfy.
    /// The detail and list screens assume a valid recipe, so an invalid one is never handed to them.
    /// </summary>
    private static SavedRecipe? ToModel(SavedRecipeEntity entity)
    {
        RecipeDto? recipe;
        try
        {
            recipe = JsonSerializer.Deserialize<RecipeDto>(entity.RecipeJson, SerializerOptions);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return null;
        }

        // A null ingredient entry ("ingredients": [null]) would throw inside ValidateRecipe, so check it first.
        if (recipe is null
            || recipe.Ingredients?.Any(ingredient => ingredient is null) == true
            || RecipeContractValidation.ValidateRecipe(recipe).Count > 0)
            return null;

        return new SavedRecipe(entity.Id, recipe, entity.SavedAt);
    }
}
