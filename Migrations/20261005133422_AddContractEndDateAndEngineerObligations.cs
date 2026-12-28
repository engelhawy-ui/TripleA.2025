using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddContractEndDateAndEngineerObligations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Add new columns first so legacy scope/terms can be
            // preserved into them before the old columns drop.
            migrationBuilder.AddColumn<bool>(
                name: "ScopeFinishingWorks",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "EngineerObligations",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
            migrationBuilder.AddColumn<string>(
                name: "ContractEndDate",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            // حفظ قبل الإسقاط: أعمدة النطاق/الشروط القديمة تُنقل
            // إلى EngineerObligations حرفيًا (والتشطيبات الداخلية/
            // الخارجية إلى ScopeFinishingWorks) بدل محوها من عقود
            // إشراف قائمة عند الترقية.
            migrationBuilder.Sql(@"
UPDATE ProfessionalSupervisionContracts
SET ScopeFinishingWorks =
        CASE WHEN ScopeInteriorFinishes <> 0
                   OR ScopeExteriorFinishes <> 0 THEN 1 ELSE 0 END,
    EngineerObligations = TRIM(COALESCE(EngineerObligations, '') ||
        CASE WHEN ContractorManagement <> 0 OR MaterialProcurement <> 0
                   OR QuantitySurveying <> 0 OR RedesignServices <> 0
                   OR ScheduleManagement <> 0 OR ScopeExteriorFinishes <> 0
                   OR ScopeInteriorFinishes <> 0 OR SupervisionOnExecution <> 0
                   OR SupplierManagement <> 0 OR TechnicalSupervision <> 0
                   OR TRIM(COALESCE(SuspensionTerms, '')) <> ''
                   OR TRIM(COALESCE(EngineerRoleDescription, '')) <> ''
                   OR TRIM(COALESCE(ContractEndCondition, '')) <> ''
             THEN ' [نطاق/شروط محفوظة من عقد الإشراف قبل الترقية:' ||
                CASE WHEN ContractorManagement <> 0 THEN ' إدارة المقاولين؛' ELSE '' END ||
                CASE WHEN MaterialProcurement <> 0 THEN ' توريد المواد؛' ELSE '' END ||
                CASE WHEN QuantitySurveying <> 0 THEN ' حصر الكميات؛' ELSE '' END ||
                CASE WHEN RedesignServices <> 0 THEN ' إعادة التصميم؛' ELSE '' END ||
                CASE WHEN ScheduleManagement <> 0 THEN ' إدارة الجدول الزمني؛' ELSE '' END ||
                CASE WHEN ScopeExteriorFinishes <> 0 THEN ' تشطيبات خارجية؛' ELSE '' END ||
                CASE WHEN ScopeInteriorFinishes <> 0 THEN ' تشطيبات داخلية؛' ELSE '' END ||
                CASE WHEN SupervisionOnExecution <> 0 THEN ' الإشراف على التنفيذ؛' ELSE '' END ||
                CASE WHEN SupplierManagement <> 0 THEN ' إدارة الموردين؛' ELSE '' END ||
                CASE WHEN TechnicalSupervision <> 0 THEN ' الإشراف الفني؛' ELSE '' END ||
                CASE WHEN TRIM(COALESCE(SuspensionTerms, '')) <> ''
                     THEN ' شروط الإيقاف: ' || SuspensionTerms || '؛' ELSE '' END ||
                CASE WHEN TRIM(COALESCE(EngineerRoleDescription, '')) <> ''
                     THEN ' وصف دور المهندس: ' || EngineerRoleDescription || '؛' ELSE '' END ||
                CASE WHEN TRIM(COALESCE(ContractEndCondition, '')) <> ''
                     THEN ' شرط انتهاء العقد: ' || ContractEndCondition || '؛' ELSE '' END ||
                ']'
             ELSE '' END);
");

            // Drop columns that are no longer needed
            migrationBuilder.DropColumn(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "ContractorManagement",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "MaterialProcurement",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "QuantitySurveying",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "RedesignServices",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "ScheduleManagement",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "ScopeExteriorFinishes",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "SupervisionOnExecution",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "SupplierManagement",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "TechnicalSupervision",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "SuspensionTerms",
                table: "ProfessionalSupervisionContracts");
            migrationBuilder.DropColumn(
                name: "EngineerRoleDescription",
                table: "ProfessionalSupervisionContracts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContractEndDate",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "EngineerObligations",
                table: "ProfessionalSupervisionContracts");

            migrationBuilder.DropColumn(
                name: "ScopeFinishingWorks",
                table: "ProfessionalSupervisionContracts");

            // Add back old columns
            migrationBuilder.AddColumn<string>(
                name: "ContractEndCondition",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ContractorManagement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MaterialProcurement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "QuantitySurveying",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RedesignServices",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScheduleManagement",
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
                name: "ScopeInteriorFinishes",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SupervisionOnExecution",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SupplierManagement",
                table: "ProfessionalSupervisionContracts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "TechnicalSupervision",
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
                name: "EngineerRoleDescription",
                table: "ProfessionalSupervisionContracts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }
    }
}
