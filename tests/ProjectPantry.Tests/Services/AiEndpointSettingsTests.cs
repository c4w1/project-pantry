using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class AiEndpointSettingsTests
{
    [Theory]
    [InlineData(AiProviderNames.Gemini, null, "https://generativelanguage.googleapis.com")]
    [InlineData(AiProviderNames.LmStudio, "", "http://localhost:1234/v1")]
    [InlineData(AiProviderNames.LmStudio, " http://127.0.0.1:1234/v1/ ", "http://127.0.0.1:1234/v1")]
    [InlineData(AiProviderNames.Gemini, "https://proxy.example/gemini/", "https://proxy.example/gemini")]
    public void TryNormalize_accepts_valid_destinations(string provider, string? value, string expected)
    {
        var valid = AiEndpointSettings.TryNormalize(provider, value, out var normalized, out var message);

        Assert.True(valid, message);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(AiProviderNames.LmStudio, "http://example.com/v1")]
    [InlineData(AiProviderNames.Gemini, "file:///tmp/endpoint")]
    [InlineData(AiProviderNames.Gemini, "https://user:password@example.com")]
    [InlineData(AiProviderNames.Gemini, "https://example.com/path?key=secret")]
    [InlineData(AiProviderNames.Gemini, "https://example.com/path#fragment")]
    [InlineData(AiProviderNames.Gemini, "not a URL")]
    public void TryNormalize_rejects_unsafe_or_malformed_destinations(string provider, string value)
    {
        var valid = AiEndpointSettings.TryNormalize(provider, value, out var normalized, out var message);

        Assert.False(valid);
        Assert.Null(normalized);
        Assert.NotEmpty(message);
    }
}
