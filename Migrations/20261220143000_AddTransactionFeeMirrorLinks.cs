using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionFeeMirrorLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // روابط ناعمة لمرايا أتعاب مصروف الموقع وتسوية تقريب
            // العقد (إصلاح اختبار قطعة 278): عمودان جديدان فارغان
            // وفهرسان فريدان جزئيان، بلا مساس بأي حركة قائمة.
            // SupervisionFeeAccrual = 13 في TransactionType.
            migrationBuilder.AddColumn<int>(
                name: "SiteProjectExpenseId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SupervisionContractId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SiteProjectExpenseId",
                table: "Transactions",
                column: "SiteProjectExpenseId",
                unique: true,
                filter: "\"Type\" = 13 AND \"SiteProjectExpenseId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SupervisionContractId",
                table: "Transactions",
                column: "SupervisionContractId",
                unique: true,
                filter: "\"Type\" = 13 AND \"SupervisionContractId\" IS NOT NULL " +
                        "AND \"SiteProjectExpenseId\" IS NULL " +
                        "AND \"PurchaseInvoiceId\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_SiteProjectExpenseId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_SupervisionContractId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SiteProjectExpenseId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SupervisionContractId",
                table: "Transactions");
        }
    }
}
