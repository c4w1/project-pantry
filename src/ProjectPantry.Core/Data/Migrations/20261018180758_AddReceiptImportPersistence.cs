using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptImportPersistence : Migration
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
                    RetailerName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseHistory", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptImportLedger",
                columns: table => new
                {
                    ImportId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptImportLedger", x => x.ImportId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_ImportId_EntryId",
                table: "PurchaseHistory",
                columns: new[] { "ImportId", "EntryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_PurchaseDate",
                table: "PurchaseHistory",
                column: "PurchaseDate");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_ReceiptId",
                table: "PurchaseHistory",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptImportLedger_ReceiptId",
                table: "ReceiptImportLedger",
                column: "ReceiptId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseHistory");

            migrationBuilder.DropTable(
                name: "ReceiptImportLedger");
        }
    }
}
