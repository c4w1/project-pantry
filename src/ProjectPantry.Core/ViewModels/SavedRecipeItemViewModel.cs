using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Presentation data for one recipe in the saved-recipes list.</summary>
public sealed class SavedRecipeItemViewModel
{
    public SavedRecipeItemViewModel(SavedRecipe savedRecipe)
    {
        SavedRecipe = savedRecipe ?? throw new ArgumentNullException(nameof(savedRecipe));
        Recipe = new RecipeItemViewModel(savedRecipe.Recipe, savedRecipe.Id);
    }

    public SavedRecipe SavedRecipe { get; }
    public RecipeItemViewModel Recipe { get; }
    public string Title => Recipe.Title;
    public string Description => Recipe.Description;
    public bool HasDescription => Recipe.HasDescription;
    public string SummaryText => Recipe.SummaryText;
    public string SavedOnText => $"Saved {SavedRecipe.SavedAt.ToLocalTime():MMM d, yyyy}";
}
