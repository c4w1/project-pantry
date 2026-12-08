using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// AI-01 end to end inside Core: real config loader, prompt builder, parser and provider clients, with
/// fake settings, a fake key store and a fake HTTP handler. No real API calls.
/// </summary>
public sealed class RecipeGenerationServiceTests
{
    private sealed class Harness
    {
        public FakeSettings Settings { get; } = new();
        public FakeKeyStorage Keys { get; } = new();
        public FakeHttpMessageHandler Http { get; } = new();

        public Harness(string? provider = AiProviderNames.Anthropic, string? key = RecipeReplies.AnthropicKey)
        {
            if (provider is not null)
                Settings.Values[AiProviderNames.SettingKey] = provider;
            if (provider is not null && key is not null)
                Keys.Keys[provider] = key;
        }

        public RecipeGenerationService Service()
        {
            var http = Http.CreateClient();
            return new RecipeGenerationService(
                new AiProviderConfigLoader(Settings, Keys, NullLogger<AiProviderConfigLoader>.Instance),
                new RecipePromptBuilder(TimeProvider.System),
                new RecipeResponseParser(),
                [
                    new AnthropicRecipeClient(http, NullLogger<AnthropicRecipeClient>.Instance),
                    new OpenAiRecipeClient(http, NullLogger<OpenAiRecipeClient>.Instance),
                    new GeminiRecipeClient(http, NullLogger<GeminiRecipeClient>.Instance),
                    new LmStudioRecipeClient(http, NullLogger<LmStudioRecipeClient>.Instance)
                ],
                NullLogger<RecipeGenerationService>.Instance);
        }
    }

    [Fact]
    public async Task Valid_reply_returns_recipes()
    {
        var harness = new Harness();
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal("Spinach Omelette", Assert.Single(result.Recipes).Title);
        Assert.Single(harness.Http.Requests);
    }

