using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateAdminPasswordHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // fix6 (🔴-1): تحديث الهاش للهاش الموثق بصيغة v2
            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 1,
                column: "PasswordHash",
                value: "v2:600000:xuD04OsD5xLZr89CNAp4Uw==:3D8K+RLAODa4u669iY6YOd47vxhGX0AI+PXvQlhh4Vg=");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 1,
                column: "PasswordHash",
                value: "AQAAAAEAACcQAAAAEPx6U/0+wUqWf8nJgV1Y1H+yB/x0p7zJ5jB1jL0jD7lJ0lT5jU8b5Q+lD1dY5jH1lA==");
        }
    }
}
