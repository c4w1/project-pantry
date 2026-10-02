// tests/ProjectPantry.Tests/ViewModels/DashboardViewModelTests.cs
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>
/// Constructed directly with a fake, never through the DI container, per CONTRIBUTING.
/// These run on any OS — that is the whole reason DashboardViewModel lives in Core.
/// </summary>
public class DashboardViewModelTests
{
    // ---- Fake -------------------------------------------------------------
    // Hand-rolled rather than a mocking library: the interface is tiny and a fake
    // with a recorded call list reads better in a failure message than a mock
    // verification error.
    private sealed class FakeNavigationService : INavigationService
    {
        public List<(Type ViewModelType, object? Parameter)> Calls { get; } = new();

        public bool CanGoBack { get; set; }
        public Type? CurrentViewModelType { get; private set; }
        public event EventHandler<Type>? Navigated;

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
            => NavigateTo(typeof(TViewModel), parameter);

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            Calls.Add((viewModelType, parameter));
            CurrentViewModelType = viewModelType;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack()
        {
            if (!CanGoBack) return false;
            CanGoBack = false;
            return true;
        }
    }

    private static DashboardViewModel CreateSut(out FakeNavigationService nav)
    {
        nav = new FakeNavigationService();
        return new DashboardViewModel(nav);
    }

    // ---- Construction -----------------------------------------------------

    [Fact]
    public void Constructor_NullNavigation_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DashboardViewModel(null!));
    }

    [Fact]
    public void NewViewModel_StartsInEmptyState()
    {
        var sut = CreateSut(out _);

        Assert.Equal(0, sut.TotalIngredients);
        Assert.Equal(0, sut.ItemsLowInStock);
        Assert.Equal(0, sut.ItemsExpiringSoon);
        Assert.True(sut.IsPantryEmpty);
        Assert.False(sut.HasInventory);
    }

    // ---- Summary properties ----------------------------------------------

    [Fact]
    public void TotalIngredients_RaisesPropertyChanged()
    {
        var sut = CreateSut(out _);
        var raised = new List<string?>();
        sut.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        sut.TotalIngredients = 12;

        Assert.Contains(nameof(DashboardViewModel.TotalIngredients), raised);
    }

    [Fact]
    public void TotalIngredients_AlsoNotifiesComputedEmptyStateProperties()
    {
        // Guards the easy-to-miss bug: IsPantryEmpty / HasInventory are plain
        // computed properties, so without the explicit OnPropertyChanged calls the
        // empty-state block never swaps out and Home looks broken after data loads.
        var sut = CreateSut(out _);
        var raised = new List<string?>();
        sut.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        sut.TotalIngredients = 3;

        Assert.Contains(nameof(DashboardViewModel.IsPantryEmpty), raised);
        Assert.Contains(nameof(DashboardViewModel.HasInventory), raised);
    }

    [Theory]
    [InlineData(0, true,  false)]
    [InlineData(1, false, true)]
    [InlineData(99, false, true)]
    public void EmptyState_TracksTotalIngredients(int total, bool expectedEmpty, bool expectedHasInventory)
    {
        var sut = CreateSut(out _);

        sut.TotalIngredients = total;

        Assert.Equal(expectedEmpty, sut.IsPantryEmpty);
        Assert.Equal(expectedHasInventory, sut.HasInventory);
    }

    [Fact]
    public void LowStockAndExpiring_AreIndependentOfEmptyState()
    {
        var sut = CreateSut(out _);

        sut.ItemsLowInStock = 4;
        sut.ItemsExpiringSoon = 2;

        Assert.Equal(4, sut.ItemsLowInStock);
        Assert.Equal(2, sut.ItemsExpiringSoon);
        Assert.True(sut.IsPantryEmpty);   // still zero ingredients tracked
    }

    // ---- Commands ---------------------------------------------------------

    [Fact]
    public void GoToPantryCommand_NavigatesToInventoryViewModel()
    {
        var sut = CreateSut(out var nav);

        sut.GoToPantryCommand.Execute(null);

        var call = Assert.Single(nav.Calls);
        Assert.Equal(typeof(InventoryViewModel), call.ViewModelType);
        Assert.Null(call.Parameter);
    }

    [Fact]
    public void GoToSettingsCommand_NavigatesToSettingsViewModel()
    {
        var sut = CreateSut(out var nav);

        sut.GoToSettingsCommand.Execute(null);

        var call = Assert.Single(nav.Calls);
        Assert.Equal(typeof(SettingsViewModel), call.ViewModelType);
    }

    [Fact]
    public void Commands_NavigateByViewModelType_NotPageType()
    {
        // The architectural assertion: a ViewModel must never hand a Page type to
        // the navigation service. Page types live in the App project, which Core
        // cannot reference — if this ever changes shape, Core stops building on
        // Linux. Asserting the namespace catches it as a test failure first.
        var sut = CreateSut(out var nav);

        sut.GoToPantryCommand.Execute(null);
        sut.GoToSettingsCommand.Execute(null);

        Assert.All(nav.Calls, c =>
            Assert.StartsWith("ProjectPantry.Core.ViewModels", c.ViewModelType.Namespace));
    }

    [Fact]
    public void BothCommands_CanExecuteWithoutParameters()
    {
        var sut = CreateSut(out _);

        Assert.True(sut.GoToPantryCommand.CanExecute(null));
        Assert.True(sut.GoToSettingsCommand.CanExecute(null));
    }

    // ---- Navigation lifecycle --------------------------------------------

    [Fact]
    public void OnNavigatedTo_DoesNotThrowAndDoesNotNavigate()
    {
        // Refresh() is currently a no-op seam. This test exists so that when DB-07
        // fills it in, an accidental navigation or an unhandled exception on the
        // refresh path fails here rather than at app startup.
        var sut = CreateSut(out var nav);

        sut.OnNavigatedTo(null);
        sut.OnNavigatedTo(42);

        Assert.Empty(nav.Calls);
    }

    [Fact]
    public void ViewModel_ImplementsINavigationAware()
    {
        var sut = CreateSut(out _);
        Assert.IsAssignableFrom<INavigationAware>(sut);
    }
}
