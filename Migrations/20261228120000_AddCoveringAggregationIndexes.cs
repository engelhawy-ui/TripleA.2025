using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddCoveringAggregationIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // خطة 4 — مهمة 81: فهارس مغطية (covering) لتجميعات
            // الأرصدة وميزان المراجعة. إضافية فقط: لا حذف ولا
            // تعديل جدول/عمود، والرجوع حذف الفهارس الثلاثة.
            // القياس الوهمي (300k حركة/600k سطر دفتر) في
            // docs/PERFORMANCE-MEASUREMENT-2026-12-28.md:
            // التجميعات الكاملة ~1.2–3.4s بالفهارس التقليدية
            // و~30–170ms بالمغطية، داخل الحدود المسجلة.
            migrationBuilder.CreateIndex(
                name: "IX_Transactions_Client_Type_Amount",
                table: "Transactions",
                columns: new[] { "ClientId", "Type", "Amount" });

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_Account_Type_Amount",
                table: "TreasuryTransactions",
                columns: new[]
                    { "RelatedAccountId", "Type", "Amount" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4GlJournalLines_Account_Debit_Credit",
                table: "Plan4GlJournalLines",
                columns: new[] { "AccountId", "Debit", "Credit" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_Client_Type_Amount",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_TreasuryTransactions_Account_Type_Amount",
                table: "TreasuryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Plan4GlJournalLines_Account_Debit_Credit",
                table: "Plan4GlJournalLines");
        }
    }
}
