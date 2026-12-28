using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class ClaudePoint9FeePercentagesDoubleToNumeric
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 9 (2026-12-28) — مقابل PostgreSQL:
            // نسب الأتعاب الثلاث من double precision إلى
            // numeric(18,6)، وهي اتفاقية النسب القائمة في
            // AppDbContext لكل decimal اسمه Percent (أوسع
            // من numeric(9,4) المقترحة في السيناريو، فلا
            // تقريب عند أربع خانات؛ التحويل يحفظ حتى ست
            // خانات عشرية كما يقرأها التطبيق). الأعمدة
            // المالية الثلاثة (خزينة وراتبا موظف)
            // numeric(18,4) أصلًا في PostgreSQL فلا عملية
            // لها هنا — تحويلها في SQLite فقط (ترحيلات
            // 20261228224000 و20261228224100).
            // قبل التنفيذ الحي: نسخة احتياطية مجرّبة
            // الاستعادة + مطابقة مجاميع قبل/بعد
            // (docs/CLAUDE-FIX-SCENARIOS-8-9-11.md، نقطة 9).
            migrationBuilder.AlterColumn<decimal>(
                name: "OfficeFeePercentage",
                schema: "triplea",
                table: "ContractPayments",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<decimal>(
                name: "FeePercentage",
                schema: "triplea",
                table: "SupervisionItems",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<decimal>(
                name: "OfficeFeePercentage",
                schema: "triplea",
                table: "SupplierPayments",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                oldClrType: typeof(double),
                oldType: "double precision");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تحذير: رجوع تقني للاكتمال فقط، ليس تراجعًا
            // آمنًا بعد كتابات جديدة (يعيد double precision
            // التقريبي). التراجع المعتمد استعادة نسخة ما
            // قبل الترحيل كاملة مع الإصدار السابق.
            migrationBuilder.AlterColumn<double>(
                name: "OfficeFeePercentage",
                schema: "triplea",
                table: "SupplierPayments",
                type: "double precision",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,6)",
                oldPrecision: 18,
                oldScale: 6);

            migrationBuilder.AlterColumn<double>(
                name: "FeePercentage",
                schema: "triplea",
                table: "SupervisionItems",
                type: "double precision",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,6)",
                oldPrecision: 18,
                oldScale: 6);

            migrationBuilder.AlterColumn<double>(
                name: "OfficeFeePercentage",
                schema: "triplea",
                table: "ContractPayments",
                type: "double precision",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,6)",
                oldPrecision: 18,
                oldScale: 6);
        }
    }
}
