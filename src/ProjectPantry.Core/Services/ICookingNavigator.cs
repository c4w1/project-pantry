namespace ProjectPantry.Core.Services;

/// <summary>Where a started cooking session goes. One implementation, App-agnostic, Core-side.</summary>
public interface ICookingNavigator
{
    /// <summary>COOK-02 cooking mode. False when the destination is not available yet.</summary>
    bool GoToCookingMode(Guid sessionId);

    /// <summary>COOK-08 confirmation, entered directly for a mark-as-cooked session (team answer #5).</summary>
    bool GoToFinishCooking(Guid sessionId);
}