using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class AiModelCatalogTests
{
    public static TheoryData<string> Providers =>
        [AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini, AiProviderNames.LmStudio];

    [Fact]
    public void Anthropic_defaults_to_haiku_and_keeps_opus_as_an_option()
    {
        Assert.Equal("claude-haiku-5-5", AiModelCatalog.Resolve(AiProviderNames.Anthropic, null)!.Id);
        Assert.Contains(AiModelCatalog.ForProvider(AiProviderNames.Anthropic), model => model.Id == "claude-opus-5-5");
    }

    [Fact]
    public void Models_with_an_announced_shutdown_are_not_offered()
    {
        // The two models recipe generation used to send: gemini-2.5-flash reroutes on 2026-12-01
        // and gpt-5-mini shuts down on 2026-12-11.
        var offered = AiModelCatalog.Providers.SelectMany(AiModelCatalog.ForProvider).Select(model => model.Id).ToList();

        Assert.DoesNotContain("gemini-2.5-flash", offered);
        Assert.DoesNotContain("gpt-5-mini", offered);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void Every_provider_offers_models_with_distinct_ids(string provider)
    {
        var ids = AiModelCatalog.ForProvider(provider).Select(model => model.Id).ToList();

        Assert.NotEmpty(ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void Every_model_shows_its_cost_in_the_list(string provider)
    {
        var models = AiModelCatalog.ForProvider(provider);

        if (provider == AiProviderNames.LmStudio)
        {
            Assert.Contains("enter the LM Studio model ID", models[0].ToString());
            return;
        }

        Assert.Contains("lowest cost", models[0].ToString());
        Assert.All(models.Skip(1), model => Assert.DoesNotContain("lowest cost", model.ToString()));
    }

    [Fact]
    public void Resolve_returns_the_saved_model()
    {
        var model = AiModelCatalog.Resolve(AiProviderNames.Anthropic, "claude-opus-5-5");

        Assert.Equal("claude-opus-5-5", model!.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("claude-opus-4-1")]
    [InlineData("gpt-6-luna")]
    public void Resolve_uses_the_default_when_the_saved_model_is_not_offered_for_that_provider(string? saved)
    {
        var model = AiModelCatalog.Resolve(AiProviderNames.Anthropic, saved);

        Assert.Equal("claude-haiku-5-5", model!.Id);
    }

    [Theory]
    [InlineData("Mistral")]
    [InlineData(null)]
    public void An_unknown_provider_has_no_models(string? provider)
    {
        Assert.Empty(AiModelCatalog.ForProvider(provider));
        Assert.Null(AiModelCatalog.Resolve(provider, "claude-opus-5-5"));
    }

    [Fact]
    public void Each_provider_has_its_own_setting_key_within_the_column_limit()
    {
        var keys = AiModelCatalog.Providers.Select(AiModelCatalog.SettingKey).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.DoesNotContain(AiProviderNames.SettingKey, keys);
        Assert.All(keys, key => Assert.True(key.Length <= 100, key));
    }
}
