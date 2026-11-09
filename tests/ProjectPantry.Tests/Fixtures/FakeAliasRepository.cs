using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>Answers alias lookups from a fixed list, for tests of what the parser does with the answer.</summary>
internal sealed class FakeAliasRepository : IAliasRepository
{
    public Dictionary<string, string> Aliases { get; } = new(StringComparer.Ordinal);
    public Exception? Throw { get; set; }
    public string? LastStore { get; private set; }

    public Task<IReadOnlyDictionary<string, IngredientAliasEntity>> LookupAsync(
        IReadOnlyCollection<string> normalizedKeys,
        string? store,
        CancellationToken cancellationToken = default)
    {
        if (Throw is not null) throw Throw;

        LastStore = store;
        IReadOnlyDictionary<string, IngredientAliasEntity> found = normalizedKeys
            .Where(Aliases.ContainsKey)
            .Distinct()
            .ToDictionary(key => key, key => new IngredientAliasEntity { NormalizedKey = key, IngredientName = Aliases[key], Store = store });
        return Task.FromResult(found);
    }

    public Task UpsertAsync(IReadOnlyList<ConfirmedReceiptItem> items, string? store, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task StageUpsertAsync(PantryDbContext context, IReadOnlyList<ConfirmedReceiptItem> items, string? store, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
