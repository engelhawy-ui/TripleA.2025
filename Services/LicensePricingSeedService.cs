namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// زرع أسعار التراخيص الرسمية (قرار 773 لسنة 2025، وبدون
    /// تخفيض قرار 1044 لسنة 2026 للصناعي) لسبع مدن طلبها صاحب
    /// البرنامج، سكني وصناعي فقط. SQL واحد idempotent يطبّقه
    /// ترحيل v02.18.10 مرة واحدة عند فتح البرنامج بعد التحديث:
    /// ينشئ المدينة الناقصة (بمطابقة أسماء بديلة معروفة حتى لا
    /// تتكرر مدينة موجودة باسم أقصر)، ويزرع البنود السبعة فقط
    /// حيث لا يوجد أي صف سعر سابق لنفس المدينة×النشاط×البند —
    /// فلا يطغى أبدًا على سعر عدّله المستخدم يدويًا، ولا يمس
    /// بنودًا أخرى أو نسبًا ثابتة، ولا يغيّر لقطات حسابات قديمة.
    /// بنود المسطحات الستة بسعر متر المدينة×النشاط كاملًا كما
    /// طلب المستخدم (بلا معاملات مخترعة)، والسور 25% منه.
    /// </summary>
    public static class LicensePricingSeedService
    {
        public const string EffectiveFrom = "2026-12-18 00:00:00";

        public const string SeedSql = @"
INSERT INTO LicenseActivities (Name, IsActive, LastUpdated)
SELECT 'سكني', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'سكني');
INSERT INTO LicenseActivities (Name, IsActive, LastUpdated)
SELECT 'صناعي', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseActivities WHERE TRIM(Name) = 'صناعي');

-- إنشاء المدن الناقصة فقط؛ الاسم البديل الأقصر الموجود أصلًا
-- (من ترحيل التسعير المرن أو إدخال المستخدم) يمنع التكرار.
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'العاشر من رمضان، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('العاشر من رمضان، الشرقية', 'العاشر من رمضان'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'الحسينية، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('الحسينية، الشرقية', 'الحسينية'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'العبور', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('العبور', 'مدينة العبور'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'مدينة بدر', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('مدينة بدر', 'بدر'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'الشروق', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('الشروق', 'مدينة الشروق'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'القاهرة الجديدة', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('القاهرة الجديدة', 'القاهره الجديده', 'مدينة القاهرة الجديدة'));
INSERT INTO LicenseCities (Name, IsActive, LastUpdated)
SELECT 'قرية الغرقدة، الحسينية، الشرقية', 1, '2026-12-18 00:00:00'
WHERE NOT EXISTS (SELECT 1 FROM LicenseCities
    WHERE TRIM(Name) IN ('قرية الغرقدة، الحسينية، الشرقية',
        'قرية الغرقده، الحسينية، الشرقية', 'الغرقدة', 'الغرقده',
        'قرية الغرقدة', 'قرية الغرقده'));

DROP TABLE IF EXISTS temp._triplea_seed_cities;
CREATE TEMP TABLE _triplea_seed_cities (
    CityId INTEGER NOT NULL,
    ResidentialRate REAL NOT NULL,
    IndustrialRate REAL NOT NULL
);
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1000, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('العاشر من رمضان، الشرقية', 'العاشر من رمضان')
ORDER BY CASE WHEN TRIM(Name) = 'العاشر من رمضان، الشرقية' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 800, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('الحسينية، الشرقية', 'الحسينية')
ORDER BY CASE WHEN TRIM(Name) = 'الحسينية، الشرقية' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('العبور', 'مدينة العبور')
ORDER BY CASE WHEN TRIM(Name) = 'العبور' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('مدينة بدر', 'بدر')
ORDER BY CASE WHEN TRIM(Name) = 'مدينة بدر' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('الشروق', 'مدينة الشروق')
ORDER BY CASE WHEN TRIM(Name) = 'الشروق' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 1400, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('القاهرة الجديدة', 'القاهره الجديده', 'مدينة القاهرة الجديدة')
ORDER BY CASE WHEN TRIM(Name) = 'القاهرة الجديدة' THEN 0 ELSE 1 END, Id
LIMIT 1;
INSERT INTO _triplea_seed_cities (CityId, ResidentialRate, IndustrialRate)
SELECT Id, 300, 1400 FROM LicenseCities
WHERE TRIM(Name) IN ('قرية الغرقدة، الحسينية، الشرقية',
    'قرية الغرقده، الحسينية، الشرقية', 'الغرقدة', 'الغرقده',
    'قرية الغرقدة', 'قرية الغرقده')
ORDER BY CASE WHEN TRIM(Name) = 'قرية الغرقدة، الحسينية، الشرقية' THEN 0 ELSE 1 END, Id
LIMIT 1;

-- البنود السبعة: المسطحات بسعر المتر كاملًا، والسور 25%.
-- أي صف موجود أصلًا لنفس التركيبة (بأي تاريخ أو حالة، وبأي
-- من أسماء البند المعروفة) يمنع الزرع لذلك البند تمامًا.
INSERT INTO LicenseCostItems
    (ItemName, UnitPrice, LicenseCityId, LicenseActivityId,
     EffectiveFrom, IsActive, LastUpdated)
SELECT item.Name,
       CASE WHEN activity.Name = 'سكني'
            THEN city.ResidentialRate ELSE city.IndustrialRate END
       * item.Factor,
       city.CityId, activity.Id,
       '2026-12-18 00:00:00', 1, '2026-12-18 00:00:00'
FROM _triplea_seed_cities city
JOIN LicenseActivities activity
  ON TRIM(activity.Name) IN ('سكني', 'صناعي')
JOIN (
    SELECT 'تكاليف السور' AS Name, 0.25 AS Factor,
           'طول السور' AS Alt1, 'السور' AS Alt2, 'سور' AS Alt3
    UNION ALL SELECT 'تكاليف البدروم', 1.0,
           'مسطح البدروم', 'البدروم', 'بدروم'
    UNION ALL SELECT 'تكاليف الدور الأرضي', 1.0,
           'مسطح الدور الارضي', 'مسطح الدور الأرضي', 'الدور الارضي'
    UNION ALL SELECT 'تكاليف الدور المتكرر', 1.0,
           'مسطح الدور المتكرر', 'الدور المتكرر', 'دور متكرر'
    UNION ALL SELECT 'تكاليف الميزانين', 1.0,
           'مسطح الميزانين', 'الميزانين', 'ميزانين'
    UNION ALL SELECT 'تكاليف غرف السطح', 1.0,
           'غرف السطح', 'غرف سطح', 'السطح'
    UNION ALL SELECT 'تكاليف الخزان السفلي', 1.0,
           'الخزان الارضي', 'الخزان الأرضي', 'خزان ارضي'
) item
WHERE NOT EXISTS (
    SELECT 1 FROM LicenseCostItems existing
    WHERE existing.LicenseCityId = city.CityId
      AND existing.LicenseActivityId = activity.Id
      AND TRIM(existing.ItemName) IN
          (item.Name, item.Alt1, item.Alt2, item.Alt3)
);

DROP TABLE IF EXISTS temp._triplea_seed_cities;
";
    }
}
