using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditTrailToTreasuryTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CreatedByUserId",
                table: "TreasuryTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedByUsername",
                table: "TreasuryTransactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryTransactions_CreatedByUserId",
                table: "TreasuryTransactions",
                column: "CreatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_TreasuryTransactions_Users_CreatedByUserId",
                table: "TreasuryTransactions",
                column: "CreatedByUserId",
                principalTable: "Users",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TreasuryTransactions_Users_CreatedByUserId",
                table: "TreasuryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_TreasuryTransactions_CreatedByUserId",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "TreasuryTransactions");

            migrationBuilder.DropColumn(
                name: "CreatedByUsername",
                table: "TreasuryTransactions");
        }
    }
}
