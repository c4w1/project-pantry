using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-06. Maps purchased products to generalized pantry ingredients. The batch shape lets a
/// remote implementation (for example an AI provider) classify a whole receipt in one request;
/// swapping implementations is one registration in App.xaml.cs.
/// </summary>
public interface IIngredientClassifier
{
    /// <summary>Returns exactly one classification per product, in the same order.</summary>
    Task<IReadOnlyList<IngredientClassification>> ClassifyAsync(
        IReadOnlyList<ProductClassificationRequest> products,
        CancellationToken cancellationToken = default);
}
