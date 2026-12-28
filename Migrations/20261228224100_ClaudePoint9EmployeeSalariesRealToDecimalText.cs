using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class ClaudePoint9EmployeeSalariesRealToDecimalText
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 9 (2026-12-28) — خطوة 2 من 3 في
            // SQLite: راتبا الموظف (الأساسي والصافي) من REAL
            // إلى TEXT المضبوط لـdecimal. لا decimal(p,s)
            // (ألفة NUMERIC = تخزين REAL فعلي). سياسة
            // الدقة: لا تقريب لمنزلتين — نسخ إعادة البناء
            // بتحويل ألفة TEXT يحفظ القيمة كما كان التطبيق
            // يقرأها decimal (حتى 15 رقمًا معنويًا)، وما زاد
            // عن منزلتين يبقى كما هو. في PostgreSQL
            // العمودان numeric(18,4) أصلًا فلا ترحيل مقابل.
            // بوابات ما قبل التنفيذ الحي ومطابقة المجاميع:
            // docs/CLAUDE-FIX-SCENARIOS-8-9-11.md، نقطة 9.
            migrationBuilder.AlterColumn<decimal>(
                name: "BaseSalary",
                table: "Employees",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "REAL");

            migrationBuilder.AlterColumn<decimal>(
                name: "NetSalary",
                table: "Employees",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "REAL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تحذير: رجوع تقني للاكتمال فقط، ليس تراجعًا
            // آمنًا بعد كتابات جديدة (يعيد REAL التقريبي).
            // التراجع المعتمد استعادة نسخة ما قبل الترحيل.
            migrationBuilder.AlterColumn<decimal>(
                name: "NetSalary",
                table: "Employees",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<decimal>(
                name: "BaseSalary",
                table: "Employees",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");
        }
    }
}
