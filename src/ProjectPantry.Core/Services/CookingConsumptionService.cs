using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// COOK-06 / COOK-09. Applies a confirmed cooking session to the pantry in one context and one
/// transaction, the same way <see cref="ReceiptInventoryImporter"/> does for receipts: the
/// deductions and the <see cref="CookedMealLedgerEntity"/> row commit together or not at all.
///
/// Amounts are clamped, never rejected: reporting more than the pantry holds takes what is there
/// and ignores the rest. Rows that reach zero stay in the table at zero.
/// </summary>
public sealed class CookingConsumptionService(
    IDbContextFactory<PantryDbContext> contextFactory,
    ILogger<CookingConsumptionService> logger)
    : ICookingConsumptionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<CookingConsumptionResult> ApplyAsync(
        CookingConsumptionConfirmation confirmation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);

        var validationIssues = CookingConsumptionValidation.Validate(confirmation);

        if (validationIssues.Count > 0)
        {
            return Result(
                CookingConsumptionStatus.ValidationFailed,
                confirmation.SessionId,
                issues: validationIssues);
        }

        var fingerprint = CreateFingerprint(confirmation);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var existing = await FindExistingAsync(db, confirmation, fingerprint, cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // Check again inside the transaction in case another apply of this session finished
            // between the first read and here.
            existing = await FindExistingAsync(db, confirmation, fingerprint, cancellationToken);

            if (existing is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return existing;
            }

            var deductions = new List<AppliedDeduction>();
            var issues = new List<CookingIssue>();
            var rowsUpdated = 0;

            foreach (var entry in confirmation.Entries.OrderBy(e => e.SequenceNumber))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var name = entry.IngredientName.Trim();

                // The column is NOCASE, so this is the same trimmed, case-insensitive match the importer uses.
                var ingredientId = await db.Ingredients
                    .AsNoTracking()
                    .Where(x => x.Name == name)
                    .Select(x => (int?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);

                if (ingredientId is null)
                {
                    deductions.Add(new AppliedDeduction(
                        entry.SequenceNumber, name, null, entry.Unit, entry.QuantityUsed, 0m));

                    issues.Add(new CookingIssue(
                        CookingIssueCodes.IngredientNotFound,
                        "No pantry ingredient has this name, so nothing was deducted.",
                        entry.SequenceNumber));

                    continue;
                }

                var id = ingredientId.Value;
                var unit = entry.Unit;

                // Soonest expiration first (no date last) is the order the inventory repository
                // already uses. Updating against the quantity read here avoids depending on the
                // UpdatedAt text representation for SQLite's optimistic concurrency check.
                var rows = await db.InventoryItems
                    .AsNoTracking()
                    .Where(x => x.IngredientId == id && x.Unit == unit && x.Quantity > 0)
                    .OrderBy(x => x.ExpirationDate == null)
                    .ThenBy(x => x.ExpirationDate)
                    .ThenBy(x => x.PurchaseDate == null)
                    .ThenBy(x => x.PurchaseDate)
                    .ThenBy(x => x.Id)
                    .ToListAsync(cancellationToken);

                var remaining = entry.QuantityUsed;
                var deducted = 0m;

                foreach (var row in rows)
                {
                    if (remaining <= 0m)
                    {
                        break;
                    }

                    var available = ToDecimal(row.Quantity);
                    var take = Math.Min(available, remaining);

                    if (take <= 0m)
                    {
                        continue;
                    }

                    // Taking the whole row sets exactly 0 instead of subtracting, so floating point
                    // can never leave a sliver like 1E-17 behind.
                    var quantityAfter = take >= available ? 0d : ToDouble(available - take);
                    var affected = await db.InventoryItems
                        .Where(x => x.Id == row.Id && x.Quantity == row.Quantity)
                        .ExecuteUpdateAsync(
                            setters => setters
                                .SetProperty(x => x.Quantity, quantityAfter)
                                .SetProperty(x => x.UpdatedAt, DateTime.UtcNow),
                            cancellationToken);

                    if (affected != 1)
                    {
                        throw new DbUpdateConcurrencyException(
                            $"Inventory row {row.Id} changed while cooking consumption was being applied.");
                    }

                    remaining -= take;
                    deducted += take;
                    rowsUpdated++;
                }

                // Anything still in `remaining` is more than the pantry held. Accepted without comment.
                deductions.Add(new AppliedDeduction(
                    entry.SequenceNumber, name, id, unit, entry.QuantityUsed, deducted));

                if (deducted == 0m)
                {
                    issues.Add(new CookingIssue(
                        CookingIssueCodes.NoMatchingStock,
                        "The pantry had nothing of this ingredient in this unit.",
                        entry.SequenceNumber));
                }
            }

            db.CookedMealLedger.Add(
                new CookedMealLedgerEntity
                {
                    SessionId = confirmation.SessionId,
                    RecipeId = confirmation.RecipeId,
                    Fingerprint = fingerprint,
                    AppliedAtUtc = confirmation.ConfirmedAtUtc.UtcDateTime,
                    DeductionsJson = JsonSerializer.Serialize(deductions, JsonOptions)
                });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Cooking session {SessionId} applied: {EntryCount} entries, {RowsUpdated} inventory rows updated",
                confirmation.SessionId,
                deductions.Count,
                rowsUpdated);

            return Result(
                deductions.Count == 0
                    ? CookingConsumptionStatus.NothingToApply
                    : CookingConsumptionStatus.Applied,
                confirmation.SessionId,
                deductions,
                issues,
                confirmation.ConfirmedAtUtc);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);

            logger.LogError(
                ex,
                "Cooking session {SessionId} could not be applied and was rolled back",
                confirmation.SessionId);

            // Issues can reach the screen, so the exception text stays in the log.
            return Result(
                CookingConsumptionStatus.Failed,
                confirmation.SessionId,
                issues:
                [
                    new CookingIssue(
                        CookingIssueCodes.PersistenceFailed,
                        "Nothing was deducted from your pantry.")
                ]);
        }
    }

    /// <summary>The result to return without writing anything, or null when this session is new.</summary>
    private async Task<CookingConsumptionResult?> FindExistingAsync(
        PantryDbContext db,
        CookingConsumptionConfirmation confirmation,
        string fingerprint,
        CancellationToken cancellationToken)
    {
        var ledger = await db.CookedMealLedger
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.SessionId == confirmation.SessionId, cancellationToken);

        if (ledger is null)
        {
            return null;
        }

        var appliedAt = new DateTimeOffset(
            DateTime.SpecifyKind(ledger.AppliedAtUtc, DateTimeKind.Utc));

        if (ledger.Fingerprint != fingerprint)
        {
            logger.LogWarning(
                "Cooking session {SessionId} was already applied at {AppliedAtUtc} with different amounts",
                confirmation.SessionId,
                appliedAt);

            return Result(
                CookingConsumptionStatus.IdempotencyConflict,
                confirmation.SessionId,
                issues:
                [
                    new CookingIssue(
                        CookingIssueCodes.SessionConflict,
                        "This cooking session was already applied with different amounts.")
                ],
                appliedAt: appliedAt);
        }

        logger.LogWarning(
            "Cooking session {SessionId} was already applied at {AppliedAtUtc}",
            confirmation.SessionId,
            appliedAt);

        return Result(
            CookingConsumptionStatus.AlreadyApplied,
            confirmation.SessionId,
            ReadDeductions(ledger),
            appliedAt: appliedAt);
    }

    private IReadOnlyList<AppliedDeduction> ReadDeductions(CookedMealLedgerEntity ledger)
    {
        try
        {
            return JsonSerializer.Deserialize<List<AppliedDeduction>>(ledger.DeductionsJson, JsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            // The replay is a courtesy; an unreadable one must not turn a safe no-op into an error.
            logger.LogWarning(ex, "Ledger row for session {SessionId} has unreadable deductions", ledger.SessionId);
            return [];
        }
    }

    /// <summary>
    /// Identifies what was confirmed, not when: the recipe and each entry, sorted, with the name
    /// lower-cased and the quantity in a fixed format so 2 and 2.00 hash the same.
    /// </summary>
    private static string CreateFingerprint(CookingConsumptionConfirmation confirmation)
    {
        var canonical = new
        {
            confirmation.RecipeId,
            Entries = confirmation.Entries
                .OrderBy(e => e.SequenceNumber)
                .Select(e => new
                {
                    e.SequenceNumber,
                    Name = e.IngredientName.Trim().ToLowerInvariant(),
                    Unit = e.Unit.ToString(),
                    Quantity = e.QuantityUsed.ToString("0.######", CultureInfo.InvariantCulture)
                })
                .ToArray()
        };

        var json = JsonSerializer.Serialize(canonical);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private static decimal ToDecimal(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
        {
            throw new InvalidOperationException("A stored inventory quantity could not be read safely.");
        }

        return (decimal)value;
    }

    private static double ToDouble(decimal value)
    {
        var converted = (double)value;

        if (double.IsNaN(converted) || double.IsInfinity(converted) || converted < 0d)
        {
            throw new InvalidOperationException("An inventory quantity could not be represented safely.");
        }

        return converted;
    }

    private static CookingConsumptionResult Result(
        CookingConsumptionStatus status,
        Guid sessionId,
        IReadOnlyList<AppliedDeduction>? deductions = null,
        IReadOnlyList<CookingIssue>? issues = null,
        DateTimeOffset? appliedAt = null) =>
        new(status, sessionId, deductions ?? [], issues ?? [], appliedAt);
}
