using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;
using ProjectPantry.Tests.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace ProjectPantry.Tests.Services;

public sealed class AiReceiptOcrProcessorTests
{
    private const string Key = RecipeReplies.AnthropicKey;
    private const string ReadHere = "This receipt was read on this PC instead.";

    private static readonly byte[] Photo = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly Guid ReceiptId = Guid.NewGuid();
    private static readonly AiReceiptReading Reading = new(
        [
            new ReceiptLineReading(["FRESH MART"], IsFood: false),
            new ReceiptLineReading(["WHL MLK 3.27"], IsFood: true, "whole milk", new ParsedQuantity(1m, MeasurementUnit.Gallon), 3.27m)
        ],
        3.27m);

    private readonly FakeReceiptOcrProcessor _local = new();
    private readonly FakeAiReader _reader = new();
    private readonly FakeReceiptImagePreparer _preparer = new();
    private readonly FakeUserSettings _settings = new();
    private readonly FakeApiKeys _keys = new();
    private readonly CapturingLogger<AiReceiptOcrProcessor> _logger = new();

    public AiReceiptOcrProcessorTests()
    {
        _settings.Values[AiReceiptOcrProcessor.SettingKey] = "true";
        _keys.Keys[AiProviderNames.Anthropic] = Key;
    }

    private AiReceiptOcrProcessor Processor => new(
        _local,
        _reader,
        _preparer,
        _settings,
        new AiProviderConfigLoader(_settings, _keys, NullLogger<AiProviderConfigLoader>.Instance),
        _logger);

    private static ReceiptImageInput Input(Stream? content = null)
        => new(ReceiptId, content ?? new MemoryStream(Photo), "image/jpeg", "receipt.jpg");

