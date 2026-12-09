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
            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 1,
                column: "Weight",
                value: 2.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 2,
                column: "Weight",
                value: 2.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 3,
                column: "Weight",
                value: 1.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 4,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 5,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 6,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 8,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 9,
                column: "Weight",
                value: 2.0m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 10,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 12,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 13,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 14,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 15,
                column: "Weight",
                value: 1.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 16,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 17,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 18,
                column: "Weight",
                value: 0.5m);

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_OccurredAt",
                table: "WorkflowMovements",
                column: "OccurredAt");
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
