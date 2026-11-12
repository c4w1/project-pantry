using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// UI-08. Suggestions for correcting classifications. Candidates come from the registered
/// <see cref="IIngredientClassifier"/>, so a replacement classifier supplies them too; the
/// shared INT-02 entry is left unchanged.
/// </summary>
public sealed class IngredientSuggestionService : IIngredientSuggestionService
{
    private readonly IIngredientRepository _ingredients;
    private readonly IInventoryRepository _inventory;
    private readonly IIngredientClassifier _classifier;
    private readonly ILogger<IngredientSuggestionService> _logger;
    private readonly IngredientAliasDictionary _aliases;

    public IngredientSuggestionService(
        IIngredientRepository ingredients,
        IInventoryRepository inventory,
        IIngredientClassifier classifier,
        ILogger<IngredientSuggestionService> logger,
        IngredientAliasDictionary? aliases = null)
    {
        _ingredients = ingredients;
        _inventory = inventory;
        _classifier = classifier;
        _logger = logger;
        _aliases = aliases ?? new IngredientAliasDictionary();
    }

    public async Task<IReadOnlyList<string>> GetKnownIngredientNamesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> pantryNames = [];
        try
        {
            pantryNames = (await _ingredients.GetAllAsync(cancellationToken)).Select(ingredient => ingredient.Name).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Suggestions are a convenience; the dictionary alone still helps.
            _logger.LogWarning(ex, "Could not load pantry ingredient names for suggestions");
        }

        return pantryNames
            .Concat(_aliases.IngredientNames)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<IReadOnlyList<string>>> GetExistingIngredientMatchesAsync(
        IReadOnlyList<string> ingredientNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ingredientNames);

        IReadOnlyList<string> pantryNames;
        try
        {
            pantryNames = (await _inventory.GetAllAsync(cancellationToken))
                .Where(item => item.Quantity > 0)
                .Select(item => item.Ingredient?.Name.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not load stocked pantry ingredients for duplicate recognition");
            return ingredientNames.Select(_ => (IReadOnlyList<string>)[]).ToArray();
        }

        return ingredientNames
            .Select(name => FindExistingMatches(name, pantryNames))
            .ToArray();
    }

    private IReadOnlyList<string> FindExistingMatches(string ingredientName, IReadOnlyList<string> pantryNames)
    {
        var targetTokens = CoreTokens(ingredientName);
        if (targetTokens.Length == 0)
            return [];

        return pantryNames
            .Select(name => (Name: name, Tokens: CoreTokens(name)))
            .Where(match => match.Tokens.Length > 0 && targetTokens.SequenceEqual(match.Tokens))
            .OrderByDescending(match => string.Equals(match.Name, ingredientName.Trim(), StringComparison.OrdinalIgnoreCase))
            .ThenBy(match => match.Name, StringComparer.OrdinalIgnoreCase)
            .Select(match => match.Name)
            .ToArray();
    }

    private string[] CoreTokens(string name)
        => IngredientAliasDictionary.Tokenize(name)
            .Where(token => !_aliases.IsDescriptor(token))
            .ToArray();

    public async Task<IReadOnlyList<IReadOnlyList<string>>> GetCandidatesAsync(
        IReadOnlyList<string> receiptDescriptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receiptDescriptions);
        if (receiptDescriptions.Count == 0)
            return [];

        var classifications = await _classifier.ClassifyAsync(
            receiptDescriptions
                .Select(description => new ProductClassificationRequest(description, ProductNameNormalizer.Normalize(description)))
                .ToList(),
            cancellationToken);

        return classifications
            .Select(classification => classification.MatchKind == IngredientMatchKind.Ambiguous && classification.Candidates is { Count: > 1 } candidates
                ? candidates
                : (IReadOnlyList<string>)[])
            .ToList();
    }
}
