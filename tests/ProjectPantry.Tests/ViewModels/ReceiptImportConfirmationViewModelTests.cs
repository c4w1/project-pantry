using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class ReceiptImportConfirmationViewModelTests
{
    [Fact]
    public void A_new_view_model_has_its_title_and_zero_counts()
    {
        var viewModel = new ReceiptImportConfirmationViewModel();

        Assert.Equal("Import Complete", viewModel.Title);
        Assert.Equal(0, viewModel.InventoryItemsAdded);
        Assert.Equal(0, viewModel.HistoryOnlyItems);
        Assert.Equal("0 items added to your pantry.", viewModel.SummaryMessage);
        Assert.Equal("No items were skipped from inventory.", viewModel.HistoryMessage);
    }

    [Theory]
    [InlineData(1, "1 item added to your pantry.")]
    [InlineData(2, "2 items added to your pantry.")]
    [InlineData(0, "0 items added to your pantry.")]
    public void Summary_uses_the_singular_for_exactly_one_item(int added, string expected)
    {
        var viewModel = new ReceiptImportConfirmationViewModel();

        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(added, 0));

        Assert.Equal(expected, viewModel.SummaryMessage);
    }

    [Theory]
    [InlineData(0, "No items were skipped from inventory.")]
    [InlineData(1, "1 item was kept in purchase history only.")]
    [InlineData(3, "3 items were kept in purchase history only.")]
    public void History_message_reports_the_lines_kept_out_of_the_pantry(int historyOnly, string expected)
    {
        var viewModel = new ReceiptImportConfirmationViewModel();

        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(2, historyOnly));

        Assert.Equal(expected, viewModel.HistoryMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a confirmation")]
    [InlineData(42)]
    public void Any_other_navigation_parameter_resets_the_counts(object? parameter)
    {
        var viewModel = new ReceiptImportConfirmationViewModel();
        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(4, 2));

        viewModel.OnNavigatedTo(parameter);

        Assert.Equal(0, viewModel.InventoryItemsAdded);
        Assert.Equal(0, viewModel.HistoryOnlyItems);
        Assert.Equal("0 items added to your pantry.", viewModel.SummaryMessage);
        Assert.Equal("No items were skipped from inventory.", viewModel.HistoryMessage);
    }

    [Fact]
    public void Counts_set_after_the_page_has_bound_raise_change_notifications()
    {
        // The page binds before OnNavigatedTo runs, so without these the old text stays on screen.
        var viewModel = new ReceiptImportConfirmationViewModel();
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(1, 1));

        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.InventoryItemsAdded), changed);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.HistoryOnlyItems), changed);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.SummaryMessage), changed);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.HistoryMessage), changed);
    }
}
