using CommunityToolkit.Mvvm.ComponentModel;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// One row of the finish-cooking dialog: a tick box ("I used this") and the amount used. The unit is
/// the recipe's and is fixed. Rows start ticked at the recipe's amount, except optional ingredients,
/// which start unticked (<see cref="RecipeIngredientRequirement.IsIncludedByDefault"/>).
/// </summary>
public partial class ConsumptionLineViewModel : ObservableObject
{
    public ConsumptionLineViewModel(RecipeIngredientRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);

        if (requirement.Quantity is not { } quantity || requirement.Unit is not { } unit)
        {
            throw new ArgumentException(
                "Only an ingredient with an amount and unit can be deducted.", nameof(requirement));
        }

        SequenceNumber = requirement.SequenceNumber;
        IngredientName = requirement.IngredientName;
        DisplayText = requirement.DisplayText;
        Unit = unit;
        PlannedQuantity = quantity;

        IsUsed = requirement.IsIncludedByDefault;
        QuantityUsed = (double)quantity;
    }

    public int SequenceNumber { get; }

    public string IngredientName { get; }

    /// <summary>The recipe's own wording, e.g. "2 cups shredded cheddar". Shown as context, never parsed.</summary>
    public string DisplayText { get; }

    public MeasurementUnit Unit { get; }

    public string UnitLabel => Unit.ToString();

    public decimal PlannedQuantity { get; }

    public string RecipeAmountText => $"Recipe: {DisplayText}";

    public string AmountAutomationName => $"Amount of {IngredientName} used, in {UnitLabel}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveQuantity))]
    public partial bool IsUsed { get; set; }

    /// <summary>
    /// Bound to a <c>NumberBox</c>, so it is a <see cref="double"/> and is NaN while the box is empty.
    /// Read <see cref="EffectiveQuantity"/>, not this, to know what will be deducted.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveQuantity))]
    public partial double QuantityUsed { get; set; }

    /// <summary>
    /// What will actually be deducted: zero when unticked, empty, negative or not a number, otherwise
    /// the amount capped and rounded to the app's quantity precision.
    /// </summary>
    public decimal EffectiveQuantity
    {
        get
        {
            if (!IsUsed)
            {
                return 0m;
            }

            var value = QuantityUsed;

            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0d)
            {
                return 0m;
            }

            var capped = Math.Min(value, (double)CookingConsumptionValidation.MaxQuantity);

            return Math.Round((decimal)capped, CookingDefaults.QuantityPrecision, MidpointRounding.AwayFromZero);
        }
    }
}