    [Theory]
    [InlineData(AiProviderNames.OpenAi, RecipeReplies.OpenAiKey, "api.openai.com")]
    [InlineData(AiProviderNames.Gemini, RecipeReplies.GeminiKey, "generativelanguage.googleapis.com")]
    [InlineData(AiProviderNames.LmStudio, "lm-studio-test-token", "localhost")]
    public async Task Uses_the_provider_chosen_in_settings(string provider, string key, string host)
    {
        var harness = new Harness(provider, key);
        harness.Http.Returns(HttpStatusCode.OK, provider is AiProviderNames.OpenAi or AiProviderNames.LmStudio
            ? RecipeReplies.OpenAi(RecipeReplies.ValidJson)
            : RecipeReplies.Gemini(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal(host, Assert.Single(harness.Http.Requests).Uri.Host);
    }

    [Fact]
    public async Task Gemini_generation_uses_the_configured_proxy_endpoint()
    {
        var harness = new Harness(AiProviderNames.Gemini, RecipeReplies.GeminiKey);
        harness.Settings.Values[AiEndpointSettings.SettingKey(AiProviderNames.Gemini)] = "https://proxy.example/gemini";
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Gemini(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal("proxy.example", Assert.Single(harness.Http.Requests).Uri.Host);
    }

    private static string RequestedModel(FakeHttpMessageHandler http) =>
        JsonNode.Parse(Assert.Single(http.Requests).Body)!["model"]!.GetValue<string>();

    [Fact]
    public async Task No_saved_model_uses_the_lowest_cost_one()
    {
        var harness = new Harness();
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal("claude-haiku-5-5", RequestedModel(harness.Http));
    }

    [Fact]
    public async Task Uses_the_model_saved_in_settings()
    {
        var harness = new Harness();
        harness.Settings.Values[AiModelCatalog.SettingKey(AiProviderNames.Anthropic)] = "claude-opus-5-5";
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal("claude-opus-5-5", RequestedModel(harness.Http));
    }

    [Fact]
    public async Task A_saved_model_no_longer_offered_falls_back_to_the_default()
    {
        var harness = new Harness();
        harness.Settings.Values[AiModelCatalog.SettingKey(AiProviderNames.Anthropic)] = "claude-opus-4-1";
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal("claude-haiku-5-5", RequestedModel(harness.Http));
    }

    [Fact]
    public async Task Only_the_selected_providers_model_setting_counts()
    {
        var harness = new Harness(AiProviderNames.OpenAi, RecipeReplies.OpenAiKey);
        harness.Settings.Values[AiModelCatalog.SettingKey(AiProviderNames.Anthropic)] = "claude-opus-5-5";
        harness.Settings.Values[AiModelCatalog.SettingKey(AiProviderNames.OpenAi)] = "gpt-6.1-terra";
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.OpenAi(RecipeReplies.ValidJson));

        await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal("gpt-6.1-terra", RequestedModel(harness.Http));
    }

    [Fact]
    public async Task No_saved_key_is_missing_api_key_and_sends_nothing()
    {
        var harness = new Harness(key: null);

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
        Assert.Contains("Settings", result.Message);
        Assert.Empty(result.Recipes);
        Assert.Empty(harness.Http.Requests);
    }

    [Fact]
    public async Task No_saved_provider_defaults_to_anthropic()
    {
        var harness = new Harness(provider: null);
        harness.Keys.Keys[AiProviderNames.Anthropic] = RecipeReplies.AnthropicKey;
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal("api.anthropic.com", Assert.Single(harness.Http.Requests).Uri.Host);
    }

    [Fact]
    public async Task Unknown_provider_is_missing_api_key()
    {
        var harness = new Harness(provider: "Mistral", key: "whatever-0123456789");

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
        Assert.Empty(harness.Http.Requests);
    }

    [Fact]
    public async Task Badly_formatted_saved_key_is_invalid_and_sends_nothing()
    {
        var harness = new Harness(key: "sk-wrong-prefix-0123");

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.InvalidApiKey, result.Failure);
        Assert.DoesNotContain("sk-wrong-prefix-0123", result.Message);
        Assert.Empty(harness.Http.Requests);
    }

    [Fact]
    public async Task Settings_read_failure_is_a_typed_failure_not_an_exception()
    {
        var harness = new Harness();
        harness.Settings.Throw = true;

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
    }

    [Fact]
    public async Task Empty_pantry_is_no_usable_pantry_data_and_sends_nothing()
    {
        var harness = new Harness();
        var request = RecipeReplies.Request() with
        {
            Pantry = [new PantrySnapshotItem("Rice", 0m, ProjectPantry.Core.Models.MeasurementUnit.Cup)]
        };

        var result = await harness.Service().GenerateAsync(request);

        Assert.Equal(RecipeGenerationFailure.NoUsablePantryData, result.Failure);
        Assert.Empty(harness.Http.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, RecipeGenerationFailure.InvalidApiKey)]
    [InlineData(HttpStatusCode.Forbidden, RecipeGenerationFailure.InvalidApiKey)]
    [InlineData(HttpStatusCode.TooManyRequests, RecipeGenerationFailure.RateLimited)]
    [InlineData(HttpStatusCode.BadGateway, RecipeGenerationFailure.Network)]
    public async Task Http_failures_are_returned_without_retrying(HttpStatusCode status, RecipeGenerationFailure expected)
    {
        var harness = new Harness();
        harness.Http.Returns(status, "{}");

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(expected, result.Failure);
        Assert.Single(harness.Http.Requests);
    }

    [Fact]
    public async Task Network_error_is_returned_as_network()
    {
        var harness = new Harness();
        harness.Http.Throws(new HttpRequestException("offline"));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
    }

    [Fact]
    public async Task Empty_reply_is_empty_response()
    {
        var harness = new Harness();
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(""));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.EmptyResponse, result.Failure);
    }

    [Fact]
    public async Task Malformed_reply_twice_is_malformed_response_after_exactly_two_requests()
    {
        var harness = new Harness();
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.Garbage));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.Equal(RecipeGenerationFailure.MalformedResponse, result.Failure);
        Assert.Equal(RecipeGenerationService.MaxAttempts, harness.Http.Requests.Count);
    }

    [Fact]
    public async Task Malformed_then_valid_reply_succeeds_on_the_retry()
    {
        var harness = new Harness();
        harness.Http
            .Returns(HttpStatusCode.OK, RecipeReplies.Anthropic("""{ "recipes": [ { "title": "Half a recipe" } ] }"""))
            .Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));

        var result = await harness.Service().GenerateAsync(RecipeReplies.Request());

        Assert.True(result.Success);
        Assert.Equal(2, harness.Http.Requests.Count);
    }

    [Fact]
    public async Task Excluded_ingredient_is_retried_and_never_returned()
    {
        var harness = new Harness();
        var unsafeJson = RecipeReplies.ValidJson.Replace("Feta Cheese", "Peanuts", StringComparison.Ordinal);
        harness.Http
            .Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(unsafeJson))
            .Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));
        var request = RecipeReplies.Request() with
        {
            Options = RecipeReplies.Request().Options with { ExcludedIngredients = ["peanut"] }
        };

        var result = await harness.Service().GenerateAsync(request);

        Assert.True(result.Success);
        Assert.Equal(2, harness.Http.Requests.Count);
        Assert.DoesNotContain(Assert.Single(result.Recipes).Ingredients,
            ingredient => ingredient.Name.Contains("peanut", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("EXPLICIT INGREDIENT EXCLUSIONS", harness.Http.Requests[0].Body);
    }

    [Fact]
    public async Task Recipes_with_only_excluded_ingredients_fail_after_the_retry()
    {
        var harness = new Harness();
        var unsafeJson = RecipeReplies.ValidJson.Replace("Feta Cheese", "Peanuts", StringComparison.Ordinal);
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(unsafeJson));
        var request = RecipeReplies.Request() with
        {
            Options = RecipeReplies.Request().Options with { ExcludedIngredients = ["peanut"] }
        };

        var result = await harness.Service().GenerateAsync(request);

        Assert.Equal(RecipeGenerationFailure.ExcludedIngredientDetected, result.Failure);
        Assert.Empty(result.Recipes);
        Assert.Equal(RecipeGenerationService.MaxAttempts, harness.Http.Requests.Count);
        Assert.Contains("cannot guarantee allergen safety", result.Message);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        var harness = new Harness();
        harness.Http.Hangs();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.Service().GenerateAsync(RecipeReplies.Request(), cts.Token));
    }

    [Fact]
    public async Task Out_of_range_options_are_repaired_before_prompting()
    {
        var harness = new Harness();
        harness.Http.Returns(HttpStatusCode.OK, RecipeReplies.Anthropic(RecipeReplies.ValidJson));
        var request = RecipeReplies.Request() with
        {
            Options = new RecipeGenerationOptions(Servings: -1, MaxTotalTimeMinutes: 0, RecipeCount: 50)
        };

        var result = await harness.Service().GenerateAsync(request);

        Assert.True(result.Success);
        var body = Assert.Single(harness.Http.Requests).Body;
        Assert.Contains($"Number of recipes: {RecipeContractValidation.MaxRecipeCount}", body);
        Assert.Contains("Servings per recipe: your choice", body);
        Assert.Contains("Maximum total time: no limit", body);
    }

    private sealed class FakeSettings : IUserSettingsRepository
    {
        public Dictionary<string, string> Values { get; } = [];
        public bool Throw { get; set; }

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => Throw
                ? Task.FromException<string?>(new InvalidOperationException("database locked"))
                : Task.FromResult(Values.GetValueOrDefault(key));

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(Values);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromResult(Values.Remove(key));
    }

    private sealed class FakeKeyStorage : IApiKeyStorageService
    {
        public Dictionary<string, string> Keys { get; } = [];

        public Task<string?> GetApiKeyAsync(string provider, CancellationToken cancellationToken = default)
            => Task.FromResult(Keys.GetValueOrDefault(provider));
        public Task SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
        {
            Keys[provider] = apiKey;
            return Task.CompletedTask;
        }
        public Task DeleteApiKeyAsync(string provider, CancellationToken cancellationToken = default)
            => Task.FromResult(Keys.Remove(provider));
    }
}
