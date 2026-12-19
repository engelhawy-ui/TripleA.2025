using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.10: زرع أسعار رسمية لسبع مدن × سكني/صناعي × سبعة
    /// بنود (مسطحات بسعر المتر كاملًا والسور 25%، صناعي بلا
    /// تخفيض) — idempotent ولا يطغى على سعر يدوي.
    /// </summary>
    public class OfficialLicenseCityPrices21810Tests
    {
        private static readonly (string City, decimal Residential, decimal Industrial)[] Expected =
        {
            ("العاشر من رمضان، الشرقية", 1000, 1400),
            ("الحسينية، الشرقية", 800, 1400),
            ("العبور", 1400, 1400),
            ("مدينة بدر", 1400, 1400),
            ("الشروق", 1400, 1400),
            ("القاهرة الجديدة", 1400, 1400),
            ("قرية الغرقدة، الحسينية، الشرقية", 300, 1400),
        };

        private static readonly string[] SurfaceItems =
        {
            "تكاليف البدروم", "تكاليف الدور الأرضي", "تكاليف الدور المتكرر",
            "تكاليف الميزانين", "تكاليف غرف السطح", "تكاليف الخزان السفلي",
        };

        private static SqliteConnection OpenSeedDb(string? setupSql = null)
        {
            string path = Path.Combine(Path.GetTempPath(),
                "triplea-seed-" + Guid.NewGuid().ToString("N") + ".db");
            var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            Exec(connection, @"
CREATE TABLE LicenseCities (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL, IsActive INTEGER NOT NULL, LastUpdated TEXT NOT NULL);
CREATE TABLE LicenseActivities (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL, IsActive INTEGER NOT NULL, LastUpdated TEXT NOT NULL);
CREATE TABLE LicenseCostItems (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ItemName TEXT NOT NULL, UnitPrice TEXT NOT NULL,
    LicenseCityId INTEGER NULL, LicenseActivityId INTEGER NULL,
    EffectiveFrom TEXT NOT NULL, IsActive INTEGER NOT NULL,
    LastUpdated TEXT NOT NULL);
CREATE UNIQUE INDEX IX_LicenseCities_Name ON LicenseCities(Name);
CREATE UNIQUE INDEX IX_LicenseActivities_Name ON LicenseActivities(Name);
CREATE UNIQUE INDEX IX_LicenseCostItems_Combo ON LicenseCostItems
    (LicenseCityId, LicenseActivityId, ItemName, EffectiveFrom);");
            if (setupSql != null) Exec(connection, setupSql);
            return connection;
        }

        private static void Exec(SqliteConnection c, string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static long Scalar(SqliteConnection c, string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        private static decimal Price(SqliteConnection c, string city,
            string activity, string item)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"
SELECT i.UnitPrice FROM LicenseCostItems i
JOIN LicenseCities ci ON ci.Id = i.LicenseCityId
JOIN LicenseActivities a ON a.Id = i.LicenseActivityId
WHERE ci.Name = $city AND a.Name = $activity AND i.ItemName = $item";
            cmd.Parameters.AddWithValue("$city", city);
            cmd.Parameters.AddWithValue("$activity", activity);
            cmd.Parameters.AddWithValue("$item", item);
            object? value = cmd.ExecuteScalar();
            Assert.NotNull(value);
            return Convert.ToDecimal(value,
                System.Globalization.CultureInfo.InvariantCulture);
        }

        [Fact]
        public void Seed_SevenCities_TwoActivities_SevenItems_OfficialRates()
        {
            using var db = OpenSeedDb();
            Exec(db, LicensePricingSeedService.SeedSql);

            Assert.Equal(7, Scalar(db, "SELECT COUNT(*) FROM LicenseCities"));
            Assert.Equal(2, Scalar(db, "SELECT COUNT(*) FROM LicenseActivities"));
            Assert.Equal(7 * 2 * 7,
                Scalar(db, "SELECT COUNT(*) FROM LicenseCostItems"));

            foreach (var (city, residential, industrial) in Expected)
            {
                foreach (string item in SurfaceItems)
                {
                    Assert.Equal(residential, Price(db, city, "سكني", item));
                    Assert.Equal(industrial, Price(db, city, "صناعي", item));
                }
                Assert.Equal(residential * 0.25m,
                    Price(db, city, "سكني", "تكاليف السور"));
                Assert.Equal(industrial * 0.25m,
                    Price(db, city, "صناعي", "تكاليف السور"));
            }

            // لا تجاري/إداري/تعليمي لهذه المدن.
            Assert.Equal(0, Scalar(db, @"
SELECT COUNT(*) FROM LicenseCostItems i
JOIN LicenseActivities a ON a.Id = i.LicenseActivityId
WHERE a.Name NOT IN ('سكني', 'صناعي')"));
        }

        [Fact]
        public void Seed_Rerun_NoDuplicates()
        {
            using var db = OpenSeedDb();
            Exec(db, LicensePricingSeedService.SeedSql);
            Exec(db, LicensePricingSeedService.SeedSql);
            Exec(db, LicensePricingSeedService.SeedSql);
            Assert.Equal(7, Scalar(db, "SELECT COUNT(*) FROM LicenseCities"));
            Assert.Equal(2, Scalar(db, "SELECT COUNT(*) FROM LicenseActivities"));
            Assert.Equal(98, Scalar(db, "SELECT COUNT(*) FROM LicenseCostItems"));
        }

        [Fact]
        public void Seed_PreservesManualPriceAndExistingShortCityName()
        {
            // مدينة العاشر موجودة باسمها القصير من ترحيل سابق،
            // وسعر أرضي سكني عدّله المستخدم يدويًا، ونشاط تجاري
            // موجود — لا تكرار مدينة، لا طغيان، لا أسعار تجاري.
            using var db = OpenSeedDb(@"
INSERT INTO LicenseCities (Id, Name, IsActive, LastUpdated)
VALUES (1, 'العاشر من رمضان', 1, '2026-12-18 00:00:00');
INSERT INTO LicenseActivities (Id, Name, IsActive, LastUpdated) VALUES
    (1, 'سكني', 1, '2026-12-18 00:00:00'),
    (2, 'تجاري', 1, '2026-12-18 00:00:00'),
    (3, 'صناعي', 1, '2026-12-18 00:00:00');
INSERT INTO LicenseCostItems
    (ItemName, UnitPrice, LicenseCityId, LicenseActivityId,
     EffectiveFrom, IsActive, LastUpdated)
VALUES ('مسطح الدور الارضي', '1234', 1, 1,
        '2025-01-01 00:00:00', 1, '2025-01-01 00:00:00');");
            Exec(db, LicensePricingSeedService.SeedSql);
            Exec(db, LicensePricingSeedService.SeedSql);

            Assert.Equal(7, Scalar(db, "SELECT COUNT(*) FROM LicenseCities"));
            Assert.Equal(1, Scalar(db,
                "SELECT COUNT(*) FROM LicenseCities WHERE Name LIKE 'العاشر%'"));
            Assert.Equal(1234, Price(db, "العاشر من رمضان", "سكني",
                "مسطح الدور الارضي"));
            // بقية بنود العاشر سكني زُرعت، والصناعي كامل.
            Assert.Equal(250, Price(db, "العاشر من رمضان", "سكني",
                "تكاليف السور"));
            Assert.Equal(1400, Price(db, "العاشر من رمضان", "صناعي",
                "تكاليف الخزان السفلي"));
            Assert.Equal(0, Scalar(db, @"
SELECT COUNT(*) FROM LicenseCostItems WHERE LicenseActivityId = 2"));
            // 98 ناقص بند الأرضي اليدوي المحفوظ.
            Assert.Equal(98, Scalar(db, "SELECT COUNT(*) FROM LicenseCostItems"));
        }


        [Fact]
        public void Seed_AllCityNameVariantsPreexisting_NoErrorNoDuplicate()
        {
            // عطل v02.18.11 على ويندوز: UNIQUE constraint failed:
            // LicenseCities.Name. كل المدن السبع موجودة مسبقًا
            // بصيغ أسماء مختلفة (مسافات زائدة، فاصلة لاتينية،
            // همزات، تاء مربوطة/هاء، اسم قصير/طويل) وأنشطة
            // بصيغ مختلفة وسعر يدوي — الزرع مرتين بلا خطأ،
            // بلا تكرار، وبلا طغيان على اليدوي.
            using var db = OpenSeedDb(@"
INSERT INTO LicenseCities (Name, IsActive, LastUpdated) VALUES
    ('  العاشر  من رمضان , الشرقيه ', 1, '2026-01-01 00:00:00'),
    ('الحسينيه', 1, '2026-01-01 00:00:00'),
    ('مدينة  العبور', 1, '2026-01-01 00:00:00'),
    ('بدر', 1, '2026-01-01 00:00:00'),
    ('مدينه الشروق', 1, '2026-01-01 00:00:00'),
    ('القاهره الجديده', 1, '2026-01-01 00:00:00'),
    ('قريه الغرقده', 1, '2026-01-01 00:00:00');
INSERT INTO LicenseActivities (Name, IsActive, LastUpdated) VALUES
    (' سكني ', 1, '2026-01-01 00:00:00'),
    ('صناعى', 1, '2026-01-01 00:00:00');
INSERT INTO LicenseCostItems
    (ItemName, UnitPrice, LicenseCityId, LicenseActivityId,
     EffectiveFrom, IsActive, LastUpdated)
VALUES ('تكاليف  السور', '999', 3, 1,
        '2025-01-01 00:00:00', 1, '2025-01-01 00:00:00');");
            Exec(db, LicensePricingSeedService.SeedSql);
            Exec(db, LicensePricingSeedService.SeedSql);

            Assert.Equal(7, Scalar(db, "SELECT COUNT(*) FROM LicenseCities"));
            Assert.Equal(2, Scalar(db, "SELECT COUNT(*) FROM LicenseActivities"));
            // 98 ناقص سور العبور السكني اليدوي المحفوظ.
            Assert.Equal(98, Scalar(db, "SELECT COUNT(*) FROM LicenseCostItems"));
            Assert.Equal(999, Scalar(db, @"
SELECT CAST(UnitPrice AS INTEGER) FROM LicenseCostItems
WHERE LicenseCityId = 3 AND LicenseActivityId = 1"));
            // الأسعار زُرعت على صفوف الصيغ الموجودة نفسها.
            Assert.Equal(1000, Scalar(db, @"
SELECT CAST(i.UnitPrice AS INTEGER) FROM LicenseCostItems i
WHERE i.LicenseCityId = 1 AND i.LicenseActivityId = 1
  AND i.ItemName = 'تكاليف البدروم'"));
            Assert.Equal(300, Scalar(db, @"
SELECT CAST(i.UnitPrice AS INTEGER) FROM LicenseCostItems i
WHERE i.LicenseCityId = 7 AND i.LicenseActivityId = 1
  AND i.ItemName = 'تكاليف البدروم'"));
        }

        [Fact]
        public void SeededItems_ResolveExactlyInTemplateCalculation()
        {
            // أسماء البنود المزروعة تطابق مرادفات الحساب مطابقة
            // دقيقة (لا تقريبية بتنبيه ولا غموض يوقف الإخراج).
            var items = SurfaceItems.Append("تكاليف السور")
                .Select((name, i) => new LicenseCostItem
                {
                    Id = i + 1, ItemName = name, UnitPrice = 1000,
                    LicenseCityId = 1, LicenseActivityId = 1,
                    EffectiveFrom = new DateTime(2026, 12, 18), IsActive = true
                }).ToList();
            var aliasSets = new[]
            {
                ClientTemplateFiles.BasementCostAliases,
                ClientTemplateFiles.GroundFloorCostAliases,
                ClientTemplateFiles.RepeatedFloorCostAliases,
                ClientTemplateFiles.MezzanineCostAliases,
                ClientTemplateFiles.RoofRoomsCostAliases,
                ClientTemplateFiles.WaterTankCostAliases,
                ClientTemplateFiles.FenceCostAliases,
            };
            foreach (string[] aliases in aliasSets)
            {
                var match = ClientTemplateFiles.ResolveCostItem(items, aliases);
                Assert.Equal(ClientTemplateFiles.CostMatchKind.Exact, match.Kind);
            }
        }

        [Fact]
        public void AvailableActivities_SeededCity_ResidentialAndIndustrialOnly()
        {
            var activities = new[]
            {
                new LicenseActivity { Id = 1, Name = "سكني", IsActive = true },
                new LicenseActivity { Id = 2, Name = "تجاري", IsActive = true },
                new LicenseActivity { Id = 3, Name = "صناعي", IsActive = true },
                new LicenseActivity { Id = 4, Name = "إداري", IsActive = true },
                new LicenseActivity { Id = 5, Name = "تعليمي", IsActive = true },
            };
            var rows = new List<LicenseCostItem>();
            int id = 0;
            foreach (int activityId in new[] { 1, 3 })
                foreach (string item in SurfaceItems.Append("تكاليف السور"))
                    rows.Add(new LicenseCostItem
                    {
                        Id = ++id, ItemName = item, UnitPrice = 1000,
                        LicenseCityId = 9, LicenseActivityId = activityId,
                        EffectiveFrom = new DateTime(2026, 12, 18),
                        IsActive = true
                    });
            var available = LicensePricingService.AvailableActivities(
                activities, rows, 9, new DateTime(2026, 12, 18));
            Assert.Equal(new[] { "سكني", "صناعي" },
                available.Select(a => a.Name).ToArray());
        }
    }
}
