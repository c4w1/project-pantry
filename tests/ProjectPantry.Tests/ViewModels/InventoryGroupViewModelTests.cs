using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class InventoryGroupViewModelTests
{
    [Fact]
    public void NoExpirationDate_HasNoExpirationWarning()
    {
        var group =
            CreateGroup(
                expirationDate: null);

        Assert.Null(
            group.EarliestExpirationDate);

        Assert.False(
            group.HasExpirationDate);

        Assert.False(
            group.IsExpired);

        Assert.False(
            group.IsExpiringSoon);

        Assert.Equal(
            string.Empty,
            group.ExpirationStatusText);
    }

    [Fact]
    public void PastExpirationDate_IsMarkedExpired()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var expiration =
            today.AddDays(-1);

        var group =
            CreateGroup(
                expiration);

        Assert.True(
            group.HasExpirationDate);

        Assert.True(
            group.IsExpired);

        Assert.False(
            group.IsExpiringSoon);

        Assert.Contains(
            "Past due",
            group.ExpirationStatusText);

        Assert.Contains(
            expiration.ToString("d"),
            group.ExpirationStatusText);
    }

    [Fact]
    public void ExpiringToday_IsMarkedUseSoon()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var group =
            CreateGroup(
                today);

        Assert.False(
            group.IsExpired);

        Assert.True(
            group.IsExpiringSoon);

        Assert.Contains(
            "Use soon",
            group.ExpirationStatusText);

        Assert.Contains(
            "expires today",
            group.ExpirationStatusText);
    }

    [Fact]
    public void ExpiringWithinThreshold_IsMarkedUseSoon()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var expiration =
            today.AddDays(
                RecipePromptBuilder.ExpiringSoonDays);

        var group =
            CreateGroup(
                expiration);

        Assert.False(
            group.IsExpired);

        Assert.True(
            group.IsExpiringSoon);

        Assert.Contains(
            "Use soon",
            group.ExpirationStatusText);

        Assert.Contains(
            $"expires in {RecipePromptBuilder.ExpiringSoonDays} days",
            group.ExpirationStatusText);
    }

    [Fact]
    public void ExpirationBeyondThreshold_IsNormalExpiration()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var expiration =
            today.AddDays(
                RecipePromptBuilder.ExpiringSoonDays + 1);

        var group =
            CreateGroup(
                expiration);

        Assert.False(
            group.IsExpired);

        Assert.False(
            group.IsExpiringSoon);

        Assert.Equal(
            $"Expires {expiration:d}",
            group.ExpirationStatusText);
    }

    [Fact]
    public void GroupUsesEarliestExpirationDate()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var ingredient =
            new IngredientEntity
            {
                Id = 1,
                Name = "Milk"
            };

        var later =
            new InventoryItemEntity
            {
                Id = 1,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    1,
                Unit =
                    MeasurementUnit.Liter,
                ExpirationDate =
                    today.AddDays(10)
            };

        var sooner =
            new InventoryItemEntity
            {
                Id = 2,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    2,
                Unit =
                    MeasurementUnit.Liter,
                ExpirationDate =
                    today.AddDays(2)
            };

        var group =
            new InventoryGroupViewModel(
                [later, sooner]);

        Assert.Equal(
            today.AddDays(2),
            group.EarliestExpirationDate);

        Assert.True(
            group.IsExpiringSoon);

        Assert.Equal(
            3,
            group.TotalQuantity);
    }

    [Fact]
    public void GroupIgnoresMissingExpirationWhenFindingEarliestDate()
    {
        var today =
            DateOnly.FromDateTime(
                DateTime.Today);

        var ingredient =
            new IngredientEntity
            {
                Id = 1,
                Name = "Eggs"
            };

        var withoutDate =
            new InventoryItemEntity
            {
                Id = 1,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    6,
                Unit =
                    MeasurementUnit.Count
            };

        var withDate =
            new InventoryItemEntity
            {
                Id = 2,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    6,
                Unit =
                    MeasurementUnit.Count,
                ExpirationDate =
                    today.AddDays(2)
            };

        var group =
            new InventoryGroupViewModel(
                [withoutDate, withDate]);

        Assert.Equal(
            today.AddDays(2),
            group.EarliestExpirationDate);

        Assert.True(
            group.IsExpiringSoon);
    }

    [Fact]
    public void QuantityAtLowStockThreshold_IsMarkedLowStock()
    {
        var ingredient =
            new IngredientEntity
            {
                Id = 1,
                Name = "Milk"
            };

        var item =
            new InventoryItemEntity
            {
                Id = 1,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    InventoryGroupViewModel.LowStockThreshold,
                Unit =
                    MeasurementUnit.Liter
            };

        var group =
            new InventoryGroupViewModel(
                [item]);

        Assert.True(
            group.IsLowStock);

        Assert.Equal(
            "Low stock",
            group.LowStockStatusText);
    }

    [Fact]
    public void QuantityAboveLowStockThreshold_IsNotMarkedLowStock()
    {
        var ingredient =
            new IngredientEntity
            {
                Id = 1,
                Name = "Eggs"
            };

        var item =
            new InventoryItemEntity
            {
                Id = 1,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    12,
                Unit =
                    MeasurementUnit.Count
            };

        var group =
            new InventoryGroupViewModel(
                [item]);

        Assert.False(
            group.IsLowStock);

        Assert.Equal(
            string.Empty,
            group.LowStockStatusText);
    }

    private static InventoryGroupViewModel
        CreateGroup(
            DateOnly? expirationDate)
    {
        var ingredient =
            new IngredientEntity
            {
                Id = 1,
                Name = "Milk"
            };

        var item =
            new InventoryItemEntity
            {
                Id = 1,
                IngredientId =
                    ingredient.Id,
                Ingredient =
                    ingredient,
                Quantity =
                    2,
                Unit =
                    MeasurementUnit.Liter,
                ExpirationDate =
                    expirationDate,
                StorageLocation =
                    StorageLocation.Fridge
            };

        return new InventoryGroupViewModel(
            [item]);
    }
}