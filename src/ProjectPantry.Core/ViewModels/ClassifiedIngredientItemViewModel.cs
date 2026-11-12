using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>A unit choice for the review screen; Unit is null for "No unit".</summary>
public sealed record UnitOption(MeasurementUnit? Unit, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One ingredient an ambiguous line could mean, with the command that picks it.</summary>
public sealed record IngredientCandidate(string Name, IRelayCommand PickCommand)
{
    public override string ToString() => Name;
}

/// <summary>
/// UI-08. One classified receipt line. Uncertain and Unresolved lines need a decision (ING-08):
/// Confirm keeps the shown ingredient name (editable first) and selects it; Exclude leaves it out of
/// the pantry. Either way the line still goes to purchase history. The ingredient name, quantity and
/// unit can all be corrected; any correction makes the line UserCorrected.
/// </summary>
public partial class ClassifiedIngredientItemViewModel : ViewModelBase
{
    private static readonly IReadOnlyList<UnitOption> AllUnitOptions =
    [
        new UnitOption(null, "No unit"),
        .. Enum.GetValues<MeasurementUnit>().Select(unit => new UnitOption(unit, Regex.Replace(unit.ToString(), "(?<=[a-z])(?=[A-Z])", " ")))
    ];

    public const int MaxNameSuggestions = 8;

    private readonly ReceiptIngredientEntry _entry;
    private readonly IReadOnlyList<string> _knownIngredients;
    private readonly IReadOnlyList<string> _pantryIngredientNames;

    /// <param name="knownIngredients">Names offered while the user types (pantry names first).</param>
    /// <param name="candidates">For an ambiguous line, every ingredient it could mean.</param>
    public ClassifiedIngredientItemViewModel(
        ReceiptIngredientEntry entry,
        IReadOnlyList<string>? knownIngredients = null,
        IReadOnlyList<string>? candidates = null,
        IReadOnlyList<string>? existingIngredientMatches = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
        _knownIngredients = knownIngredients ?? [];
        _pantryIngredientNames = existingIngredientMatches ?? [];
        Candidates = (candidates ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new IngredientCandidate(name, new RelayCommand(() => IngredientName = name)))
            .ToList();
        PantryCandidates = _pantryIngredientNames
            .Where(name => !string.Equals(name, entry.IngredientName ?? entry.SuggestedIngredientName, StringComparison.OrdinalIgnoreCase))
            .Select(name => new IngredientCandidate(name, new RelayCommand(() => IngredientName = name)))
            .ToList();
        IngredientName = entry.IngredientName ?? entry.SuggestedIngredientName ?? string.Empty;
        IncludeInInventory = entry.IncludeInInventory;
        QuantityValue = entry.Quantity is { } quantity ? (double)quantity : double.NaN;
        SelectedUnit = AllUnitOptions.First(option => option.Unit == entry.Unit);
    }

    /// <summary>"No unit" first, then every <see cref="MeasurementUnit"/>.</summary>
    public IReadOnlyList<UnitOption> UnitOptions => AllUnitOptions;

    public Guid EntryId => _entry.EntryId;
    public string ReceiptDescription => _entry.ReceiptDescription;
    public ReceiptIngredientStatus ClassificationStatus => _entry.Status;
    /// <summary>Classified as non-food and not overridden by the user.</summary>
    public bool IsNonFood => _entry.Status == ReceiptIngredientStatus.NonFood && !IsMarkedAsFood;
    public bool IsNameEditable => !IsNonFood;
    public bool CanMarkAsFood => IsNonFood;

    /// <summary>Uncertain, Unresolved, or a non-food line the user says is food: each needs Confirm or Exclude.</summary>
    public bool RequiresConfirmation => IngredientClassificationPolicy.RequiresConfirmation(_entry.Status) || IsMarkedAsFood;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNonFood))]
    [NotifyPropertyChangedFor(nameof(IsNameEditable))]
    [NotifyPropertyChangedFor(nameof(CanMarkAsFood))]
    [NotifyPropertyChangedFor(nameof(RequiresConfirmation))]
    [NotifyPropertyChangedFor(nameof(NeedsDecision))]
    [NotifyPropertyChangedFor(nameof(ShowCandidates))]
    [NotifyPropertyChangedFor(nameof(HasNoPendingDecision))]
    [NotifyPropertyChangedFor(nameof(CanEditInclusion))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsMarkedAsFood { get; set; }

    public const string LearnedText = "Learned from your earlier correction";
    public const string AiReadText = "Read by AI";

    public string ConfidenceText => _entry.MatchKind switch
    {
        IngredientMatchKind.Learned => LearnedText,
        IngredientMatchKind.AiReader => AiReadText,
        _ => _entry.ClassificationConfidence is decimal confidence
            ? $"{confidence:P0} match"
            : "Confidence unavailable"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(HasName))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string IngredientName { get; set; }

    /// <summary>Known names matching what's typed: names starting with it first, then names containing it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> NameSuggestions { get; private set; } = [];

    public IReadOnlyList<IngredientCandidate> Candidates { get; }

    public IReadOnlyList<IngredientCandidate> PantryCandidates { get; }

    public string ExistingPantryMatchMessage => HasExistingPantryIngredient
        ? $"Already tracked as {ExistingPantryIngredientName}. This purchase will use that ingredient."
        : string.Empty;

    public string? ExistingPantryIngredientName => _pantryIngredientNames
        .FirstOrDefault(name => string.Equals(name, IngredientName.Trim(), StringComparison.OrdinalIgnoreCase));

    public bool HasExistingPantryIngredient => ExistingPantryIngredientName is not null;

    public bool HasPantryCandidates => !HasExistingPantryIngredient && PantryCandidates.Count > 0;

    /// <summary>Show "Did you mean" choices only while the line still needs a decision.</summary>
    public bool ShowCandidates => Candidates.Count > 0 && NeedsDecision;

    partial void OnIngredientNameChanged(string value)
    {
        OnPropertyChanged(nameof(ExistingPantryIngredientName));
        OnPropertyChanged(nameof(HasExistingPantryIngredient));
        OnPropertyChanged(nameof(HasPantryCandidates));
        OnPropertyChanged(nameof(ExistingPantryMatchMessage));
        var query = value?.Trim() ?? string.Empty;
        NameSuggestions = query.Length == 0
            ? []
            : _knownIngredients
                .Where(name => !name.Equals(query, StringComparison.OrdinalIgnoreCase))
                .Select(name => (Name: name, Position: name.IndexOf(query, StringComparison.OrdinalIgnoreCase)))
                .Where(match => match.Position >= 0)
                .OrderBy(match => match.Position == 0 ? 0 : 1)
                .Select(match => match.Name)
                .Take(MaxNameSuggestions)
                .ToList();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IncludeInInventory { get; set; }

    /// <summary>NaN when there is no quantity, which is how NumberBox shows an empty value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuantityErrorText))]
    [NotifyPropertyChangedFor(nameof(HasQuantityError))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial double QuantityValue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuantityErrorText))]
    [NotifyPropertyChangedFor(nameof(HasQuantityError))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial UnitOption SelectedUnit { get; set; }

    /// <summary>INT-02: quantity and unit are both present or both absent, and a quantity is positive.</summary>
    public string QuantityErrorText
    {
        get
        {
            var hasQuantity = !double.IsNaN(QuantityValue);
            if (hasQuantity && (!double.IsFinite(QuantityValue) || QuantityValue <= 0 || QuantityValue > (double)MaxQuantity))
                return "Quantity must be more than zero.";
            var hasUnit = SelectedUnit?.Unit is not null;   // the ComboBox may clear SelectedItem to null
            if (hasQuantity != hasUnit)
                return "Enter both a quantity and a unit, or neither.";
            return string.Empty;
        }
    }

    public bool HasQuantityError => QuantityErrorText.Length > 0;

    private const decimal MaxQuantity = 1_000_000m;

    private decimal? EditedQuantity => double.IsFinite(QuantityValue) && QuantityValue > 0 && QuantityValue <= (double)MaxQuantity
        ? (decimal)QuantityValue
        : null;

    private bool IsQuantityChanged => EditedQuantity != _entry.Quantity || SelectedUnit?.Unit != _entry.Unit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDecision))]
    [NotifyPropertyChangedFor(nameof(ShowCandidates))]
    [NotifyPropertyChangedFor(nameof(HasNoPendingDecision))]
    [NotifyPropertyChangedFor(nameof(CanEditInclusion))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsConfirmed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDecision))]
    [NotifyPropertyChangedFor(nameof(ShowCandidates))]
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
            if (IsMarkedAsFood) return "Marked as food: check the ingredient, then confirm";
            if (_entry.Status == ReceiptIngredientStatus.Uncertain) return "Not sure: confirm or change the ingredient";
            if (_entry.Status == ReceiptIngredientStatus.Unresolved) return "No match: enter the ingredient or exclude it";
            if (IsRenamed || IsQuantityChanged) return "Changed by you";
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

    /// <summary>Overrides a wrong non-food call: the line becomes editable and needs Confirm or Exclude.</summary>
    [RelayCommand]
    private void MarkAsFood()
    {
        if (!IsNonFood)
            return;

        if (!HasName)
            IngredientName = ProductNameNormalizer.Normalize(ReceiptDescription);
        IsExcluded = false;
        IsConfirmed = false;
        IsMarkedAsFood = true;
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

    /// <summary>
    /// The reviewed INT-02 entry with the edited quantity and unit. A confirmed line, or a matched line
    /// whose name, quantity or unit was changed, becomes UserCorrected and keeps the machine suggestion.
    /// Only valid while <see cref="HasQuantityError"/> is false.
    /// </summary>
    public ReceiptIngredientEntry ToEntry()
    {
        var reviewed = _entry with { Quantity = EditedQuantity, Unit = EditedQuantity is null ? null : SelectedUnit?.Unit };

        if (IsNonFood)
            return reviewed with { IncludeInInventory = false };

        var name = IngredientName.Trim();
        var suggestion = _entry.IngredientName ?? _entry.SuggestedIngredientName;

        if (name.Length == 0)
            return reviewed with
            {
                Status = RequiresConfirmation ? _entry.Status : ReceiptIngredientStatus.Unresolved,
                IngredientName = null,
                SuggestedIngredientName = suggestion,
                IncludeInInventory = false
            };

        if (IsConfirmed || (!RequiresConfirmation && (IsRenamed || IsQuantityChanged)))
            return reviewed with
            {
                Status = ReceiptIngredientStatus.UserCorrected,
                IngredientName = name,
                SuggestedIngredientName = suggestion,
                IncludeInInventory = IncludeInInventory
            };

        // Unconfirmed or excluded uncertain lines keep their status (an excluded "this is food" line
        // stays NonFood); they can't add stock.
        return reviewed with { IncludeInInventory = !RequiresConfirmation && IncludeInInventory };
    }
}
