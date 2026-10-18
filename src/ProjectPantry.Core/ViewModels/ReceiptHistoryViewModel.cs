using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Receipt-history browser backed by locally persisted purchase records.</summary>
public partial class ReceiptHistoryViewModel : ViewModelBase, INavigationAware
{
    private readonly IPurchaseHistoryRepository _purchaseHistoryRepository;
    private int _loadGeneration;

    public ReceiptHistoryViewModel(IPurchaseHistoryRepository purchaseHistoryRepository)
    {
        ArgumentNullException.ThrowIfNull(purchaseHistoryRepository);
        _purchaseHistoryRepository = purchaseHistoryRepository;
        Title = "Receipt History";
    }

    [ObservableProperty]
    private ObservableCollection<ReceiptHistorySummaryViewModel> receipts = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedReceipt))]
    private ReceiptHistorySummaryViewModel? selectedReceipt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private string errorMessage = string.Empty;

    public bool HasReceipts => Receipts.Count > 0;
    public bool HasSelectedReceipt => SelectedReceipt is not null;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsEmpty => !IsBusy && !HasError && !HasReceipts;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var loadGeneration = Interlocked.Increment(ref _loadGeneration);
        IsBusy = true;
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(IsEmpty));

        try
        {
            var selectedImportId = SelectedReceipt?.ImportId;
            var records = await _purchaseHistoryRepository.GetAllAsync(cancellationToken);
            var multipleImports = records.GroupBy(record => record.ReceiptId)
                .Where(group => group.Select(record => record.ImportId).Distinct().Skip(1).Any())
                .Select(group => group.Key)
                .ToHashSet();
            var summaries = records
                .GroupBy(record => new { record.ReceiptId, record.ImportId })
                .Select(group => new ReceiptHistorySummaryViewModel(
                    group.Key.ReceiptId,
                    group.Key.ImportId,
                    group,
                    multipleImports.Contains(group.Key.ReceiptId)))
                .OrderByDescending(summary => summary.PurchaseDate)
                .ThenBy(summary => summary.ReceiptId)
                .ThenBy(summary => summary.ImportId)
                .ToArray();

            if (loadGeneration != Volatile.Read(ref _loadGeneration))
                return;

            Receipts = new ObservableCollection<ReceiptHistorySummaryViewModel>(summaries);
            SelectedReceipt = selectedImportId is Guid id
                ? Receipts.FirstOrDefault(receipt => receipt.ImportId == id) ?? Receipts.FirstOrDefault()
                : Receipts.FirstOrDefault();
            OnPropertyChanged(nameof(HasReceipts));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (loadGeneration == Volatile.Read(ref _loadGeneration))
                ErrorMessage = "Receipt history could not be loaded. Please try again.";
        }
        finally
        {
            if (loadGeneration == Volatile.Read(ref _loadGeneration))
            {
                IsBusy = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public void OnNavigatedTo(object? parameter)
        => _ = LoadAsync();

    [RelayCommand]
    private async Task RefreshAsync()
        => await LoadAsync();
}