// src/ProjectPantry.Core/Services/INavigationService.cs
namespace ProjectPantry.Core.Services;

/// <summary>
/// Navigation contract consumed by ViewModels. Deliberately contains no WinUI types
/// (no Frame, no Page) so ProjectPantry.Core still builds and tests on Linux/macOS.
/// The implementation lives in ProjectPantry.App because it holds the shell Frame.
/// </summary>
public interface INavigationService
{
    /// <summary>True when there is at least one entry on the back stack.</summary>
    bool CanGoBack { get; }

    /// <summary>ViewModel type of the destination currently shown in the shell frame.</summary>
    Type? CurrentViewModelType { get; }

    /// <summary>Raised after a navigation completes, with the destination ViewModel type.</summary>
    event EventHandler<Type>? Navigated;

    /// <summary>
    /// Navigate to the page registered for <typeparamref name="TViewModel"/>.
    /// Returns false if the request was a no-op (same destination, same parameter).
    /// </summary>
    bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class;

    /// <summary>Non-generic overload, for callers that only have a <see cref="Type"/>.</summary>
    bool NavigateTo(Type viewModelType, object? parameter = null);

    /// <summary>Pops the back stack. Returns false when there is nothing to go back to.</summary>
    bool GoBack();
}

/// <summary>
/// Optional. Implement on a ViewModel that needs the navigation parameter
/// (e.g. PAN-09 passing an ingredient id into the detail view). Pages forward
/// the parameter from OnNavigatedTo; the ViewModel never touches WinUI event args.
/// </summary>
public interface INavigationAware
{
    void OnNavigatedTo(object? parameter);
}
