using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// The whole loop over a real database, with the real parser, classifier, retailer identifier, importer
/// and both review view models: import a receipt, correct an item, import the same text again.
/// </summary>
public sealed class AliasLearningEndToEndTests : IAsyncLifetime
{
    private readonly FakeNavigationService _navigation = new();
    private TestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await TestDatabase.CreateAsync();

    public Task DisposeAsync()
    {
        _database.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_corrected_item_resolves_from_its_alias_on_the_next_import_with_no_correction()
    {
        var text = ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartSupercenter);

        var first = await ClassifyAsync(text);
        Assert.Equal(0, first.ConfirmationCount);
        var milk = first.Items.Single(item => item.ReceiptDescription == "GV WHL MLK 1GAL");
        Assert.Equal("Milk", milk.IngredientName);
        milk.IngredientName = "Oat Milk";
        await ApproveAsync(first);

        var second = await ClassifyAsync(text);

        var learned = second.Items.Single(item => item.ReceiptDescription == "GV WHL MLK 1GAL");
        Assert.Equal("Oat Milk", learned.IngredientName);
        Assert.Equal(ClassifiedIngredientItemViewModel.LearnedText, learned.ConfidenceText);
        Assert.False(learned.NeedsDecision);
        Assert.True(learned.IncludeInInventory);
        Assert.Equal(0, second.ConfirmationCount);

        var entry = EntryFor(second, "GV WHL MLK 1GAL");
        Assert.Equal(ReceiptIngredientStatus.Classified, entry.Status);
        Assert.Equal(IngredientMatchKind.Learned, entry.MatchKind);
        Assert.Equal("Oat Milk", entry.IngredientName);
        Assert.Equal(1m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Gallon, entry.Unit);

        // The rest of the receipt still comes from the dictionary.
        Assert.NotEqual(IngredientMatchKind.Learned, EntryFor(second, "BANANAS").MatchKind);

        // Approving it again adds stock to the ingredient the first import created, and adds no second name.
        await ApproveAsync(second);
        await using var db = _database.Factory.CreateDbContext();
        var ingredient = await db.Ingredients.SingleAsync(x => x.Name == "Oat Milk");
        // Same ingredient, unit and (no) expiration date, so the second purchase joins the first one's pantry row.
        var stock = await db.InventoryItems.SingleAsync(x => x.IngredientId == ingredient.Id);
        Assert.Equal(2d, stock.Quantity);
        Assert.False(await db.Ingredients.AnyAsync(x => x.Name == "Milk"));
        var alias = await db.IngredientAliases.SingleAsync();
        Assert.Equal("GV WHL MLK 1GAL", alias.NormalizedKey);
        Assert.Equal("Walmart", alias.Store);
    }

    [Fact]
    public async Task A_line_nobody_could_match_is_named_once_and_never_asked_about_again()
    {
        var text = ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiNoisyOcr);

        var first = await ClassifyAsync(text);
        var unknown = first.Items.Single(item => item.ReceiptDescription == "ZZQX PRDCT");
        Assert.True(unknown.NeedsDecision);
        unknown.IngredientName = "Sparkling Water";
        unknown.ConfirmCommand.Execute(null);
        foreach (var other in first.Items.Where(item => item.NeedsDecision))
            other.ExcludeCommand.Execute(null);
        await ApproveAsync(first);

        var second = await ClassifyAsync(text);

        var learned = second.Items.Single(item => item.ReceiptDescription == "ZZQX PRDCT");
        Assert.Equal("Sparkling Water", learned.IngredientName);
        Assert.False(learned.NeedsDecision);
        Assert.Equal(ClassifiedIngredientItemViewModel.LearnedText, learned.ConfidenceText);

