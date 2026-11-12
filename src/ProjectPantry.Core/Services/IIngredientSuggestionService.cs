namespace ProjectPantry.Core.Services;

/// <summary>UI-08. Helps the user correct a classification: known ingredient names and ambiguous-match candidates.</summary>
public interface IIngredientSuggestionService
{
    /// <summary>
    /// Names to suggest while typing: the user's existing pantry ingredients first (the importer
    /// matches names exactly, so picking one reuses that ingredient), then the dictionary's names.
    /// </summary>
    Task<IReadOnlyList<string>> GetKnownIngredientNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Currently stocked pantry names matching each proposed ingredient, in input order.</summary>
    Task<IReadOnlyList<IReadOnlyList<string>>> GetExistingIngredientMatchesAsync(
        IReadOnlyList<string> ingredientNames,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// For each receipt description, the ingredients an ambiguous match could mean
    /// ("PEPPER" → Bell Peppers, Black Pepper); empty when the match isn't ambiguous.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<string>>> GetCandidatesAsync(
        IReadOnlyList<string> receiptDescriptions,
        CancellationToken cancellationToken = default);
}
