using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class TransactionsDecimalText
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // أعمدة Transactions المالية الثلاثة من
            // decimal(p,s) (ألفة NUMERIC في SQLite =
            // تخزين REAL فعلي) إلى TEXT المضبوط لـdecimal،
            // مع بقاء الدقة معلنة بـPrecision(18,2/4/6)
            // في النموذج: في PostgreSQL تبقى
            // numeric(18,2) وnumeric(18,4) وnumeric(18,6)
            // كما هي بلا تغيير مقياس، فلا ترحيل مقابل
            // هناك. سياسة الدقة: لا تقريب أبدًا — إعادة
            // بناء الجدول تنسخ القيمة بتحويل ألفة TEXT
            // (تمثيل عشري حتى 15 رقمًا معنويًا، وهو نفس
            // ما كان التطبيق يقرأه decimal من REAL).
            // قبل التنفيذ على أي قاعدة حية: نسخة احتياطية
            // مجرّبة الاستعادة + مطابقة مجاميع قبل/بعد.
            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "Transactions",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18, 2)");

            migrationBuilder.AlterColumn<decimal>(
                name: "OriginalAmount",
                table: "Transactions",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18, 4)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRateToEgp",
                table: "Transactions",
                type: "TEXT",
                precision: 18,
                scale: 6,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18, 6)",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // تحذير: رجوع تقني للاكتمال فقط، ليس تراجعًا
            // آمنًا بعد كتابات جديدة — يعيد ألفة NUMERIC
            // (تخزين REAL فعلي) وقد يفقد دقة قيم كُتبت
            // مضبوطة. التراجع المعتمد استعادة نسخة ما
            // قبل الترحيل كاملة مع الإصدار السابق، لا هذا
            // الـDown على قاعدة حية بقرار منفرد.
            migrationBuilder.AlterColumn<decimal>(
                name: "ExchangeRateToEgp",
                table: "Transactions",
                type: "decimal(18, 6)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "TEXT",
                oldPrecision: 18,
                oldScale: 6,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "OriginalAmount",
                table: "Transactions",
                type: "decimal(18, 4)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "TEXT",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "Transactions",
                type: "decimal(18, 2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "TEXT",
                oldPrecision: 18,
                oldScale: 2);
        }
    }
}
