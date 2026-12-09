using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddIndexesForPerformance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_Date_RelatedAccountId",
                table: "TreasuryTransactions",
                columns: new[] { "Date", "RelatedAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_Date_ClientId",
                table: "Transactions",
                columns: new[] { "Date", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_TransactionNumber_PaymentDate",
                table: "SupplierPayments",
                columns: new[] { "TransactionNumber", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_InvoiceNumber_InvoiceDate",
                table: "PurchaseInvoices",
                columns: new[] { "InvoiceNumber", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Clients_ClientCode",
                table: "Clients",
                column: "ClientCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TreasuryTransactions_Date_RelatedAccountId",
                table: "TreasuryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_Date_ClientId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_TransactionNumber_PaymentDate",
                table: "SupplierPayments");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_InvoiceNumber_InvoiceDate",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_Clients_ClientCode",
                table: "Clients");
        }
    }
}
