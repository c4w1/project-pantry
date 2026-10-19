using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectPantry.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseHistoryLineOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OcrLineSequenceNumber",
                table: "PurchaseHistory",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseHistory_ReceiptId_ImportId_OcrLineSequenceNumber",
                table: "PurchaseHistory",
                columns: new[] { "ReceiptId", "ImportId", "OcrLineSequenceNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PurchaseHistory_ReceiptId_ImportId_OcrLineSequenceNumber",
                table: "PurchaseHistory");

            migrationBuilder.DropColumn(
                name: "OcrLineSequenceNumber",
                table: "PurchaseHistory");
        }
    }
}
