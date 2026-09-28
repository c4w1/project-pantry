using System.ComponentModel.DataAnnotations;

namespace ProjectPantry.Core.Models;

/// <summary>
/// A kind of ingredient that can be tracked in the pantry.
/// </summary>
public sealed class Ingredient
{
    /// <summary>Unique identifier for this ingredient.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Name used to identify the ingredient.</summary>
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;
}