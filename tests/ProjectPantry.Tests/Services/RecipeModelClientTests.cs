using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>AI-03 / AI-07 / AI-09: request shape and error mapping per provider, against a fake handler.</summary>
public sealed class RecipeModelClientTests
{
    private static readonly RecipePrompt Prompt = new("system text", "user text", RecipePromptBuilder.RecipeJsonSchema);

    public static TheoryData<string> Providers =>
        [AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini];

    private static IRecipeModelClient Client(string provider, FakeHttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var http = handler.CreateClient(timeout);
        return provider switch
        {
            AiProviderNames.Anthropic => new AnthropicRecipeClient(http, NullLogger<AnthropicRecipeClient>.Instance),
            AiProviderNames.OpenAi => new OpenAiRecipeClient(http, NullLogger<OpenAiRecipeClient>.Instance),
            AiProviderNames.Gemini => new GeminiRecipeClient(http, NullLogger<GeminiRecipeClient>.Instance),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
    }

    private static string KeyFor(string provider) => provider switch
    {
        AiProviderNames.Anthropic => RecipeReplies.AnthropicKey,
        AiProviderNames.OpenAi => RecipeReplies.OpenAiKey,
        _ => RecipeReplies.GeminiKey
    };

    private static string Envelope(string provider, string text) => provider switch
    {
        AiProviderNames.Anthropic => RecipeReplies.Anthropic(text),
        AiProviderNames.OpenAi => RecipeReplies.OpenAi(text),
        _ => RecipeReplies.Gemini(text)
    };

    [Fact]
    public async Task Anthropic_request_uses_messages_api_with_structured_output_and_key_header()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.Anthropic, handler).CompleteAsync(Prompt, RecipeReplies.AnthropicKey);

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal(AnthropicRecipeClient.Endpoint, sent.Uri.ToString());
        Assert.Equal(RecipeReplies.AnthropicKey, sent.Headers["x-api-key"]);
        Assert.Equal(AnthropicRecipeClient.ApiVersion, sent.Headers["anthropic-version"]);
        Assert.Equal(AnthropicRecipeClient.FallbackBeta, sent.Headers["anthropic-beta"]);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal(AnthropicRecipeClient.Model, body["model"]!.GetValue<string>());
        Assert.Equal("system text", body["system"]!.GetValue<string>());
        Assert.Equal("user text", body["messages"]![0]!["content"]!.GetValue<string>());
        Assert.Equal("json_schema", body["output_config"]!["format"]!["type"]!.GetValue<string>());
        Assert.NotNull(body["output_config"]!["format"]!["schema"]!["properties"]!["recipes"]);
        Assert.Equal("default", body["fallbacks"]!.GetValue<string>());
        Assert.Null(body["temperature"]);
    }

    [Fact]
    public async Task OpenAi_request_uses_strict_json_schema_and_bearer_auth()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.OpenAi, handler).CompleteAsync(Prompt, RecipeReplies.OpenAiKey);

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(OpenAiRecipeClient.Endpoint, sent.Uri.ToString());
        Assert.Equal($"Bearer {RecipeReplies.OpenAiKey}", sent.Headers["Authorization"]);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("user text", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Equal("json_schema", body["response_format"]!["type"]!.GetValue<string>());
        Assert.True(body["response_format"]!["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.NotNull(body["response_format"]!["json_schema"]!["schema"]!["properties"]!["recipes"]);
    }

    [Fact]
    public async Task Gemini_request_uses_json_mode_and_key_header_not_query_string()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Gemini(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.Gemini, handler).CompleteAsync(Prompt, RecipeReplies.GeminiKey);

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(GeminiRecipeClient.Endpoint, sent.Uri.ToString());
        Assert.Equal(RecipeReplies.GeminiKey, sent.Headers["x-goog-api-key"]);
        Assert.DoesNotContain("key=", sent.Uri.Query);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("system text", body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("user text", body["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("application/json", body["generationConfig"]!["responseMimeType"]!.GetValue<string>());
        Assert.NotNull(body["generationConfig"]!["responseJsonSchema"]!["properties"]!["recipes"]);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Api_key_is_never_in_the_url_or_body(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, Envelope(provider, RecipeReplies.ValidJson));

        await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider));

        var sent = Assert.Single(handler.Requests);
        Assert.DoesNotContain(KeyFor(provider), sent.Uri.ToString());
        Assert.DoesNotContain(KeyFor(provider), sent.Body);
    }

    public static TheoryData<string, HttpStatusCode, RecipeGenerationFailure> StatusCases()
    {
        var data = new TheoryData<string, HttpStatusCode, RecipeGenerationFailure>();
        foreach (var provider in new[] { AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini })
        {
            data.Add(provider, HttpStatusCode.Unauthorized, RecipeGenerationFailure.InvalidApiKey);
            data.Add(provider, HttpStatusCode.Forbidden, RecipeGenerationFailure.InvalidApiKey);
            data.Add(provider, HttpStatusCode.TooManyRequests, RecipeGenerationFailure.RateLimited);
            data.Add(provider, HttpStatusCode.InternalServerError, RecipeGenerationFailure.Network);
            data.Add(provider, HttpStatusCode.ServiceUnavailable, RecipeGenerationFailure.Network);
            data.Add(provider, HttpStatusCode.NotFound, RecipeGenerationFailure.Network);
            data.Add(provider, HttpStatusCode.BadRequest, RecipeGenerationFailure.Network);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(StatusCases))]
    public async Task Http_status_codes_map_to_typed_failures(string provider, HttpStatusCode status, RecipeGenerationFailure expected)
    {
        var handler = new FakeHttpMessageHandler().Returns(status, """{"error":{"message":"nope"}}""");

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider));

        Assert.Null(result.Text);
        Assert.Equal(expected, result.Failure);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.DoesNotContain(KeyFor(provider), result.Message);
    }

    [Fact]
    public async Task Gemini_400_for_a_bad_key_is_an_invalid_key()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.BadRequest,
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""");

        var result = await Client(AiProviderNames.Gemini, handler).CompleteAsync(Prompt, RecipeReplies.GeminiKey);

        Assert.Equal(RecipeGenerationFailure.InvalidApiKey, result.Failure);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Network_errors_map_to_network(string provider)
    {
        var handler = new FakeHttpMessageHandler().Throws(new HttpRequestException("No such host is known."));

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider));

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Timeouts_map_to_network(string provider)
    {
        var handler = new FakeHttpMessageHandler().Hangs();

        var result = await Client(provider, handler, TimeSpan.FromMilliseconds(50)).CompleteAsync(Prompt, KeyFor(provider));

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
        Assert.Contains("too long", result.Message);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Caller_cancellation_throws_instead_of_failing(string provider)
    {
        var handler = new FakeHttpMessageHandler().Hangs();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), cts.Token));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Empty_body_or_empty_text_is_an_empty_response(string provider)
    {
        var emptyBody = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, "");
        var emptyText = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, Envelope(provider, "   "));
        var noContent = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, "{}");

        foreach (var handler in new[] { emptyBody, emptyText, noContent })
        {
            var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider));
            Assert.Equal(RecipeGenerationFailure.EmptyResponse, result.Failure);
        }
    }

    [Fact]
    public async Task Refusals_are_reported_as_declined_empty_responses()
    {
        var anthropic = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic("", stopReason: "refusal"));
        var openAi = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(null, refusal: "I can't help with that."));
        var gemini = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Gemini("", finishReason: "SAFETY"));

        foreach (var (provider, handler) in new[] { (AiProviderNames.Anthropic, anthropic), (AiProviderNames.OpenAi, openAi), (AiProviderNames.Gemini, gemini) })
        {
            var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider));
            Assert.Equal(RecipeGenerationFailure.EmptyResponse, result.Failure);
            Assert.Contains("declined", result.Message);
        }
    }

    [Fact]
    public async Task Anthropic_skips_thinking_blocks_and_joins_text_blocks()
    {
        var envelope = new JsonObject
        {
            ["stop_reason"] = "end_turn",
            ["content"] = new JsonArray(
                new JsonObject { ["type"] = "thinking", ["thinking"] = "ignored" },
                new JsonObject { ["type"] = "text", ["text"] = "{\"recipes\":" },
                new JsonObject { ["type"] = "text", ["text"] = "[]}" })
        }.ToJsonString();
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, envelope);

        var result = await Client(AiProviderNames.Anthropic, handler).CompleteAsync(Prompt, RecipeReplies.AnthropicKey);

        Assert.Equal("{\"recipes\":[]}", result.Text);
    }
}
