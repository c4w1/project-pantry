using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>Records navigation so a ViewModel test can check where it went.</summary>
internal sealed class FakeNavigationService : INavigationService
{
    public List<(Type ViewModelType, object? Parameter)> Calls { get; } = [];

    public int GoBackCalls { get; private set; }

    public bool CanGoBack => true;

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
        GoBackCalls++;
        return true;
    }
}
