using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SimpleAccountingAppNew.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddAccountingPeriodsAndFinancialReversal
        : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نقطتا Claude 1+2 (PostgreSQL الأساسية، مخطط
            // triplea): مرآة ترحيل SQLite نفسه — جدولا
            // فترات/أحداث وأعمدة عكس على الجداول الأربعة،
            // إضافي فقط بلا بذر رجعي وبلا إعادة كتابة.
            migrationBuilder.CreateTable(
                name: "AccountingPeriods",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<int>(
                        type: "integer", nullable: false)
                        .Annotation(
                            "Npgsql:ValueGenerationStrategy",
                            NpgsqlValueGenerationStrategy
                                .IdentityByDefaultColumn),
                    Year = table.Column<int>(
                        type: "integer", nullable: false),
                    Month = table.Column<int>(
                        type: "integer", nullable: false),
                    Status = table.Column<int>(
                        type: "integer", nullable: false),
                    RowVersion = table.Column<long>(
                        type: "bigint", nullable: false),
                    ClosedAtUtc = table.Column<System.DateTime>(
                        type: "timestamp without time zone",
                        nullable: true),
                    ClosedByUsername = table.Column<string>(
                        type: "character varying(200)",
                        maxLength: 200, nullable: true),
                    ReopenCount = table.Column<int>(
                        type: "integer", nullable: false),
                    LastReopenReason = table.Column<string>(
                        type: "character varying(1000)",
                        maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<System.DateTime>(
                        type: "timestamp without time zone",
                        nullable: false),
                    UpdatedAtUtc = table.Column<System.DateTime>(
                        type: "timestamp without time zone",
                        nullable: false),
                    SyncId = table.Column<string>(
                        type: "character varying(64)",
                        maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_AccountingPeriods", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AccountingPeriodEvents",
                schema: "triplea",
                columns: table => new
                {
                    Id = table.Column<System.Guid>(
                        type: "uuid", nullable: false),
                    PeriodId = table.Column<int>(
                        type: "integer", nullable: false),
                    FromStatus = table.Column<int>(
                        type: "integer", nullable: false),
                    ToStatus = table.Column<int>(
                        type: "integer", nullable: false),
                    Reason = table.Column<string>(
                        type: "character varying(1000)",
                        maxLength: 1000, nullable: true),
                    RequestedBy = table.Column<string>(
                        type: "character varying(200)",
                        maxLength: 200, nullable: false),
                    ApprovedBy = table.Column<string>(
                        type: "character varying(200)",
                        maxLength: 200, nullable: true),
                    OccurredAtUtc = table.Column<System.DateTime>(
                        type: "timestamp without time zone",
                        nullable: false),
                    CorrelationId = table.Column<string>(
                        type: "character varying(64)",
                        maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_AccountingPeriodEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UX_AccountingPeriods_Year_Month",
                schema: "triplea",
                table: "AccountingPeriods",
                columns: new[] { "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriods_SyncId",
                schema: "triplea",
                table: "AccountingPeriods",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriodEvents_PeriodId",
                schema: "triplea",
                table: "AccountingPeriodEvents",
                column: "PeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPeriodEvents_CorrelationId",
                schema: "triplea",
                table: "AccountingPeriodEvents",
                column: "CorrelationId");

            foreach (string table in new[]
                     {
                         "Transactions", "TreasuryTransactions",
                         "SupplierPayments", "OfficeExpenses"
                     })
            {
                migrationBuilder.AddColumn<int>(
                    name: "ReversalOfId", schema: "triplea",
                    table: table, type: "integer", nullable: true);
                migrationBuilder.AddColumn<int>(
                    name: "ReversedById", schema: "triplea",
                    table: table, type: "integer", nullable: true);
                migrationBuilder.AddColumn<string>(
                    name: "ReversalReason", schema: "triplea",
                    table: table,
                    type: "character varying(1000)",
                    maxLength: 1000, nullable: true);
                migrationBuilder.AddColumn<System.DateTime>(
                    name: "ReversedAtUtc", schema: "triplea",
                    table: table,
                    type: "timestamp without time zone",
                    nullable: true);
                migrationBuilder.AddColumn<string>(
                    name: "ReversedByUsername", schema: "triplea",
                    table: table,
                    type: "character varying(200)",
                    maxLength: 200, nullable: true);
                migrationBuilder.CreateIndex(
                    name: $"UX_{table}_ReversalOfId",
                    schema: "triplea",
                    table: table, column: "ReversalOfId",
                    unique: true);
                migrationBuilder.CreateIndex(
                    name: $"UX_{table}_ReversedById",
                    schema: "triplea",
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
                    name: $"UX_{table}_ReversalOfId",
                    schema: "triplea", table: table);
                migrationBuilder.DropIndex(
                    name: $"UX_{table}_ReversedById",
                    schema: "triplea", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversalOfId",
                    schema: "triplea", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedById",
                    schema: "triplea", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversalReason",
                    schema: "triplea", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedAtUtc",
                    schema: "triplea", table: table);
                migrationBuilder.DropColumn(
                    name: "ReversedByUsername",
                    schema: "triplea", table: table);
            }

            migrationBuilder.DropTable(
                name: "AccountingPeriodEvents", schema: "triplea");
            migrationBuilder.DropTable(
                name: "AccountingPeriods", schema: "triplea");
        }
    }
}
