namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// One row per cooking session whose deductions were applied (table: CookedMealLedger, COOK-09).
/// Written in the same transaction as the deductions, so a rollback leaves no row and a retry of
/// the same session is safe. It is not a cooking history: it holds just enough to make a second
/// apply of the same session a no-op.
/// </summary>
public class CookedMealLedgerEntity
{
    /// <summary>Primary key. The idempotency key minted once when cooking started.</summary>
    public Guid SessionId { get; set; }

    public Guid RecipeId { get; set; }

    /// <summary>SHA-256 (hex) of the confirmed amounts. Same session and different hash is a conflict.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public DateTime AppliedAtUtc { get; set; }

    /// <summary>The applied deductions as JSON, so a repeat apply can report what the first one did.</summary>
    public string DeductionsJson { get; set; } = "[]";
}
