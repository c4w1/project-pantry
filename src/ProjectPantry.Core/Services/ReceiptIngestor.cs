using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// <see cref="IReceiptIngestor"/> over the ingestion stages:
///
/// <see cref="ReceiptLineFilter"/> → <see cref="IAliasRepository"/> (one lookup) → <see cref="IReceiptLineClassifier"/>
/// (one call, unresolved lines only; skipped when every line has an alias) → <see cref="ReceiptClassificationValidator"/>
/// → <see cref="IngredientNameMatcher"/>.
///
/// A quantity printed on the receipt always wins over the classifier's. A classifier failure leaves its
/// lines Unresolved instead of failing the receipt. Logging records counts only, never receipt text.
/// </summary>
public sealed class ReceiptIngestor : IReceiptIngestor
{
    private const decimal AliasConfidence = 1m;

    private readonly IAliasRepository _aliases;
    private readonly IReceiptLineClassifier _classifier;
    private readonly IIngredientRepository _ingredients;
    private readonly ILogger<ReceiptIngestor> _logger;

    public ReceiptIngestor(
        IAliasRepository aliases,
        IReceiptLineClassifier classifier,
        IIngredientRepository ingredients,
        ILogger<ReceiptIngestor> logger)
    {
        _aliases = aliases;
        _classifier = classifier;
        _ingredients = ingredients;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ParsedReceiptItem>> IngestAsync(
        string ocrText,
        string? store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ocrText);
        cancellationToken.ThrowIfCancellationRequested();

        var lines = ReceiptLineFilter.Filter(ocrText);
        if (lines.Count == 0)
        {
            _logger.LogInformation("Receipt ingest found no product lines");
            return [];
        }

        var keys = lines.Select(line => line.NormalizedKey).Distinct(StringComparer.Ordinal).ToList();
        var aliases = await _aliases.LookupAsync(keys, store, cancellationToken);
        var knownNames = (await _ingredients.GetAllAsync(cancellationToken)).Select(ingredient => ingredient.Name).ToList();

        var unresolved = keys.Where(key => !aliases.ContainsKey(key)).ToList();
        var classified = unresolved.Count == 0
            ? new Dictionary<string, ValidatedClassification>()
            : ReceiptClassificationValidator.Validate(unresolved, await ClassifyAsync(unresolved, knownNames, cancellationToken));

        var items = new List<ParsedReceiptItem>(lines.Count);
        var nonFood = 0;
        foreach (var line in lines)
        {
            if (aliases.TryGetValue(line.NormalizedKey, out var alias))
            {
                items.Add(Item(line, alias.IngredientName, null, null, ParsedItemSource.Alias, AliasConfidence, knownNames));
                continue;
            }

            var result = classified[line.NormalizedKey];
            switch (result.Outcome)
            {
                case ClassificationOutcome.NonFood:
                    nonFood++;
                    break;
                case ClassificationOutcome.Accepted:
                    items.Add(Item(line, result.IngredientName, result.Amount, result.Unit,
                        ParsedItemSource.Classifier, result.Confidence, knownNames));
                    break;
                default:
                    items.Add(Item(line, null, null, null, ParsedItemSource.Unresolved, 0m, knownNames));
                    break;
            }
        }

        _logger.LogInformation(
            "Receipt ingested: {LineCount} product lines, {AliasCount} by alias, {ClassifiedCount} classified, {UnresolvedCount} unresolved, {NonFoodCount} non-food dropped, {ClassifierLineCount} lines sent to the classifier",
            lines.Count,
            items.Count(item => item.Source == ParsedItemSource.Alias),
            items.Count(item => item.Source == ParsedItemSource.Classifier),
            items.Count(item => item.Source == ParsedItemSource.Unresolved),
            nonFood,
            unresolved.Count);

        return items;
    }

    public async Task ConfirmItemsAsync(
        IReadOnlyList<ConfirmedReceiptItem> items,
        string? store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        var normalized = items
            .Select(item =>
            {
                ArgumentNullException.ThrowIfNull(item);
                var key = ReceiptLineFilter.NormalizedKey(item.NormalizedKey ?? string.Empty);
                // The same rule as ReceiptLineFilter: a line without letters is never a product.
                return !key.Any(char.IsLetter)
                    ? throw new ArgumentException("A confirmed item has no receipt line text.", nameof(items))
                    : item with { NormalizedKey = key };
            })
            .ToList();
        if (normalized.Count == 0)
            return;

        await _aliases.UpsertAsync(normalized, store, cancellationToken);
        _logger.LogInformation("Saved {AliasCount} confirmed receipt aliases", normalized.Count);
    }

    private async Task<IReadOnlyList<ReceiptLineClassification>> ClassifyAsync(
        IReadOnlyList<string> lines,
        IReadOnlyList<string> knownNames,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _classifier.ClassifyAsync(lines, knownNames, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The receipt still loads; every line it would have classified is left for the user.
            _logger.LogWarning(ex, "Receipt line classifier failed for {LineCount} lines", lines.Count);
            return [];
        }
    }

    private static ParsedReceiptItem Item(
        FilteredReceiptLine line,
        string? ingredientName,
        decimal? classifierAmount,
        MeasurementUnit? classifierUnit,
        ParsedItemSource source,
        decimal confidence,
        IReadOnlyCollection<string> knownNames)
    {
        var existing = ingredientName is null ? null : IngredientNameMatcher.Match(ingredientName, knownNames);
        var printed = line.Amount is not null;

        return new ParsedReceiptItem(
            line.SequenceNumber,
            line.RawText,
            line.NormalizedKey,
            existing ?? ingredientName,
            printed ? line.Amount : classifierAmount,
            printed ? line.Unit : classifierUnit,
            line.Price,
            source,
            confidence,
            MatchesExistingIngredient: existing is not null);
    }
}
