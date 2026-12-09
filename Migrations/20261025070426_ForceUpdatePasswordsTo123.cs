using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class ForceUpdatePasswordsTo123 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // fix6 (🔴-1): تحديث كلمات المرور إلى الهاشات الموثقة بصيغة v2
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'v2:600000:xuD04OsD5xLZr89CNAp4Uw==:3D8K+RLAODa4u669iY6YOd47vxhGX0AI+PXvQlhh4Vg=' WHERE Username = 'admin'");
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'v2:600000:PSXfGm5bJtbCO0sbAAZm6g==:btIWwdXgAzZnooU3bJp67/Y+9Xk5vpGoqYpdeTzFHA0=' WHERE Username = 'accountant'");
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'v2:600000:6LpI3RntUf1zgLU+92o9mA==:1UVSqjJtlzWJItGUqIUi3RlcOJXh+z7/zGNwk9+c9fE=' WHERE Username = 'viewer'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // استعادة كلمات المرور القديمة
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'DzZJdzqzEh/VUTBsWiPw/zCllCRX8HXIaLNPUOhkyU2Y/gV+wHp1d93euzLzaVa7' WHERE Username = 'admin'");
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'AQAAAAEAACcQAAAAEPx6U/0+wUqWf8nJgV1Y1H+yB/x0p7zJ5jB1jL0jD7lJ0lT5jU8b5Q+lD1dY5jH1lA==' WHERE Username = 'accountant'");
            migrationBuilder.Sql(
                "UPDATE Users SET PasswordHash = 'AQAAAAEAACcQAAAAEPx6U/0+wUqWf8nJgV1Y1H+yB/x0p7zJ5jB1jL0jD7lJ0lT5jU8b5Q+lD1dY5jH1lA==' WHERE Username = 'viewer'");
        }
    }
}
