using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ImportId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptDescription = table.Column<string>(type: "TEXT", nullable: false),
                    IngredientName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                    ClassificationStatus = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    ProductIdentifier = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Quantity = table.Column<decimal>(type: "TEXT", nullable: true),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    PurchaseDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    RetailerName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IngredientId = table.Column<int>(type: "INTEGER", nullable: true),
                    InventoryItemId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseHistory", x => x.Id);
                    table.CheckConstraint("CK_PurchaseHistory_Quantity_Positive", "\"Quantity\" IS NULL OR \"Quantity\" > 0");
                    table.CheckConstraint("CK_PurchaseHistory_Quantity_Unit_Pair", "(\"Quantity\" IS NULL AND \"Unit\" IS NULL) OR (\"Quantity\" IS NOT NULL AND \"Unit\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PurchaseHistory_Ingredients_IngredientId",
                        column: x => x.IngredientId,
                        principalTable: "Ingredients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PurchaseHistory_Inventory_InventoryItemId",
                        column: x => x.InventoryItemId,
                        principalTable: "Inventory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_ImportId_EntryId",
                table: "PurchaseHistory",
                columns: new[] { "ImportId", "EntryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_IngredientId",
                table: "PurchaseHistory",
                column: "IngredientId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_InventoryItemId",
                table: "PurchaseHistory",
                column: "InventoryItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_ReceiptId",
                table: "PurchaseHistory",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_PurchaseDate",
                table: "PurchaseHistory",
                column: "PurchaseDate");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseHistory");
        }
    }
}
