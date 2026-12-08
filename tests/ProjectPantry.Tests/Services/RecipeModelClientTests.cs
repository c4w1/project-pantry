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
        [AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini, AiProviderNames.LmStudio];

    private static IRecipeModelClient Client(string provider, FakeHttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var http = handler.CreateClient(timeout);
        return provider switch
        {
            AiProviderNames.Anthropic => new AnthropicRecipeClient(http, NullLogger<AnthropicRecipeClient>.Instance),
            AiProviderNames.OpenAi => new OpenAiRecipeClient(http, NullLogger<OpenAiRecipeClient>.Instance),
            AiProviderNames.Gemini => new GeminiRecipeClient(http, NullLogger<GeminiRecipeClient>.Instance),
            AiProviderNames.LmStudio => new LmStudioRecipeClient(http, NullLogger<LmStudioRecipeClient>.Instance),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
    }

    private static AiModelOption DefaultModel(string provider) => AiModelCatalog.ForProvider(provider)[0];

    private static AiModelOption AnthropicModel(string id) =>
        AiModelCatalog.ForProvider(AiProviderNames.Anthropic).Single(model => model.Id == id);

    private static string KeyFor(string provider) => provider switch
    {
        AiProviderNames.Anthropic => RecipeReplies.AnthropicKey,
        AiProviderNames.OpenAi => RecipeReplies.OpenAiKey,
        AiProviderNames.Gemini => RecipeReplies.GeminiKey,
        _ => "lm-studio-test-token"
    };

    private static string Envelope(string provider, string text) => provider switch
    {
        AiProviderNames.Anthropic => RecipeReplies.Anthropic(text),
        AiProviderNames.OpenAi => RecipeReplies.OpenAi(text),
        AiProviderNames.LmStudio => RecipeReplies.OpenAi(text),
        _ => RecipeReplies.Gemini(text)
    };

    [Fact]
    public async Task Anthropic_request_uses_messages_api_with_structured_output_and_key_header()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.Anthropic, handler).CompleteAsync(Prompt, RecipeReplies.AnthropicKey, DefaultModel(AiProviderNames.Anthropic));

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal(AnthropicRecipeClient.Endpoint, sent.Uri.ToString());
        Assert.Equal(RecipeReplies.AnthropicKey, sent.Headers["x-api-key"]);
        Assert.Equal(AnthropicRecipeClient.ApiVersion, sent.Headers["anthropic-version"]);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("claude-haiku-5-5", body["model"]!.GetValue<string>());
        Assert.Equal("system text", body["system"]!.GetValue<string>());
        Assert.Equal("user text", body["messages"]![0]!["content"]!.GetValue<string>());
        Assert.Equal("json_schema", body["output_config"]!["format"]!["type"]!.GetValue<string>());
        Assert.NotNull(body["output_config"]!["format"]!["schema"]!["properties"]!["recipes"]);
        Assert.Equal("low", body["output_config"]!["effort"]!.GetValue<string>());
        Assert.Null(body["temperature"]);
        Assert.Null(body["top_p"]);
        Assert.Null(body["top_k"]);
    }

    [Fact]
    public async Task Haiku_request_leaves_out_fallbacks_because_it_has_no_server_side_fallback()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        await Client(AiProviderNames.Anthropic, handler)
            .CompleteAsync(Prompt, RecipeReplies.AnthropicKey, AnthropicModel("claude-haiku-5-5"));

        var sent = Assert.Single(handler.Requests);
        Assert.Null(JsonNode.Parse(sent.Body)!["fallbacks"]);
        Assert.False(sent.Headers.ContainsKey("anthropic-beta"));
    }

    [Theory]
    [InlineData("claude-sonnet-5-5")]
    [InlineData("claude-opus-5-5")]
    public async Task Sonnet_and_Opus_requests_ask_for_the_server_side_fallback(string modelId)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        await Client(AiProviderNames.Anthropic, handler)
            .CompleteAsync(Prompt, RecipeReplies.AnthropicKey, AnthropicModel(modelId));

        var sent = Assert.Single(handler.Requests);
        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal(modelId, body["model"]!.GetValue<string>());
        Assert.Equal("default", body["fallbacks"]!.GetValue<string>());
        Assert.Equal(AnthropicRecipeClient.FallbackBeta, sent.Headers["anthropic-beta"]);
    }

    [Theory]
    [InlineData(AiProviderNames.Anthropic)]
    [InlineData(AiProviderNames.OpenAi)]
    public async Task A_model_without_an_effort_setting_sends_no_effort(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, Envelope(provider, RecipeReplies.ValidJson));

        await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), new AiModelOption("some-model", "Some model"));

        var sent = Assert.Single(handler.Requests);
        Assert.Equal("some-model", JsonNode.Parse(sent.Body)!["model"]!.GetValue<string>());
        Assert.DoesNotContain("effort", sent.Body);
    }

    public static TheoryData<string, string> EveryOfferedModel()
    {
        var data = new TheoryData<string, string>();
        foreach (var provider in AiModelCatalog.Providers)
        {
            foreach (var model in AiModelCatalog.ForProvider(provider))
                data.Add(provider, model.Id);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryOfferedModel))]
    public async Task Every_offered_model_is_the_one_requested(string provider, string modelId)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, Envelope(provider, RecipeReplies.ValidJson));
        var model = AiModelCatalog.ForProvider(provider).Single(option => option.Id == modelId);

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), model);

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        var requested = provider == AiProviderNames.Gemini
            ? sent.Uri.AbsolutePath
            : JsonNode.Parse(sent.Body)!["model"]!.GetValue<string>();
        Assert.Contains(modelId, requested);
    }

    [Fact]
    public async Task OpenAi_request_uses_strict_json_schema_and_bearer_auth()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.OpenAi, handler).CompleteAsync(Prompt, RecipeReplies.OpenAiKey, DefaultModel(AiProviderNames.OpenAi));

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(OpenAiRecipeClient.Endpoint, sent.Uri.ToString());
        Assert.Equal($"Bearer {RecipeReplies.OpenAiKey}", sent.Headers["Authorization"]);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("gpt-6-luna", body["model"]!.GetValue<string>());
        Assert.Equal("low", body["reasoning_effort"]!.GetValue<string>());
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

        var result = await Client(AiProviderNames.Gemini, handler).CompleteAsync(Prompt, RecipeReplies.GeminiKey, DefaultModel(AiProviderNames.Gemini));

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
            sent.Uri.ToString());
        Assert.Equal(RecipeReplies.GeminiKey, sent.Headers["x-goog-api-key"]);
        Assert.DoesNotContain("key=", sent.Uri.Query);

        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("system text", body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("user text", body["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("application/json", body["generationConfig"]!["responseMimeType"]!.GetValue<string>());
        Assert.NotNull(body["generationConfig"]!["responseJsonSchema"]!["properties"]!["recipes"]);
        Assert.DoesNotContain("effort", sent.Body);
        Assert.Null(body["generationConfig"]!["thinkingConfig"]);
    }

    [Fact]
    public async Task LmStudio_uses_openai_chat_completions_and_json_schema_without_requiring_a_key()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(RecipeReplies.ValidJson));

        var result = await Client(AiProviderNames.LmStudio, handler).CompleteAsync(
            Prompt, string.Empty, new AiModelOption("gemma-local", "gemma-local"), baseUrl: "http://localhost:1234/v1");

        Assert.Equal(RecipeReplies.ValidJson, result.Text);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal("http://localhost:1234/v1/chat/completions", sent.Uri.ToString());
        Assert.False(sent.Headers.ContainsKey("Authorization"));
        var body = JsonNode.Parse(sent.Body)!;
        Assert.Equal("gemma-local", body["model"]!.GetValue<string>());
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("json_schema", body["response_format"]!["type"]!.GetValue<string>());
        Assert.True(body["response_format"]!["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.NotNull(body["response_format"]!["json_schema"]!["schema"]!["properties"]!["recipes"]);
    }

    [Fact]
    public async Task LmStudio_includes_a_bearer_token_only_when_configured()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(RecipeReplies.ValidJson));

        await Client(AiProviderNames.LmStudio, handler).CompleteAsync(
            Prompt, "optional-local-token", DefaultModel(AiProviderNames.LmStudio));

        Assert.Equal("Bearer optional-local-token", Assert.Single(handler.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task LmStudio_explains_when_a_model_or_json_schema_format_is_rejected()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.BadRequest, "unsupported response format");

        var result = await Client(AiProviderNames.LmStudio, handler).CompleteAsync(
            Prompt, string.Empty, DefaultModel(AiProviderNames.LmStudio));

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
        Assert.Contains("model supports JSON Schema structured output", result.Message);
        Assert.DoesNotContain("unsupported response format", result.Message);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Api_key_is_never_in_the_url_or_body(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, Envelope(provider, RecipeReplies.ValidJson));

        await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));

        var sent = Assert.Single(handler.Requests);
        Assert.DoesNotContain(KeyFor(provider), sent.Uri.ToString());
        Assert.DoesNotContain(KeyFor(provider), sent.Body);
    }

    public static TheoryData<string, HttpStatusCode, RecipeGenerationFailure> StatusCases()
    {
        var data = new TheoryData<string, HttpStatusCode, RecipeGenerationFailure>();
        foreach (var provider in new[] { AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini, AiProviderNames.LmStudio })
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

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));

        Assert.Null(result.Text);
        Assert.Equal(expected, result.Failure);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.DoesNotContain(KeyFor(provider), result.Message);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_rejected_model_points_the_user_at_the_model_setting(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.NotFound, """{"error":{"message":"no such model"}}""");

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
        Assert.Contains("another model in Settings", result.Message);
        Assert.DoesNotContain("no such model", result.Message);
    }

    [Fact]
    public async Task Gemini_400_for_a_bad_key_is_an_invalid_key()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.BadRequest,
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""");

        var result = await Client(AiProviderNames.Gemini, handler).CompleteAsync(Prompt, RecipeReplies.GeminiKey, DefaultModel(AiProviderNames.Gemini));

        Assert.Equal(RecipeGenerationFailure.InvalidApiKey, result.Failure);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Network_errors_map_to_network(string provider)
    {
        var handler = new FakeHttpMessageHandler().Throws(new HttpRequestException("No such host is known."));

        var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Timeouts_map_to_network(string provider)
    {
        var handler = new FakeHttpMessageHandler().Hangs();

        var result = await Client(provider, handler, TimeSpan.FromMilliseconds(50)).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));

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
            () => Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider), cts.Token));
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
            var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));
            Assert.Equal(RecipeGenerationFailure.EmptyResponse, result.Failure);
        }
    }

    [Fact]
    public async Task Refusals_are_reported_as_declined_empty_responses()
    {
        var anthropic = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Anthropic("", stopReason: "refusal"));
        var openAi = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(null, refusal: "I can't help with that."));
        var gemini = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.Gemini("", finishReason: "SAFETY"));
        var lmStudio = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(null, refusal: "I can't help with that."));

        foreach (var (provider, handler) in new[] { (AiProviderNames.Anthropic, anthropic), (AiProviderNames.OpenAi, openAi), (AiProviderNames.Gemini, gemini), (AiProviderNames.LmStudio, lmStudio) })
        {
            var result = await Client(provider, handler).CompleteAsync(Prompt, KeyFor(provider), DefaultModel(provider));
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

        var result = await Client(AiProviderNames.Anthropic, handler).CompleteAsync(Prompt, RecipeReplies.AnthropicKey, DefaultModel(AiProviderNames.Anthropic));

        Assert.Equal("{\"recipes\":[]}", result.Text);
    }
}
