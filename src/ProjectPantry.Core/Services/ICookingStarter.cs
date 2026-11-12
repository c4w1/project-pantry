using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

public enum CookingStartStatus
{
    /// <summary>A new session was created, stored and shown.</summary>
    Started,

    /// <summary>The same recipe was already in progress; its step position was kept.</summary>
    Resumed,

    /// <summary>The draft failed INT-05 validation. Nothing was stored.</summary>
    InvalidRecipe,

    /// <summary>A different recipe is in progress. Re-call with discardExisting: true to replace it.</summary>
    SessionInProgress,

    /// <summary>The session is stored but its destination page does not exist yet.</summary>
    NavigationUnavailable
}

public sealed record CookingStartResult(
    CookingStartStatus Status,
    Guid? SessionId = null,
    IReadOnlyList<string>? Errors = null,
    string? BlockingRecipeTitle = null)
{
    public bool IsStarted => Status is CookingStartStatus.Started or CookingStartStatus.Resumed;

    public IReadOnlyList<string> ValidationErrors => Errors ?? [];
}

/// <summary>
/// COOK-01. The single entry point into the cooking lane, so every recipe surface starts a session
/// the same way and the <c>SessionId</c> is minted in exactly one place.
/// </summary>
public interface ICookingStarter
{
    /// <summary>Starts cooking mode (COOK-02…05) for a recipe.</summary>
    CookingStartResult StartCooking(CookingSessionDraft draft, bool discardExisting = false);

    /// <summary>
    /// Mints a session and goes straight to the COOK-08 confirmation, skipping cooking mode
    /// (team answer #5). The deduction path is otherwise identical, including COOK-09.
    /// </summary>
    CookingStartResult MarkAsCooked(CookingSessionDraft draft, bool discardExisting = false);
}