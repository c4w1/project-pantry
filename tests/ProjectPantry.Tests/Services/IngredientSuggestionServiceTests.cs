using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class IngredientSuggestionServiceTests
{
    private readonly FakeIngredientRepository _repository = new();

    [Fact]
    public async Task Known_names_list_the_users_pantry_ingredients_first()
    {
        _repository.Names = ["Sharp Cheddar", "Bananas"];

        var names = await CreateService().GetKnownIngredientNamesAsync();

        Assert.Equal(["Sharp Cheddar", "Bananas"], names.Take(2));
        Assert.Contains("Cheddar Cheese", names);   // then the dictionary
    }

    [Fact]
    public async Task Known_names_are_deduplicated_keeping_the_pantry_spelling()
    {
        _repository.Names = ["bananas ", "  ", "BANANAS"];

        var names = await CreateService().GetKnownIngredientNamesAsync();

        Assert.Equal("bananas", names[0]);
        Assert.Single(names, name => name.Equals("Bananas", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
    }

    [Fact]
    public async Task Known_names_fall_back_to_the_dictionary_when_the_pantry_cannot_be_read()
    {
        _repository.Throw = new InvalidOperationException("database locked");

        var names = await CreateService().GetKnownIngredientNamesAsync();

        Assert.Contains("Cheddar Cheese", names);
    }

    [Fact]
    public async Task Known_names_honor_cancellation()
    {
        _repository.Throw = new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService().GetKnownIngredientNamesAsync());
    }

    [Fact]
    public async Task Candidates_list_every_meaning_of_an_ambiguous_line_and_nothing_otherwise()
    {
        var candidates = await CreateService().GetCandidatesAsync(["PEPPER", "KRFT SHRD CHDR", "ZZQX PRDCT", "MlLK 2% GAL"]);

        Assert.Equal(4, candidates.Count);
        Assert.Equal(["Bell Peppers", "Black Pepper"], candidates[0]);
        Assert.Empty(candidates[1]);   // a confident match
        Assert.Empty(candidates[2]);   // no match
        Assert.Empty(candidates[3]);   // a misread word has one guess, already shown as the name
    }

    [Fact]
    public async Task Candidates_for_nothing_is_nothing()
    {
        Assert.Empty(await CreateService().GetCandidatesAsync([]));
    }

    private IngredientSuggestionService CreateService()
        => new(_repository, new RuleBasedIngredientClassifier(), NullLogger<IngredientSuggestionService>.Instance);

    internal sealed class FakeIngredientRepository : IIngredientRepository
    {
        public IReadOnlyList<string> Names { get; set; } = [];
        public Exception? Throw { get; set; }

        public Task<IReadOnlyList<IngredientEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            if (Throw is not null) throw Throw;
            IReadOnlyList<IngredientEntity> result = Names.Select((name, i) => new IngredientEntity { Id = i + 1, Name = name }).ToList();
            return Task.FromResult(result);
        }

        public Task<IngredientEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IngredientEntity?> GetByNameAsync(string name, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IngredientEntity> AddAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
