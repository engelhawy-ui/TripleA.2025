namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// زرع أسعار التراخيص الرسمية (قرار 773 لسنة 2025، وبدون
    /// تخفيض قرار 1044 لسنة 2026 للصناعي) لسبع مدن طلبها صاحب
    /// البرنامج، سكني وصناعي فقط. SQL واحد idempotent يطبّقه
    /// ترحيل v02.18.10 عند فتح البرنامج بعد التحديث، وزرع أول
    /// تشغيل على قاعدة جديدة.
    ///
    /// إصلاح v02.18.12: المطابقة مطبّعة بالكامل (مسافات وفواصل
    /// وهمزات وتاء مربوطة وألف مقصورة تُزال/تُوحّد قبل المقارنة)
    /// وكل إدخال INSERT OR IGNORE، فلا يفشل الترحيل كله أبدًا
    /// بسبب مدينة أو نشاط أو بند موجود بصيغة اسم مختلفة، ولا
    /// تتكرر مدينة، ولا يُطغى على سعر عدّله المستخدم يدويًا.
    /// بنود المسطحات الستة بسعر متر المدينة×النشاط كاملًا،
    /// والسور 25% منه.
    /// </summary>
    public static class LicensePricingSeedService
    {
        public const string EffectiveFrom = "2026-12-18 00:00:00";

        /// <summary>تعبير SQL يطبّع اسمًا عربيًا للمقارنة المتسامحة.</summary>
        private static string Norm(string column) =>
            "REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(" +
            "REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(" +
            column +
            ", ' ', ''), char(9), ''), '،', ''), ',', ''), 'ـ', ''), '-', ''), " +
            "'أ', 'ا'), 'إ', 'ا'), 'آ', 'ا'), 'ة', 'ه'), 'ى', 'ي'), " +
            "'ؤ', 'و'), 'ئ', 'ي')";

        public static readonly string SeedSql = @"
-- أنشطة: مطابقة مطبّعة + OR IGNORE فلا يفشل الزرع أبدًا باسم موجود.
INSERT OR IGNORE INTO LicenseActivities (Name, IsActive, LastUpdated)
SELECT 'سكني', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities
    WHERE " + Norm("Name") + @" = 'سكني');
INSERT OR IGNORE INTO LicenseActivities (Name, IsActive, LastUpdated)
SELECT 'صناعي', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities
    WHERE " + Norm("Name") + @" = 'صناعي');

