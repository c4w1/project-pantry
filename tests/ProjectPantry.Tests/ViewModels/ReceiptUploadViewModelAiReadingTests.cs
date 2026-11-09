using System.ComponentModel;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>What the upload page shows for a result from the AI reader, or from falling back after it.</summary>
public sealed class ReceiptUploadViewModelAiReadingTests : IDisposable
{
    private const string FallbackNote = "Couldn't reach Anthropic. This receipt was read on this PC instead.";
    private const string ScannedStatus = "Receipt scanned. Review or edit the extracted text below.";

    private static readonly ReceiptLineReading Store = new(["FRESH MART"], IsFood: false);
    private static readonly ReceiptLineReading Bananas = new(["BANANAS", "2 @ 0.63 1.26"], IsFood: true, "bananas", Price: 1.26m);

    private readonly string _dir;
    private readonly FakeReceiptOcrProcessor _ocr = new();
    private readonly FakeNavigationService _navigation = new();
    private readonly ReceiptUploadViewModel _vm;

    public ReceiptUploadViewModelAiReadingTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pantry-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _vm = new ReceiptUploadViewModel(
            _ocr,
            new ReceiptStorageService(Path.Combine(_dir, "stored")),
            new FakeReceiptImagePreparer(),
            _navigation,
            NullLogger<ReceiptUploadViewModel>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task ScanAsync(string name = "receipt.jpg")
    {
        var path = Path.Combine(_dir, name);
        await File.WriteAllBytesAsync(path, [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.True(_vm.SetReceiptFile(path));
        await _vm.SubmitCommand.ExecuteAsync(null);
    }

    private void RespondWithReading(decimal? subtotal = 1.26m)
        => _ocr.Respond = input => AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], subtotal), input.ReceiptId);

    private void RespondWithLocalReadingAndNote(ReceiptOcrStatus status = ReceiptOcrStatus.Succeeded)
        => _ocr.Respond = input => new ReceiptOcrResult(
            input.ReceiptId, status, "MILK", [new ReceiptOcrLine(1, "MILK", 0.95m)], 0.95m, ReviewNote: FallbackNote);

    [Fact]
    public async Task Lines_the_reader_read_say_so_and_are_not_flagged_as_low_confidence()
    {
        RespondWithReading();

        await ScanAsync();

        Assert.Equal(3, _vm.ReviewedLines.Count);
        Assert.All(_vm.ReviewedLines, line =>
        {
            Assert.Equal("Read by AI", line.ConfidenceText);
            Assert.False(line.IsLowConfidence);
        });
        Assert.False(_vm.HasLowConfidence);
        Assert.Equal("Read by AI", _vm.OverallConfidenceText);
        Assert.Equal(ScannedStatus, _vm.Status);
        Assert.False(_vm.HasReviewNote);
    }

    [Fact]
    public async Task Prices_that_do_not_add_up_show_the_note_with_the_normal_status()
    {
        RespondWithReading(subtotal: 9.99m);

        await ScanAsync();

        Assert.True(_vm.HasReviewNote);
        Assert.Contains("add up to 1.26", _vm.ReviewNote);
        Assert.Contains("subtotal is 9.99", _vm.ReviewNote);
        Assert.Equal(ScannedStatus, _vm.Status);
        Assert.False(_vm.HasError);
        Assert.False(_vm.HasLowConfidence);
    }

