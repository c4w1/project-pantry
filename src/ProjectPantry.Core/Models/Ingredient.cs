using System.ComponentModel.DataAnnotations;

namespace ProjectPantry.Core.Models;

public sealed class Ingredient
{
    public Guid Id { get; init; } = Guid.NewGuid();

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;
}