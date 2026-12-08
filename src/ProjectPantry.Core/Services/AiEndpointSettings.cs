namespace ProjectPantry.Core.Services;

/// <summary>Per-provider endpoint settings and validation for providers with configurable destinations.</summary>
public static class AiEndpointSettings
{
    public static string SettingKey(string provider) => $"AiBaseUrl.{provider}";

    public static string? DefaultBaseUrl(string provider) => provider switch
    {
        AiProviderNames.Gemini => "https://generativelanguage.googleapis.com",
        AiProviderNames.LmStudio => "http://localhost:1234/v1",
        _ => null
    };

    public static bool SupportsCustomBaseUrl(string provider) => DefaultBaseUrl(provider) is not null;

    /// <summary>
    /// Accept absolute HTTPS URLs, plus HTTP only for loopback hosts. User info, query strings, and
    /// fragments are rejected so credentials cannot be embedded in or leaked through endpoint URLs.
    /// </summary>
    public static bool TryNormalize(
        string provider,
        string? value,
        out string? normalized,
        out string message)
    {
        normalized = null;
        message = string.Empty;

        if (!SupportsCustomBaseUrl(provider))
            return true;

        var candidate = string.IsNullOrWhiteSpace(value) ? DefaultBaseUrl(provider)! : value.Trim();
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps &&
             !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment)
            )
        {
            message = "Enter an absolute HTTPS endpoint URL. HTTP is allowed only for a local loopback address; credentials, query strings, and fragments aren't allowed.";
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }
}
