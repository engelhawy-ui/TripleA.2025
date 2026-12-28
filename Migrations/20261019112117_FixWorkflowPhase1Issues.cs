using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class FixWorkflowPhase1Issues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // أوزان البذور الافتراضية (1.0) وحدها تُحدَّث؛ أي وزن
            // خصّصه المستخدم قبل الترقية يبقى كما هو بدل الكتابة
            // فوقه بالمفتاح فقط.
            migrationBuilder.Sql(@"
UPDATE WorkflowTemplateSteps SET Weight = '2.0' WHERE Id = 1 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '2.0' WHERE Id = 2 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '1.5' WHERE Id = 3 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 4 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 5 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 6 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 8 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '2.0' WHERE Id = 9 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 10 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 12 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 13 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 14 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '1.5' WHERE Id = 15 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 16 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 17 AND CAST(Weight AS REAL) = 1;
UPDATE WorkflowTemplateSteps SET Weight = '0.5' WHERE Id = 18 AND CAST(Weight AS REAL) = 1;
");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkflowMovements_OccurredAt",
                table: "WorkflowMovements");

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 1,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 2,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 3,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 4,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 5,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 6,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 8,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 9,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 10,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 12,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 13,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 14,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 15,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 16,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 17,
                column: "Weight",
                value: 1.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 18,
                column: "Weight",
                value: 1.0m);
        }
    }
}
