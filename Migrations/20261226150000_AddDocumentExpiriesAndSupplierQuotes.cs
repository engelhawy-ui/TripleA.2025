using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentExpiriesAndSupplierQuotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // بندا 11 و13 في هجرة واحدة لفرعهما المشترك:
            // جداول جديدة فقط، لا تعديل جداول قائمة ولا بذر
            // ولا استنتاج تواريخ/أسعار. حذف مرتبط مقيد حتى
            // لا تضيع سلسلة تجديد أو قرار معتمد.
            migrationBuilder.CreateTable(
                name: "DocumentExpiries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OwnerLabel = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    EmployeeId = table.Column<int>(type: "INTEGER", nullable: true),
                    EngineerId = table.Column<int>(type: "INTEGER", nullable: true),
                    DocumentNumber = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IssueDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ExpiryDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AlertLeadDays = table.Column<int>(type: "INTEGER", nullable: false),
                    ResponsibleUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    ClosedReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RenewedFromId = table.Column<int>(type: "INTEGER", nullable: true),
                    SnoozedUntil = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SnoozeReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SnoozedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    SnoozedTotalDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    LastModifiedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentExpiries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_Engineers_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Engineers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentExpiries_DocumentExpiries_RenewedFromId",
                        column: x => x.RenewedFromId,
                        principalTable: "DocumentExpiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuoteRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Specification = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    NeededByDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: true),
                    ClientId = table.Column<int>(type: "INTEGER", nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    SelectedQuoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    DecisionReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DecidedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    DecidedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    DecisionWasSelfApproval = table.Column<bool>(type: "INTEGER", nullable: false),
                    SelfApprovalReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteRequests_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteRequests_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DocumentExpiryEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    DocumentExpiryId = table.Column<int>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Detail = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentExpiryEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentExpiryEvents_DocumentExpiries_DocumentExpiryId",
                        column: x => x.DocumentExpiryId,
                        principalTable: "DocumentExpiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    SupplierId = table.Column<int>(type: "INTEGER", nullable: false),
                    QuoteDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SupplierQuoteNumber = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ValidUntil = table.Column<DateTime>(type: "TEXT", nullable: true),
                    TransportAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    TaxBasis = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18, 2)", nullable: true),
                    DeliveryDays = table.Column<int>(type: "INTEGER", nullable: true),
                    PaymentTerms = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    FileReference = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    SupersedesQuoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    LastModifiedByUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SupplierQuoteRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "SupplierQuoteRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SuppliersOrContractors_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "SuppliersOrContractors",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierQuotes_SupplierQuotes_SupersedesQuoteId",
                        column: x => x.SupersedesQuoteId,
                        principalTable: "SupplierQuotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // رابط العرض المختار بعد إنشاء جدول العروض
            migrationBuilder.AddForeignKey(
                name: "FK_SupplierQuoteRequests_SupplierQuotes_SelectedQuoteId",
                table: "SupplierQuoteRequests",
                column: "SelectedQuoteId",
                principalTable: "SupplierQuotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateTable(
                name: "SupplierQuoteEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    RequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    QuoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    IsSelfApproval = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteEvents_SupplierQuoteRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "SupplierQuoteRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierQuoteLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    QuoteId = table.Column<int>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18, 4)", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierQuoteLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierQuoteLines_SupplierQuotes_QuoteId",
                        column: x => x.QuoteId,
                        principalTable: "SupplierQuotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_State_ExpiryDate",
                table: "DocumentExpiries",
                columns: new[] { "State", "ExpiryDate" });
            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_EmployeeId",
                table: "DocumentExpiries",
                column: "EmployeeId");
            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_EngineerId",
                table: "DocumentExpiries",
                column: "EngineerId");
            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiries_RenewedFromId",
                table: "DocumentExpiries",
                column: "RenewedFromId");
            migrationBuilder.CreateIndex(
                name: "IX_DocumentExpiryEvents_DocumentExpiryId_OccurredAtUtc",
                table: "DocumentExpiryEvents",
                columns: new[] { "DocumentExpiryId", "OccurredAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_State_CreatedAtUtc",
                table: "SupplierQuoteRequests",
                columns: new[] { "State", "CreatedAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_ClientId",
                table: "SupplierQuoteRequests",
                column: "ClientId");
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_SiteProjectId",
                table: "SupplierQuoteRequests",
                column: "SiteProjectId");
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteRequests_SelectedQuoteId",
                table: "SupplierQuoteRequests",
                column: "SelectedQuoteId");
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_RequestId_SupplierId",
                table: "SupplierQuotes",
                columns: new[] { "RequestId", "SupplierId" });
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_SupplierId",
                table: "SupplierQuotes",
                column: "SupplierId");
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotes_SupersedesQuoteId",
                table: "SupplierQuotes",
                column: "SupersedesQuoteId");
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteEvents_RequestId_OccurredAtUtc",
                table: "SupplierQuoteEvents",
                columns: new[] { "RequestId", "OccurredAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuoteLines_QuoteId_SortOrder",
                table: "SupplierQuoteLines",
                columns: new[] { "QuoteId", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DocumentExpiryEvents");
            migrationBuilder.DropTable(name: "SupplierQuoteEvents");
            migrationBuilder.DropTable(name: "SupplierQuoteLines");
            // لا DropForeignKey لدورة Requests<->Quotes هنا:
            // الجدولان يُحذفان في هذا الـDown نفسه، ومولّد
            // SQLite لا يدعم DropForeignKey لجدول غائب عن
            // نموذج الهدف (NotSupportedException عند النزول).
            // لكن حذف الجدولين معًا لا يكفي وحده: مع تفعيل
            // FK يكون DROP TABLE حذفًا ضمنيًا للصفوف، فيفشل
            // أي ترتيب إذا وُجد عرض مختار (دورة Restrict)،
            // ويفشل حذف الجدول ذي المرجع الذاتي Restrict
            // (SupersedesQuoteId/RenewedFromId) إذا امتلأ.
            // تصفير الروابط الثلاثة أولًا — الجداول محذوفة
            // في هذا الـDown أصلًا — ثم الحذف ابنًا فأبًا.
            migrationBuilder.Sql(
                "UPDATE \"SupplierQuoteRequests\" " +
                "SET \"SelectedQuoteId\" = NULL;");
            migrationBuilder.Sql(
                "UPDATE \"SupplierQuotes\" " +
                "SET \"SupersedesQuoteId\" = NULL;");
            migrationBuilder.Sql(
                "UPDATE \"DocumentExpiries\" " +
                "SET \"RenewedFromId\" = NULL;");
            migrationBuilder.DropTable(name: "SupplierQuotes");
            migrationBuilder.DropTable(name: "SupplierQuoteRequests");
            migrationBuilder.DropTable(name: "DocumentExpiries");
        }
    }
}
