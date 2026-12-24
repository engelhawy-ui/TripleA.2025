using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddChangeOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // أوامر التغيير واعتماد العميل (بند 7): جداول جديدة
            // فقط + رابط أمر في بند التسليم بدل المرجع الحر
            // (مراجعة سند: استبدال لا إضافة بجانبه — نص المرجع
            // القديم إن وُجد يُحفظ في حدث تعديل حقول إلحاقي
            // دائم قبل حذفه، لا في حقل قابل للتحرير)
            // + رابط مرآة أتعاب الأمر في المعاملات. لا قيد فريد
            // على رقم الأمر: جهازان رقّما معًا لاحقة عرض.
            migrationBuilder.Sql(
                "INSERT OR IGNORE INTO \"SiteNoteEvents\" " +
                "(\"Id\", \"NoteId\", \"ProjectId\", \"EventType\", " +
                "\"FromState\", \"ToState\", \"OccurredAtUtc\", " +
                "\"ActorUsername\", \"Reason\", " +
                "\"IsExceptionalApproval\") " +
                "SELECT printf('c07e0000-0000-4000-8000-%012d', " +
                "\"Id\"), \"Id\", \"ProjectId\", 'FieldsEdited', " +
                "\"SnagState\", \"SnagState\", " +
                "strftime('%Y-%m-%d %H:%M:%f', 'now'), 'نظام', " +
                "'مرجع أمر تغيير سابق (نص حر قبل بند 7): ' || " +
                "\"ChangeOrderReference\", 0 FROM \"SiteNotes\" " +
                "WHERE \"ChangeOrderReference\" IS NOT NULL " +
                "AND TRIM(\"ChangeOrderReference\") <> ''");
            migrationBuilder.DropColumn(
                name: "ChangeOrderReference", table: "SiteNotes");
            migrationBuilder.AddColumn<int>(
                name: "ChangeOrderId", table: "SiteNotes",
                type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ChangeOrderId", table: "Transactions",
                type: "INTEGER", nullable: true);

            migrationBuilder.CreateTable(
                name: "ChangeOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ApprovalMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ApprovalRecordedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ApprovalRecordedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ApprovalWasExceptional = table.Column<bool>(type: "INTEGER", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ApprovedContentHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: false),
                    DrawingAttachmentId = table.Column<int>(type: "INTEGER", nullable: true),
                    DrawingReference = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    DurationEffectDays = table.Column<int>(type: "INTEGER", nullable: true),
                    ExecutionReference = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    FeeConfirmedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FeeConfirmedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    FeeConfirmedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    FeeFixedAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    FeeKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    FeePercentage = table.Column<decimal>(type: "decimal(18, 4)", nullable: true),
                    FeeSuggestedPercentage = table.Column<decimal>(type: "decimal(18, 4)", nullable: true),
                    IssuedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IssuedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    IssuedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    Payer = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProposalExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReasonCategory = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ReasonDetails = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    ReplacesChangeOrderId = table.Column<int>(type: "INTEGER", nullable: true),
                    ShowInClientReport = table.Column<bool>(type: "INTEGER", nullable: false),
                    SignerCapacity = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    SignerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    SourceSnagNoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    TermsText = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrders_SiteProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeOrders_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeOrderLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ChangeOrderId = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    LineKind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    PriceSource = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrderLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrderLines_ChangeOrders_ChangeOrderId",
                        column: x => x.ChangeOrderId,
                        principalTable: "ChangeOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeOrderEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ApprovalMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ChangeOrderId = table.Column<int>(type: "INTEGER", nullable: false),
                    ContentHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    DocumentPdfBytes = table.Column<byte[]>(type: "BLOB", nullable: true),
                    DocumentPdfHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    EvidenceBytes = table.Column<byte[]>(type: "BLOB", nullable: true),
                    EvidenceFileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    EvidenceHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    FeeAccrualId = table.Column<int>(type: "INTEGER", nullable: true),
                    FeeAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    FromState = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    IsExceptionalApproval = table.Column<bool>(type: "INTEGER", nullable: false),
                    MachineName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    SignerCapacity = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    SignerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ToState = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeOrderEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeOrderEvents_ChangeOrders_ChangeOrderId",
                        column: x => x.ChangeOrderId,
                        principalTable: "ChangeOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_ProjectId_Number",
                table: "ChangeOrders",
                columns: new[] { "ProjectId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_ProjectId_State",
                table: "ChangeOrders",
                columns: new[] { "ProjectId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrders_StageId",
                table: "ChangeOrders",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderLines_ChangeOrderId_SortOrder",
                table: "ChangeOrderLines",
                columns: new[] { "ChangeOrderId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderEvents_ChangeOrderId_OccurredAtUtc",
                table: "ChangeOrderEvents",
                columns: new[] { "ChangeOrderId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeOrderEvents_ProjectId_OccurredAtUtc",
                table: "ChangeOrderEvents",
                columns: new[] { "ProjectId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // رجوع هيكلي فقط لبيئة تجريبية: لا يُستخدم لحذف
            // اعتمادات موقعة في قاعدة حية أبدًا (انظر ملف البند)
            migrationBuilder.DropTable(name: "ChangeOrderEvents");
            migrationBuilder.DropTable(name: "ChangeOrderLines");
            migrationBuilder.DropTable(name: "ChangeOrders");
            migrationBuilder.DropColumn(
                name: "ChangeOrderId", table: "SiteNotes");
            migrationBuilder.DropColumn(
                name: "ChangeOrderId", table: "Transactions");
            migrationBuilder.AddColumn<string>(
                name: "ChangeOrderReference", table: "SiteNotes",
                type: "TEXT", maxLength: 200, nullable: true);
        }
    }
}
