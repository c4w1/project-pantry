using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class ReceiptImportReviewViewModelTests
{
    [Fact]
    public void Confirmation_navigation_updates_bound_counts_and_summary()
    {
        var viewModel = new ReceiptImportConfirmationViewModel();
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(3, 2));

        Assert.Equal(3, viewModel.InventoryItemsAdded);
        Assert.Equal(2, viewModel.HistoryOnlyItems);
        Assert.Equal("3 items added to your pantry.", viewModel.SummaryMessage);
        Assert.Equal("2 items were kept in purchase history only.", viewModel.HistoryMessage);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.SummaryMessage), changedProperties);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.HistoryMessage), changedProperties);
    }

    [Fact]
    public async Task Navigating_with_classified_receipt_preserves_reviewed_entries_for_import()
    {
        var receiptId = Guid.NewGuid();
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "ORGANIC OAT MILK", ReceiptIngredientStatus.Classified,
            "Oat milk", "Milk", 2m, MeasurementUnit.Liter, "12345", 4, 0.92m, true);
        var retailer = new RetailerIdentificationResult(
            RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");
        var importer = new FakeImporter();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(importer, navigation);

        viewModel.OnNavigatedTo(new ClassifiedReceipt(receiptId, [entry], retailer));
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var request = Assert.IsType<ReceiptInventoryImportRequest>(importer.LastRequest);
        Assert.Equal(receiptId, request.ReceiptId);
        Assert.Equal(retailer, request.Retailer);
        var imported = Assert.Single(request.Entries);
        Assert.Equal(entry.EntryId, imported.EntryId);
        Assert.Equal(entry.ReceiptDescription, imported.ReceiptDescription);
        Assert.Equal(entry.IngredientName, imported.IngredientName);
        Assert.Equal(entry.SuggestedIngredientName, imported.SuggestedIngredientName);
        Assert.Equal(entry.ProductIdentifier, imported.ProductIdentifier);
        Assert.Equal(entry.OcrLineSequenceNumber, imported.OcrLineSequenceNumber);
        Assert.Equal(entry.ClassificationConfidence, imported.ClassificationConfidence);
        Assert.Equal(entry.Quantity, imported.Quantity);
        Assert.Equal(entry.Unit, imported.Unit);
        Assert.Equal(entry.Status, imported.Status);
        Assert.True(imported.IncludeInInventory);
        Assert.Equal(typeof(ReceiptImportConfirmationViewModel), navigation.LastTarget);
    }

    [Fact]
    public async Task Invalid_navigation_payload_does_not_import_sample_or_empty_data()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);

        viewModel.OnNavigatedTo(null);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Items);
        Assert.Null(importer.LastRequest);
        Assert.Contains("Scan a receipt first", viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task History_only_receipt_can_be_imported_without_inventory_selection()
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "DISH SOAP", ReceiptIngredientStatus.NonFood,
            IncludeInInventory: false);
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [entry]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.False(importer.LastRequest!.Entries.Single().IncludeInInventory);
    }

    [Fact]
    public async Task Uncertain_item_cannot_be_enabled_for_inventory_on_import_review()
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "MYSTERY ITEM", ReceiptIngredientStatus.Uncertain,
            SuggestedIngredientName: "Apples", IncludeInInventory: false);
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [entry]));

        Assert.False(viewModel.Items.Single().CanIncludeInInventory);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.False(importer.LastRequest!.Entries.Single().IncludeInInventory);
        Assert.Equal(ReceiptIngredientStatus.Uncertain, importer.LastRequest.Entries.Single().Status);
    }

    [Fact]
    public async Task Opening_an_already_imported_receipt_disables_approve_and_says_why()
    {
        var receiptId = Guid.NewGuid();
        var importer = new FakeImporter();
        importer.ImportedReceipts.Add(receiptId);
        var viewModel = CreateViewModel(importer);

        viewModel.OnNavigatedTo(new ClassifiedReceipt(receiptId, [MilkEntry()]));
        await viewModel.CheckAlreadyImportedAsync();

        Assert.True(viewModel.IsAlreadyImported);
        Assert.False(viewModel.ApproveImportCommand.CanExecute(null));
        Assert.Contains("already been imported", viewModel.ConfirmationMessage);

        await viewModel.ApproveImportCommand.ExecuteAsync(null);
        Assert.Null(importer.LastRequest);
    }

    [Fact]
    public async Task Opening_a_new_receipt_leaves_approve_enabled()
    {
        var viewModel = CreateViewModel(new FakeImporter());

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        await viewModel.CheckAlreadyImportedAsync();

        Assert.False(viewModel.IsAlreadyImported);
        Assert.True(viewModel.ApproveImportCommand.CanExecute(null));
        Assert.Empty(viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task A_failed_already_imported_check_leaves_approve_enabled()
    {
        var importer = new FakeImporter { LookupFailure = new InvalidOperationException("Storage unavailable.") };
        var viewModel = CreateViewModel(importer);

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        await viewModel.CheckAlreadyImportedAsync();

        Assert.False(viewModel.IsAlreadyImported);
        Assert.True(viewModel.ApproveImportCommand.CanExecute(null));
        Assert.Empty(viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task Approve_refused_as_already_imported_disables_approve()
    {
        var importer = new FakeImporter { NextStatus = ReceiptInventoryImportStatus.AlreadyImported };
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsAlreadyImported);
        Assert.False(viewModel.ApproveImportCommand.CanExecute(null));
        Assert.Contains("already been imported", viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task Going_back_from_confirmation_and_reopening_the_review_does_not_import_twice()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var receipt = new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]);

        var firstVisit = CreateViewModel(importer);
        firstVisit.OnNavigatedTo(receipt);
        await firstVisit.CheckAlreadyImportedAsync();
        await firstVisit.ApproveImportCommand.ExecuteAsync(null);

        // Frame.GoBack builds a new page and ViewModel, with a new ImportId, for the same receipt.
        var afterGoingBack = CreateViewModel(importer);
        afterGoingBack.OnNavigatedTo(receipt);
        await afterGoingBack.CheckAlreadyImportedAsync();

        Assert.True(afterGoingBack.IsAlreadyImported);
        Assert.False(afterGoingBack.ApproveImportCommand.CanExecute(null));
        await afterGoingBack.ApproveImportCommand.ExecuteAsync(null);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(1, await db.InventoryItems.CountAsync());
        Assert.Equal(1, await db.PurchaseHistory.CountAsync());
    }

    [Fact]
    public async Task Expiration_date_set_on_a_review_item_reaches_the_import_without_marking_it_corrected()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        var expiry = DateTime.Today.AddDays(5);

        viewModel.Items.Single().ExpirationDate = new DateTimeOffset(expiry);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var imported = Assert.Single(importer.LastRequest!.Entries);
        Assert.Equal(DateOnly.FromDateTime(expiry), imported.ExpirationDate);
        Assert.Equal(ReceiptIngredientStatus.Classified, imported.Status);
    }

    [Fact]
    public async Task Review_item_with_no_expiration_date_imports_without_one()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        Assert.Null(viewModel.Items.Single().ExpirationDate);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Null(importer.LastRequest!.Entries.Single().ExpirationDate);
    }

    [Fact]
    public void Review_item_starts_from_the_expiration_date_on_its_entry()
    {
        var expiry = DateOnly.FromDateTime(DateTime.Today.AddDays(5));

        var item = new ReceiptImportReviewItem(MilkEntry() with { ExpirationDate = expiry });

        Assert.Equal(expiry, DateOnly.FromDateTime(item.ExpirationDate!.Value.DateTime));
        Assert.Equal(expiry, item.ToContract().ExpirationDate);
    }

    [Fact]
    public async Task Expiration_date_on_an_item_left_out_of_the_pantry_is_not_imported()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        var item = viewModel.Items.Single();

        item.ExpirationDate = new DateTimeOffset(DateTime.Today.AddDays(-30));
        item.IncludeInInventory = false;
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Null(importer.LastRequest!.Entries.Single().ExpirationDate);
    }

    [Fact]
    public async Task Purchase_date_defaults_to_today()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        Assert.Equal(DateTime.Today, viewModel.PurchaseDate!.Value.Date);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), importer.LastRequest!.PurchaseDate);
    }

    [Fact]
    public async Task Changed_purchase_date_reaches_the_import()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        var lastWeek = DateTime.Today.AddDays(-7);

        viewModel.PurchaseDate = new DateTimeOffset(lastWeek);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Equal(DateOnly.FromDateTime(lastWeek), importer.LastRequest!.PurchaseDate);
    }

    [Fact]
    public async Task Clearing_the_purchase_date_imports_it_as_unknown()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        viewModel.PurchaseDate = null;
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.Null(importer.LastRequest!.PurchaseDate);
    }

    [Fact]
    public async Task Future_purchase_date_is_refused_with_a_message()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        viewModel.PurchaseDate = new DateTimeOffset(DateTime.Today.AddDays(1));
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Null(importer.LastRequest);
        Assert.Contains("future", viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task Expiration_date_before_the_purchase_date_is_refused_naming_the_item()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        viewModel.Items.Single().ExpirationDate = new DateTimeOffset(DateTime.Today.AddDays(-1));
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Null(importer.LastRequest);
        Assert.Contains("Milk", viewModel.ConfirmationMessage);
        Assert.Contains("before the purchase date", viewModel.ConfirmationMessage);
    }

    [Fact]
    public void Opening_another_receipt_resets_the_purchase_date_to_today()
    {
        var viewModel = CreateViewModel(new FakeImporter());
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.PurchaseDate = new DateTimeOffset(DateTime.Today.AddDays(-7));

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        Assert.Equal(DateTime.Today, viewModel.PurchaseDate!.Value.Date);
    }

    [Fact]
    public async Task Import_that_throws_is_logged_and_shows_a_friendly_message()
    {
        var failure = new InvalidOperationException("SQLite Error 5: database is locked");
        var logger = new CapturingLogger<ReceiptImportReviewViewModel>();
        var viewModel = new ReceiptImportReviewViewModel(
            new FakeImporter { ImportFailure = failure }, new FakeNavigationService(), logger);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsApproved);
        Assert.Equal("The receipt import failed. Please try again.", viewModel.ConfirmationMessage);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(failure, entry.Exception);
    }

    [Theory]
    [InlineData(ReceiptInventoryImportStatus.ValidationFailed, "some information is invalid")]
    [InlineData(ReceiptInventoryImportStatus.IdempotencyConflict, "conflicts with an earlier import")]
    public async Task Developer_facing_issue_text_is_logged_instead_of_shown(
        ReceiptInventoryImportStatus status, string expectedMessage)
    {
        const string developerText = "Entry 22222222-2222-2222-2222-222222222222: ExpirationDate must not be before PurchaseDate.";
        var logger = new CapturingLogger<ReceiptImportReviewViewModel>();
        var viewModel = new ReceiptImportReviewViewModel(
            new FakeImporter
            {
                NextStatus = status,
                NextIssues = [new ReceiptImportIssue(ReceiptImportIssueCode.InvalidRequest, developerText)]
            },
            new FakeNavigationService(),
            logger);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Contains(expectedMessage, viewModel.ConfirmationMessage);
        Assert.DoesNotContain("22222222", viewModel.ConfirmationMessage);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains(developerText));
    }

    [Fact]
    public async Task Failed_status_shows_the_importers_safe_message()
    {
        var viewModel = CreateViewModel(new FakeImporter
        {
            NextStatus = ReceiptInventoryImportStatus.Failed,
            NextIssues = [new ReceiptImportIssue(ReceiptImportIssueCode.PersistenceError, "Nothing was added to your pantry. Please try again.")]
        });
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Equal(
            "The receipt import failed. Nothing was added to your pantry. Please try again.",
            viewModel.ConfirmationMessage);
    }

    // ---------------------------------------------------------------- checks before the importer is called

    [Fact]
    public async Task Selected_item_with_a_blank_name_is_refused_before_the_importer_is_called()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].IngredientName = "   ";

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Null(importer.LastRequest);
        Assert.False(viewModel.IsApproved);
        Assert.Contains("ingredient name", viewModel.ConfirmationMessage);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(2_000_000d)]
    public async Task Quantity_that_is_not_a_usable_amount_is_refused(double quantity)
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].Quantity = quantity;

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.True(viewModel.Items[0].HasQuantityError);
        Assert.Null(importer.LastRequest);
        Assert.Contains("positive quantity", viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task Cleared_quantity_with_a_unit_still_selected_is_refused()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].Quantity = double.NaN;   // what an emptied NumberBox reports

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.True(viewModel.Items[0].HasQuantityError);
        Assert.Null(importer.LastRequest);
    }

    [Fact]
    public async Task Cleared_quantity_and_unit_import_the_line_without_an_amount()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        var item = viewModel.Items[0];
        item.Quantity = double.NaN;
        item.SelectedUnit = item.UnitOptions.Single(option => option.Unit is null);

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.False(item.HasQuantityError);
        var imported = Assert.Single(importer.LastRequest!.Entries);
        Assert.Null(imported.Quantity);
        Assert.Null(imported.Unit);
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, imported.Status);
    }

    // ---------------------------------------------------------------- what the user's edits send

    [Fact]
    public async Task Renaming_an_item_marks_it_user_corrected_and_trims_the_name()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].IngredientName = "  Whole Milk  ";

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var imported = Assert.Single(importer.LastRequest!.Entries);
        Assert.Equal("Whole Milk", imported.IngredientName);
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, imported.Status);
    }

    [Fact]
    public async Task Changing_only_the_case_of_a_name_is_not_a_correction()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].IngredientName = "MILK";

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Equal(ReceiptIngredientStatus.Classified, Assert.Single(importer.LastRequest!.Entries).Status);
    }

    [Fact]
    public async Task Changing_the_quantity_marks_the_item_user_corrected()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].Quantity = 2;

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var imported = Assert.Single(importer.LastRequest!.Entries);
        Assert.Equal(2m, imported.Quantity);
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, imported.Status);
    }

    [Fact]
    public async Task Unticking_an_item_sends_it_for_purchase_history_only()
    {
        var importer = new FakeImporter();
        var viewModel = CreateViewModel(importer);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));
        viewModel.Items[0].IncludeInInventory = false;

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var imported = Assert.Single(importer.LastRequest!.Entries);
        Assert.False(imported.IncludeInInventory);
        Assert.Equal(ReceiptIngredientStatus.Classified, imported.Status);
    }

    [Fact]
    public async Task A_purchase_added_to_an_existing_pantry_row_counts_as_added()
    {
        var navigation = new FakeNavigationService();
        var importer = new FakeImporter { IncludedAction = InventoryImportAction.InventoryRowUpdated };
        var viewModel = CreateViewModel(importer, navigation);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Equal(new ReceiptImportConfirmation(1, 0), navigation.LastParameter);
    }

    [Fact]
    public void Opening_a_receipt_shows_its_retailer_and_a_summary_of_the_items()
    {
        var soap = new ReceiptIngredientEntry(
            Guid.NewGuid(), "DISH SOAP", ReceiptIngredientStatus.NonFood, IncludeInInventory: false);
        var retailer = new RetailerIdentificationResult(RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");
        var viewModel = CreateViewModel(new FakeImporter());
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry(), soap], retailer));

        Assert.Equal("Walmart", viewModel.RetailerDisplayName);
        Assert.Equal(1, viewModel.SelectedItemCount);
        Assert.Equal("2 items found • 1 selected for pantry", viewModel.ReviewSummary);

        changed.Clear();
        viewModel.Items[0].IncludeInInventory = false;

        Assert.Equal("2 items found • 0 selected for pantry", viewModel.ReviewSummary);
        Assert.Contains(nameof(ReceiptImportReviewViewModel.ReviewSummary), changed);
    }

    [Theory]
    [InlineData(RetailerIdentificationStatus.Unrecognized)]
    [InlineData(RetailerIdentificationStatus.Failed)]
    [InlineData(null)]
    public void A_receipt_with_no_identified_retailer_says_so(RetailerIdentificationStatus? status)
    {
        var retailer = status is { } value
            ? new RetailerIdentificationResult(value, ErrorCode: value == RetailerIdentificationStatus.Failed ? "X" : null)
            : null;
        var viewModel = CreateViewModel(new FakeImporter());

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()], retailer));

        Assert.Equal("Unrecognized retailer", viewModel.RetailerDisplayName);
    }

    [Fact]
    public void Opening_another_receipt_replaces_the_retailer_of_the_last_one()
    {
        var retailer = new RetailerIdentificationResult(RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");
        var viewModel = CreateViewModel(new FakeImporter());
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()], retailer));

        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry()]));

        Assert.Equal("Unrecognized retailer", viewModel.RetailerDisplayName);
    }

    [Fact]
    public async Task Confirmation_is_given_the_counts_of_added_and_history_only_items()
    {
        var soap = new ReceiptIngredientEntry(
            Guid.NewGuid(), "DISH SOAP", ReceiptIngredientStatus.NonFood, IncludeInInventory: false);
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(new FakeImporter(), navigation);
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [MilkEntry(), soap]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsApproved);
        Assert.Equal(new ReceiptImportConfirmation(1, 1), navigation.LastParameter);
    }

    private static ReceiptIngredientEntry MilkEntry() => new(
        Guid.NewGuid(), "WHOLE MILK", ReceiptIngredientStatus.Classified, "Milk",
        Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true);

    private static ReceiptImportReviewViewModel CreateViewModel(
        IReceiptInventoryImporter importer,
        INavigationService? navigation = null)
        => new(importer, navigation ?? new FakeNavigationService(), NullLogger<ReceiptImportReviewViewModel>.Instance);

    private sealed class FakeImporter : IReceiptInventoryImporter
    {
        public ReceiptInventoryImportRequest? LastRequest { get; private set; }
        public HashSet<Guid> ImportedReceipts { get; } = [];
        public Exception? LookupFailure { get; init; }
        public Exception? ImportFailure { get; init; }

        /// <summary>What the importer reports for a line that reached the pantry.</summary>
        public InventoryImportAction IncludedAction { get; init; } = InventoryImportAction.InventoryRowCreated;
        public ReceiptInventoryImportStatus NextStatus { get; init; } = ReceiptInventoryImportStatus.Imported;
        public IReadOnlyList<ReceiptImportIssue> NextIssues { get; init; } = [];

        public Task<bool> IsReceiptImportedAsync(Guid receiptId, CancellationToken cancellationToken = default)
            => LookupFailure is null
                ? Task.FromResult(ImportedReceipts.Contains(receiptId))
                : Task.FromException<bool>(LookupFailure);

        public Task<ReceiptInventoryImportResult> ImportAsync(
            ReceiptInventoryImportRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            if (ImportFailure is not null)
                return Task.FromException<ReceiptInventoryImportResult>(ImportFailure);

            var changes = request.Entries.Select(entry => new InventoryImportChange(
                entry.EntryId,
                entry.IngredientName,
                entry.IncludeInInventory
                    ? IncludedAction
                    : InventoryImportAction.PurchaseHistoryOnlyUnresolvedOrNonFood,
                entry.Quantity,
                entry.Unit)).ToArray();
            return Task.FromResult(new ReceiptInventoryImportResult(NextStatus, changes, [], NextIssues));
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Type? LastTarget { get; private set; }
        public object? LastParameter { get; private set; }
        public Type? CurrentViewModelType => LastTarget;
        public bool CanGoBack => false;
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

        public bool GoBack() => false;
    }
}