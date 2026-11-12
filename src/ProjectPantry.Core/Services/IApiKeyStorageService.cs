namespace ProjectPantry.Core.Services;

/// <summary>
/// Keeps each AI provider's API key in the operating system's credential store.
/// A failure of the store itself is thrown, never reported as "no key saved".
/// </summary>
public interface IApiKeyStorageService
{
    /// <summary>Returns the saved key, or null only when none is saved for this provider.</summary>
    string? GetApiKey(string provider);

    void SaveApiKey(string provider, string apiKey);

    /// <summary>Removes the saved key. Does nothing when none is saved.</summary>
    void DeleteApiKey(string provider);
}