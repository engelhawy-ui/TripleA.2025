using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class ClaudePoint9FeePercentagesDoubleToDecimalText
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 9 (2026-12-28) — خطوة 3 من 3 في
            // SQLite: نسب الأتعاب الثلاث من double/REAL إلى
            // decimal/TEXT المضبوط. سياسة الدقة: لا تقريب
            // لمنزلتين ولا لأربع — نسخ إعادة البناء بتحويل
            // ألفة TEXT يحفظ القيمة كما كان التطبيق يقرأها
            // (حتى 15 رقمًا معنويًا؛ 4.5 تبقى "4.5" و2.675
            // تبقى "2.675" حرفيًا). المقابل في PostgreSQL
            // ترحيل 20261228224300 (double precision إلى
            // numeric(18,6) باتفاقية النسب القائمة).
            // بوابات ما قبل التنفيذ الحي ومطابقة المجاميع:
            // docs/CLAUDE-FIX-SCENARIOS-8-9-11.md، نقطة 9.
            migrationBuilder.AlterColumn<decimal>(
                name: "OfficeFeePercentage",
                table: "ContractPayments",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(double),
                oldType: "REAL");

            migrationBuilder.AlterColumn<decimal>(
                name: "FeePercentage",
                table: "SupervisionItems",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(double),
                oldType: "REAL");

            migrationBuilder.AlterColumn<decimal>(
                name: "OfficeFeePercentage",
                table: "SupplierPayments",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(double),
                oldType: "REAL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تحذير: رجوع تقني للاكتمال فقط، ليس تراجعًا
            // آمنًا بعد كتابات جديدة (يعيد double/REAL
            // التقريبي). التراجع المعتمد استعادة نسخة ما
            // قبل الترحيل كاملة مع الإصدار السابق.
            migrationBuilder.AlterColumn<double>(
                name: "OfficeFeePercentage",
                table: "SupplierPayments",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<double>(
                name: "FeePercentage",
                table: "SupervisionItems",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<double>(
                name: "OfficeFeePercentage",
                table: "ContractPayments",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");
        }
    }
}
