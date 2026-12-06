using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

public sealed class CookingStarter : ICookingStarter
{
    private readonly ICookingSessionStore _sessions;
    private readonly ICookingNavigator _navigator;
    private readonly ILogger<CookingStarter> _logger;

    public CookingStarter(
        ICookingSessionStore sessions,
        ICookingNavigator navigator,
        ILogger<CookingStarter> logger)
    {
        _sessions = sessions;
        _navigator = navigator;
        _logger = logger;
    }

    public CookingStartResult StartCooking(CookingSessionDraft draft, bool discardExisting = false) =>
        Start(draft, CookingSessionOrigin.CookingMode, discardExisting);

    public CookingStartResult MarkAsCooked(CookingSessionDraft draft, bool discardExisting = false) =>
        Start(draft, CookingSessionOrigin.DirectMarkAsCooked, discardExisting);

    private CookingStartResult Start(
        CookingSessionDraft draft,
        CookingSessionOrigin origin,
        bool discardExisting)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var errors = CookingContractValidation.ValidateDraft(draft, origin);

        if (errors.Count > 0)
        {
            // Recipe id only: a recipe title can be AI-generated text and has no place in a log line.
            _logger.LogWarning(
                "Cooking could not be started for recipe {RecipeId}: {ErrorCount} contract violations",
                draft.RecipeId, errors.Count);

            return new CookingStartResult(CookingStartStatus.InvalidRecipe, Errors: errors);
        }

        var current = _sessions.Current;

        if (current is not null && !_sessions.WasApplied(current.SessionId))
        {
            // Same recipe, still unapplied: resume rather than mint a second session for the same
            // cook. Minting a new id here would throw away the step position and leave an orphaned
            // session that COOK-09 can never reconcile.
            if (current.RecipeId == draft.RecipeId && !discardExisting)
            {
                var resumed = Navigate(current);

                _logger.LogInformation(
                    "Resumed cooking session {SessionId} for recipe {RecipeId}",
                    current.SessionId, current.RecipeId);

                return resumed.Status == CookingStartStatus.NavigationUnavailable
                    ? resumed with { SessionId = current.SessionId }
                    : new CookingStartResult(CookingStartStatus.Resumed, current.SessionId);
            }

            // A different recipe is in flight. Discarding it silently is the kind of state loss
            // that generates bug reports, so the caller has to ask for it explicitly.
            if (current.RecipeId != draft.RecipeId && !discardExisting)
            {
                _logger.LogInformation(
                    "Start cooking blocked for recipe {RecipeId}: session {SessionId} is still in progress",
                    draft.RecipeId, current.SessionId);

                return new CookingStartResult(
                    CookingStartStatus.SessionInProgress,
                    BlockingRecipeTitle: current.RecipeTitle);
            }
        }

        // COOK-09: minted once, here, at the earliest point. Never at confirm time, never per
        // navigation, and never again to retry a failed apply.
        var session = CookingSessionRequest.FromDraft(Guid.NewGuid(), draft, origin);

        _sessions.Start(session);

        var navigation = Navigate(session);

        return navigation.Status == CookingStartStatus.NavigationUnavailable
            ? navigation with { SessionId = session.SessionId }
            : new CookingStartResult(CookingStartStatus.Started, session.SessionId);
    }

    private CookingStartResult Navigate(CookingSessionRequest session)
    {
        var navigated = session.Origin == CookingSessionOrigin.DirectMarkAsCooked
            ? _navigator.GoToFinishCooking(session.SessionId)
            : _navigator.GoToCookingMode(session.SessionId);

        return navigated
            ? new CookingStartResult(CookingStartStatus.Started, session.SessionId)
            : new CookingStartResult(CookingStartStatus.NavigationUnavailable, session.SessionId);
    }
}