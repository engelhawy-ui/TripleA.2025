using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class EnhanceWorkflowSystemPhase1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowAttachments_WorkflowSteps_StepId",
                table: "WorkflowAttachments");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowHistory_WorkflowSteps_StepId",
                table: "WorkflowHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_WorkflowStages_StageId",
                table: "WorkflowSteps");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_Workflows_WorkflowId",
                table: "WorkflowSteps");

            migrationBuilder.AddColumn<int>(
                name: "ExpectedDays",
                table: "WorkflowTemplateSteps",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                table: "WorkflowSteps",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DueDate",
                table: "WorkflowSteps",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpectedDays",
                table: "WorkflowSteps",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCancelled",
                table: "WorkflowSteps",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsCustom",
                table: "WorkflowSteps",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SourceTemplateStepId",
                table: "WorkflowSteps",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Authorities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Authorities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowMovements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WorkflowId = table.Column<int>(type: "INTEGER", nullable: false),
                    StepId = table.Column<int>(type: "INTEGER", nullable: true),
                    AuthorityId = table.Column<int>(type: "INTEGER", nullable: true),
                    AuthorityName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    MovementType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ResponsiblePerson = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Fee = table.Column<decimal>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowMovements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowMovements_Authorities_AuthorityId",
                        column: x => x.AuthorityId,
                        principalTable: "Authorities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowMovements_WorkflowSteps_StepId",
                        column: x => x.StepId,
                        principalTable: "WorkflowSteps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowMovements_Workflows_WorkflowId",
                        column: x => x.WorkflowId,
                        principalTable: "Workflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Authorities",
                columns: new[] { "Id", "CreatedAt", "IsActive", "Name", "Notes" },
                values: new object[,]
                {
                    { 1, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "مكتب المهندس", null },
                    { 2, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "نقابة المهندسين", null },
                    { 3, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "الجهاز", null },
                    { 4, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "الحماية المدنية", null },
                    { 5, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة التأمين", null },
                    { 6, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة الكهرباء", null },
                    { 7, new DateTime(2024, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), true, "شركة المياه", null }
                });

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 1,
                column: "ExpectedDays",
                value: 7);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 2,
                column: "ExpectedDays",
                value: 7);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 3,
                column: "ExpectedDays",
                value: 5);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 4,
                column: "ExpectedDays",
                value: 2);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 5,
                column: "ExpectedDays",
                value: 3);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 6,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 7,
                column: "ExpectedDays",
                value: 14);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 8,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 9,
                column: "ExpectedDays",
                value: 30);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 10,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 11,
                column: "ExpectedDays",
                value: 7);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 12,
                column: "ExpectedDays",
                value: 3);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 13,
                column: "ExpectedDays",
                value: 2);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 14,
                column: "ExpectedDays",
                value: 3);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 15,
                column: "ExpectedDays",
                value: 5);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 16,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 17,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 18,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 19,
                column: "ExpectedDays",
                value: 7);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 20,
                column: "ExpectedDays",
                value: 3);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 21,
                column: "ExpectedDays",
                value: 5);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 22,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 23,
                column: "ExpectedDays",
                value: 1);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 24,
                column: "ExpectedDays",
                value: 14);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 25,
                column: "ExpectedDays",
                value: 7);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 26,
                column: "ExpectedDays",
                value: 3);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 27,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 28,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 29,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 30,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 31,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 32,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 33,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 34,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 35,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 36,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 37,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 38,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 39,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 40,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 41,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 42,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 43,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 44,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 45,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 46,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 47,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 48,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 49,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 50,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 51,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 52,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.UpdateData(
                table: "WorkflowTemplateSteps",
                keyColumn: "Id",
                keyValue: 53,
                column: "ExpectedDays",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_AuthorityId",
                table: "WorkflowMovements",
                column: "AuthorityId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_StepId",
                table: "WorkflowMovements",
                column: "StepId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowMovements_WorkflowId",
                table: "WorkflowMovements",
                column: "WorkflowId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowAttachments_WorkflowSteps_StepId",
                table: "WorkflowAttachments",
                column: "StepId",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowHistory_WorkflowSteps_StepId",
                table: "WorkflowHistory",
                column: "StepId",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowSteps_WorkflowStages_StageId",
                table: "WorkflowSteps",
                column: "StageId",
                principalTable: "WorkflowStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowSteps_Workflows_WorkflowId",
                table: "WorkflowSteps",
                column: "WorkflowId",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowAttachments_WorkflowSteps_StepId",
                table: "WorkflowAttachments");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowHistory_WorkflowSteps_StepId",
                table: "WorkflowHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_WorkflowStages_StageId",
                table: "WorkflowSteps");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowSteps_Workflows_WorkflowId",
                table: "WorkflowSteps");

            migrationBuilder.DropTable(
                name: "WorkflowMovements");

            migrationBuilder.DropTable(
                name: "Authorities");

            migrationBuilder.DropColumn(
                name: "ExpectedDays",
                table: "WorkflowTemplateSteps");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                table: "WorkflowSteps");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "WorkflowSteps");

            migrationBuilder.DropColumn(
                name: "ExpectedDays",
                table: "WorkflowSteps");

            migrationBuilder.DropColumn(
                name: "IsCancelled",
                table: "WorkflowSteps");

            migrationBuilder.DropColumn(
                name: "IsCustom",
                table: "WorkflowSteps");

            migrationBuilder.DropColumn(
                name: "SourceTemplateStepId",
                table: "WorkflowSteps");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowAttachments_WorkflowSteps_StepId",
                table: "WorkflowAttachments",
                column: "StepId",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowHistory_WorkflowSteps_StepId",
                table: "WorkflowHistory",
                column: "StepId",
                principalTable: "WorkflowSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowSteps_WorkflowStages_StageId",
                table: "WorkflowSteps",
                column: "StageId",
                principalTable: "WorkflowStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkflowSteps_Workflows_WorkflowId",
                table: "WorkflowSteps",
                column: "WorkflowId",
                principalTable: "Workflows",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
