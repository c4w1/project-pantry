using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class AnthropicReceiptReaderTests
{
    private const string Key = RecipeReplies.AnthropicKey;
    private static readonly byte[] Image = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private const string OneItem = """
        {
          "lines": [
            { "index": 1, "raw": "GV WHL MLK 1GAL 3.27 N", "is_food": true, "name": "whole milk", "weight": { "value": 1, "unit": "gallon" }, "price": 3.27 }
          ],
          "subtotal": 3.27
        }
        """;

    private readonly FakeHttpMessageHandler _handler = new();

    private AnthropicReceiptReader CreateReader(TimeSpan? timeout = null)
        => new(_handler.CreateClient(timeout), NullLogger<AnthropicReceiptReader>.Instance);

    private async Task<JsonNode> SentBodyAsync()
    {
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(OneItem));
        await CreateReader().ReadAsync(Image, "image/jpeg", Key);
        return JsonNode.Parse(_handler.Requests.Single().Body)!;
    }

    private static string Line(int index, string raw, bool isFood = true, string? name = null, string weight = "null", string price = "null")
    {
        var nameJson = name is null ? "null" : $"\"{name}\"";
        return $$"""{ "index": {{index}}, "raw": {{JsonValue.Create(raw).ToJsonString()}}, "is_food": {{(isFood ? "true" : "false")}}, "name": {{nameJson}}, "weight": {{weight}}, "price": {{price}} }""";
    }

    private async Task<AiReceiptReading> ReadAsync(string subtotal, params string[] lines)
    {
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(
            $$"""{ "lines": [{{string.Join(",", lines)}}], "subtotal": {{subtotal}} }"""));

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Null(result.Failure);
        return result.Reading!;
    }

    [Fact]
    public async Task The_request_goes_to_the_messages_endpoint_with_the_key_in_a_header()
    {
        await SentBodyAsync();

        var request = _handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(AnthropicRecipeClient.Endpoint, request.Uri.ToString());
        Assert.Equal(Key, request.Headers["x-api-key"]);
        Assert.Equal(AnthropicRecipeClient.ApiVersion, request.Headers["anthropic-version"]);
        Assert.DoesNotContain(Key, request.Body);
        Assert.False(request.Headers.ContainsKey("anthropic-beta"));
    }

    [Fact]
    public async Task The_model_is_haiku_5_5_with_nothing_it_rejects()
    {
        var body = await SentBodyAsync();

        Assert.Equal("claude-haiku-5-5", body["model"]!.GetValue<string>());
        foreach (var rejected in new[] { "temperature", "top_p", "top_k", "fallbacks", "thinking" })
            Assert.Null(body[rejected]);
        Assert.Null(body["output_config"]!["effort"]);
    }

    [Fact]
    public async Task The_image_goes_first_and_base64_encoded()
    {
        var body = await SentBodyAsync();

        var content = body["messages"]![0]!["content"]!.AsArray();
        Assert.Equal("image", content[0]!["type"]!.GetValue<string>());
        var source = content[0]!["source"]!;
        Assert.Equal("base64", source["type"]!.GetValue<string>());
        Assert.Equal("image/jpeg", source["media_type"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(Image), source["data"]!.GetValue<string>());
        Assert.Equal("text", content[1]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_reply_shape_goes_in_output_config_as_a_json_schema()
    {
        var body = await SentBodyAsync();

        var format = body["output_config"]!["format"]!;
        Assert.Equal("json_schema", format["type"]!.GetValue<string>());
        var line = format["schema"]!["properties"]!["lines"]!["items"]!["properties"]!;
        Assert.Equal(
            ["index", "raw", "is_food", "name", "weight", "price"],
            line.AsObject().Select(property => property.Key));
        Assert.NotNull(format["schema"]!["properties"]!["subtotal"]);
    }

    [Fact]
    public void The_schema_stays_within_what_structured_outputs_accept()
    {
        var schema = JsonNode.Parse(AnthropicReceiptReader.JsonSchema)!;
        var unions = 0;

        Walk(schema);

        Assert.True(unions <= 16, $"{unions} union-typed parameters");

        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var banned in new[] { "minimum", "maximum", "multipleOf", "minLength", "maxLength", "maxItems", "$ref" })
                        Assert.False(obj.ContainsKey(banned), banned);

                    if (obj["type"]?.ToString() == "object")
                    {
                        Assert.False(obj["additionalProperties"]!.GetValue<bool>());
                        var properties = obj["properties"]!.AsObject().Select(property => property.Key).Order();
                        var required = obj["required"]!.AsArray().Select(name => name!.GetValue<string>()).Order();
                        Assert.Equal(properties, required);
                    }

                    if (obj["type"] is JsonArray || obj.ContainsKey("anyOf"))
                        unions++;

                    foreach (var property in obj)
                        Walk(property.Value);
                    break;

                case JsonArray array:
                    foreach (var item in array)
                        Walk(item);
                    break;
            }
        }
    }

    [Theory]
    [InlineData("expand")]
    [InlineData("brands")]
    [InlineData("nutrition")]
    [InlineData("fold")]
    [InlineData("subtotal")]
    public void The_prompt_states_each_rule_for_names_and_lines(string rule)
    {
        var expected = rule switch
        {
            "expand" => "Expand abbreviations",
            "brands" => "Drop brands and marketing words",
            "nutrition" => "Keep descriptors that change nutrition, such as 2%, whole wheat, low sodium",
            "fold" => "Fold it into the item above",
            _ => "subtotal: the amount printed on the subtotal line"
        };

        Assert.Contains(expected, AnthropicReceiptReader.SystemText);
    }

    [Fact]
    public async Task A_reply_becomes_one_reading_per_line_with_its_name_weight_and_price()
    {
        var reading = await ReadAsync("3.27", Line(1, "WALMART"), Line(
            2, "GV WHL MLK 1GAL 3.27 N", name: "whole milk", weight: """{ "value": 1, "unit": "gallon" }""", price: "3.27"));

        Assert.Equal(2, reading.Lines.Count);
        Assert.Equal(["WALMART"], reading.Lines[0].PrintedLines);
        Assert.Null(reading.Lines[0].Name);
        Assert.False(reading.Lines[0].IsPurchasedItem);

        var milk = reading.Lines[1];
        Assert.Equal(["GV WHL MLK 1GAL 3.27 N"], milk.PrintedLines);
        Assert.Equal("whole milk", milk.Name);
        Assert.True(milk.IsFood);
        Assert.Equal(new ParsedQuantity(1m, MeasurementUnit.Gallon), milk.Quantity);
        Assert.Equal(3.27m, milk.Price);
        Assert.True(milk.IsPurchasedItem);
        Assert.Equal(3.27m, reading.Subtotal);
    }

    [Fact]
    public async Task A_missing_subtotal_is_null()
        => Assert.Null((await ReadAsync("null", Line(1, "BANANAS 1.26", name: "bananas", price: "1.26"))).Subtotal);

    [Fact]
    public async Task Lines_are_put_in_printed_order()
    {
        var reading = await ReadAsync("null", Line(2, "SECOND"), Line(1, "FIRST"));

        Assert.Equal(["FIRST", "SECOND"], reading.Lines.Select(line => line.PrintedLines[0]));
    }

    [Fact]
    public async Task A_folded_quantity_line_stays_with_its_item_as_its_own_printed_line()
    {
        var reading = await ReadAsync("6.98", Line(
            1, "KRO LARGE EGGS 12CT\n  2 @ 3.49      6.98  F", name: "large eggs", weight: """{ "value": 24, "unit": "count" }""", price: "6.98"));

        var eggs = Assert.Single(reading.Lines);
        Assert.Equal(["KRO LARGE EGGS 12CT", "2 @ 3.49      6.98  F"], eggs.PrintedLines);
        Assert.Equal(6.98m, eggs.Price);
    }

    [Theory]
    [InlineData("2 @ 1.49 2.98")]
    [InlineData("2.13 lb @ 0.59 /lb")]
    [InlineData("QTY 2")]
    public async Task A_quantity_line_the_model_left_on_its_own_is_folded_into_the_item_above(string quantityLine)
    {
        var reading = await ReadAsync("2.98",
            Line(1, "BANANAS", name: "bananas", price: "2.98"),
            Line(2, quantityLine, isFood: false, price: "2.98"));

        var bananas = Assert.Single(reading.Lines);
        Assert.Equal(["BANANAS", quantityLine], bananas.PrintedLines);
        Assert.Equal("bananas", bananas.Name);
        Assert.Equal(2.98m, bananas.Price);
    }

    [Fact]
    public async Task A_folded_line_supplies_the_weight_and_price_its_item_was_missing()
    {
        var reading = await ReadAsync("6.98",
            Line(1, "KRO LARGE EGGS", name: "large eggs"),
            Line(2, "2 @ 3.49 6.98", isFood: false, weight: """{ "value": 2, "unit": "count" }""", price: "6.98"));

        var eggs = Assert.Single(reading.Lines);
        Assert.Equal(new ParsedQuantity(2m, MeasurementUnit.Count), eggs.Quantity);
        Assert.Equal(6.98m, eggs.Price);
    }

    [Fact]
    public async Task A_named_line_that_starts_like_a_quantity_is_an_item_of_its_own()
    {
        var reading = await ReadAsync("9.45",
            Line(1, "MILK 3.27", name: "milk", price: "3.27"),
            Line(2, "2 @ 3.09 BANANAS 6.18", name: "bananas", price: "6.18"));

        Assert.Equal(["milk", "bananas"], reading.Lines.Select(line => line.Name));
    }

    [Fact]
    public async Task A_quantity_line_above_any_item_stays_a_line_of_its_own()
    {
        var reading = await ReadAsync("null", Line(1, "2 @ 1.49"), Line(2, "WALMART"), Line(3, "2 @ 1.49"));

        Assert.Equal(3, reading.Lines.Count);
    }

    [Theory]
    [InlineData("""{ "value": 0, "unit": "pound" }""")]
    [InlineData("""{ "value": -1, "unit": "pound" }""")]
    [InlineData("""{ "value": 2, "unit": "bushel" }""")]
    [InlineData("""{ "value": 2, "unit": null }""")]
    public async Task A_weight_inventory_could_not_store_is_treated_as_not_printed(string weight)
    {
        var reading = await ReadAsync("null", Line(1, "BANANAS", name: "bananas", weight: weight));

        Assert.Null(reading.Lines[0].Quantity);
    }

    [Theory]
    [InlineData("count", MeasurementUnit.Count)]
    [InlineData("gram", MeasurementUnit.Gram)]
    [InlineData("kilogram", MeasurementUnit.Kilogram)]
    [InlineData("ounce", MeasurementUnit.Ounce)]
    [InlineData("pound", MeasurementUnit.Pound)]
    [InlineData("milliliter", MeasurementUnit.Milliliter)]
    [InlineData("liter", MeasurementUnit.Liter)]
    [InlineData("fluid_ounce", MeasurementUnit.FluidOunce)]
    [InlineData("pint", MeasurementUnit.Pint)]
    [InlineData("quart", MeasurementUnit.Quart)]
    [InlineData("gallon", MeasurementUnit.Gallon)]
    public async Task Every_unit_in_the_schema_maps_to_a_measurement_unit(string name, MeasurementUnit unit)
    {
        Assert.Contains($"\"{name}\"", AnthropicReceiptReader.JsonSchema);

        var reading = await ReadAsync("null", Line(1, "BANANAS", name: "bananas", weight: $$"""{ "value": 2, "unit": "{{name}}" }"""));

        Assert.Equal(new ParsedQuantity(2m, unit), reading.Lines[0].Quantity);
    }

    [Fact]
    public async Task A_blank_name_is_no_name_and_a_blank_line_is_skipped()
    {
        var reading = await ReadAsync("null", Line(1, "   "), Line(2, "ZZQX PRDCT 4.99", name: "  ", price: "4.99"));

        var line = Assert.Single(reading.Lines);
        Assert.Null(line.Name);
        Assert.True(line.IsPurchasedItem);
    }

    [Theory]
    [InlineData(-1.00, false)]
    [InlineData(0.00, false)]
    [InlineData(1.00, true)]
    public void A_line_with_no_name_is_a_purchase_only_if_it_cost_something(double price, bool purchased)
        => Assert.Equal(purchased, new ReceiptLineReading(["LINE"], IsFood: true, Price: (decimal)price).IsPurchasedItem);

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, AiReceiptReadFailure.InvalidApiKey)]
    [InlineData(HttpStatusCode.Forbidden, AiReceiptReadFailure.InvalidApiKey)]
    [InlineData(HttpStatusCode.TooManyRequests, AiReceiptReadFailure.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, AiReceiptReadFailure.Unavailable)]
    [InlineData((HttpStatusCode)529, AiReceiptReadFailure.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, AiReceiptReadFailure.RequestRejected)]
    [InlineData(HttpStatusCode.NotFound, AiReceiptReadFailure.RequestRejected)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, AiReceiptReadFailure.RequestRejected)]
    public async Task An_error_status_is_a_failed_read(HttpStatusCode status, AiReceiptReadFailure failure)
    {
        _handler.Returns(status, """{ "type": "error" }""");

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Null(result.Reading);
        Assert.Equal(failure, result.Failure);
    }

    [Fact]
    public async Task No_connection_is_a_failed_read()
    {
        _handler.Throws(new HttpRequestException("no route to host"));

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.Unavailable, result.Failure);
    }

    [Fact]
    public async Task A_timeout_is_a_failed_read()
    {
        _handler.Hangs();

        var result = await CreateReader(TimeSpan.FromMilliseconds(50)).ReadAsync(Image, "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.Unavailable, result.Failure);
    }

    [Fact]
    public async Task Cancelling_throws_rather_than_reporting_a_failure()
    {
        _handler.Hangs();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateReader().ReadAsync(Image, "image/jpeg", Key, cancellation.Token));
    }

    [Fact]
    public async Task A_refusal_is_a_failed_read_even_with_text_in_it()
    {
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(OneItem, stopReason: "refusal"));

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.Declined, result.Failure);
    }

    [Fact]
    public async Task A_reply_cut_off_at_the_token_limit_is_a_failed_read()
    {
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(OneItem, stopReason: "max_tokens"));

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.BadReply, result.Failure);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{ \"lines\": [ { \"index\": 1, \"raw\": \"CUT OFF")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{ \"lines\": null, \"subtotal\": null }")]
    [InlineData("{ \"lines\": [], \"subtotal\": null }")]
    [InlineData("{ \"lines\": [ { \"index\": 1 } ], \"subtotal\": null }")]
    [InlineData("{ \"lines\": [ { \"index\": \"one\", \"raw\": \"X\", \"is_food\": true } ], \"subtotal\": null }")]
    [InlineData("{ \"lines\": [ { \"index\": 1, \"raw\": \"X\", \"is_food\": true, \"price\": \"3.27\" } ], \"subtotal\": null }")]
    public async Task A_malformed_reply_is_a_failed_read(string text)
    {
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(text));

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Null(result.Reading);
        Assert.Equal(AiReceiptReadFailure.BadReply, result.Failure);
    }

    [Theory]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("""{ "content": "not a list" }""")]
    [InlineData("""{ "stop_reason": 7, "content": [] }""")]
    [InlineData("""{ "content": [ { "type": "text", "text": 7 } ] }""")]
    [InlineData("null")]
    public async Task An_unexpected_response_envelope_is_a_failed_read(string body)
    {
        _handler.Returns(HttpStatusCode.OK, body);

        var result = await CreateReader().ReadAsync(Image, "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.BadReply, result.Failure);
    }

    [Fact]
    public async Task An_image_over_the_documented_size_is_never_sent()
    {
        var result = await CreateReader().ReadAsync(new byte[7_500_001], "image/jpeg", Key);

        Assert.Equal(AiReceiptReadFailure.ImageNotSendable, result.Failure);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task An_image_at_the_documented_size_is_sent_and_is_10_MB_once_encoded()
    {
        var image = new byte[7_500_000];
        _handler.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(OneItem));

        var result = await CreateReader().ReadAsync(image, "image/jpeg", Key);

        Assert.Null(result.Failure);
        var sent = JsonNode.Parse(_handler.Requests.Single().Body)!["messages"]![0]!["content"]![0]!["source"]!["data"]!;
        Assert.Equal(10_000_000, sent.GetValue<string>().Length);
    }

    [Theory]
    [InlineData("image/heic")]
    [InlineData("application/pdf")]
    [InlineData("")]
    public async Task A_format_the_model_does_not_take_is_never_sent(string contentType)
    {
        var result = await CreateReader().ReadAsync(Image, contentType, Key);

        Assert.Equal(AiReceiptReadFailure.ImageNotSendable, result.Failure);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    [InlineData("image/gif")]
    public void The_documented_formats_are_accepted(string contentType)
        => Assert.True(AnthropicReceiptReader.ImageLimits.AcceptsFormat(contentType));

    [Fact]
    public async Task The_log_never_carries_the_key_the_image_or_the_reply()
    {
        const string secretReply = "{ \"lines\": [ { \"index\": 1, \"raw\": \"CARD 4417 SECRET-REPLY\", \"is_food\": false, \"name\": null, \"weight\": null, \"price\": null } ], \"subtotal\": null }";
        var replies = new[]
        {
            (HttpStatusCode.OK, RecipeReplies.Anthropic(secretReply)),
            (HttpStatusCode.OK, RecipeReplies.Anthropic("SECRET-REPLY is not JSON")),
            (HttpStatusCode.OK, RecipeReplies.Anthropic(secretReply, stopReason: "refusal")),
            (HttpStatusCode.OK, RecipeReplies.Anthropic(secretReply, stopReason: "max_tokens")),
            (HttpStatusCode.BadRequest, """{ "error": { "message": "SECRET-REPLY" } }"""),
            (HttpStatusCode.InternalServerError, "SECRET-REPLY")
        };
        var image = System.Text.Encoding.ASCII.GetBytes("SECRET-IMAGE-BYTES");
        var logger = new CapturingLogger<AnthropicReceiptReader>();

        foreach (var (status, body) in replies)
        {
            var handler = new FakeHttpMessageHandler().Returns(status, body);
            await new AnthropicReceiptReader(handler.CreateClient(), logger).ReadAsync(image, "image/png", Key);
        }

        var throwing = new FakeHttpMessageHandler().Throws(new HttpRequestException("SECRET-REPLY"));
        await new AnthropicReceiptReader(throwing.CreateClient(), logger).ReadAsync(image, "image/png", Key);

        Assert.NotEmpty(logger.Entries);
        var encodedImage = Convert.ToBase64String(image);
        foreach (var entry in logger.Entries)
        {
            Assert.Null(entry.Exception);
            Assert.DoesNotContain(Key, entry.Message);
            Assert.DoesNotContain("SECRET", entry.Message);
            Assert.DoesNotContain(encodedImage, entry.Message);
        }
    }
}
