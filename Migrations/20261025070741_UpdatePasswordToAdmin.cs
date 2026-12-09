using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdatePasswordToAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // fix6 (🔴-1): تحديث كلمة المرور للهاش الموثق بصيغة v2
            migrationBuilder.Sql(
                "UPDATE Users SET Username = 'admin', PasswordHash = 'v2:600000:xuD04OsD5xLZr89CNAp4Uw==:3D8K+RLAODa4u669iY6YOd47vxhGX0AI+PXvQlhh4Vg=' WHERE Id = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // لا يوجد استعادة ضرورية
        }
    }
}
