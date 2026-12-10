using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddEngineerEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // البريد الإلكتروني للمهندس — عمود اختياري، لا يؤثر على البيانات القائمة
            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Engineers",
                type: "TEXT",
                maxLength: 255,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Email",
                table: "Engineers");
        }
    }
}
