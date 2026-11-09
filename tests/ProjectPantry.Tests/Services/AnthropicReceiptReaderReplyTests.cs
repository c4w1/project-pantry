using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>The reader and the review flow's first steps against whole replies based on the receipt fixtures.</summary>
public sealed class AnthropicReceiptReaderReplyTests
{
    private static readonly byte[] Image = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private static async Task<AiReceiptReadResult> SendAsync(string reply, string stopReason = "end_turn")
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(reply, stopReason));
        return await new AnthropicReceiptReader(handler.CreateClient(), NullLogger<AnthropicReceiptReader>.Instance)
            .ReadAsync(Image, "image/jpeg", RecipeReplies.AnthropicKey);
    }

    private static async Task<AiReceiptReading> ReadAsync(string fixture)
    {
        var result = await SendAsync(ReceiptAiReplies.Read(fixture));
        Assert.Null(result.Failure);
        return result.Reading!;
    }

    private static string[] PrintedLinesOf(string textFixture) => ReceiptTextFixtures.Read(textFixture)
        .Split('\n')
        .Select(line => line.Trim())
        .Where(line => line.Length > 0)
        .ToArray();

    private static async Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(AiReceiptReading reading)
    {
        var parser = new ReceiptIngredientParser(
            new RuleBasedIngredientClassifier(),
            new FakeAliasRepository(),
            new IngredientSuggestionServiceTests.FakeIngredientRepository(),
            NullLogger<ReceiptIngredientParser>.Instance);

        return await parser.ParseAsync(AiReadingConverter.ToOcrResult(reading, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(ReceiptAiReplies.WalmartSupercenter, ReceiptTextFixtures.WalmartSupercenter)]
    [InlineData(ReceiptAiReplies.WalmartSupercenterUnfolded, ReceiptTextFixtures.WalmartSupercenter)]
    [InlineData(ReceiptAiReplies.KrogerMultiBuy, ReceiptTextFixtures.KrogerMultiBuy)]
    public async Task A_read_becomes_every_printed_line_of_its_receipt_in_order(string reply, string receipt)
    {
        var result = AiReadingConverter.ToOcrResult(await ReadAsync(reply), Guid.NewGuid());

        Assert.Equal(PrintedLinesOf(receipt), result.Lines!.Select(line => line.Text));
        Assert.Equal(PrintedLinesOf(receipt), result.Text.Split('\n'));
    }

    [Fact]
    public async Task The_misread_reply_differs_from_its_receipt_only_in_the_price_it_misread()
    {
        var result = AiReadingConverter.ToOcrResult(await ReadAsync(ReceiptAiReplies.AldiWeeklyMisread), Guid.NewGuid());

        var receipt = PrintedLinesOf(ReceiptTextFixtures.AldiWeekly);
        var read = result.Lines!.Select(line => line.Text).ToArray();
        Assert.Equal(receipt.Length, read.Length);

        var different = Enumerable.Range(0, receipt.Length).Where(i => receipt[i] != read[i]).ToList();
        var line = Assert.Single(different);
        Assert.Equal("BNLS CHKN BRST VALUE PK      8.97 F", receipt[line]);
        Assert.Equal("BNLS CHKN BRST VALUE PK      6.97 F", read[line]);
    }

    [Fact]
    public async Task A_clean_read_adds_up_to_its_subtotal()
    {
        var reading = await ReadAsync(ReceiptAiReplies.WalmartSupercenter);

        Assert.Equal(42.44m, reading.Subtotal);
        Assert.Equal(42.44m, reading.Lines.Sum(line => line.Price ?? 0m));
        Assert.Null(ReceiptPriceCheck.DescribeMismatch(reading));
        Assert.Equal(ReceiptOcrStatus.Succeeded, AiReadingConverter.ToOcrResult(reading, Guid.NewGuid()).Status);
    }

    [Fact]
    public async Task A_misread_price_is_flagged_for_review_with_both_amounts()
    {
        var result = AiReadingConverter.ToOcrResult(await ReadAsync(ReceiptAiReplies.AldiWeeklyMisread), Guid.NewGuid());

        Assert.Equal(ReceiptOcrStatus.PartiallySucceeded, result.Status);
        Assert.Contains("add up to 19.96", result.ReviewNote);
        Assert.Contains("subtotal is 21.96", result.ReviewNote);
    }

    [Fact]
    public async Task A_receipt_with_no_subtotal_line_has_nothing_to_check_and_is_not_flagged()
    {
        var reading = await ReadAsync(ReceiptAiReplies.KrogerMultiBuy);

        Assert.Null(reading.Subtotal);
        Assert.Null(ReceiptPriceCheck.DescribeMismatch(reading));
        Assert.Equal(ReceiptOcrStatus.Succeeded, AiReadingConverter.ToOcrResult(reading, Guid.NewGuid()).Status);
    }

    [Fact]
    public async Task Quantity_lines_stay_with_their_items()
    {
        var reading = await ReadAsync(ReceiptAiReplies.WalmartSupercenter);

        var bananas = reading.Lines.Single(line => line.Name == "bananas");
        Assert.Equal(["BANANAS             000000004011 KF  1.26 N", "2.13 lb @ 1 lb /0.59"], bananas.PrintedLines);
        Assert.Equal(new ParsedQuantity(2.13m, MeasurementUnit.Pound), bananas.Quantity);

        var corn = reading.Lines.Single(line => line.Name == "corn");
        Assert.Equal(["DEL MONTE CORN 15OZ 002400016287 F   2.96 N", "2 @ 1.48"], corn.PrintedLines);
        Assert.Equal(new ParsedQuantity(30m, MeasurementUnit.Ounce), corn.Quantity);
    }

    [Fact]
    public async Task A_reply_that_left_its_quantity_lines_unfolded_reads_the_same_and_counts_no_price_twice()
    {
        var folded = await ReadAsync(ReceiptAiReplies.WalmartSupercenter);
        var unfolded = await ReadAsync(ReceiptAiReplies.WalmartSupercenterUnfolded);

        Assert.Equal(
            folded.Lines.Select(line => (line.Name, line.IsFood, line.Quantity, line.Price, Printed: string.Join("|", line.PrintedLines))),
            unfolded.Lines.Select(line => (line.Name, line.IsFood, line.Quantity, line.Price, Printed: string.Join("|", line.PrintedLines))));
        Assert.Null(ReceiptPriceCheck.DescribeMismatch(unfolded));
    }

    [Fact]
    public async Task Discounts_count_toward_the_prices_but_are_not_items()
    {
        var reading = await ReadAsync(ReceiptAiReplies.KrogerMultiBuy);

        Assert.Equal(30.93m, reading.Lines.Sum(line => line.Price ?? 0m));

        var entries = await ParseAsync(reading);
        Assert.Equal(
            ["KRO LARGE EGGS 12CT", "YOPLAIT ORIG STRWBRY 6OZ", "SIMPLE TRUTH ORG BLUEBERRIES", "KRO WHL MLK GAL", "COCA COLA 12PK 12OZ", "BNLS CHKN THGH"],
            entries.Select(entry => entry.ReceiptDescription));
    }

    [Fact]
    public async Task The_names_and_amounts_it_read_are_what_the_review_pages_start_with()
    {
        var entries = await ParseAsync(await ReadAsync(ReceiptAiReplies.WalmartSupercenter));

        Assert.All(entries, entry => Assert.Equal(IngredientMatchKind.AiReader, entry.MatchKind));
        Assert.Equal(
            [
                ("Whole Milk", 1m, MeasurementUnit.Gallon),
                ("Bananas", 2.13m, MeasurementUnit.Pound),
                ("Large Eggs", 18m, MeasurementUnit.Count),
                ("Boneless Chicken Breast", (decimal?)null, (MeasurementUnit?)null),
                ("Boneless Chicken Breast", null, null),
                ("Peanut Butter", null, null),
                ("Corn", 30m, MeasurementUnit.Ounce)
            ],
            entries
                .Where(entry => entry.Status == ReceiptIngredientStatus.Classified)
                .Select(entry => (entry.IngredientName!, entry.Quantity, entry.Unit)));

        var towels = Assert.Single(entries, entry => entry.Status == ReceiptIngredientStatus.NonFood);
        Assert.Equal("BOUNTY PAPER TOWEL", towels.ReceiptDescription);
    }

    [Theory]
    [InlineData(ReceiptAiReplies.MalformedWrongShape)]
    [InlineData(ReceiptAiReplies.MalformedNotJson)]
    [InlineData(ReceiptAiReplies.CutOff)]
    public async Task A_malformed_reply_is_a_failed_read(string reply)
    {
        var result = await SendAsync(ReceiptAiReplies.Read(reply));

        Assert.Null(result.Reading);
        Assert.Equal(AiReceiptReadFailure.BadReply, result.Failure);
    }

    [Fact]
    public async Task A_reply_cut_off_at_the_token_limit_is_a_failed_read()
    {
        var result = await SendAsync(ReceiptAiReplies.Read(ReceiptAiReplies.CutOff), stopReason: "max_tokens");

        Assert.Equal(AiReceiptReadFailure.BadReply, result.Failure);
    }

    [Fact]
    public async Task A_refusal_is_a_failed_read_even_if_it_came_with_a_whole_receipt()
    {
        var result = await SendAsync(ReceiptAiReplies.Read(ReceiptAiReplies.WalmartSupercenter), stopReason: "refusal");

        Assert.Equal(AiReceiptReadFailure.Declined, result.Failure);
    }
}
