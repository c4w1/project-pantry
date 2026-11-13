using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// The only database write in the cooking lane. Deducts what the user confirmed from the pantry,
/// all or nothing, once per cooking session.
/// </summary>
public interface ICookingConsumptionService
{
    /// <summary>
    /// Deducts each entry from matching pantry rows (same ingredient, same unit), soonest expiration
    /// first. An entry larger than the pantry holds takes everything there is and the rest is ignored;
    /// rows are left at zero, never deleted. Nothing is written unless everything succeeds.
    /// Cancelling the token throws <see cref="OperationCanceledException"/> and writes nothing.
    /// </summary>
    Task<CookingConsumptionResult> ApplyAsync(
        CookingConsumptionConfirmation confirmation,
        CancellationToken cancellationToken = default);
}
