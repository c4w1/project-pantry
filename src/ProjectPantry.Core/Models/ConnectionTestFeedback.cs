namespace ProjectPantry.Core.Models;

/// <summary>
/// What the settings page shows in its result dialog after Test Connection.
/// <see cref="Success"/> is true only when the provider accepted the key.
/// </summary>
public sealed record ConnectionTestFeedback(bool Success, string Title, string Message);