    /// <summary>Makes the local reader read its stream, as Tesseract does, so a test can see what it got.</summary>
    private Func<byte[]> ReadLocallyAndKeepTheBytes()
    {
        byte[] bytes = [];
        _local.Respond = input =>
        {
            using var memory = new MemoryStream();
            input.Content.CopyTo(memory);
            bytes = memory.ToArray();
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "MILK", [new ReceiptOcrLine(1, "MILK", 0.9m)], 0.9m);
        };
        return () => bytes;
    }

    // ---------------------------------------------------------------- off

    [Fact]
    public async Task With_no_saved_setting_the_photo_goes_straight_to_the_local_reader()
    {
        _settings.Values.Clear();
        var input = Input();

        var result = await Processor.ExtractAsync(input);

        Assert.Same(input, _local.LastInput);
        Assert.Equal(0, _reader.Calls);
        Assert.Null(_preparer.LastVisionCall);
        Assert.Null(result.ReviewNote);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("TRUE")]
    [InlineData("1")]
    public async Task Any_saved_value_but_true_counts_as_off(string saved)
    {
        _settings.Values[AiReceiptOcrProcessor.SettingKey] = saved;

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(0, _reader.Calls);
        Assert.Null(result.ReviewNote);
    }

    [Fact]
    public async Task Turned_off_it_never_reads_the_key()
    {
        _settings.Values.Clear();
        _keys.Throw = new InvalidOperationException("the key was read");

        var result = await Processor.ExtractAsync(Input());

        Assert.Null(result.ReviewNote);
    }

    [Fact]
    public async Task A_setting_that_cannot_be_read_counts_as_off_with_no_note()
    {
        _settings.Throw = new InvalidOperationException("locked");

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(0, _reader.Calls);
        Assert.NotNull(_local.LastInput);
        Assert.Null(result.ReviewNote);
    }

    // ---------------------------------------------------------------- on, with a reading

    [Fact]
    public async Task A_reading_becomes_the_result_and_the_local_reader_is_not_used()
    {
        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(ReceiptId, result.ReceiptId);
        Assert.Equal(ReceiptOcrStatus.Succeeded, result.Status);
        Assert.Equal(["FRESH MART", "WHL MLK 3.27"], result.Lines!.Select(line => line.Text));
        Assert.Same(Reading.Lines[1], result.Lines![1].Reading);
        Assert.Null(result.ReviewNote);
        Assert.Null(_local.LastInput);
    }

    [Fact]
    public async Task A_reading_whose_prices_do_not_add_up_is_flagged()
    {
        _reader.Result = new AiReceiptReadResult(Reading with { Subtotal = 9.99m });

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(ReceiptOcrStatus.PartiallySucceeded, result.Status);
        Assert.Contains("subtotal is 9.99", result.ReviewNote);
        Assert.Null(_local.LastInput);
    }

    [Fact]
    public async Task The_reader_gets_the_photos_bytes_type_and_the_saved_key_trimmed()
    {
        _keys.Keys[AiProviderNames.Anthropic] = $"  {Key}\n";

        await Processor.ExtractAsync(Input());

        Assert.Equal(Photo, _reader.Image);
        Assert.Equal("image/jpeg", _reader.ContentType);
        Assert.Equal(Key, _reader.ApiKey);
    }

    [Fact]
    public async Task It_uses_the_Anthropic_key_whichever_provider_is_chosen_for_recipes()
    {
        _settings.Values[AiProviderNames.SettingKey] = AiProviderNames.OpenAi;
        _keys.Keys[AiProviderNames.OpenAi] = "sk-openai-0000000000";

        await Processor.ExtractAsync(Input());

        Assert.Equal(Key, _reader.ApiKey);
    }

    [Fact]
    public async Task The_image_is_prepared_to_the_readers_limits()
    {
        await Processor.ExtractAsync(Input());

        Assert.Same(_reader.Limits, _preparer.LastVisionCall!.Value.Limits);
        Assert.Equal("image/jpeg", _preparer.LastVisionCall!.Value.ContentType);
    }

    [Fact]
    public async Task A_rewritten_image_is_what_gets_sent_and_it_is_deleted_afterwards()
    {
        var rewritten = Path.Combine(Path.GetTempPath(), $"pantry-test-{Guid.NewGuid():N}.jpg");
        byte[] smaller = [9, 9, 9];
        _preparer.Respond = _ =>
        {
            File.WriteAllBytes(rewritten, smaller);
            return new PreparedReceiptImage(rewritten, "image/png", IsTemporary: true);
        };

        await Processor.ExtractAsync(Input());

        Assert.Equal(smaller, _reader.Image);
        Assert.Equal("image/png", _reader.ContentType);
        Assert.False(File.Exists(rewritten));
    }

    [Fact]
    public async Task The_temporary_copy_is_deleted_after_a_reading()
    {
        await Processor.ExtractAsync(Input());

        Assert.False(File.Exists(_preparer.LastVisionCall!.Value.SourcePath));
    }

    [Fact]
    public async Task A_photo_the_preparer_cannot_decode_is_sent_as_it_is()
    {
        _preparer.Throw = new InvalidOperationException("no WebP decoder");

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(Photo, _reader.Image);
        Assert.Equal(ReceiptOcrStatus.Succeeded, result.Status);
        Assert.Null(result.ReviewNote);
    }

    // ---------------------------------------------------------------- falling back

    [Fact]
    public async Task With_no_key_it_reads_here_and_says_how_to_turn_the_reader_on()
    {
        _keys.Keys.Clear();
        var input = Input();

        var result = await Processor.ExtractAsync(input);

        Assert.Same(input, _local.LastInput);
        Assert.Equal(0, _reader.Calls);
        Assert.Equal($"Add your Anthropic API key in Settings to read receipts with AI. {ReadHere}", result.ReviewNote);
    }

    [Fact]
    public async Task With_a_key_in_the_wrong_format_it_reads_here_and_says_to_fix_it()
    {
        _keys.Keys[AiProviderNames.Anthropic] = "not-a-key";

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(0, _reader.Calls);
        Assert.Equal($"Your saved Anthropic API key doesn't look right. Update it in Settings. {ReadHere}", result.ReviewNote);
    }

    [Theory]
    [InlineData(AiReceiptReadFailure.ImageNotSendable, "This photo couldn't be sent to the AI reader.")]
    [InlineData(AiReceiptReadFailure.InvalidApiKey, "Anthropic rejected your API key. Check it in Settings.")]
    [InlineData(AiReceiptReadFailure.RateLimited, "Anthropic is limiting requests right now.")]
    [InlineData(AiReceiptReadFailure.Unavailable, "Couldn't reach Anthropic.")]
    [InlineData(AiReceiptReadFailure.RequestRejected, "Anthropic couldn't handle the request.")]
    [InlineData(AiReceiptReadFailure.Declined, "Anthropic declined to read this image.")]
    [InlineData(AiReceiptReadFailure.BadReply, "The AI reader sent back a reply that couldn't be read.")]
    public async Task A_failed_read_falls_back_on_the_whole_photo_and_says_why(AiReceiptReadFailure failure, string explanation)
    {
        _reader.Result = AiReceiptReadResult.Failed(failure);
        var localBytes = ReadLocallyAndKeepTheBytes();

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(Photo, localBytes());
        Assert.Equal("MILK", result.Text);
        Assert.Equal(0.9m, result.Confidence);
        Assert.Equal($"{explanation} {ReadHere}", result.ReviewNote);
        Assert.False(File.Exists(_preparer.LastVisionCall!.Value.SourcePath));
    }

    [Fact]
    public async Task Every_failure_has_its_own_explanation()
    {
        var notes = new List<string?>();
        foreach (var failure in Enum.GetValues<AiReceiptReadFailure>())
        {
            _reader.Result = AiReceiptReadResult.Failed(failure);
            notes.Add((await Processor.ExtractAsync(Input())).ReviewNote);
        }

        Assert.Equal(notes.Count, notes.Distinct().Count());
        Assert.DoesNotContain(notes, note => note!.StartsWith("The AI reader ran into a problem"));
    }

    [Fact]
    public async Task The_fallback_keeps_the_photos_type_and_receipt_id()
    {
        _reader.Result = AiReceiptReadResult.Failed(AiReceiptReadFailure.Unavailable);

        await Processor.ExtractAsync(Input());

        Assert.Equal(ReceiptId, _local.LastInput!.ReceiptId);
        Assert.Equal("image/jpeg", _local.LastInput.ContentType);
        Assert.Equal("receipt.jpg", _local.LastInput.FileName);
    }

    [Fact]
    public async Task An_unexpected_exception_from_the_reader_falls_back_too()
    {
        _reader.Throw = new InvalidOperationException("a bug");
        var localBytes = ReadLocallyAndKeepTheBytes();

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(Photo, localBytes());
        Assert.Equal($"The AI reader ran into a problem. {ReadHere}", result.ReviewNote);
    }

    [Fact]
    public async Task A_cancellation_that_is_not_the_callers_falls_back()
    {
        _reader.Throw = new TaskCanceledException("the HTTP client gave up");

        var result = await Processor.ExtractAsync(Input());

        Assert.NotNull(_local.LastInput);
        Assert.Contains(ReadHere, result.ReviewNote);
    }

    [Fact]
    public async Task When_the_local_reader_also_fails_the_failure_keeps_the_note()
    {
        _reader.Result = AiReceiptReadResult.Failed(AiReceiptReadFailure.Unavailable);
        _local.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Failed, string.Empty, ErrorCode: "ENGINE_UNAVAILABLE");

        var result = await Processor.ExtractAsync(Input());

        Assert.Equal(ReceiptOcrStatus.Failed, result.Status);
        Assert.Equal($"Couldn't reach Anthropic. {ReadHere}", result.ReviewNote);
    }

    [Fact]
    public async Task A_photo_that_cannot_be_copied_is_read_here_from_the_start_of_the_stream()
    {
        var localBytes = ReadLocallyAndKeepTheBytes();
        var input = Input(new FailsOnFirstCopy(Photo));

        var result = await Processor.ExtractAsync(input);

        Assert.Equal(0, _reader.Calls);
        Assert.Equal(Photo, localBytes());
        Assert.Equal($"The AI reader ran into a problem. {ReadHere}", result.ReviewNote);
    }

    // ---------------------------------------------------------------- cancelling

    [Fact]
    public async Task Cancelling_during_the_read_does_not_fall_back_and_leaves_no_copy()
    {
        using var cancellation = new CancellationTokenSource();
        _reader.BeforeRead = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Processor.ExtractAsync(Input(), cancellation.Token));

        Assert.Null(_local.LastInput);
        Assert.False(File.Exists(_preparer.LastVisionCall!.Value.SourcePath));
    }

    [Fact]
    public async Task Cancelling_during_preparation_does_not_fall_back_or_send_the_photo()
    {
        using var cancellation = new CancellationTokenSource();
        _preparer.Respond = _ =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("unreachable");
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Processor.ExtractAsync(Input(), cancellation.Token));

        Assert.Equal(0, _reader.Calls);
        Assert.Null(_local.LastInput);
    }

    [Fact]
    public async Task Cancelling_before_it_starts_reads_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Processor.ExtractAsync(Input(), cancelled.Token));

        Assert.Equal(0, _reader.Calls);
        Assert.Null(_local.LastInput);
    }

    [Fact]
    public async Task Cancelling_the_fallback_read_throws_and_leaves_no_copy()
    {
        _reader.Result = AiReceiptReadResult.Failed(AiReceiptReadFailure.Unavailable);
        _local.ThrowOnExtract = new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Processor.ExtractAsync(Input()));

        Assert.False(File.Exists(_preparer.LastVisionCall!.Value.SourcePath));
    }

    // ---------------------------------------------------------------- what reaches the log

    [Fact]
    public async Task The_log_never_carries_the_key_a_path_or_an_exceptions_message()
    {
        const string Secret = "SECRET-IN-THE-MESSAGE";

        await Processor.ExtractAsync(Input());

        _reader.Result = AiReceiptReadResult.Failed(AiReceiptReadFailure.BadReply);
        await Processor.ExtractAsync(Input());

        _reader.Throw = new InvalidOperationException(Secret);
        await Processor.ExtractAsync(Input());
        _reader.Throw = null;

        _preparer.Throw = new IOException(Secret);
        await Processor.ExtractAsync(Input());
        _preparer.Throw = null;

        await Processor.ExtractAsync(Input(new FailsOnFirstCopy(Photo)));

        _keys.Keys.Clear();
        await Processor.ExtractAsync(Input());

        _settings.Throw = new InvalidOperationException(Secret);
        await Processor.ExtractAsync(Input());

        Assert.NotEmpty(_logger.Entries);
        Assert.All(_logger.Entries, entry =>
        {
            Assert.Null(entry.Exception);
            Assert.DoesNotContain(Secret, entry.Message);
            Assert.DoesNotContain(Key, entry.Message);
            Assert.DoesNotContain(Path.GetTempPath(), entry.Message);
            Assert.DoesNotContain("project-pantry-ai", entry.Message);
        });
    }

    private sealed class FakeAiReader : IAiReceiptReader
    {
        public VisionImageLimits Limits { get; } = AnthropicReceiptReader.ImageLimits;
        public AiReceiptReadResult Result { get; set; } = new(Reading);
        public Exception? Throw { get; set; }
        public Action? BeforeRead { get; set; }
        public int Calls { get; private set; }
        public byte[]? Image { get; private set; }
        public string? ContentType { get; private set; }
        public string? ApiKey { get; private set; }

        public Task<AiReceiptReadResult> ReadAsync(byte[] image, string contentType, string apiKey, CancellationToken cancellationToken = default)
        {
            Calls++;
            Image = image;
            ContentType = contentType;
            ApiKey = apiKey;
            BeforeRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (Throw is not null) throw Throw;
            return Task.FromResult(Result);
        }
    }

    /// <summary>A photo whose first copy fails part of the way through, as a full disk would.</summary>
    private sealed class FailsOnFirstCopy(byte[] bytes) : MemoryStream(bytes)
    {
        private bool _failed;

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            if (!_failed)
            {
                _failed = true;
                Position = 4;
                throw new IOException("SECRET-IN-THE-MESSAGE");
            }

            await base.CopyToAsync(destination, bufferSize, cancellationToken);
        }
    }
}
