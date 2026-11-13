using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCookedMealLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CookedMealLedger",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RecipeId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    AppliedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DeductionsJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CookedMealLedger", x => x.SessionId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CookedMealLedger_RecipeId",
                table: "CookedMealLedger",
                column: "RecipeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CookedMealLedger");
        }
    }
}
