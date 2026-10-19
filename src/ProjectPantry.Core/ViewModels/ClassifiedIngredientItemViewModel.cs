using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// UI-08. One classified receipt line. Uncertain and Unresolved lines need a decision (ING-08):
/// Confirm keeps the shown ingredient name (editable first) and selects it; Exclude leaves it out of
/// the pantry. Either way the line still goes to purchase history.
/// </summary>
public partial class ClassifiedIngredientItemViewModel : ViewModelBase
{
    private readonly ReceiptIngredientEntry _entry;

    public ClassifiedIngredientItemViewModel(ReceiptIngredientEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
        IngredientName = entry.IngredientName ?? entry.SuggestedIngredientName ?? string.Empty;
        IncludeInInventory = entry.IncludeInInventory;
    }

    public Guid EntryId => _entry.EntryId;
    public string ReceiptDescription => _entry.ReceiptDescription;
    public ReceiptIngredientStatus ClassificationStatus => _entry.Status;
    public bool IsNonFood => _entry.Status == ReceiptIngredientStatus.NonFood;
    public bool IsNameEditable => !IsNonFood;
    public bool RequiresConfirmation => IngredientClassificationPolicy.RequiresConfirmation(_entry.Status);

    public string QuantityText => _entry is { Quantity: { } quantity, Unit: { } unit }
        ? $"{quantity:0.##} {unit}"
        : "No quantity on receipt";

    public string ConfidenceText => _entry.ClassificationConfidence is decimal confidence
        ? $"{confidence:P0} match"
        : "Confidence unavailable";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(HasName))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string IngredientName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IncludeInInventory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDecision))]
    [NotifyPropertyChangedFor(nameof(HasNoPendingDecision))]
    [NotifyPropertyChangedFor(nameof(CanEditInclusion))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsConfirmed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDecision))]
    [NotifyPropertyChangedFor(nameof(HasNoPendingDecision))]
    [NotifyPropertyChangedFor(nameof(CanEditInclusion))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsExcluded { get; set; }

    public bool HasName => !string.IsNullOrWhiteSpace(IngredientName);

    /// <summary>True until the user confirms or excludes a line the classifier wasn't sure about.</summary>
    public bool NeedsDecision => RequiresConfirmation && !IsConfirmed && !IsExcluded;
    public bool HasNoPendingDecision => !NeedsDecision;   // x:Bind has no "not"

    public bool CanEditInclusion => !IsNonFood && !NeedsDecision;

    public string StatusText
    {
        get
        {
            if (IsNonFood) return "Not food: kept in purchase history only";
            if (IsExcluded) return "Excluded from your pantry";
            if (IsConfirmed) return "Confirmed by you";
            if (_entry.Status == ReceiptIngredientStatus.Uncertain) return "Not sure: confirm or change the ingredient";
            if (_entry.Status == ReceiptIngredientStatus.Unresolved) return "No match: enter the ingredient or exclude it";
            if (IsRenamed) return "Changed by you";
            return IncludeInInventory ? "Matched" : "Matched, not adding to pantry";
        }
    }

    private bool IsRenamed => !string.Equals(IngredientName.Trim(), _entry.IngredientName ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    private bool CanConfirm() => HasName;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        IsExcluded = false;
        IsConfirmed = true;
        IncludeInInventory = true;
    }

    [RelayCommand]
    private void Exclude()
    {
        IsConfirmed = false;
        IsExcluded = true;
        IncludeInInventory = false;
    }

    /// <summary>ListView uses this as each row's accessible name, so screen readers announce the item, not the type.</summary>
    public override string ToString() => $"{ReceiptDescription}: {StatusText}";

    /// <summary>The reviewed INT-02 entry. A confirmed or renamed line becomes UserCorrected, keeping the machine suggestion.</summary>
    public ReceiptIngredientEntry ToEntry()
    {
        if (IsNonFood)
            return _entry with { IncludeInInventory = false };

        var name = IngredientName.Trim();
        var suggestion = _entry.IngredientName ?? _entry.SuggestedIngredientName;

        if (name.Length == 0)
            return _entry with
            {
                Status = RequiresConfirmation ? _entry.Status : ReceiptIngredientStatus.Unresolved,
                IngredientName = null,
                SuggestedIngredientName = suggestion,
                IncludeInInventory = false
            };

        if (IsConfirmed || (!RequiresConfirmation && IsRenamed))
            return _entry with
            {
                Status = ReceiptIngredientStatus.UserCorrected,
                IngredientName = name,
                SuggestedIngredientName = suggestion,
                IncludeInInventory = IncludeInInventory
            };

        // Unconfirmed or excluded uncertain lines keep their status; they can't add stock.
        return _entry with { IncludeInInventory = !RequiresConfirmation && IncludeInInventory };
    }
}
