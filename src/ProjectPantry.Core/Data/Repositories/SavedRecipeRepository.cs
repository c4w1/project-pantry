using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="ISavedRecipeRepository"/>
public sealed class SavedRecipeRepository(IDbContextFactory<PantryDbContext> contextFactory) : ISavedRecipeRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var validationErrors = RecipeContractValidation.ValidateRecipe(recipe);
        if (validationErrors.Count > 0)
            throw new ArgumentException(string.Join(" ", validationErrors), nameof(recipe));

        var savedRecipe = new SavedRecipe(Guid.NewGuid(), recipe, DateTime.UtcNow);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.SavedRecipes.Add(ToEntity(savedRecipe));
        await db.SaveChangesAsync(cancellationToken);
        return savedRecipe;
    }

    public async Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var entities = await db.SavedRecipes.AsNoTracking()
            .OrderByDescending(recipe => recipe.SavedAt)
            .ThenBy(recipe => recipe.Title)
            .ToListAsync(cancellationToken);

        return entities.Select(ToModel).ToArray();
    }

    public async Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            return null;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await db.SavedRecipes.AsNoTracking()
            .SingleOrDefaultAsync(recipe => recipe.Id == id, cancellationToken);
        return entity is null ? null : ToModel(entity);
    }

    private static SavedRecipeEntity ToEntity(SavedRecipe recipe) => new()
    {
        Id = recipe.Id,
        Title = recipe.Recipe.Title.Trim(),
        RecipeJson = JsonSerializer.Serialize(recipe.Recipe, SerializerOptions),
        SavedAt = recipe.SavedAt
    };

    private static SavedRecipe ToModel(SavedRecipeEntity entity)
    {
        var recipe = JsonSerializer.Deserialize<RecipeDto>(entity.RecipeJson, SerializerOptions)
            ?? throw new InvalidOperationException("A saved recipe could not be read.");
        return new SavedRecipe(entity.Id, recipe, entity.SavedAt);
    }
}
