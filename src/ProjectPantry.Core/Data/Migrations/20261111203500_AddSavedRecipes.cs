using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ProjectPantry.Core.Data;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <summary>Adds local persistence for user-saved generated recipes.</summary>
    [DbContext(typeof(PantryDbContext))]
    [Migration("20261111203500_AddSavedRecipes")]
    public partial class AddSavedRecipes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SavedRecipes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    RecipeJson = table.Column<string>(type: "TEXT", nullable: false),
                    SavedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedRecipes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SavedRecipes_SavedAt",
                table: "SavedRecipes",
                column: "SavedAt");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "SavedRecipes");
        }
    }
}
