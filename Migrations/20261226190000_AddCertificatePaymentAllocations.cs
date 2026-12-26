using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddCertificatePaymentAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ربط دفعات مقاولين BOQ (بند 8): جدول تصنيف
            // إلحاقي جديد فقط لدفعات مورد قائمة — لا تعديل
            // جداول قائمة ولا بذر ولا مال جديد. بلا مفاتيح
            // أجنبية معلنة كأحداث الاحتجاز؛ الدمج يصلح
            // الروابط بعد إعادة الترقيم.
            migrationBuilder.CreateTable(
                name: "CertificatePaymentAllocations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 36, nullable: false),
                    ActorRole = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ActorUserKey = table.Column<int>(type: "INTEGER", nullable: true),
                    ActorUsername = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AgreementId = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18, 2)", nullable: false),
                    CertificateId = table.Column<int>(type: "INTEGER", nullable: true),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    ReversedKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    ReversesAllocationId = table.Column<string>(type: "TEXT", maxLength: 36, nullable: true),
                    SupplierPaymentId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificatePaymentAllocations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_AgreementId_OccurredAtUtc",
                table: "CertificatePaymentAllocations",
                columns: new[] { "AgreementId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_CertificateId",
                table: "CertificatePaymentAllocations",
                column: "CertificateId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificatePaymentAllocations_SupplierPaymentId",
                table: "CertificatePaymentAllocations",
                column: "SupplierPaymentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CertificatePaymentAllocations");
        }
    }
}
