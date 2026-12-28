using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class FixProjectNameColumn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // كان هذا الترحيل فارغًا رغم أن مصممه يصف أعمدة
            // نطاق/شروط عقد الإشراف، فالقاعدة الجديدة لا تملكها
            // ويفشل الترحيل التالي عند قراءة ScopeInteriorFinishes
            // (no such column). إضافتها هنا تطابق المصمم؛ القواعد
            // التي عدّت هذا الترحيل أصلًا لا يعاد تشغيله عليها.
            migrationBuilder.AddColumn<string>(
                name: "ContractDuration",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "FeeBasisDescription",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProjectName",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ScopeConcreteWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeElectricalWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeExteriorFinishes",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeFlooringWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeInsulationWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopeMasonryWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ScopeOtherWork",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ScopePaintingWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopePlasterWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScopePlumbingWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SuspensionTerms",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "VisitSchedule",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContractDuration",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "FeeBasisDescription",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ProjectName",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeConcreteWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeElectricalWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeExteriorFinishes",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeFlooringWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeInsulationWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeMasonryWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeOtherWork",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopePaintingWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopePlasterWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopePlumbingWorks",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "SuspensionTerms",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "VisitSchedule",
                table: "ProfessionalSupervisionContracts");
        }
    }
}
