using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountingPeriodsAndFinancialReversal
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطتا Claude 1+2 (2026-12-28): جدولا فترات
            // محاسبية فعلية وأحداثها الإلحاقية، وأعمدة عكس
            // على الجداول المالية الأربعة. إضافي فقط: لا
            // إعادة كتابة صفوف قائمة ولا بذر فترات رجعي
            // (غياب صف = مفتوحة)، فإصدار سابق يتجاهل
            // الجدولين والأعمدة — لكن أي قفل/عكس سُجّل
            // يفقد فرضه عند الرجوع، والرجوع بعد أول قفل
            // قرار واعٍ بنسخة احتياطية مجرّبة الاستعادة.
            migrationBuilder.CreateTable(
                name: "AccountingPeriods",
                columns: table => new
                {
                    Id = table.Column<int>(
                        type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Year = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    Month = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    Status = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(
                        type: "INTEGER", nullable: false),
                    ClosedAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: true),
                    ClosedByUsername = table.Column<string>(
                        type: "TEXT", maxLength: 200, nullable: true),
                    ReopenCount = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    LastReopenReason = table.Column<string>(
                        type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false),
                    SyncId = table.Column<string>(
                        type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_AccountingPeriods", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AccountingPeriodEvents",
                columns: table => new
                {
                    Id = table.Column<System.Guid>(
                        type: "TEXT", nullable: false),
                    PeriodId = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    FromStatus = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    ToStatus = table.Column<int>(
                        type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(
                        type: "TEXT", maxLength: 1000, nullable: true),
                    RequestedBy = table.Column<string>(
                        type: "TEXT", maxLength: 200, nullable: false),
                    ApprovedBy = table.Column<string>(
                        type: "TEXT", maxLength: 200, nullable: true),
                    OccurredAtUtc = table.Column<System.DateTime>(
                        type: "TEXT", nullable: false),
                    CorrelationId = table.Column<string>(
                        type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_AccountingPeriodEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UX_AccountingPeriods_Year_Month",
                table: "AccountingPeriods",
                columns: new[] { "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriods_SyncId",
                table: "AccountingPeriods",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriodEvents_PeriodId",
                table: "AccountingPeriodEvents",
                column: "PeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriodEvents_CorrelationId",
                table: "AccountingPeriodEvents",
                column: "CorrelationId");

            foreach (string table in new[]
                     {
                         "Transactions", "TreasuryTransactions",
                         "SupplierPayments", "OfficeExpenses"
                     })
            {
                migrationBuilder.AddColumn<int>(
                    name: "ReversalOfId", table: table,
                    type: "INTEGER", nullable: true);
                migrationBuilder.AddColumn<int>(
                    name: "ReversedById", table: table,
                    type: "INTEGER", nullable: true);
                migrationBuilder.AddColumn<string>(
                    name: "ReversalReason", table: table,
                    type: "TEXT", maxLength: 1000, nullable: true);
                migrationBuilder.AddColumn<System.DateTime>(
                    name: "ReversedAtUtc", table: table,
                    type: "TEXT", nullable: true);
                migrationBuilder.AddColumn<string>(
                    name: "ReversedByUsername", table: table,
                    type: "TEXT", maxLength: 200, nullable: true);
                migrationBuilder.CreateIndex(
                    name: $"UX_{table}_ReversalOfId",
                    table: table, column: "ReversalOfId",
                    unique: true);
                migrationBuilder.CreateIndex(
                    name: $"UX_{table}_ReversedById",
                    table: table, column: "ReversedById",
                    unique: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (string table in new[]
                     {
                         "Transactions", "TreasuryTransactions",
                         "SupplierPayments", "OfficeExpenses"
                     })
            {
                migrationBuilder.DropIndex(
                    name: $"UX_{table}_ReversalOfId", table: table);
                migrationBuilder.DropIndex(
                    name: $"UX_{table}_ReversedById", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversalOfId", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedById", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversalReason", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedAtUtc", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedByUsername", table: table);
            }

            migrationBuilder.DropTable(name: "AccountingPeriodEvents");
            migrationBuilder.DropTable(name: "AccountingPeriods");
        }
    }
}
