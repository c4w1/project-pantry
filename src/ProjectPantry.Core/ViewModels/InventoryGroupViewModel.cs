using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// A display group for inventory rows with the same ingredient and unit.
/// </summary>
public sealed class InventoryGroupViewModel
{
    /// <summary>
    /// Sprint 4 PAN-07 uses a deliberately simple low-stock rule.
    /// More advanced per-ingredient thresholds are deferred.
    /// </summary>
    public const double LowStockThreshold = 1.0;

    public InventoryGroupViewModel(
        IEnumerable<InventoryItemEntity> entries)
    {
        Entries =
            entries
                .OrderBy(entry =>
                    entry.ExpirationDate is null)
                .ThenBy(entry =>
                    entry.ExpirationDate)
                .ThenBy(entry =>
                    entry.Id)
                .ToArray();

        var first =
            Entries.First();

        IngredientId =
            first.IngredientId;

        IngredientName =
            first.Ingredient?.Name ??
            "Unknown ingredient";

        Unit =
            first.Unit;

        TotalQuantity =
            Entries.Sum(entry =>
                entry.Quantity);

        EntryCount =
            Entries.Count;

        StorageSummary =
            Entries
                .Select(entry =>
                    entry.StorageLocation)
                .Distinct()
                .Count() == 1
                    ? Entries[0]
                        .StorageLocation
                        .ToString()
                    : "Multiple locations";

        var expirationDates =
            Entries
                .Where(entry =>
                    entry.ExpirationDate.HasValue)
                .Select(entry =>
                    entry.ExpirationDate!.Value)
                .ToList();

        EarliestExpirationDate =
            expirationDates.Count == 0
                ? null
                : expirationDates.Min();
    }

    public int IngredientId { get; }

    public string IngredientName { get; }

    public MeasurementUnit Unit { get; }

    public double TotalQuantity { get; }

    public int EntryCount { get; }

    public IReadOnlyList<InventoryItemEntity> Entries { get; }

    public string TotalQuantityText =>
        $"{TotalQuantity:0.##} {Unit}";

    public string EntryCountText =>
        $"{EntryCount} {(EntryCount == 1 ? "entry" : "entries")}";

    public string StorageSummary { get; }

    // ---------------------------------------------------------------------
    // Low-stock status
    // ---------------------------------------------------------------------

    public bool IsLowStock =>
        TotalQuantity > 0 &&
        TotalQuantity <= LowStockThreshold;

    public string LowStockStatusText =>
        IsLowStock
            ? "Low stock"
            : string.Empty;

    // ---------------------------------------------------------------------
    // Expiration status
    // ---------------------------------------------------------------------

    public DateOnly? EarliestExpirationDate { get; }

    public bool HasExpirationDate =>
        EarliestExpirationDate.HasValue;

    public bool IsExpired
    {
        get
        {
            if (EarliestExpirationDate is not
                DateOnly expiration)
            {
                return false;
            }

            var today =
                DateOnly.FromDateTime(
                    DateTime.Today);

            return expiration <
                   today;
        }
    }

    public bool IsExpiringSoon
    {
        get
        {
            if (EarliestExpirationDate is not
                DateOnly expiration)
            {
                return false;
            }

            var today =
                DateOnly.FromDateTime(
                    DateTime.Today);

            var daysRemaining =
                expiration.DayNumber -
                today.DayNumber;

            return daysRemaining >= 0
                   &&
                   daysRemaining <=
                   RecipePromptBuilder.ExpiringSoonDays;
        }
    }

    public string ExpirationStatusText
    {
        get
        {
            if (EarliestExpirationDate is not
                DateOnly expiration)
            {
                return string.Empty;
            }

            var today =
                DateOnly.FromDateTime(
                    DateTime.Today);

            var daysRemaining =
                expiration.DayNumber -
                today.DayNumber;

            if (daysRemaining < 0)
            {
                return
                    $"Past due • expired {expiration:d}";
            }

            if (daysRemaining == 0)
            {
                return
                    $"Use soon • expires today ({expiration:d})";
            }

            if (daysRemaining <=
                RecipePromptBuilder.ExpiringSoonDays)
            {
                return
                    $"Use soon • expires in {daysRemaining} day{(daysRemaining == 1 ? "" : "s")} ({expiration:d})";
            }

            return
                $"Expires {expiration:d}";
        }
    }
}