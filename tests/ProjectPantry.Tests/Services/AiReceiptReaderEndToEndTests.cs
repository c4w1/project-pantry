using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;
using ProjectPantry.Tests.ViewModels;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// The whole flow over a real database, from the photo to the pantry: the real reader on a fake network, the
/// real processor, settings and config loader, the real parser, classifier and importer, and all three review
/// view models. Only the network, the key store, the Windows image decoders and Tesseract are stand-ins.
/// </summary>
public sealed class AiReceiptReaderEndToEndTests : IAsyncLifetime
{
    private const string MilkLine = "GV WHL MLK 1GAL";

    private readonly FakeHttpMessageHandler _handler = new();
    private readonly FakeReceiptOcrProcessor _tesseract = new();
    private readonly FakeApiKeys _keys = new();
    private readonly FakeNavigationService _navigation = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pantry-tests-" + Guid.NewGuid().ToString("N"));

    private TestDatabase _database = null!;
    private UserSettingsRepository _settings = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _database = await TestDatabase.CreateAsync();
        _settings = new UserSettingsRepository(_database.Factory);
        _keys.Keys[AiProviderNames.Anthropic] = RecipeReplies.AnthropicKey;
        await TurnTheReaderAsync(on: true);
    }

    public Task DisposeAsync()
    {
        _database.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    private Task TurnTheReaderAsync(bool on) => _settings.SetAsync(AiReceiptOcrProcessor.SettingKey, AiReceiptOcrProcessor.ToSavedValue(on));

    private void ModelReplies(string fixture)
        => _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(ReceiptAiReplies.Read(fixture)));

    private void TesseractReads(string textFixture)
    {
        var printed = ReceiptTextFixtures.Read(textFixture).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var lines = printed.Select((line, index) => new ReceiptOcrLine(index + 1, line, 0.95m)).ToList();
        _tesseract.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, string.Join('\n', printed), lines, 0.95m);
    }

    [Fact]
    public async Task A_photo_read_by_AI_reaches_the_pantry_and_a_rename_beats_the_reader_on_the_next_scan()
    {
        ModelReplies(ReceiptAiReplies.WalmartSupercenter);

        var upload = await ScanAsync();
        Assert.False(upload.HasReviewNote);
        Assert.False(upload.HasLowConfidence);
        Assert.All(upload.ReviewedLines, line => Assert.Equal(ReceiptOcrLineViewModel.ReadByAiText, line.ConfidenceText));

        var first = await ClassifyAsync(upload);
        Assert.Equal(0, first.ConfirmationCount);
        var milk = first.Items.Single(item => item.ReceiptDescription == MilkLine);
        Assert.Equal("Whole Milk", milk.IngredientName);
        Assert.Equal(ClassifiedIngredientItemViewModel.AiReadText, milk.ConfidenceText);
        Assert.True(first.Items.Single(item => item.ReceiptDescription == "BOUNTY PAPER TOWEL").IsNonFood);

        milk.IngredientName = "Oat Milk";
        foreach (var unmeasured in first.Items.Where(item => item.IncludeInInventory && item.ToEntry().Quantity is null))
        {
            unmeasured.QuantityValue = 1;
            unmeasured.SelectedUnit = unmeasured.UnitOptions.First(option => option.Unit == MeasurementUnit.Count);
        }
        await ApproveAsync(first);

        await using (var db = _database.Factory.CreateDbContext())
        {
            var inventory = await db.InventoryItems.Include(item => item.Ingredient).ToListAsync();
            // The receipt has two chicken lines. They are the same ingredient, unit and (no)
            // expiration date, so they share one pantry row.
            Assert.Equal(
                ["Bananas", "Boneless Chicken Breast", "Corn", "Large Eggs", "Oat Milk", "Peanut Butter"],
                inventory.Select(item => item.Ingredient!.Name).Order());
            var eggs = inventory.Single(item => item.Ingredient!.Name == "Large Eggs");
            Assert.Equal(18d, eggs.Quantity);
            Assert.Equal(MeasurementUnit.Count, eggs.Unit);

            // Only the rename is learned. Nobody decided anything about the names left as the reader read them.
            var alias = await db.IngredientAliases.SingleAsync();
            Assert.Equal(MilkLine, alias.NormalizedKey);
            Assert.Equal("Oat Milk", alias.IngredientName);
            Assert.Equal("Walmart", alias.Store);
        }

        var second = await ClassifyAsync(await ScanAsync());

        var learned = second.Items.Single(item => item.ReceiptDescription == MilkLine);
        Assert.Equal("Oat Milk", learned.IngredientName);
        Assert.Equal(ClassifiedIngredientItemViewModel.LearnedText, learned.ConfidenceText);
        Assert.False(learned.NeedsDecision);
        Assert.Equal(ClassifiedIngredientItemViewModel.AiReadText, second.Items.Single(item => item.ReceiptDescription == "BANANAS").ConfidenceText);
        Assert.Equal(0, second.ConfirmationCount);

        Assert.Equal(2, _handler.Requests.Count);
        Assert.Null(_tesseract.LastInput);
    }

    [Fact]
    public async Task A_rename_made_on_an_AI_read_also_applies_when_Tesseract_reads_the_same_receipt()
    {
        ModelReplies(ReceiptAiReplies.WalmartSupercenter);
        var first = await ClassifyAsync(await ScanAsync());
        first.Items.Single(item => item.ReceiptDescription == MilkLine).IngredientName = "Oat Milk";
        foreach (var other in first.Items.Where(item => item.IncludeInInventory && item.ReceiptDescription != MilkLine))
            other.ExcludeCommand.Execute(null);
        await ApproveAsync(first);

        await TurnTheReaderAsync(on: false);
        TesseractReads(ReceiptTextFixtures.WalmartSupercenter);
        var requestsSoFar = _handler.Requests.Count;

        var second = await ClassifyAsync(await ScanAsync());

        var learned = second.Items.Single(item => item.ReceiptDescription == MilkLine);
        Assert.Equal("Oat Milk", learned.IngredientName);
        Assert.Equal(ClassifiedIngredientItemViewModel.LearnedText, learned.ConfidenceText);
        Assert.Equal(requestsSoFar, _handler.Requests.Count);
    }

    [Fact]
    public async Task Prices_that_do_not_add_up_are_flagged_and_fixing_the_line_hands_it_back_to_the_rules()
    {
        ModelReplies(ReceiptAiReplies.AldiWeeklyMisread);

        var upload = await ScanAsync();

        Assert.True(upload.HasReviewNote);
        Assert.Contains("add up to 19.96", upload.ReviewNote);
        Assert.Contains("subtotal is 21.96", upload.ReviewNote);

        // The flag doesn't stop anything: the user checks the photo, and corrects the line it misread.
        var misread = upload.ReviewedLines.Single(line => line.Text.StartsWith("BNLS CHKN BRST VALUE PK", StringComparison.Ordinal));
        misread.Text = "BNLS CHKN BRST VALUE PK      8.97 F";

        var classification = await ClassifyAsync(upload);

        Assert.Equal(ClassifiedIngredientItemViewModel.AiReadText, classification.Items.Single(item => item.ReceiptDescription.Contains("BANANAS")).ConfidenceText);
        var chicken = classification.Items.Single(item => item.ReceiptDescription.StartsWith("BNLS CHKN BRST", StringComparison.Ordinal));
        Assert.NotEqual(ClassifiedIngredientItemViewModel.AiReadText, chicken.ConfidenceText);
        Assert.Equal("Chicken Breast", chicken.IngredientName);
    }

    [Fact]
    public async Task A_reply_that_cannot_be_read_falls_back_to_Tesseract_and_says_so()
    {
        ModelReplies(ReceiptAiReplies.MalformedNotJson);
        TesseractReads(ReceiptTextFixtures.WalmartSupercenter);

        var upload = await ScanAsync();

        Assert.Single(_handler.Requests);
        Assert.NotNull(_tesseract.LastInput);
        Assert.Equal("The AI reader sent back a reply that couldn't be read. This receipt was read on this PC instead.", upload.ReviewNote);
        Assert.False(upload.HasError);

        var classification = await ClassifyAsync(upload);

        var milk = classification.Items.Single(item => item.ReceiptDescription == MilkLine);
        Assert.Equal("Milk", milk.IngredientName);
        Assert.NotEqual(ClassifiedIngredientItemViewModel.AiReadText, milk.ConfidenceText);
    }

    [Fact]
    public async Task With_no_key_saved_nothing_is_sent_and_the_scan_still_works()
    {
        _keys.Keys.Clear();
        TesseractReads(ReceiptTextFixtures.WalmartSupercenter);

        var upload = await ScanAsync();

        Assert.Empty(_handler.Requests);
        Assert.Equal("Add your Anthropic API key in Settings to read receipts with AI. This receipt was read on this PC instead.", upload.ReviewNote);
        Assert.NotEmpty((await ClassifyAsync(upload)).Items);
    }

    [Fact]
    public async Task With_the_toggle_off_nothing_is_sent_and_nothing_is_said()
    {
        await TurnTheReaderAsync(on: false);
        TesseractReads(ReceiptTextFixtures.WalmartSupercenter);

        var upload = await ScanAsync();

        Assert.Empty(_handler.Requests);
        Assert.False(upload.HasReviewNote);
        Assert.NotEmpty((await ClassifyAsync(upload)).Items);
    }

    private async Task<ReceiptUploadViewModel> ScanAsync()
    {
        var preparer = new FakeReceiptImagePreparer();
        var processor = new AiReceiptOcrProcessor(
            _tesseract,
            new AnthropicReceiptReader(_handler.CreateClient(), NullLogger<AnthropicReceiptReader>.Instance),
            preparer,
            _settings,
            new AiProviderConfigLoader(_settings, _keys, NullLogger<AiProviderConfigLoader>.Instance),
            NullLogger<AiReceiptOcrProcessor>.Instance);
        var upload = new ReceiptUploadViewModel(
            processor,
            new ReceiptStorageService(Path.Combine(_dir, "stored")),
            preparer,
            _navigation,
            NullLogger<ReceiptUploadViewModel>.Instance);

        var photo = Path.Combine(_dir, "receipt.jpg");
        await File.WriteAllBytesAsync(photo, [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.True(upload.SetReceiptFile(photo));
        await upload.SubmitCommand.ExecuteAsync(null);
        return upload;
    }

    private async Task<IngredientClassificationViewModel> ClassifyAsync(ReceiptUploadViewModel upload)
    {
        upload.ClassifyIngredientsCommand.Execute(null);
        var handoff = Assert.IsType<ReceiptOcrResult>(_navigation.Calls[^1].Parameter);

        var classifier = new RuleBasedIngredientClassifier();
        var ingredients = new IngredientRepository(_database.Factory);
        var classification = new IngredientClassificationViewModel(
            new ReceiptIngredientParser(classifier, new AliasRepository(_database.Factory), ingredients, NullLogger<ReceiptIngredientParser>.Instance),
            new RetailerIdentifier(),
            new IngredientSuggestionService(ingredients, new InventoryRepository(_database.Factory), classifier, NullLogger<IngredientSuggestionService>.Instance),
            _navigation,
            NullLogger<IngredientClassificationViewModel>.Instance);

        await classification.LoadCommand.ExecuteAsync(handoff);
        Assert.Empty(classification.ErrorMessage);
        return classification;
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
}
