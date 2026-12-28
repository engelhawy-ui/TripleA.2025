using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class UpdateEmployeeModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // حفظ قبل الإسقاط: تاريخ انتهاء الخدمة وسببه يُنقلان
            // إلى ملاحظات الموظف بدل محوهما.
            migrationBuilder.Sql(@"
UPDATE Employees
SET Notes = TRIM(COALESCE(Notes, '') ||
        CASE WHEN EndDate IS NOT NULL
             THEN ' [انتهاء الخدمة قبل الترقية: ' || EndDate || ']' ELSE '' END ||
        CASE WHEN TRIM(COALESCE(DepartureReason, '')) <> ''
             THEN ' [سبب المغادرة قبل الترقية: ' || DepartureReason || ']' ELSE '' END)
WHERE EndDate IS NOT NULL
   OR TRIM(COALESCE(DepartureReason, '')) <> '';
");

            migrationBuilder.DropColumn(
                name: "DepartureReason",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "Employees");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DepartureReason",
                table: "Employees",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EndDate",
                table: "Employees",
                type: "TEXT",
                nullable: true);
        }
    }
}
