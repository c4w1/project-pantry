using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// UI-08. Classification review: shows what each receipt line was classified as, with its
/// quantity and confidence, and asks the user to confirm or exclude the lines the classifier
/// wasn't sure about (ING-08) before handing the entries to the import review page.
///
/// Navigate here with the reviewed <see cref="ReceiptOcrResult"/> as the parameter. Continue
/// navigates to <see cref="ReceiptImportReviewViewModel"/> with a <see cref="ClassifiedReceipt"/>.
/// </summary>
public partial class IngredientClassificationViewModel : ViewModelBase, INavigationAware
{
    private readonly IReceiptIngredientParser _parser;
    private readonly IRetailerIdentifier _retailerIdentifier;
    private readonly INavigationService _navigation;
    private readonly IIngredientSuggestionService _suggestions;
    private readonly ILogger<IngredientClassificationViewModel> _logger;

    private Guid _receiptId;
    private RetailerIdentificationResult? _retailer;
    private IReadOnlyList<string>? _knownIngredients;
    private ReceiptOcrResult? _ocrResult;

    public IngredientClassificationViewModel(
        IReceiptIngredientParser parser,
        IRetailerIdentifier retailerIdentifier,
        IIngredientSuggestionService suggestions,
        INavigationService navigation,
        ILogger<IngredientClassificationViewModel> logger)
    {
        _parser = parser;
        _retailerIdentifier = retailerIdentifier;
        _suggestions = suggestions;
        _navigation = navigation;
        _logger = logger;

        Title = "Check Ingredients";
        Items.CollectionChanged += OnItemsChanged;
    }

    public ObservableCollection<ClassifiedIngredientItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    /// <summary>True once a load has finished, so the empty state isn't shown before anything ran.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasLoaded { get; set; }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool CanRetryClassification => _ocrResult is not null;

    public bool HasItems => Items.Count > 0;
    public bool IsEmpty => HasLoaded && !IsBusy && !HasItems && !HasError;

    public int ConfirmationCount => Items.Count(item => item.NeedsDecision);
    public bool NeedsConfirmation => ConfirmationCount > 0;

    public string ConfirmationTitle => ConfirmationCount == 1
        ? "1 item needs your confirmation"
        : $"{ConfirmationCount} items need your confirmation";

