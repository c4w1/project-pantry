using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Services;
using Windows.Security.Credentials;

namespace ProjectPantry.App.Services;

public sealed class WindowsApiKeyStorageService : IApiKeyStorageService
{
    private const string ResourceName = "ProjectPantry.ApiKey";

    // HRESULT_FROM_WIN32(ERROR_NOT_FOUND): what PasswordVault.Retrieve throws when nothing is stored.
    private const int ElementNotFound = unchecked((int)0x80070490);

    private readonly PasswordVault _vault = new();
    private readonly ILogger<WindowsApiKeyStorageService> _logger;

    public WindowsApiKeyStorageService(ILogger<WindowsApiKeyStorageService> logger)
    {
        _logger = logger;
    }

    public string? GetApiKey(string provider)
    {
        try
        {
            var credential = _vault.Retrieve(ResourceName, provider);

            credential.RetrievePassword();

            return credential.Password;
        }
        catch (Exception ex) when (ex.HResult == ElementNotFound)
        {
            return null;
        }
        catch (Exception ex)
        {
            // Anything else means the vault itself failed. Reporting that as "no key saved" would
            // send the user off to re-enter a key that is still there.
            _logger.LogError(ex, "Could not read the {Provider} API key from Windows Credential Locker", provider);
            throw;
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

        try
        {
            _vault.Add(credential);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not save the {Provider} API key to Windows Credential Locker", provider);
            throw;
        }
    }

    public void DeleteApiKey(string provider)
    {
        try
        {
            var credential = _vault.Retrieve(ResourceName, provider);
            _vault.Remove(credential);
        }
        catch (Exception ex) when (ex.HResult == ElementNotFound)
        {
            // No stored credential means there is nothing to delete.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not remove the {Provider} API key from Windows Credential Locker", provider);
            throw;
        }
    }
}
