using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.16: انهيار فتح «إدارة العملاء» بعد اعتماد نسخة
    /// السحابة — InvalidOperationException: The data is NULL at
    /// ordinal 1 في SqliteValueReader.GetString. السبب: صفوف
    /// LicenseCostItems قديمة/خارجية قيم EffectiveFrom وIsActive
    /// (ومدينتها/نشاطها) NULL، والعمودان في القاعدة الحية قابلان
    /// لـNULL بينما كان النموذج يعلنهما غير قابلين، فقرأ EF
    /// العمود رقم 1 (EffectiveFrom) دون فحص IsDBNull. الإصلاح:
    /// النوعان قابلان لـNULL في النموذج، وNULL تعني افتراضي هجرة
    /// التسعير المرن (سارٍ من 2024-01-01 وفعّال) عبر
    /// EffectiveFromOrDefault/IsActiveOrDefault، بلا تعديل بيانات.
    /// بيانات اصطناعية فقط وبمخطط القاعدة الحية نفسه.
    /// </summary>
    [Collection("PermissionService")]
    public class LicenseCostItemNullTolerance21816Tests
    {
        private static string CreateLiveLikeDb()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-null-cost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "synthetic.db");
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            Exec(connection, @"
CREATE TABLE LicenseCities (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL, IsActive INTEGER NOT NULL, LastUpdated TEXT NOT NULL);
CREATE TABLE LicenseActivities (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL, IsActive INTEGER NOT NULL, LastUpdated TEXT NOT NULL);
-- مخطط القاعدة الحية حرفيًا: EffectiveFrom/IsActive قابلان لـNULL
CREATE TABLE LicenseCostItems (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ItemName TEXT NOT NULL, UnitPrice TEXT NOT NULL,
    LastUpdated TEXT NOT NULL,
    EffectiveFrom TEXT, IsActive INTEGER,
    LicenseActivityId INTEGER, LicenseCityId INTEGER);
INSERT INTO LicenseCities (Id, Name, IsActive, LastUpdated)
    VALUES (1, 'مدينة تجريبية', 1, '2026-12-18 00:00:00');
INSERT INTO LicenseActivities (Id, Name, IsActive, LastUpdated)
    VALUES (1, 'سكني', 1, '2026-12-18 00:00:00');
-- صف طبيعي كامل
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, LastUpdated, EffectiveFrom, IsActive,
     LicenseCityId, LicenseActivityId)
    VALUES (1, 'بند طبيعي', '100', '2026-12-18 00:00:00',
            '2026-12-18 00:00:00', 1, 1, 1);
-- الصفوف المسببة للانهيار: NULL في الأربعة كما في الحية
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, LastUpdated, EffectiveFrom, IsActive,
     LicenseCityId, LicenseActivityId)
    VALUES (99, 'بند قديم', '50', '2024-01-01 00:00:00',
            NULL, NULL, NULL, NULL),
           (100, 'بند قديم ثانٍ', '60', '2024-01-01 00:00:00',
            NULL, NULL, NULL, NULL);
-- صف مرتبط بمدينة/نشاط لكن تاريخه وحالته NULL
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, LastUpdated, EffectiveFrom, IsActive,
     LicenseCityId, LicenseActivityId)
    VALUES (101, 'بند مرتبط بلا تاريخ', '70', '2024-01-01 00:00:00',
            NULL, NULL, 1, 1);
-- صف معطّل صراحة يبقى معطّلًا
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, LastUpdated, EffectiveFrom, IsActive,
     LicenseCityId, LicenseActivityId)
    VALUES (102, 'بند معطّل', '80', '2024-01-01 00:00:00',
            '2024-01-01 00:00:00', 0, 1, 1);");
            return path;
        }

        private static void Exec(SqliteConnection c, string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static AppDbContext ContextFor(string path)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        [Fact]
        public void LoadLicensePricingQueries_NullEffectiveFromAndIsActive_DoNotThrow()
        {
            string path = CreateLiveLikeDb();
            using var db = ContextFor(path);

            // نفس استعلامات ClientsPage.LoadLicensePricing حرفيًا
            var cities = db.LicenseCities.AsNoTracking()
                .OrderBy(c => c.Name).ToList();
            var activities = db.LicenseActivities.AsNoTracking()
                .OrderBy(a => a.Name).ToList();
            var rows = db.LicenseCostItems.AsNoTracking().ToList();

            Assert.Single(cities);
            Assert.Single(activities);
            Assert.Equal(5, rows.Count);

            var orphan = rows.Single(r => r.Id == 99);
            Assert.Null(orphan.EffectiveFrom);
            Assert.Null(orphan.IsActive);
            Assert.Equal(new DateTime(2024, 1, 1),
                orphan.EffectiveFromOrDefault);
            Assert.True(orphan.IsActiveOrDefault);

            var disabled = rows.Single(r => r.Id == 102);
            Assert.False(disabled.IsActiveOrDefault);
        }

        [Fact]
        public void PricingLogic_NullRows_InertOrDefaulted_NormalRowsUnaffected()
        {
            string path = CreateLiveLikeDb();
            using var db = ContextFor(path);
            var rows = db.LicenseCostItems.AsNoTracking().ToList();
            var activities = db.LicenseActivities.AsNoTracking().ToList();
            var onDate = new DateTime(2026, 12, 19);

            // الصفوف اليتيمة (بلا مدينة/نشاط) لا تدخل التسعير،
            // والمرتبط بلا تاريخ يُعامل بالافتراضي، والمعطّل خارج
            var effective = LicensePricingService.SelectEffectivePriceRows(
                rows, cityId: 1, activityId: 1, onDate);
            Assert.Equal(
                new[] { "بند طبيعي", "بند مرتبط بلا تاريخ" },
                effective.Select(r => r.ItemName)
                    .OrderBy(n => n, StringComparer.Ordinal).ToArray());

            var available = LicensePricingService.AvailableActivities(
                activities, rows, cityId: 1, onDate);
            Assert.Single(available);

            // تكرار التركيبة يقارن بالافتراضي لا ينهار على NULL
            var candidate = new LicenseCostItem
            {
                ItemName = "بند مرتبط بلا تاريخ",
                LicenseCityId = 1,
                LicenseActivityId = 1,
                EffectiveFrom = new DateTime(2024, 1, 1),
            };
            Assert.True(LicensePricingService.IsDuplicateCombination(
                rows, candidate));

            // نسخ أسعار المدينة يتخطى اليتيم ولا ينهار
            var planned = LicensePricingService.PlanCopyCityPrices(
                rows, sourceCityId: 1, targetCityId: 2, onDate);
            Assert.Equal(2, planned.Count);
            Assert.All(planned, p =>
            {
                Assert.Equal(2, p.LicenseCityId);
                Assert.True(p.IsActiveOrDefault);
            });
        }

        [Fact]
        public void Find_NullRow_LoadsAndTogglesFromDefault()
        {
            string path = CreateLiveLikeDb();
            using var db = ContextFor(path);

            // مسار ManageLicenseCostsPage.TogglePrice_Click
            var row = db.LicenseCostItems.Find(99);
            Assert.NotNull(row);
            row!.IsActive = !row.IsActiveOrDefault;
            Assert.False(row.IsActive);
        }
    }
}
