using Microsoft.Extensions.Logging;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Core.Services;

public sealed class CookingNavigator : ICookingNavigator
{
    private readonly INavigationService _navigation;
    private readonly ILogger<CookingNavigator> _logger;

    public CookingNavigator(INavigationService navigation, ILogger<CookingNavigator> logger)
    {
        _navigation = navigation;
        _logger = logger;
    }

    public bool GoToCookingMode(Guid sessionId) =>
        _navigation.NavigateTo<CookingModeViewModel>(sessionId);

    public bool GoToFinishCooking(Guid sessionId)
    {
        // TODO (COOK-08): _navigation.NavigateTo<FinishCookingViewModel>(sessionId);
        // Until the confirmation sheet exists there is nowhere to send a direct mark-as-cooked
        // session. The session is still minted and stored, so nothing is lost when COOK-08 lands.
        _logger.LogWarning(
            "The finish-cooking confirmation is not available yet; session {SessionId} was started but not shown (COOK-08)",
            sessionId);

        return false;
    }
}