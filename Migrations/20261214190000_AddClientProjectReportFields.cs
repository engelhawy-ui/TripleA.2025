using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddClientProjectReportFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // تقرير متابعة المشروع للعميل (v02.15.00) — حقول بأقل إدخال
            // وبقيم افتراضية لا تغيّر سلوك البيانات القديمة:
            // تصنيف الملاحظة «عام»، إظهار الصورة تلقائي (null)،
            // سبب التوقف ظاهر للعميل، ولا تاريخ إصدار سابق.
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "SiteNotes",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "عام");

            migrationBuilder.AddColumn<bool>(
                name: "ShowInClientReport",
                table: "SiteAttachments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowReasonToClient",
                table: "SiteStagePauses",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastClientReportIssuedAt",
                table: "SiteProjects",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "SiteNotes");

            migrationBuilder.DropColumn(
                name: "ShowInClientReport",
                table: "SiteAttachments");

            migrationBuilder.DropColumn(
                name: "ShowReasonToClient",
                table: "SiteStagePauses");

            migrationBuilder.DropColumn(
                name: "LastClientReportIssuedAt",
                table: "SiteProjects");
        }
    }
}
