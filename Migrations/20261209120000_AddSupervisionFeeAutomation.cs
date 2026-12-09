using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddSupervisionFeeAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نوع العقد على عقود الإشراف الاحترافية (0 = غير محدد للعقود القديمة)
            migrationBuilder.AddColumn<int>(
                name: "ContractKind",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // تاريخ انتهاء حقيقي لعقود الإشراف (بدل النص الحر) — تستخدمه إشعارات قرب الانتهاء
            migrationBuilder.AddColumn<DateTime>(
                name: "EndDate",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: true);

            // نصيب يدوي اختياري لمرحلة في توزيع المبلغ الثابت
            migrationBuilder.AddColumn<decimal>(
                name: "FixedFeeShareOverride",
                table: "SiteProjectStages",
                type: "TEXT",
                nullable: true);

            // هل المرحلة داخل نطاق عقد الإشراف؟ — القيمة الافتراضية true حتى لا تخرج
            // أي مرحلة قائمة من النطاق بعد التحديث (حرجة: بدونها تصبح كل المراحل خارج النطاق)
            migrationBuilder.AddColumn<bool>(
                name: "IsInContractScope",
                table: "SiteProjectStages",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "SiteProjectExpenses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: true),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    LicenseContractId = table.Column<int>(type: "INTEGER", nullable: true),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ExpenseKind = table.Column<int>(type: "INTEGER", nullable: false),
                    IncludeInFeeBase = table.Column<bool>(type: "INTEGER", nullable: false),
                    PaidBy = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteProjectExpenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_ProfessionalLicenseContracts_LicenseContractId",
                        column: x => x.LicenseContractId,
                        principalTable: "ProfessionalLicenseContracts",
                        principalColumn: "ID");
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteProjectExpenses_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeAccruals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupervisionContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    StageId = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceType = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceId = table.Column<int>(type: "INTEGER", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    BasisAmount = table.Column<decimal>(type: "TEXT", nullable: true),
                    AppliedPercentage = table.Column<decimal>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeAccruals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_ProfessionalSupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeAccruals_SiteProjectStages_StageId",
                        column: x => x.StageId,
                        principalTable: "SiteProjectStages",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeCollections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupervisionContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    TransactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    AllocatedTo = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeCollections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeCollections_ProfessionalSupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeCollections_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupervisionFeeTermsHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupervisionContractId = table.Column<int>(type: "INTEGER", nullable: false),
                    FeesType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    ContractKind = table.Column<int>(type: "INTEGER", nullable: false),
                    FeesPercentage = table.Column<decimal>(type: "TEXT", nullable: false),
                    TotalFees = table.Column<decimal>(type: "TEXT", nullable: true),
                    EffectiveFrom = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ChangedByUser = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisionFeeTermsHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisionFeeTermsHistory_ProfessionalSupervisionContracts_SupervisionContractId",
                        column: x => x.SupervisionContractId,
                        principalTable: "ProfessionalSupervisionContracts",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_LicenseContractId",
                table: "SiteProjectExpenses",
                column: "LicenseContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_SiteProjectId",
                table: "SiteProjectExpenses",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteProjectExpenses_StageId",
                table: "SiteProjectExpenses",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SiteProjectId",
                table: "SupervisionFeeAccruals",
                column: "SiteProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SourceType_SourceId",
                table: "SupervisionFeeAccruals",
                columns: new[] { "SourceType", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_StageId",
                table: "SupervisionFeeAccruals",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeAccruals_SupervisionContractId",
                table: "SupervisionFeeAccruals",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_SupervisionContractId",
                table: "SupervisionFeeCollections",
                column: "SupervisionContractId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeCollections_TransactionId_AllocatedTo",
                table: "SupervisionFeeCollections",
                columns: new[] { "TransactionId", "AllocatedTo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupervisionFeeTermsHistory_SupervisionContractId",
                table: "SupervisionFeeTermsHistory",
                column: "SupervisionContractId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SiteProjectExpenses");

            migrationBuilder.DropTable(
                name: "SupervisionFeeAccruals");

            migrationBuilder.DropTable(
                name: "SupervisionFeeCollections");

            migrationBuilder.DropTable(
                name: "SupervisionFeeTermsHistory");

            migrationBuilder.DropColumn(
                name: "ContractKind",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FixedFeeShareOverride",
                table: "SiteProjectStages");

            migrationBuilder.DropColumn(
                name: "IsInContractScope",
                table: "SiteProjectStages");
        }
    }
}
