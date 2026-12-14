using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddUserSecurityFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // أعلام أمان الحسابات: تعطيل الحسابات الافتراضية المعروفة
            // وفرض تغيير كلمة المرور، دون حذف أي حساب قائم. إزالة زرع
            // المستخدمين من النموذج مقصودة بلا DeleteData حتى لا يُحذف
            // حساب مدير حقيقي عند الترقية؛ الإبطال يتم وقت التشغيل عبر
            // DefaultAccountGuard.
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "MustChangePassword",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "MustChangePassword",
                table: "Users");
        }
    }
}