    public string SummaryText
    {
        get
        {
            if (!HasItems) return string.Empty;
            var adding = Items.Count(item => item.IncludeInInventory);
            var nonFood = Items.Count(item => item.IsNonFood);
            var summary = $"{Items.Count} products found. {adding} will be added to your pantry.";
            return nonFood == 0 ? summary : $"{summary} {nonFood} {(nonFood == 1 ? "isn't" : "aren't")} food.";
        }
    }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is ReceiptOcrResult ocrResult)
        {
            _ocrResult = ocrResult;
            OnPropertyChanged(nameof(CanRetryClassification));
            _ = LoadCommand.ExecuteAsync(ocrResult);
            return;
        }

        _ocrResult = null;
        OnPropertyChanged(nameof(CanRetryClassification));
        _logger.LogWarning(
            "Ingredient classification opened without an OCR result ({ParameterType})",
            parameter?.GetType().Name ?? "null");
        ErrorMessage = "There's no scanned receipt to classify. Scan a receipt first.";
    }

    [RelayCommand]
    private async Task LoadAsync(ReceiptOcrResult? ocrResult, CancellationToken cancellationToken)
    {
        if (ocrResult is null)
            return;

        Items.Clear();
        ErrorMessage = string.Empty;
        HasLoaded = false;
        _receiptId = ocrResult.ReceiptId;
        _retailer = null;

        try
        {
            IsBusy = true;
            StatusMessage = "Matching receipt items to pantry ingredients…";

            // The retailer comes first because it chooses which learned aliases win. A failed
            // identification is null here and parsing carries on without a store.
            _retailer = await IdentifyRetailerAsync(ocrResult, cancellationToken);
            var entries = await _parser.ParseAsync(ocrResult, _retailer?.NormalizedName, cancellationToken);
            var knownIngredients = await LoadKnownIngredientsAsync(cancellationToken);
            var candidates = await LoadCandidatesAsync(entries, cancellationToken);
            var pantryMatches = await LoadExistingIngredientMatchesAsync(entries, cancellationToken);

            foreach (var entry in entries)
                Items.Add(new ClassifiedIngredientItemViewModel(
                    entry,
                    knownIngredients,
                    candidates.GetValueOrDefault(entry.EntryId),
                    pantryMatches.GetValueOrDefault(entry.EntryId)));

            StatusMessage = entries.Count == 0
                ? string.Empty
                : NeedsConfirmation
                    ? "Confirm or exclude the highlighted items, then continue."
                    : "Everything was matched. Check the list, then continue.";
        }
        catch (OperationCanceledException)
        {
            _retailer = null;
            _logger.LogInformation("Classification of receipt {ReceiptId} was cancelled", _receiptId);
            StatusMessage = "Classification cancelled.";
        }
        catch (Exception ex)
        {
            _retailer = null;
            _logger.LogError(ex, "Classification of receipt {ReceiptId} failed", _receiptId);
            StatusMessage = string.Empty;

            ErrorMessage =
                "We couldn't match the receipt items. Try matching again; if the problem continues, go back and scan the receipt again.";
        }
        finally
        {
            IsBusy = false;
            HasLoaded = true;
        }
    }

    private async Task<RetailerIdentificationResult?> IdentifyRetailerAsync(
        ReceiptOcrResult ocrResult,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _retailerIdentifier.IdentifyAsync(ocrResult, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Retailer identification is unavailable for receipt {ReceiptId}", _receiptId);
            return null;
        }
    }

    [RelayCommand]
    private Task RetryClassificationAsync(CancellationToken cancellationToken)
        => _ocrResult is null
            ? Task.CompletedTask
            : LoadAsync(_ocrResult, cancellationToken);

    // Suggestions only help with corrections, so a failure here is logged and the page still works.
    private async Task<IReadOnlyList<string>> LoadKnownIngredientsAsync(CancellationToken cancellationToken)
    {
        if (_knownIngredients is not null)
            return _knownIngredients;

        try
        {
            return _knownIngredients = await _suggestions.GetKnownIngredientNamesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Ingredient name suggestions are unavailable for receipt {ReceiptId}", _receiptId);
            return [];
        }
    }

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> LoadCandidatesAsync(
        IReadOnlyList<ReceiptIngredientEntry> entries, CancellationToken cancellationToken)
    {
        var uncertain = entries.Where(entry => entry.Status == ReceiptIngredientStatus.Uncertain).ToList();
        if (uncertain.Count == 0)
            return [];

        try
        {
            var candidates = await _suggestions.GetCandidatesAsync(
                uncertain.Select(entry => entry.ReceiptDescription).ToList(), cancellationToken);
            return uncertain
                .Zip(candidates, (entry, names) => (entry.EntryId, names))
                .ToDictionary(pair => pair.EntryId, pair => pair.names);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Ingredient candidates are unavailable for receipt {ReceiptId}", _receiptId);
            return [];
        }
    }

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> LoadExistingIngredientMatchesAsync(
        IReadOnlyList<ReceiptIngredientEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
            return [];

        try
        {
            var names = entries
                .Select(entry => entry.IngredientName ?? entry.SuggestedIngredientName ?? string.Empty)
                .ToList();
            var matches = await _suggestions.GetExistingIngredientMatchesAsync(names, cancellationToken);
            return entries
                .Zip(matches, (entry, pantryNames) => (entry.EntryId, pantryNames))
                .ToDictionary(pair => pair.EntryId, pair => pair.pantryNames);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Existing pantry matches are unavailable for receipt {ReceiptId}", _receiptId);
            return [];
        }
    }

    [RelayCommand]
    private void ConfirmAllSuggestions()
    {
        foreach (var item in Items.Where(item => item.NeedsDecision && item.HasName))
            item.ConfirmCommand.Execute(null);
    }

    private bool CanContinue() => HasItems && !IsBusy && !NeedsConfirmation && !Items.Any(item => item.HasQuantityError);

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void Continue()
    {
        ErrorMessage = string.Empty;

        if (Items.Any(item => item.IncludeInInventory && !item.HasName))
        {
            ErrorMessage = "Every item you're adding needs an ingredient name.";
            return;
        }

        var entries = Items.Select(item => item.ToEntry()).ToList();
        var errors = entries.SelectMany(ReceiptContractValidation.ValidateIngredient).ToList();
        if (errors.Count > 0)
        {
            _logger.LogError("Reviewed entries for receipt {ReceiptId} failed INT-02 validation: {Errors}",
                _receiptId, string.Join("; ", errors));
            ErrorMessage = "Some items couldn't be prepared for import. Please check them and try again.";
            return;
        }

        _logger.LogInformation("Receipt {ReceiptId} classification reviewed: {EntryCount} entries, {SelectedCount} selected",
            _receiptId, entries.Count, entries.Count(entry => entry.IncludeInInventory));
        _navigation.NavigateTo<ReceiptImportReviewViewModel>(new ClassifiedReceipt(_receiptId, entries, _retailer));
    }

    [RelayCommand]
    private void GoBack() => _navigation.GoBack();

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
        {
            OnPropertyChanged(nameof(IsEmpty));
            ContinueCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null) foreach (ClassifiedIngredientItemViewModel item in e.OldItems) item.PropertyChanged -= OnItemPropertyChanged;
        if (e.NewItems is not null) foreach (ClassifiedIngredientItemViewModel item in e.NewItems) item.PropertyChanged += OnItemPropertyChanged;
        if (e.Action == NotifyCollectionChangedAction.Reset)
            OnPropertyChanged(nameof(IsEmpty));
        NotifySummaryChanged();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => NotifySummaryChanged();

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ConfirmationCount));
        OnPropertyChanged(nameof(NeedsConfirmation));
        OnPropertyChanged(nameof(ConfirmationTitle));
        OnPropertyChanged(nameof(SummaryText));
        ContinueCommand.NotifyCanExecuteChanged();
    }
}
