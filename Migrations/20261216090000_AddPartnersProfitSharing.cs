using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddPartnersProfitSharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // الشركاء وتوزيع الأرباح (v02.16.00): شركاء بأسهم
            // سارية بتاريخها، عضويات مشروع بنسب، توزيعات مقفلة
            // (مشروع/فترة) بخطوط أنصبة، وحساب جارٍ قيوده موقّعة.
            // كل المفاتيح Restrict: دفتر الشركاء لا يُمسح تبعًا
            // لحذف شريك أو مشروع أو حركة خزينة.
            migrationBuilder.CreateTable(
                name: "Partners",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    WorkCompensationMonthly = table.Column<decimal>(type: "TEXT", nullable: false),
                    CapitalAmount = table.Column<decimal>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Partners", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PartnerDistributions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Scope = table.Column<int>(type: "INTEGER", nullable: false),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodFrom = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodTo = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DistributionDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CollectedRevenue = table.Column<decimal>(type: "TEXT", nullable: false),
                    DirectCosts = table.Column<decimal>(type: "TEXT", nullable: false),
                    OverheadPercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    OverheadAmount = table.Column<decimal>(type: "TEXT", nullable: false),
                    NetProfit = table.Column<decimal>(type: "TEXT", nullable: false),
                    UndistributedReceivable = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefinitionNote = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsLocked = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerDistributions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerDistributions_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerProjectMemberships",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PartnerId = table.Column<int>(type: "INTEGER", nullable: false),
                    SiteProjectId = table.Column<int>(type: "INTEGER", nullable: false),
                    SharePercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LeftAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerProjectMemberships", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerProjectMemberships_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerProjectMemberships_SiteProjects_SiteProjectId",
                        column: x => x.SiteProjectId,
                        principalTable: "SiteProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerSharePeriods",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PartnerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Shares = table.Column<decimal>(type: "TEXT", nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerSharePeriods", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerSharePeriods_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerCurrentEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PartnerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    EntryDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DistributionId = table.Column<int>(type: "INTEGER", nullable: true),
                    TreasuryTransactionId = table.Column<int>(type: "INTEGER", nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerCurrentEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_PartnerDistributions_DistributionId",
                        column: x => x.DistributionId,
                        principalTable: "PartnerDistributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerCurrentEntries_TreasuryTransactions_TreasuryTransactionId",
                        column: x => x.TreasuryTransactionId,
                        principalTable: "TreasuryTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartnerDistributionLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DistributionId = table.Column<int>(type: "INTEGER", nullable: false),
                    PartnerId = table.Column<int>(type: "INTEGER", nullable: false),
                    SharePercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartnerDistributionLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartnerDistributionLines_PartnerDistributions_DistributionId",
                        column: x => x.DistributionId,
                        principalTable: "PartnerDistributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartnerDistributionLines_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_DistributionId",
                table: "PartnerCurrentEntries",
                column: "DistributionId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_PartnerId_EntryDate",
                table: "PartnerCurrentEntries",
                columns: new[] { "PartnerId", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerCurrentEntries_TreasuryTransactionId",
                table: "PartnerCurrentEntries",
                column: "TreasuryTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributionLines_DistributionId_PartnerId",
                table: "PartnerDistributionLines",
                columns: new[] { "DistributionId", "PartnerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PartnerDistributions_Scope_SiteProjectId_PeriodFrom_PeriodTo",
                table: "PartnerDistributions",
                columns: new[] { "Scope", "SiteProjectId", "PeriodFrom", "PeriodTo" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerProjectMemberships_SiteProjectId_PartnerId",
                table: "PartnerProjectMemberships",
                columns: new[] { "SiteProjectId", "PartnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_PartnerSharePeriods_PartnerId_EffectiveFrom",
                table: "PartnerSharePeriods",
                columns: new[] { "PartnerId", "EffectiveFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PartnerCurrentEntries");

            migrationBuilder.DropTable(
                name: "PartnerDistributionLines");

            migrationBuilder.DropTable(
                name: "PartnerProjectMemberships");

            migrationBuilder.DropTable(
                name: "PartnerSharePeriods");

            migrationBuilder.DropTable(
                name: "PartnerDistributions");

            migrationBuilder.DropTable(
                name: "Partners");
        }
    }
}