-- مدن ناقصة فقط، بمطابقة مطبّعة لكل الصيغ المعروفة.
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'العاشر من رمضان، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('العاشرمنرمضانالشرقيه', 'العاشرمنرمضان'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'الحسينية، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('الحسينيهالشرقيه', 'الحسينيه'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'العبور', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('العبور', 'مدينهالعبور'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'مدينة بدر', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('مدينهبدر', 'بدر'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'الشروق', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('الشروق', 'مدينهالشروق'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'القاهرة الجديدة', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('القاهرهالجديده', 'القاهرهالجديده', 'مدينهالقاهرهالجديده'));
INSERT OR IGNORE INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'قرية الغرقدة، الحسينية، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE " + Norm("Name") + @" IN ('قريهالغرقدهالحسينيهالشرقيه', 'قريهالغرقدهالحسينيهالشرقيه', 'الغرقده', 'الغرقده', 'قريهالغرقده', 'قريهالغرقده'));

DROP TABLE IF EXISTS temp._triplea_seed_cities;
CREATE TEMP TABLE _triplea_seed_cities (
    CityId INTEGER NOT NULL,
    ResidentialRate REAL NOT NULL,
    IndustrialRate REAL NOT NULL
);
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1000, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('العاشرمنرمضانالشرقيه', 'العاشرمنرمضان')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'العاشرمنرمضانالشرقيه' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 800, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('الحسينيهالشرقيه', 'الحسينيه')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'الحسينيهالشرقيه' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('العبور', 'مدينهالعبور')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'العبور' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('مدينهبدر', 'بدر')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'مدينهبدر' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('الشروق', 'مدينهالشروق')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'الشروق' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('القاهرهالجديده', 'القاهرهالجديده', 'مدينهالقاهرهالجديده')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'القاهرهالجديده' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 300, 1400 FROM LicenseCities
WHERE " + Norm("Name") + @" IN ('قريهالغرقدهالحسينيهالشرقيه', 'قريهالغرقدهالحسينيهالشرقيه', 'الغرقده', 'الغرقده', 'قريهالغرقده', 'قريهالغرقده')
ORDER BY CASE WHEN " + Norm("Name") + @" = 'قريهالغرقدهالحسينيهالشرقيه' THEN 0 ELSE 1 END, Id
LIMIT 1;

-- البنود السبعة: أي صف موجود لنفس التركيبة بأي صيغة اسم
-- يمنع الزرع لذلك البند، وOR IGNORE يحمي من أي تعارض فريد.
INSERT OR IGNORE INTO LicenseCostItems
    (ItemName, UnitPrice, LicenseCityId, LicenseActivityId,
     EffectiveFrom, IsActive, LastUpdated)
SELECT item.Name,
       CASE WHEN " + Norm("activity.Name") + @" = 'سكني'
            THEN city.ResidentialRate ELSE city.IndustrialRate END
       * item.Factor,
       city.CityId, activity.Id,
       '2026-12-18 00:00:00', 1, '2026-12-18 00:00:00'
FROM _triplea_seed_cities city
JOIN LicenseActivities activity
  ON " + Norm("activity.Name") + @" IN ('سكني', 'صناعي')
JOIN (
    SELECT 'تكاليف السور' AS Name, 0.25 AS Factor, 'تكاليفالسور' AS A1, 'طولالسور' AS A2, 'السور' AS A3, 'سور' AS A4 UNION ALL SELECT 'تكاليف البدروم' AS Name, 1.0 AS Factor, 'تكاليفالبدروم' AS A1, 'مسطحالبدروم' AS A2, 'البدروم' AS A3, 'بدروم' AS A4 UNION ALL SELECT 'تكاليف الدور الأرضي' AS Name, 1.0 AS Factor, 'تكاليفالدورالارضي' AS A1, 'مسطحالدورالارضي' AS A2, 'مسطحالدورالارضي' AS A3, 'الدورالارضي' AS A4 UNION ALL SELECT 'تكاليف الدور المتكرر' AS Name, 1.0 AS Factor, 'تكاليفالدورالمتكرر' AS A1, 'مسطحالدورالمتكرر' AS A2, 'الدورالمتكرر' AS A3, 'دورمتكرر' AS A4 UNION ALL SELECT 'تكاليف الميزانين' AS Name, 1.0 AS Factor, 'تكاليفالميزانين' AS A1, 'مسطحالميزانين' AS A2, 'الميزانين' AS A3, 'ميزانين' AS A4 UNION ALL SELECT 'تكاليف غرف السطح' AS Name, 1.0 AS Factor, 'تكاليفغرفالسطح' AS A1, 'غرفالسطح' AS A2, 'غرفسطح' AS A3, 'السطح' AS A4 UNION ALL SELECT 'تكاليف الخزان السفلي' AS Name, 1.0 AS Factor, 'تكاليفالخزانالسفلي' AS A1, 'الخزانالارضي' AS A2, 'الخزانالارضي' AS A3, 'خزانارضي' AS A4
) item
WHERE NOT EXISTS (
    SELECT 1 FROM LicenseCostItems existing
    WHERE existing.LicenseCityId = city.CityId
      AND existing.LicenseActivityId = activity.Id
      AND " + Norm("existing.ItemName") + @" IN (item.A1, item.A2, item.A3, item.A4)
);

DROP TABLE IF EXISTS temp._triplea_seed_cities;
";
    }
}
