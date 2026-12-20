using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class RestrictContractClientDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // علاقات عقود العميل ودفعاتها من Cascade إلى Restrict:
            // حذف عميل له عقد/دفعة يُمنع بدل حذف عقوده تبعًا له.
            // تغيير سلوك حذف فقط — لا صف يُعدَّل أو يُحذف، وإعادة
            // بناء جداول SQLite داخليًا تنسخ الصفوف كما هي.
            migrationBuilder.DropForeignKey(
                name: "FK_ContractPayments_Clients_ClientId",
                table: "ContractPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts");

            migrationBuilder.AddForeignKey(
                name: "FK_ContractPayments_Clients_ClientId",
                table: "ContractPayments",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                table: "ProfessionalLicenseContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                table: "ProfessionalSupervisionContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContractPayments_Clients_ClientId",
                table: "ContractPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                table: "ProfessionalLicenseContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts");

            migrationBuilder.AddForeignKey(
                name: "FK_ContractPayments_Clients_ClientId",
                table: "ContractPayments",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_LandLicenseContracts_Clients_ClientId",
                table: "LandLicenseContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfessionalLicenseContracts_Clients_ClientId",
                table: "ProfessionalLicenseContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfessionalSupervisionContracts_Clients_ClientId",
                table: "ProfessionalSupervisionContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_SupervisionContracts_Clients_ClientId",
                table: "SupervisionContracts",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "ID",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