    [Fact]
    public async Task The_note_is_announced_to_the_page()
    {
        var changed = new List<string?>();
        ((INotifyPropertyChanged)_vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        RespondWithReading(subtotal: 9.99m);

        await ScanAsync();

        Assert.Contains(nameof(_vm.ReviewNote), changed);
        Assert.Contains(nameof(_vm.HasReviewNote), changed);
        Assert.Contains(nameof(_vm.OverallConfidenceText), changed);
    }

    [Fact]
    public async Task A_fallback_note_shows_above_a_normal_local_scan()
    {
        RespondWithLocalReadingAndNote();

        await ScanAsync();

        Assert.Equal(FallbackNote, _vm.ReviewNote);
        Assert.Contains("95", Assert.Single(_vm.ReviewedLines).ConfidenceText);
        Assert.Contains("95", _vm.OverallConfidenceText);
        Assert.False(_vm.HasError);
    }

    [Fact]
    public async Task A_partial_local_scan_keeps_its_own_status_beside_the_note()
    {
        RespondWithLocalReadingAndNote(ReceiptOcrStatus.PartiallySucceeded);

        await ScanAsync();

        Assert.Equal("Review the highlighted lines before continuing.", _vm.Status);
        Assert.Equal(FallbackNote, _vm.ReviewNote);
    }

    [Fact]
    public async Task When_the_local_reader_fails_too_the_note_explains_the_failure()
    {
        _ocr.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Failed, string.Empty, ErrorCode: "X", ReviewNote: FallbackNote);

        await ScanAsync();

        Assert.True(_vm.HasError);
        Assert.Equal(FallbackNote, _vm.ReviewNote);
        Assert.False(_vm.HasOcrResult);
    }

    [Fact]
    public async Task The_next_scan_clears_the_note()
    {
        RespondWithReading(subtotal: 9.99m);
        await ScanAsync();

        RespondWithReading();
        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.False(_vm.HasReviewNote);
    }

    [Fact]
    public async Task Choosing_another_file_clears_the_note()
    {
        RespondWithReading(subtotal: 9.99m);
        await ScanAsync();

        var other = Path.Combine(_dir, "other.jpg");
        await File.WriteAllBytesAsync(other, [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]);
        _vm.SetReceiptFile(other);

        Assert.False(_vm.HasReviewNote);
    }

    [Fact]
    public async Task Removing_the_receipt_clears_the_note()
    {
        RespondWithReading(subtotal: 9.99m);
        await ScanAsync();

        _vm.Clear();

        Assert.False(_vm.HasReviewNote);
        Assert.Equal("Overall confidence unavailable", _vm.OverallConfidenceText);
    }

    [Fact]
    public async Task The_handoff_carries_each_lines_reading_and_numbers_the_lines_again()
    {
        RespondWithReading();
        await ScanAsync();

        _vm.RemoveReviewedLineCommand.Execute(_vm.ReviewedLines[0]);
        _vm.ClassifyIngredientsCommand.Execute(null);

        var result = Assert.IsType<ReceiptOcrResult>(_navigation.Calls.Single().Parameter);
        Assert.Equal([1, 2], result.Lines!.Select(line => line.SequenceNumber));
        Assert.All(result.Lines!, line => Assert.Same(Bananas, line.Reading));
        Assert.Equal(ReceiptOcrStatus.Succeeded, result.Status);
    }

    [Fact]
    public async Task The_handoff_leaves_the_note_on_this_page()
    {
        RespondWithReading(subtotal: 9.99m);
        await ScanAsync();

        Assert.Null(_vm.ReviewedOcrResult!.ReviewNote);
        Assert.Equal(ReceiptOcrStatus.PartiallySucceeded, _vm.ReviewedOcrResult!.Status);
    }

    [Fact]
    public async Task A_line_the_user_adds_has_no_reading_so_it_is_highlighted()
    {
        RespondWithReading();
        await ScanAsync();

        _vm.AddReviewedLineCommand.Execute(null);

        Assert.True(_vm.HasLowConfidence);
        Assert.True(_vm.ReviewedLines[^1].IsLowConfidence);
        Assert.Equal("Confidence unavailable", _vm.ReviewedLines[^1].ConfidenceText);
        Assert.Equal("Read by AI", _vm.OverallConfidenceText);
    }

    [Fact]
    public void A_line_with_no_reading_behaves_as_it_always_did()
    {
        Assert.True(new ReceiptOcrLineViewModel(1, "MILK", null).IsLowConfidence);
        Assert.True(new ReceiptOcrLineViewModel(1, "MILK", 0.5m).IsLowConfidence);
        Assert.False(new ReceiptOcrLineViewModel(1, "MILK", 0.9m).IsLowConfidence);
        Assert.Equal("Confidence unavailable", new ReceiptOcrLineViewModel(1, "MILK", null).ConfidenceText);
    }
}
