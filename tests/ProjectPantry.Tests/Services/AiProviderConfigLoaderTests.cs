using ProjectPantry.Core.Models.Recipes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class AiProviderConfigLoaderTests
{
    private const string AnthropicKey = RecipeReplies.AnthropicKey;

    private readonly FakeUserSettings _settings = new();
    private readonly FakeApiKeys _keys = new();

    private AiProviderConfigLoader Loader(CapturingLogger<AiProviderConfigLoader>? logger = null)
        => new(_settings, _keys, (Microsoft.Extensions.Logging.ILogger<AiProviderConfigLoader>?)logger ?? NullLogger<AiProviderConfigLoader>.Instance);

    [Fact]
    public async Task A_named_provider_is_loaded_whichever_one_is_chosen_in_Settings()
    {
        _settings.Values[AiProviderNames.SettingKey] = AiProviderNames.OpenAi;
        _keys.Keys[AiProviderNames.Anthropic] = $"  {AnthropicKey}  ";

        var result = await Loader().LoadAsync(AiProviderNames.Anthropic);

        Assert.Equal(AiProviderNames.Anthropic, result.Config!.Provider);
        Assert.Equal(AnthropicKey, result.Config.ApiKey);
    }

    [Fact]
    public async Task With_no_provider_named_it_still_loads_the_one_chosen_in_Settings()
    {
        _settings.Values[AiProviderNames.SettingKey] = AiProviderNames.OpenAi;
        _keys.Keys[AiProviderNames.Anthropic] = AnthropicKey;

        var result = await Loader().LoadAsync();

        Assert.Null(result.Config);
        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
        Assert.Contains(AiProviderNames.OpenAi, result.Message);
    }

    [Fact]
    public async Task A_named_provider_with_no_key_is_reported_as_missing()
    {
        var result = await Loader().LoadAsync(AiProviderNames.Anthropic);

        Assert.Null(result.Config);
        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
    }

    [Fact]
    public async Task Gemini_uses_its_default_endpoint_or_the_saved_proxy_endpoint()
    {
        _keys.Keys[AiProviderNames.Gemini] = RecipeReplies.GeminiKey;

        var defaultResult = await Loader().LoadAsync(AiProviderNames.Gemini);
        Assert.Equal("https://generativelanguage.googleapis.com", defaultResult.Config!.BaseUrl);

        _settings.Values[AiEndpointSettings.SettingKey(AiProviderNames.Gemini)] = "https://proxy.example/gemini/";
        var proxyResult = await Loader().LoadAsync(AiProviderNames.Gemini);
        Assert.Equal("https://proxy.example/gemini", proxyResult.Config!.BaseUrl);
    }

    [Fact]
    public async Task LmStudio_needs_no_key_and_uses_its_default_local_endpoint()
    {
        var result = await Loader().LoadAsync(AiProviderNames.LmStudio);

        Assert.NotNull(result.Config);
        Assert.Equal(string.Empty, result.Config.ApiKey);
        Assert.Equal("http://localhost:1234/v1", result.Config.BaseUrl);
    }

    [Fact]
    public async Task An_invalid_saved_endpoint_prevents_provider_calls()
    {
        _keys.Keys[AiProviderNames.LmStudio] = "optional-token";
        _settings.Values[AiEndpointSettings.SettingKey(AiProviderNames.LmStudio)] = "http://remote.example/v1";

        var result = await Loader().LoadAsync(AiProviderNames.LmStudio);

        Assert.Null(result.Config);
        Assert.Equal(RecipeGenerationFailure.Network, result.Failure);
        Assert.Contains("endpoint is invalid", result.Message);
    }

    [Fact]
    public async Task A_key_in_the_wrong_format_is_reported_as_invalid_without_repeating_it()
    {
        _keys.Keys[AiProviderNames.Anthropic] = "not-a-real-key";

        var result = await Loader().LoadAsync(AiProviderNames.Anthropic);

        Assert.Null(result.Config);
        Assert.Equal(RecipeGenerationFailure.InvalidApiKey, result.Failure);
        Assert.DoesNotContain("not-a-real-key", result.Message);
    }

    [Fact]
    public async Task A_provider_the_app_does_not_know_is_reported_as_missing()
    {
        var result = await Loader().LoadAsync("Nobody");

        Assert.Null(result.Config);
        Assert.Equal(RecipeGenerationFailure.MissingApiKey, result.Failure);
    }

    [Fact]
    public async Task Settings_that_cannot_be_read_are_reported_and_logged_by_type_only()
    {
        var logger = new CapturingLogger<AiProviderConfigLoader>();
        _settings.Throw = new InvalidOperationException("SECRET in the message");

        foreach (var result in new[] { await Loader(logger).LoadAsync(), await Loader(logger).LoadAsync(AiProviderNames.Anthropic) })
        {
            Assert.Null(result.Config);
            Assert.Contains("couldn't be read", result.Message);
        }

        Assert.Equal(2, logger.Entries.Count);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Null(entry.Exception);
            Assert.DoesNotContain("SECRET", entry.Message);
        });
    }

    [Fact]
    public async Task Cancelling_throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Loader().LoadAsync(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Loader().LoadAsync(AiProviderNames.Anthropic, cancelled.Token));
    }
}
