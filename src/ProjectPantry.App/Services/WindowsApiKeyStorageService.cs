using ProjectPantry.Core.Services;
using Windows.Security.Credentials;

namespace ProjectPantry.App.Services;

public sealed class WindowsApiKeyStorageService : IApiKeyStorageService
{
    private const string ResourceName = "ProjectPantry.ApiKey";

    private readonly PasswordVault _vault = new();

    public string? GetApiKey(string provider)
    {
        try
        {
            var credential = _vault.Retrieve(ResourceName, provider);

            credential.RetrievePassword();

            return credential.Password;
        }
        catch
        {
            // Retrieve throws when no matching credential exists.
            return null;
        }
    }

    public void SaveApiKey(string provider, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new ArgumentException(
                "Provider cannot be empty.",
                nameof(provider));
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException(
                "API key cannot be empty.",
                nameof(apiKey));
        }

        DeleteApiKey(provider);

        var credential = new PasswordCredential(
            ResourceName,
            provider,
            apiKey);

        _vault.Add(credential);
    }

    public void DeleteApiKey(string provider)
    {
        try
        {
            var credential = _vault.Retrieve(ResourceName, provider);
            _vault.Remove(credential);
        }
        catch
        {
            // No stored credential means there is nothing to delete.
        }
    }
}