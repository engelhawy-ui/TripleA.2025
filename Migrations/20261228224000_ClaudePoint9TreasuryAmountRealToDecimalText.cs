using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class ClaudePoint9TreasuryAmountRealToDecimalText
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطة Claude 9 (2026-12-28) — خطوة 1 من 3 في
            // SQLite: مبلغ الخزينة (أخطر عمود REAL مالي) من
            // REAL إلى TEXT، وهو تخزين EF المضبوط لـdecimal
            // في SQLite. لا decimal(p,s): ألفته NUMERIC
            // فيُخزَّن REAL فعليًا ويبقى العيب باسم أجمل.
            // سياسة الدقة: لا تقريب لمنزلتين أبدًا — إعادة
            // بناء الجدول تنسخ القيمة بتحويل ألفة TEXT
            // (تمثيل عشري حتى 15 رقمًا معنويًا، وهو نفس ما
            // كان التطبيق يقرأه decimal من REAL)، فالقيمة
            // ذات أكثر من منزلتين تبقى كما هي ولا تُقرَّب
            // صامتًا. في PostgreSQL العمود numeric(18,4)
            // أصلًا فلا ترحيل مقابل لهذه الخطوة.
            // قبل التنفيذ على أي قاعدة حية: نسخة احتياطية
            // مجرّبة الاستعادة + مطابقة مجاميع قبل/بعد
            // (docs/CLAUDE-FIX-SCENARIOS-8-9-11.md، نقطة 9).
            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "TreasuryTransactions",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "REAL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تحذير: هذا الرجوع تقني للاكتمال فقط وليس
            // تراجعًا آمنًا بعد كتابات جديدة — يعيد التمثيل
            // التقريبي REAL وقد يفقد دقة قيم كُتبت مضبوطة.
            // التراجع المعتمد استعادة نسخة ما قبل الترحيل
            // كاملة مع الإصدار السابق، لا هذا الـDown على
            // قاعدة حية بقرار منفرد.
            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "TreasuryTransactions",
                type: "REAL",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT");
        }
    }
}
