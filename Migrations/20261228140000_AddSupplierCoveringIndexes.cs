using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierCoveringIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // خطة 4 — مهمة 81 (موجة لاحقة): فهارس مغطية
            // لتجميعات أرصدة الموردين في CashFlowForecastService
            // (فواتير المكتب لكل مورد: مجموع وأقدم تاريخ،
            // ودفعات كل مورد بفلتر الفاتورة المرتبطة). إضافية
            // فقط: لا حذف ولا تعديل جدول/عمود، والرجوع حذف
            // الفهرسين. القياس الوهمي في
            // docs/PLAN4-TASKS-78-81-MEASUREMENT.md (موجة 3).
            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_Payer_Supplier_Total_Date",
                table: "PurchaseInvoices",
                columns: new[]
                {
                    "Payer", "SupplierOrContractorId",
                    "TotalAmount", "InvoiceDate"
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_Supplier_Invoice_Amount",
                table: "SupplierPayments",
                columns: new[]
                {
                    "SupplierOrContractorId", "PurchaseInvoiceId",
                    "Amount"
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_Payer_Supplier_Total_Date",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_Supplier_Invoice_Amount",
                table: "SupplierPayments");
        }
    }
}
