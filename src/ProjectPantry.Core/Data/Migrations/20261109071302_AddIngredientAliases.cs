using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIngredientAliases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IngredientAliases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    NormalizedKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    IngredientName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    Store = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IngredientAliases", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IngredientAliases_NormalizedKey_NoStore",
                table: "IngredientAliases",
                column: "NormalizedKey",
                unique: true,
                filter: "\"Store\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_IngredientAliases_NormalizedKey_Store",
                table: "IngredientAliases",
                columns: new[] { "NormalizedKey", "Store" },
                unique: true,
                filter: "\"Store\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IngredientAliases");
        }
    }
}
