using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class IngredientClassificationViewModelTests
{
    private readonly FakeParser _parser = new();
    private readonly FakeRetailerIdentifier _retailerIdentifier = new();
    private readonly FakeNavigationService _navigation = new();
    private readonly FakeSuggestionService _suggestions = new();

    private static readonly ReceiptIngredientEntry Cheddar = new(Guid.NewGuid(), "KRFT SHRD CHDR",
        ReceiptIngredientStatus.Classified, "Cheddar Cheese", "Cheddar Cheese", 8m, MeasurementUnit.Ounce,
        OcrLineSequenceNumber: 1, ClassificationConfidence: 0.85m, IncludeInInventory: true);

    private static readonly ReceiptIngredientEntry Pepper = new(Guid.NewGuid(), "PEPPER",
        ReceiptIngredientStatus.Uncertain, SuggestedIngredientName: "Bell Peppers",
        OcrLineSequenceNumber: 2, ClassificationConfidence: 0.60m);

    private static readonly ReceiptIngredientEntry Mystery = new(Guid.NewGuid(), "ZZQX PRDCT",
        ReceiptIngredientStatus.Unresolved, SuggestedIngredientName: "Zzqx Prdct",
        OcrLineSequenceNumber: 3, ClassificationConfidence: 0m);

    private static readonly ReceiptIngredientEntry Soap = new(Guid.NewGuid(), "DAWN DISH SOAP",
        ReceiptIngredientStatus.NonFood, OcrLineSequenceNumber: 4, ClassificationConfidence: 0.80m);

    [Fact]
    public async Task Navigating_with_an_ocr_result_classifies_it()
    {
        var ocr = Ocr();
        _parser.Entries = [Cheddar, Soap];
        var viewModel = CreateViewModel();

        viewModel.OnNavigatedTo(ocr);
        await _parser.Called;

        Assert.Same(ocr, _parser.LastInput);
        Assert.Equal(["KRFT SHRD CHDR", "DAWN DISH SOAP"], viewModel.Items.Select(item => item.ReceiptDescription));
        Assert.True(viewModel.HasItems);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.HasLoaded);
    }

    [Fact]
    public void Navigating_without_an_ocr_result_shows_an_error_and_parses_nothing()
    {
        var viewModel = CreateViewModel();

        viewModel.OnNavigatedTo(null);

        Assert.True(viewModel.HasError);
        Assert.Null(_parser.LastInput);
    }

    [Fact]
    public async Task Rows_show_name_quantity_confidence_and_status()
    {
        var viewModel = await LoadAsync(Cheddar, Pepper, Mystery, Soap);

        var cheddar = viewModel.Items[0];
        Assert.Equal("Cheddar Cheese", cheddar.IngredientName);
        Assert.Equal(8d, cheddar.QuantityValue);
        Assert.Equal(MeasurementUnit.Ounce, cheddar.SelectedUnit.Unit);
        Assert.Equal("85% match", cheddar.ConfidenceText.Replace(" %", "%"));
        Assert.Equal("Matched", cheddar.StatusText);
        Assert.False(cheddar.NeedsDecision);

        Assert.Equal("Bell Peppers", viewModel.Items[1].IngredientName);   // suggestion pre-filled
        Assert.True(double.IsNaN(viewModel.Items[1].QuantityValue));
        Assert.Null(viewModel.Items[1].SelectedUnit.Unit);
        Assert.True(viewModel.Items[1].NeedsDecision);
        Assert.True(viewModel.Items[2].NeedsDecision);

        Assert.Equal("PEPPER: Not sure: confirm or change the ingredient", viewModel.Items[1].ToString());   // row's accessible name

        Assert.True(viewModel.Items[3].IsNonFood);
        Assert.False(viewModel.Items[3].CanEditInclusion);
        Assert.False(viewModel.Items[3].IsNameEditable);
    }

    [Fact]
    public async Task Uncertain_and_unresolved_rows_block_continue_until_each_is_decided()
    {
        var viewModel = await LoadAsync(Cheddar, Pepper, Mystery);

        Assert.Equal(2, viewModel.ConfirmationCount);
        Assert.Equal("2 items need your confirmation", viewModel.ConfirmationTitle);
        Assert.False(viewModel.ContinueCommand.CanExecute(null));

        viewModel.Items[1].ConfirmCommand.Execute(null);
        Assert.Equal("1 item needs your confirmation", viewModel.ConfirmationTitle);
        Assert.False(viewModel.ContinueCommand.CanExecute(null));

        viewModel.Items[2].ExcludeCommand.Execute(null);
        Assert.False(viewModel.NeedsConfirmation);
        Assert.True(viewModel.ContinueCommand.CanExecute(null));
    }

    [Fact]
    public async Task Deciding_a_row_raises_change_notifications_for_the_page()
    {
        var viewModel = await LoadAsync(Pepper);
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var canExecuteChanged = false;
        viewModel.ContinueCommand.CanExecuteChanged += (_, _) => canExecuteChanged = true;

        viewModel.Items[0].ConfirmCommand.Execute(null);

        Assert.Contains(nameof(IngredientClassificationViewModel.NeedsConfirmation), changed);
        Assert.Contains(nameof(IngredientClassificationViewModel.SummaryText), changed);
        Assert.True(canExecuteChanged);
    }

    [Fact]
    public async Task Confirm_needs_an_ingredient_name()
    {
        var viewModel = await LoadAsync(Mystery);
        var item = viewModel.Items[0];

        item.IngredientName = "  ";
        Assert.False(item.ConfirmCommand.CanExecute(null));

        item.IngredientName = "Dragon Fruit";
        Assert.True(item.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task ConfirmAllSuggestions_confirms_every_pending_row_that_has_a_name()
    {
        var viewModel = await LoadAsync(Cheddar, Pepper, Mystery);
        viewModel.Items[2].IngredientName = string.Empty;

        viewModel.ConfirmAllSuggestionsCommand.Execute(null);

        Assert.True(viewModel.Items[1].IsConfirmed);
        Assert.False(viewModel.Items[2].IsConfirmed);
        Assert.Equal(1, viewModel.ConfirmationCount);
    }

    [Fact]
    public async Task Continue_hands_every_reviewed_entry_to_the_import_review()
    {
        var viewModel = await LoadAsync(Cheddar, Pepper, Mystery, Soap);
        viewModel.Items[1].ConfirmCommand.Execute(null);   // accept "Bell Peppers"
        viewModel.Items[2].IngredientName = "Dragon Fruit";
        viewModel.Items[2].ConfirmCommand.Execute(null);

        viewModel.ContinueCommand.Execute(null);

        Assert.Equal(typeof(ReceiptImportReviewViewModel), _navigation.LastTarget);
        var handoff = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter);
        Assert.Equal(_parser.LastInput!.ReceiptId, handoff.ReceiptId);
        Assert.Equal([Cheddar.EntryId, Pepper.EntryId, Mystery.EntryId, Soap.EntryId], handoff.Entries.Select(entry => entry.EntryId));

        Assert.Equal(Cheddar, handoff.Entries[0]);

        Assert.Equal(ReceiptIngredientStatus.UserCorrected, handoff.Entries[1].Status);
        Assert.Equal("Bell Peppers", handoff.Entries[1].IngredientName);
        Assert.Equal("Bell Peppers", handoff.Entries[1].SuggestedIngredientName);
        Assert.True(handoff.Entries[1].IncludeInInventory);
        Assert.Equal(0.60m, handoff.Entries[1].ClassificationConfidence);

        Assert.Equal(ReceiptIngredientStatus.UserCorrected, handoff.Entries[2].Status);
        Assert.Equal("Dragon Fruit", handoff.Entries[2].IngredientName);
        Assert.Equal("Zzqx Prdct", handoff.Entries[2].SuggestedIngredientName);

        Assert.Equal(ReceiptIngredientStatus.NonFood, handoff.Entries[3].Status);
        Assert.False(handoff.Entries[3].IncludeInInventory);

        Assert.All(handoff.Entries, entry => Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry)));
    }

    [Fact]
    public async Task Continue_preserves_identified_retailer_for_import_history()
    {
        _parser.Entries = [Cheddar];
        _retailerIdentifier.Result = new RetailerIdentificationResult(
            RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "WALMART SUPERCENTER\nMILK");
        var viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(ocr);
        viewModel.ContinueCommand.Execute(null);

        Assert.Same(ocr, _retailerIdentifier.LastInput);
        Assert.Equal(_retailerIdentifier.Result, Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter).Retailer);
    }

    [Fact]
    public async Task Load_gives_the_parser_the_identified_retailer()
    {
        _retailerIdentifier.Result = new RetailerIdentificationResult(
            RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");

        await CreateViewModel().LoadCommand.ExecuteAsync(Ocr());

        Assert.Equal("Walmart", _parser.LastStore);
    }

    [Fact]
    public async Task Load_parses_without_a_store_when_the_retailer_is_not_recognized()
    {
        _parser.Entries = [Cheddar];

        var viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(Ocr());

        Assert.Null(_parser.LastStore);
        Assert.Single(viewModel.Items);
    }

    [Fact]
    public async Task Load_still_parses_when_identifying_the_retailer_fails()
    {
        _parser.Entries = [Cheddar];
        _retailerIdentifier.Throw = new InvalidOperationException("identifier failed");

        var viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(Ocr());

        Assert.Null(_parser.LastStore);
        Assert.Single(viewModel.Items);
        Assert.Empty(viewModel.ErrorMessage);
    }

    [Fact]
    public async Task Marking_a_non_food_row_as_food_blocks_continue_until_it_is_decided()
    {
        var viewModel = await LoadAsync(Cheddar, Soap);
        Assert.True(viewModel.ContinueCommand.CanExecute(null));

        viewModel.Items[1].MarkAsFoodCommand.Execute(null);
        Assert.Equal(1, viewModel.ConfirmationCount);
        Assert.False(viewModel.ContinueCommand.CanExecute(null));

        viewModel.Items[1].IngredientName = "Dish Soap Nuts";
        viewModel.Items[1].ConfirmCommand.Execute(null);
        viewModel.ContinueCommand.Execute(null);

        var entry = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter).Entries[1];
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Equal("Dish Soap Nuts", entry.IngredientName);
    }

    [Fact]
    public async Task Excluded_uncertain_rows_go_to_history_only()
    {
        var viewModel = await LoadAsync(Cheddar, Pepper);
        viewModel.Items[1].ExcludeCommand.Execute(null);

        viewModel.ContinueCommand.Execute(null);

        var entry = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter).Entries[1];
        Assert.Equal(ReceiptIngredientStatus.Uncertain, entry.Status);
        Assert.False(entry.IncludeInInventory);
    }

    [Fact]
    public async Task Renaming_a_matched_row_records_a_user_correction()
    {
        var viewModel = await LoadAsync(Cheddar);
        viewModel.Items[0].IngredientName = "Sharp Cheddar";
        Assert.Equal("Changed by you", viewModel.Items[0].StatusText);

        viewModel.ContinueCommand.Execute(null);

        var entry = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter).Entries[0];
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Equal("Sharp Cheddar", entry.IngredientName);
        Assert.Equal("Cheddar Cheese", entry.SuggestedIngredientName);
    }

    [Fact]
    public async Task Unticking_a_matched_row_keeps_it_out_of_the_pantry()
    {
        var viewModel = await LoadAsync(Cheddar);
        viewModel.Items[0].IncludeInInventory = false;

        viewModel.ContinueCommand.Execute(null);

        var entry = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter).Entries[0];
        Assert.Equal(ReceiptIngredientStatus.Classified, entry.Status);
        Assert.False(entry.IncludeInInventory);
    }

    [Fact]
    public async Task A_quantity_without_a_unit_blocks_continue_until_fixed()
    {
        var viewModel = await LoadAsync(Cheddar);
        var item = viewModel.Items[0];

        item.SelectedUnit = item.UnitOptions[0];   // "No unit" while 8 is still entered
        Assert.True(item.HasQuantityError);
        Assert.False(viewModel.ContinueCommand.CanExecute(null));

        item.SelectedUnit = item.UnitOptions.Single(option => option.Unit == MeasurementUnit.Pound);
        Assert.True(viewModel.ContinueCommand.CanExecute(null));
    }

    [Fact]
    public async Task Continue_refuses_an_included_row_without_a_name()
    {
        var viewModel = await LoadAsync(Cheddar);
        viewModel.Items[0].IngredientName = " ";

        viewModel.ContinueCommand.Execute(null);

        Assert.True(viewModel.HasError);
        Assert.Null(_navigation.LastTarget);
    }

    [Fact]
    public async Task A_parser_failure_shows_a_friendly_error_without_details()
    {
        _parser.Throw = new InvalidOperationException("secret internal detail");
        var viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(Ocr());

        Assert.True(viewModel.HasError);
        Assert.DoesNotContain("secret", viewModel.ErrorMessage);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.IsEmpty);
    }

    [Fact]
    public async Task A_receipt_without_products_shows_the_empty_state()
    {
        var viewModel = await LoadAsync();

        Assert.True(viewModel.IsEmpty);
        Assert.False(viewModel.ContinueCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cancelling_classification_is_not_an_error()
    {
        _parser.Throw = new OperationCanceledException();
        var viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(Ocr());

        Assert.False(viewModel.HasError);
        Assert.Equal("Classification cancelled.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task The_page_is_busy_while_classifying()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<ReceiptIngredientEntry>>();
        _parser.Respond = gate.Task;
        var viewModel = CreateViewModel();

        var load = viewModel.LoadCommand.ExecuteAsync(Ocr());
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.IsEmpty);

        gate.SetResult([Cheddar]);
        await load;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.ContinueCommand.CanExecute(null));
    }

    [Fact]
    public async Task Back_navigates_back()
    {
        var viewModel = await LoadAsync(Cheddar);

        viewModel.GoBackCommand.Execute(null);

        Assert.True(_navigation.WentBack);
    }

    [Fact]
    public async Task Works_end_to_end_with_the_real_parser_on_a_fixture()
    {
        var classifier = new RuleBasedIngredientClassifier();
        var parser = new ReceiptIngredientParser(classifier, new FakeAliasRepository(),
            new Services.IngredientSuggestionServiceTests.FakeIngredientRepository(), NullLogger<ReceiptIngredientParser>.Instance);
        var suggestions = new IngredientSuggestionService(new Services.IngredientSuggestionServiceTests.FakeIngredientRepository(),
            new Services.IngredientSuggestionServiceTests.FakeInventoryRepository(),
            classifier, NullLogger<IngredientSuggestionService>.Instance);
        var viewModel = new IngredientClassificationViewModel(parser, new RetailerIdentifier(), suggestions, _navigation,
            NullLogger<IngredientClassificationViewModel>.Instance);

        await viewModel.LoadCommand.ExecuteAsync(ReceiptFixtures.LoadOcr(ReceiptFixtures.NoisyAldi));
        Assert.Equal(3, viewModel.ConfirmationCount);   // misread MILK, unknown product, ambiguous PEPPER

        var pepper = viewModel.Items.Single(item => item.ReceiptDescription == "PEPPER");
        Assert.Equal(["Bell Peppers", "Black Pepper"], pepper.Candidates.Select(candidate => candidate.Name));
        pepper.Candidates[1].PickCommand.Execute(null);

        viewModel.ConfirmAllSuggestionsCommand.Execute(null);
        viewModel.ContinueCommand.Execute(null);

        var handoff = Assert.IsType<ClassifiedReceipt>(_navigation.LastParameter);
        Assert.Empty(ReceiptContractValidation.ValidateImportRequest(
            new ReceiptInventoryImportRequest(Guid.NewGuid(), handoff.ReceiptId, handoff.Entries)));
        Assert.Contains(handoff.Entries, entry => entry is { ReceiptDescription: "PEPPER", IngredientName: "Black Pepper" });
    }

    [Fact]
    public async Task Rows_get_known_names_and_uncertain_rows_get_their_candidates()
    {
        _suggestions.Names = ["Sharp Cheddar", "Bell Peppers", "Black Pepper"];
        _suggestions.Candidates = ["Bell Peppers", "Black Pepper"];

        var viewModel = await LoadAsync(Cheddar, Pepper, Mystery);

        Assert.Equal(["PEPPER"], _suggestions.CandidateRequests);   // only uncertain rows are asked about
        Assert.Equal(["Bell Peppers", "Black Pepper"], viewModel.Items[1].Candidates.Select(candidate => candidate.Name));
        Assert.Empty(viewModel.Items[0].Candidates);

        viewModel.Items[0].IngredientName = "sharp";
        Assert.Equal(["Sharp Cheddar"], viewModel.Items[0].NameSuggestions);
    }

    [Fact]
    public async Task Rows_offer_existing_pantry_names_for_descriptor_variants()
    {
        var entry = Cheddar with { IngredientName = "Milk", SuggestedIngredientName = "Milk" };
        _parser.Entries = [entry];
        _suggestions.PantryMatches = [["Whole Milk"]];

        var viewModel = await LoadAsync(entry);
        var item = Assert.Single(viewModel.Items);
        Assert.True(item.HasPantryCandidates);
        Assert.Equal("Whole Milk", item.PantryCandidates.Single().Name);

        item.PantryCandidates.Single().PickCommand.Execute(null);

        Assert.Equal("Whole Milk", item.IngredientName);
        Assert.True(item.HasExistingPantryIngredient);
        Assert.Equal("Whole Milk", item.ExistingPantryIngredientName);
        Assert.False(item.HasPantryCandidates);
    }

    [Fact]
    public async Task Rows_identify_an_exact_existing_pantry_ingredient()
    {
        var entry = Cheddar with { IngredientName = "Milk", SuggestedIngredientName = "Milk" };
        _parser.Entries = [entry];
        _suggestions.PantryMatches = [["Milk"]];

        var viewModel = await LoadAsync(entry);
        var item = Assert.Single(viewModel.Items);

        Assert.True(item.HasExistingPantryIngredient);
        Assert.Equal("Already tracked as Milk. This purchase will use that ingredient.", item.ExistingPantryMatchMessage);
        Assert.Empty(item.PantryCandidates);
    }

    [Fact]
    public async Task Known_names_are_loaded_once_per_page()
    {
        _parser.Entries = [Cheddar];
        var viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(Ocr());
        await viewModel.LoadCommand.ExecuteAsync(Ocr());

        Assert.Equal(1, _suggestions.NameLoads);
    }

    [Fact]
    public async Task Classification_still_works_when_suggestions_fail()
    {
        _suggestions.Throw = new InvalidOperationException("database locked");

        var viewModel = await LoadAsync(Cheddar, Pepper);

        Assert.False(viewModel.HasError);
        Assert.Equal(2, viewModel.Items.Count);
        Assert.Empty(viewModel.Items[1].Candidates);
    }

    private async Task<IngredientClassificationViewModel> LoadAsync(params ReceiptIngredientEntry[] entries)
    {
        _parser.Entries = entries;
        var viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(Ocr());
        return viewModel;
    }

    private IngredientClassificationViewModel CreateViewModel()
        => new(_parser, _retailerIdentifier, _suggestions, _navigation, NullLogger<IngredientClassificationViewModel>.Instance);

    private sealed class FakeRetailerIdentifier : IRetailerIdentifier
    {
        public RetailerIdentificationResult Result { get; set; } = new(RetailerIdentificationStatus.Unrecognized);
        public Exception? Throw { get; set; }
        public ReceiptOcrResult? LastInput { get; private set; }

        public Task<RetailerIdentificationResult> IdentifyAsync(
            ReceiptOcrResult ocrResult,
            CancellationToken cancellationToken = default)
        {
            LastInput = ocrResult;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeSuggestionService : IIngredientSuggestionService
    {
        public IReadOnlyList<string> Names { get; set; } = [];
        public IReadOnlyList<string> Candidates { get; set; } = [];
        public IReadOnlyList<IReadOnlyList<string>> PantryMatches { get; set; } = [];
        public Exception? Throw { get; set; }
        public int NameLoads { get; private set; }
        public List<string> CandidateRequests { get; } = [];

        public Task<IReadOnlyList<string>> GetKnownIngredientNamesAsync(CancellationToken cancellationToken = default)
        {
            NameLoads++;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Names);
        }

        public Task<IReadOnlyList<IReadOnlyList<string>>> GetCandidatesAsync(
            IReadOnlyList<string> receiptDescriptions, CancellationToken cancellationToken = default)
        {
            if (Throw is not null) throw Throw;
            CandidateRequests.AddRange(receiptDescriptions);
            IReadOnlyList<IReadOnlyList<string>> result = receiptDescriptions.Select(_ => Candidates).ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<IReadOnlyList<string>>> GetExistingIngredientMatchesAsync(
            IReadOnlyList<string> ingredientNames,
            CancellationToken cancellationToken = default)
            => Task.FromResult(PantryMatches.Count == ingredientNames.Count
                ? PantryMatches
                : (IReadOnlyList<IReadOnlyList<string>>)ingredientNames.Select(_ => (IReadOnlyList<string>)[]).ToList());
    }

    private static ReceiptOcrResult Ocr() => new(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "KRFT SHRD CHDR 2.98");

    private sealed class FakeParser : IReceiptIngredientParser
    {
        private readonly TaskCompletionSource _called = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<ReceiptIngredientEntry> Entries { get; set; } = [];
        public Task<IReadOnlyList<ReceiptIngredientEntry>>? Respond { get; set; }
        public Exception? Throw { get; set; }
        public ReceiptOcrResult? LastInput { get; private set; }
        public string? LastStore { get; private set; }
        public Task Called => _called.Task;

        public async Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(
            ReceiptOcrResult ocrResult, string? store = null, CancellationToken cancellationToken = default)
        {
            LastInput = ocrResult;
            LastStore = store;
            try
            {
                if (Throw is not null) throw Throw;
                return Respond is null ? Entries : await Respond;
            }
            finally
            {
                _called.TrySetResult();
            }
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Type? LastTarget { get; private set; }
        public object? LastParameter { get; private set; }
        public bool WentBack { get; private set; }

        public bool CanGoBack => true;
        public Type? CurrentViewModelType => LastTarget;
        public event EventHandler<Type>? Navigated;

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
            => NavigateTo(typeof(TViewModel), parameter);

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            LastTarget = viewModelType;
            LastParameter = parameter;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack()
        {
            WentBack = true;
            return true;
        }
    }
}
