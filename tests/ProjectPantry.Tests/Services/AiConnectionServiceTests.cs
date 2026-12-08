using System.Net;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class AiConnectionServiceTests
{
    private const string Key = "pp-test-key-1234567890";

    public static TheoryData<string> Providers =>
        [AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini, AiProviderNames.LmStudio];

    private static AiConnectionService Service(FakeHttpMessageHandler handler, TimeSpan? timeout = null) =>
        new(handler.CreateClient(timeout));

    [Fact]
    public async Task Anthropic_test_lists_models_using_the_api_version_generation_uses()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, """{"data":[]}""");

        await Service(handler).TestConnectionAsync(AiProviderNames.Anthropic, Key);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("https://api.anthropic.com/v1/models?limit=1", sent.Uri.ToString());
        Assert.Equal(Key, sent.Headers["x-api-key"]);
        Assert.Equal(AnthropicRecipeClient.ApiVersion, sent.Headers["anthropic-version"]);
    }

    [Fact]
    public async Task OpenAi_test_lists_models_with_a_bearer_token()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, """{"data":[]}""");

        await Service(handler).TestConnectionAsync(AiProviderNames.OpenAi, Key);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("https://api.openai.com/v1/models", sent.Uri.ToString());
        Assert.Equal($"Bearer {Key}", sent.Headers["Authorization"]);
    }

    [Fact]
    public async Task Gemini_test_lists_models_with_the_key_in_a_header()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, """{"models":[]}""");

        await Service(handler).TestConnectionAsync(AiProviderNames.Gemini, Key);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1", sent.Uri.ToString());
        Assert.Equal(Key, sent.Headers["x-goog-api-key"]);
    }

    [Fact]
    public async Task Gemini_connection_test_uses_the_configured_base_url()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, "{}");

        await Service(handler).TestConnectionAsync(AiProviderNames.Gemini, Key, "https://gemini-proxy.example/api");

        var sent = Assert.Single(handler.Requests);
        Assert.Equal("https://gemini-proxy.example/api/v1beta/models?pageSize=1", sent.Uri.ToString());
        Assert.Equal(Key, sent.Headers["x-goog-api-key"]);
    }

    [Fact]
    public async Task LmStudio_tests_its_openai_compatible_models_endpoint_without_a_key()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK, "{\"data\":[]}");

        await Service(handler).TestConnectionAsync(AiProviderNames.LmStudio, string.Empty, "http://localhost:1234/v1");

        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("http://localhost:1234/v1/models", sent.Uri.ToString());
        Assert.False(sent.Headers.ContainsKey("Authorization"));
        Assert.Empty(sent.Body);
    }

    [Fact]
    public async Task A_remote_http_endpoint_is_rejected_without_sending_a_key()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK);

        var result = await Service(handler).TestConnectionAsync(
            AiProviderNames.LmStudio, Key, "http://remote.example/v1");

        Assert.False(result.Success);
        Assert.Contains("HTTPS", result.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_test_spends_no_tokens_and_keeps_the_key_out_of_the_url(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK);

        await Service(handler).TestConnectionAsync(provider, Key);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Empty(sent.Body);
        Assert.DoesNotContain(Key, sent.Uri.ToString());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Success_names_the_provider(string provider)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK);

        var result = await Service(handler).TestConnectionAsync(provider, Key);

        Assert.True(result.Success);
        Assert.Equal($"{provider} connection successful.", result.Message);
    }

    [Theory]
    [InlineData(AiProviderNames.Anthropic, HttpStatusCode.Unauthorized, "Anthropic rejected the API key.")]
    [InlineData(AiProviderNames.Anthropic, HttpStatusCode.Forbidden, "Anthropic refused access for this API key.")]
    [InlineData(AiProviderNames.Anthropic, HttpStatusCode.TooManyRequests, "Anthropic was reached, but the request was rate limited.")]
    [InlineData(AiProviderNames.Anthropic, HttpStatusCode.BadRequest, "Anthropic returned 400 BadRequest.")]
    [InlineData(AiProviderNames.Anthropic, HttpStatusCode.InternalServerError, "Anthropic returned 500 InternalServerError.")]
    [InlineData(AiProviderNames.OpenAi, HttpStatusCode.Unauthorized, "OpenAI rejected the API key.")]
    [InlineData(AiProviderNames.OpenAi, HttpStatusCode.Forbidden, "OpenAI refused access for this API key.")]
    [InlineData(AiProviderNames.OpenAi, HttpStatusCode.TooManyRequests, "OpenAI was reached, but the request was rate limited.")]
    [InlineData(AiProviderNames.OpenAi, HttpStatusCode.BadRequest, "OpenAI returned 400 BadRequest.")]
    [InlineData(AiProviderNames.OpenAi, HttpStatusCode.ServiceUnavailable, "OpenAI returned 503 ServiceUnavailable.")]
    [InlineData(AiProviderNames.Gemini, HttpStatusCode.BadRequest, "Google Gemini rejected the API key or its configuration.")]
    [InlineData(AiProviderNames.Gemini, HttpStatusCode.Unauthorized, "Google Gemini rejected the API key or its configuration.")]
    [InlineData(AiProviderNames.Gemini, HttpStatusCode.Forbidden, "Google Gemini rejected the API key or its configuration.")]
    [InlineData(AiProviderNames.Gemini, HttpStatusCode.TooManyRequests, "Google Gemini was reached, but the request was rate limited.")]
    [InlineData(AiProviderNames.Gemini, HttpStatusCode.InternalServerError, "Google Gemini returned 500 InternalServerError.")]
    [InlineData(AiProviderNames.LmStudio, HttpStatusCode.Unauthorized, "LM Studio rejected the API key.")]
    [InlineData(AiProviderNames.LmStudio, HttpStatusCode.TooManyRequests, "LM Studio was reached, but the request was rate limited.")]
    public async Task Failure_statuses_map_to_a_message(string provider, HttpStatusCode status, string message)
    {
        var handler = new FakeHttpMessageHandler().Returns(status, "provider's own error text");

        var result = await Service(handler).TestConnectionAsync(provider, Key);

        Assert.False(result.Success);
        Assert.Equal(message, result.Message);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_request_that_never_answers_times_out(string provider)
    {
        var handler = new FakeHttpMessageHandler().Hangs();

        var result = await Service(handler, TimeSpan.FromMilliseconds(50)).TestConnectionAsync(provider, Key);

        Assert.False(result.Success);
        Assert.Equal($"The {provider} connection test timed out.", result.Message);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task No_connection_says_so_without_the_exception_text(string provider)
    {
        var handler = new FakeHttpMessageHandler().Throws(new HttpRequestException("dns lookup failed"));

        var result = await Service(handler).TestConnectionAsync(provider, Key);

        Assert.False(result.Success);
        Assert.Equal($"Could not connect to {provider}. Check your internet connection.", result.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_key_sends_nothing(string apiKey)
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK);

        var result = await Service(handler).TestConnectionAsync(AiProviderNames.Anthropic, apiKey);

        Assert.False(result.Success);
        Assert.Equal("Enter an API key before testing the connection.", result.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task An_unsupported_provider_sends_nothing()
    {
        var handler = new FakeHttpMessageHandler().Returns(HttpStatusCode.OK);

        var result = await Service(handler).TestConnectionAsync("Mistral", Key);

        Assert.False(result.Success);
        Assert.Equal("Unsupported AI provider: Mistral", result.Message);
        Assert.Empty(handler.Requests);
    }
}