        // MlLK was excluded, not named, so it is still a question.
        Assert.True(second.Items.Single(item => item.ReceiptDescription == "MlLK 2% GAL").NeedsDecision);
    }

    [Fact]
    public async Task A_correction_made_at_one_store_is_used_at_another_until_that_store_has_its_own()
    {
        var walmart = ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartSupercenter);
        var kroger = "KROGER\nBNLS CHKN BRST 9.84 F\nTOTAL 9.84";

        var first = await ClassifyAsync(walmart);
        first.Items.First(item => item.ReceiptDescription == "BNLS CHKN BRST").IngredientName = "Chicken Tenders";
        await ApproveAsync(first);

        var elsewhere = await ClassifyAsync(kroger);
        var fromWalmart = Assert.Single(elsewhere.Items);
        Assert.Equal("Chicken Tenders", fromWalmart.IngredientName);
        fromWalmart.IngredientName = "Chicken Cutlets";
        await ApproveAsync(elsewhere);

        Assert.Equal("Chicken Cutlets", Assert.Single((await ClassifyAsync(kroger)).Items).IngredientName);
        Assert.Equal("Chicken Tenders", (await ClassifyAsync(walmart)).Items.First(item => item.ReceiptDescription == "BNLS CHKN BRST").IngredientName);
    }

    [Fact]
    public async Task A_plural_typed_at_review_reuses_the_ingredient_and_is_learned_under_its_stored_spelling()
    {
        var text = "WALMART\nTHIN SLICED BREAST 7.99 F\nTOTAL 7.99";
        await using (var seed = _database.Factory.CreateDbContext())
        {
            seed.Ingredients.Add(new IngredientEntity { Name = "Chicken Breast", DefaultUnit = MeasurementUnit.Count });
            await seed.SaveChangesAsync();
        }

        var first = await ClassifyAsync(text);
        var item = Assert.Single(first.Items);
        item.IngredientName = "chicken breasts";
        item.QuantityValue = 2;
        item.SelectedUnit = item.UnitOptions.First(option => option.Unit == MeasurementUnit.Count);
        item.ConfirmCommand.Execute(null);
        await ApproveAsync(first);

        await using var db = _database.Factory.CreateDbContext();
        Assert.Equal("Chicken Breast", (await db.Ingredients.SingleAsync()).Name);
        Assert.Equal("Chicken Breast", (await db.IngredientAliases.SingleAsync()).IngredientName);
        Assert.Equal("Chicken Breast", Assert.Single((await ClassifyAsync(text)).Items).IngredientName);
    }

    /// <summary>A new ReceiptId per call, as a new scan gets: one receipt id can only be imported once.</summary>
    private async Task<IngredientClassificationViewModel> ClassifyAsync(string text)
    {
        var classifier = new RuleBasedIngredientClassifier();
        var ingredients = new IngredientRepository(_database.Factory);
        var parser = new ReceiptIngredientParser(
            classifier,
            new AliasRepository(_database.Factory),
            ingredients,
            NullLogger<ReceiptIngredientParser>.Instance);
        var suggestions = new IngredientSuggestionService(
            ingredients,
            new InventoryRepository(_database.Factory),
            classifier,
            NullLogger<IngredientSuggestionService>.Instance);
        var viewModel = new IngredientClassificationViewModel(
            parser,
            new RetailerIdentifier(),
            suggestions,
            _navigation,
            NullLogger<IngredientClassificationViewModel>.Instance);

        await viewModel.LoadCommand.ExecuteAsync(new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, text));
        Assert.Empty(viewModel.ErrorMessage);
        return viewModel;
    }

    private async Task ApproveAsync(IngredientClassificationViewModel classification)
    {
        classification.ContinueCommand.Execute(null);
        var handoff = Assert.IsType<ClassifiedReceipt>(_navigation.Calls[^1].Parameter);

        var review = new ReceiptImportReviewViewModel(
            new ReceiptInventoryImporter(_database.Factory, NullLogger<ReceiptInventoryImporter>.Instance),
            _navigation,
            NullLogger<ReceiptImportReviewViewModel>.Instance);
        review.OnNavigatedTo(handoff);
        await review.CheckAlreadyImportedAsync();
        await review.ApproveImportCommand.ExecuteAsync(null);

        Assert.True(review.IsApproved, review.ConfirmationMessage);
    }

    private static ReceiptIngredientEntry EntryFor(IngredientClassificationViewModel viewModel, string description)
        => viewModel.Items.Select(item => item.ToEntry()).First(entry => entry.ReceiptDescription == description);
}
