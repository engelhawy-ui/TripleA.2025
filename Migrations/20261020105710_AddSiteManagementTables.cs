using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSiteManagementTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SiteProjectTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TypeName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjects",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ProjectName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: false),
                    PhoneNumber = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    SiteAddress = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    City = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    PieceNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ProjectTypeId = table.Column<int>(type: "INTEGER", nullable: false),
                    WorkNature = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ContractDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PlannedStartDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PlannedEndDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ResponsibleEngineerId = table.Column<int>(type: "INTEGER", nullable: true),
                    Contractor = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    GeneralNotes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CoverImagePath = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ProgressPercentage = table.Column<decimal>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjects_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SiteProjects_Engineers_ResponsibleEngineerId",
                        column: x => x.ResponsibleEngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjects_SiteProjectTypes_ProjectTypeId",
                        column: x => x.ProjectTypeId,
                        principalTable: "SiteProjectTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteWorkflowTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TemplateName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ProjectTypeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteWorkflowTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplates_SiteProjectTypes_ProjectTypeId",
                        column: x => x.ProjectTypeId,
                        principalTable: "SiteProjectTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteAuditLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    OldValue = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: true),
                    NewValue = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: true),
                    PerformedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    PerformedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RelatedStageId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteAuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteAuditLogs_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteProjectStages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ParentStageId = table.Column<int>(type: "INTEGER", nullable: true),
                    PlannedStartDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PlannedEndDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PlannedDurationDays = table.Column<int>(type: "INTEGER", nullable: true),
                    ActualStartDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ActualEndDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ProgressPercentage = table.Column<decimal>(type: "TEXT", nullable: false),
                    Weight = table.Column<decimal>(type: "TEXT", nullable: false),
                    ResponsibleEngineerId = table.Column<int>(type: "INTEGER", nullable: true),
                    Contractor = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    LastUpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_Engineers_ResponsibleEngineerId",
                        column: x => x.ResponsibleEngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_SiteProjectStages_ParentStageId",
                        column: x => x.ParentStageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectStages_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteWorkflowTemplateStages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TemplateId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ParentStageId = table.Column<int>(type: "INTEGER", nullable: true),
                    PlannedDurationDays = table.Column<int>(type: "INTEGER", nullable: true),
                    DefaultWeight = table.Column<decimal>(type: "TEXT", nullable: false),
                    IsMandatory = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteWorkflowTemplateStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplateStages_SiteWorkflowTemplateStages_ParentStageId",
                        column: x => x.ParentStageId,
                        principalTable: "SiteWorkflowTemplateStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteWorkflowTemplateStages_SiteWorkflowTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalTable: "SiteWorkflowTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteDailyLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    LogDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LogTime = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RecordedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    WorksCompleted = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    WorksInProgress = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    LaborTeams = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Equipment = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Materials = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    TechnicalNotes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Problems = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    RequiredActions = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    LogStatus = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteDailyLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteDailyLogs_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteDailyLogs_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteNotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AssignedTo = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    DueDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Priority = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsClientVisible = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteNotes_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteNotes_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteStagePauses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: false),
                    PauseStartTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResumeTime = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PauseReason = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AdditionalDescription = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RecordedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsExcludedFromDuration = table.Column<bool>(type: "INTEGER", nullable: false),
                    ExclusionReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteStagePauses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteStagePauses_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SiteStagePauses_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    DailyLogId = table.Column<int>(type: "INTEGER", nullable: true),
                    NoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    FileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    ThumbnailPath = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    FileType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    UploadedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UploadedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteDailyLogs_DailyLogId",
                        column: x => x.DailyLogId,
                        principalTable: "SiteDailyLogs",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteNotes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "SiteNotes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteAttachments_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_DailyLogId",
                table: "SiteAttachments",
                column: "DailyLogId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_NoteId",
                table: "SiteAttachments",
                column: "NoteId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_ProjectId",
                table: "SiteAttachments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAttachments_StageId",
                table: "SiteAttachments",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteAuditLogs_ProjectId",
                table: "SiteAuditLogs",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteDailyLogs_ProjectId",
                table: "SiteDailyLogs",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteDailyLogs_StageId",
                table: "SiteDailyLogs",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_ProjectId",
                table: "SiteNotes",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_StageId",
                table: "SiteNotes",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ClientId",
                table: "SiteProjects",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ProjectTypeId",
                table: "SiteProjects",
                column: "ProjectTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjects_ResponsibleEngineerId",
                table: "SiteProjects",
                column: "ResponsibleEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ParentStageId",
                table: "SiteProjectStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ProjectId",
                table: "SiteProjectStages",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectStages_ResponsibleEngineerId",
                table: "SiteProjectStages",
                column: "ResponsibleEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteStagePauses_ProjectId",
                table: "SiteStagePauses",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteStagePauses_StageId",
                table: "SiteStagePauses",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplates_ProjectTypeId",
                table: "SiteWorkflowTemplates",
                column: "ProjectTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplateStages_ParentStageId",
                table: "SiteWorkflowTemplateStages",
                column: "ParentStageId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteWorkflowTemplateStages_TemplateId",
                table: "SiteWorkflowTemplateStages",
                column: "TemplateId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SiteAttachments");

            migrationBuilder.DropTable(
                name: "SiteAuditLogs");

            migrationBuilder.DropTable(
                name: "SiteStagePauses");

            migrationBuilder.DropTable(
                name: "SiteWorkflowTemplateStages");

            migrationBuilder.DropTable(
                name: "SiteDailyLogs");

            migrationBuilder.DropTable(
                name: "SiteNotes");

            migrationBuilder.DropTable(
                name: "SiteWorkflowTemplates");

            migrationBuilder.DropTable(
                name: "SiteProjectStages");

            migrationBuilder.DropTable(
                name: "SiteProjects");

            migrationBuilder.DropTable(
                name: "SiteProjectTypes");
        }
    }
}
