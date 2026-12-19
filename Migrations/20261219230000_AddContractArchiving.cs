using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddContractArchiving : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // أرشفة عقود الإشراف والتراخيص: عمودان إضافيان فقط
            // على صف العقد نفسه. الصفوف القائمة تأخذ IsArchived=0
            // وArchivedAt=null فلا يتغير أي عقد أو رقم قائم، ولا
            // يُمس سجل الاستحقاق أو التحصيلات أو أي قيد. الترحيل
            // يعمل مرة واحدة بسجل __EFMigrationsHistory كالمعتاد؛
            // نسخة قاعدة أقدم بلا العمودين تُرحَّل عند أول فتح،
            // ونسخة مُرحَّلة أصلًا لا يعاد عليها.
            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ArchivedAt",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "ProfessionalLicenseContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ArchivedAt",
                table: "ProfessionalLicenseContracts",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "ProfessionalSupervisionContracts");
        }
    }
}
