using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IAliasRepository"/>
public sealed class AliasRepository(IDbContextFactory<PantryDbContext> contextFactory, TimeProvider? timeProvider = null)
    : IAliasRepository
{
    private const int MaxKeyLength = 200;
    private const int MaxNameLength = 100;
    private const int MaxStoreLength = 100;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyDictionary<string, IngredientAliasEntity>> LookupAsync(
        IReadOnlyCollection<string> normalizedKeys,
        string? store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(normalizedKeys);
        var keys = normalizedKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count == 0)
            return new Dictionary<string, IngredientAliasEntity>();

        store = NormalizeStore(store);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.IngredientAliases.AsNoTracking()
            .Where(alias => keys.Contains(alias.NormalizedKey))
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(alias => alias.NormalizedKey, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(alias => store is not null && string.Equals(alias.Store, store, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(alias => alias.ConfirmedAt)
                    .First(),
                StringComparer.Ordinal);
    }

    public async Task UpsertAsync(
        IReadOnlyList<ConfirmedReceiptItem> items,
        string? store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        var latest = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            latest[Required(item.NormalizedKey, MaxKeyLength, nameof(items))] = Required(item.IngredientName, MaxNameLength, nameof(items));
        }
        if (latest.Count == 0)
            return;

        store = NormalizeStore(store);
        if (store?.Length > MaxStoreLength)
            throw new ArgumentException($"Store names are at most {MaxStoreLength} characters.", nameof(store));

        var keys = latest.Keys.ToList();
        var now = _time.GetUtcNow().UtcDateTime;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Store uses NOCASE collation, so this matches the store case-insensitively (and NULL to NULL).
        var existing = await db.IngredientAliases
            .Where(alias => keys.Contains(alias.NormalizedKey) && alias.Store == store)
            .ToDictionaryAsync(alias => alias.NormalizedKey, StringComparer.Ordinal, cancellationToken);

        foreach (var (key, ingredientName) in latest)
        {
            if (existing.TryGetValue(key, out var alias))
            {
                alias.IngredientName = ingredientName;
                alias.ConfirmedAt = now;
            }
            else
            {
                db.IngredientAliases.Add(new IngredientAliasEntity
                {
                    NormalizedKey = key,
                    IngredientName = ingredientName,
                    Store = store,
                    CreatedAt = now,
                    ConfirmedAt = now
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string? NormalizeStore(string? store)
        => string.IsNullOrWhiteSpace(store) ? null : store.Trim();

    private static string Required(string? value, int maxLength, string parameterName)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Alias keys and ingredient names must not be empty.", parameterName);
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"Alias values are limited to {maxLength} characters.", parameterName);
        return trimmed;
    }
}
