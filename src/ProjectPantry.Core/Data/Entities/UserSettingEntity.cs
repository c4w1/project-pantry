namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// One app preference as a key/value pair (table: UserSettings, DB-05), e.g. "Theme" = "Dark".
/// Never store secrets here: the AI API key belongs in Windows user-encrypted storage (API-02).
/// </summary>
public class UserSettingEntity
{
    /// <summary>Setting name, the primary key. Max 100 characters.</summary>
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}
