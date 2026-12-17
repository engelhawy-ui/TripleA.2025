using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Services;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class SeedOfficialLicenseCityPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // v02.18.10: زرع أسعار رسمية لسبع مدن (سكني/صناعي فقط،
            // صناعي بلا تخفيض) — بيانات فقط، بلا تغيير نموذج.
            // SQL idempotent ولا يطغى على سعر موجود يدويًا.
            migrationBuilder.Sql(LicensePricingSeedService.SeedSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // حذف ما زرعه هذا الترحيل بعينه فقط (نفس تاريخ السريان
            // والبنود السبعة)، والمدن المزروعة إن لم تُستخدم.
            migrationBuilder.Sql(@"
DELETE FROM LicenseCostItems
WHERE EffectiveFrom = '2026-12-18 00:00:00'
  AND TRIM(ItemName) IN ('تكاليف السور', 'تكاليف البدروم',
      'تكاليف الدور الأرضي', 'تكاليف الدور المتكرر',
      'تكاليف الميزانين', 'تكاليف غرف السطح', 'تكاليف الخزان السفلي');
DELETE FROM LicenseCities
WHERE LastUpdated = '2026-12-18 00:00:00'
  AND TRIM(Name) IN ('العاشر من رمضان، الشرقية', 'الحسينية، الشرقية',
      'العبور', 'مدينة بدر', 'الشروق', 'القاهرة الجديدة',
      'قرية الغرقدة، الحسينية، الشرقية')
  AND Id NOT IN (SELECT LicenseCityId FROM LicenseCostItems
                 WHERE LicenseCityId IS NOT NULL)
  AND Id NOT IN (SELECT LicenseCityId FROM Clients
                 WHERE LicenseCityId IS NOT NULL);");
        }
    }
}
