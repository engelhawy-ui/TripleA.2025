using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSnagHandoverNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ملاحظات التسليم Snag (بند 10، قيود سند 2123-2125):
            // علامة IsSnag منفصلة لا تصنيف جديد في Category،
            // وحالات التسليم في SnagState لا في Status، وأحداث
            // GUID إلحاقية تُدمج اتحادًا والحالة مشتقة منها.
            // الأعمدة الجديدة اختيارية/بافتراضي آمن: الملاحظات
            // القائمة تبقى ملاحظات عامة بلا تصنيف تخميني.
            migrationBuilder.AddColumn<bool>(
                name: "IsSnag", table: "SiteNotes", type: "INTEGER",
                nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<int>(
                name: "SnagNumber", table: "SiteNotes", type: "INTEGER",
                nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagState", table: "SiteNotes", type: "TEXT",
                maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagKind", table: "SiteNotes", type: "TEXT",
                maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagSeverity", table: "SiteNotes", type: "TEXT",
                maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagLocation", table: "SiteNotes", type: "TEXT",
                maxLength: 300, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagTrade", table: "SiteNotes", type: "TEXT",
                maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "SnagRoundType", table: "SiteNotes", type: "TEXT",
                maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "SnagRoundDate", table: "SiteNotes", type: "TEXT",
                nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ResponsibleContractorId", table: "SiteNotes",
                type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "RequiredRepair", table: "SiteNotes", type: "TEXT",
                maxLength: 2000, nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "SnagReopenCount", table: "SiteNotes", type: "INTEGER",
                nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<int>(
                name: "LastVerificationRequestedByUserKey",
                table: "SiteNotes", type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ClosureApprovedByUserKey", table: "SiteNotes",
                type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "ClosureWasExceptional", table: "SiteNotes",
                type: "INTEGER", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<DateTime>(
                name: "DeferredUntil", table: "SiteNotes", type: "TEXT",
                nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ChangeOrderReference", table: "SiteNotes",
                type: "TEXT", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "CreatedByUserKey", table: "SiteNotes",
                type: "INTEGER", nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnagPhotoRole", table: "SiteAttachments",
                type: "TEXT", maxLength: 20, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ContentHash", table: "SiteAttachments",
                type: "TEXT", maxLength: 64, nullable: true);

            migrationBuilder.CreateTable(
                name: "SiteNoteEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    NoteId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    FromState = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ToState = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    EvidenceAttachmentId = table.Column<int>(type: "INTEGER", nullable: true),
                    EvidenceHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    EvidenceFileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    IsExceptionalApproval = table.Column<bool>(type: "INTEGER", nullable: false),
                    MachineName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteNoteEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteNoteEvents_SiteNotes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "SiteNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // تقرير PDF مكتمل داخل القاعدة فيسافر مع المزامنة
            // بينما الصور ملفات محلية (قرار المستخدم/ترشيح سند)
            migrationBuilder.CreateTable(
                name: "SnagReports",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    Audience = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    RoundType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    GeneratedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GeneratedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    GeneratedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    FileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    PdfBytes = table.Column<byte[]>(type: "BLOB", nullable: false),
                    PdfSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    ItemCount = table.Column<int>(type: "INTEGER", nullable: false),
                    OpenCount = table.Column<int>(type: "INTEGER", nullable: false),
                    BlockerOpenCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ClosedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    BlockerOverrideReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    MachineName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnagReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SnagReportSignatures",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ReportId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    FileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    FileBytes = table.Column<byte[]>(type: "BLOB", nullable: false),
                    FileSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UploadedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    UploadedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnagReportSignatures", x => x.Id);
                });

            // الفهرس المركب يغطي فهرس المشروع المفرد فيسقط الزائد
            migrationBuilder.DropIndex(
                name: "IX_SiteNotes_ProjectId", table: "SiteNotes");
            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_ProjectId_IsSnag",
                table: "SiteNotes",
                columns: new[] { "ProjectId", "IsSnag" });
            migrationBuilder.CreateIndex(
                name: "IX_SiteNoteEvents_NoteId_OccurredAtUtc",
                table: "SiteNoteEvents",
                columns: new[] { "NoteId", "OccurredAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SiteNoteEvents_ProjectId_OccurredAtUtc",
                table: "SiteNoteEvents",
                columns: new[] { "ProjectId", "OccurredAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SnagReports_ProjectId_GeneratedAtUtc",
                table: "SnagReports",
                columns: new[] { "ProjectId", "GeneratedAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SnagReportSignatures_ReportId",
                table: "SnagReportSignatures",
                column: "ReportId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "SiteNoteEvents");
            migrationBuilder.DropTable(name: "SnagReportSignatures");
            migrationBuilder.DropTable(name: "SnagReports");
            migrationBuilder.DropIndex(
                name: "IX_SiteNotes_ProjectId_IsSnag", table: "SiteNotes");
            migrationBuilder.CreateIndex(
                name: "IX_SiteNotes_ProjectId",
                table: "SiteNotes", column: "ProjectId");
            foreach (string column in new[]
                     {
                         "IsSnag", "SnagNumber", "SnagState", "SnagKind",
                         "SnagSeverity", "SnagLocation", "SnagTrade",
                         "SnagRoundType", "SnagRoundDate",
                         "ResponsibleContractorId", "RequiredRepair",
                         "SnagReopenCount",
                         "LastVerificationRequestedByUserKey",
                         "ClosureApprovedByUserKey", "ClosureWasExceptional",
                         "DeferredUntil", "ChangeOrderReference",
                         "CreatedByUserKey"
                     })
                migrationBuilder.DropColumn(name: column, table: "SiteNotes");
            migrationBuilder.DropColumn(
                name: "SnagPhotoRole", table: "SiteAttachments");
            migrationBuilder.DropColumn(
                name: "ContentHash", table: "SiteAttachments");
        }
    }
}
