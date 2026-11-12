using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Holds the one in-flight cooking session. Registered as a singleton because view models are
/// transient: navigating away from cooking mode and back must not restart the recipe at step 1.
/// This is deliberately not a cache and must not grow into one.
/// </summary>
public interface ICookingSessionStore
{
    CookingSessionRequest? Current { get; }

    /// <summary>One-based, clamped to the current session's steps. 1 when there are no steps.</summary>
    int CurrentStepNumber { get; }

    bool IsCurrentApplied { get; }

    /// <summary>Raised after any mutation, so a reattaching view model can refresh.</summary>
    event EventHandler? Changed;

    /// <summary>Replaces the current session. Throws <see cref="ArgumentException"/> on a contract violation.</summary>
    void Start(CookingSessionRequest session);

    /// <summary>Returns the stored session when the id matches, otherwise null.</summary>
    CookingSessionRequest? Get(Guid sessionId);

    void UpdateStep(int stepNumber);

    void MarkApplied(Guid sessionId);

    bool WasApplied(Guid sessionId);

    void Clear();
}