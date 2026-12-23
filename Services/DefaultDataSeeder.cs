using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// زرع أول تشغيل على قاعدة جديدة فقط: نماذج العملاء كما هي
    /// في بيانات المكتب الحالية (أ، ب، نموذج ج، أ1 — مستخرجة
    /// قراءة فقط من لقطة آمنة لقاعدة البيانات الحية 2026-12-17،
    /// أسماء ومساحات عامة فقط بلا بيانات عملاء)، ومدن وأنشطة
    /// وبنود وأسعار تكاليف التراخيص. قاعدة قائمة لا تُمس هنا
    /// إطلاقًا؛ أسعار المدن الجديدة تصلها بترحيل v02.18.10
    /// غير الطاغي على التعديلات اليدوية.
    /// </summary>
    public static class DefaultDataSeeder
    {
        public static readonly ClientModelConfiguration[] DefaultModels =
        {
            new() { ModelName = "أ", DefaultGroundFloorArea = 150m,
                DefaultRepeatedFloorArea = 120m, DefaultMezzanineArea = 0m,
                DefaultBasementArea = 80m, DefaultRoofRoomsArea = 30m,
                DefaultWaterTankArea = 0m, DefaultFenceLength = 40m,
                HasMezzanineFloor = false },
            new() { ModelName = "ب", DefaultGroundFloorArea = 134m,
                DefaultRepeatedFloorArea = 136.3m, DefaultMezzanineArea = 0m,
                DefaultBasementArea = 134m, DefaultRoofRoomsArea = 0m,
                DefaultWaterTankArea = 0m, DefaultFenceLength = 52.91m,
                // العلم مشتق من المساحة (صفر هنا) فلا ميزانين بلا مساحة
                HasMezzanineFloor = false },
            new() { ModelName = "نموذج ج", DefaultGroundFloorArea = 120m,
                DefaultRepeatedFloorArea = 100m, DefaultMezzanineArea = 0m,
                DefaultBasementArea = 0m, DefaultRoofRoomsArea = 25m,
                DefaultWaterTankArea = 0m, DefaultFenceLength = 35m,
                HasMezzanineFloor = false },
            new() { ModelName = "أ1", DefaultGroundFloorArea = 108m,
                DefaultRepeatedFloorArea = 125m, DefaultMezzanineArea = 0m,
                DefaultBasementArea = 50.24m, DefaultRoofRoomsArea = 0m,
                DefaultWaterTankArea = 0m, DefaultFenceLength = 50.24m,
                HasMezzanineFloor = false },
        };

        private static readonly string[] DefaultActivities =
            { "سكني", "تجاري", "صناعي", "إداري", "تعليمي" };

        /// <returns>عدد الصفوف المزروعة (نماذج+أنشطة)؛ صفر لقاعدة قائمة.</returns>
        public static int EnsureFirstRunDefaults(
            AppDbContext db, bool isNewDatabase)
        {
            if (!isNewDatabase) return 0;
            using var systemScope = PermissionService.BeginSystemSaveScope(
                "زرع بيانات أول تشغيل");
            int added = 0;

            // النماذج: قاعدة جديدة تحمل زرع الترحيلات العام
            // («نموذج أ/ب/ج» بأرقام عامة) — يُستبدل بنماذج المكتب
            // الفعلية ما دام لا عملاء بعد؛ وأي نموذج آخر موجود
            // يُترك كما هو ويُستكمل الناقص بالاسم فقط.
            var models = db.ClientModelConfigurations.ToList();
            bool noClients = !db.Clients.Any();
            foreach (var fallback in DefaultModels)
            {
                var sameName = models.FirstOrDefault(m =>
                    LicensePricingService.SameName(m.ModelName, fallback.ModelName));
                if (sameName != null) continue;
                var generic = noClients ? models.FirstOrDefault(m =>
                    LicensePricingService.SameName(
                        m.ModelName, "نموذج " + fallback.ModelName)) : null;
                if (generic != null)
                {
                    generic.ModelName = fallback.ModelName;
                    generic.DefaultGroundFloorArea = fallback.DefaultGroundFloorArea;
                    generic.DefaultRepeatedFloorArea = fallback.DefaultRepeatedFloorArea;
                    generic.DefaultMezzanineArea = fallback.DefaultMezzanineArea;
                    generic.DefaultBasementArea = fallback.DefaultBasementArea;
                    generic.DefaultRoofRoomsArea = fallback.DefaultRoofRoomsArea;
                    generic.DefaultWaterTankArea = fallback.DefaultWaterTankArea;
                    generic.DefaultFenceLength = fallback.DefaultFenceLength;
                    generic.HasMezzanineFloor =
                        ClientModelService.DeriveHasMezzanine(
                            fallback.DefaultMezzanineArea);
                    generic.LastUpdated = DateTime.Now;
                }
                else
                {
                    var copy = ClientModelService.CopyModel(
                        fallback, fallback.ModelName);
                    db.ClientModelConfigurations.Add(copy);
                    models.Add(copy);
                }
                added++;
            }

            var existingActivities = db.LicenseActivities.ToList();
            foreach (string activity in DefaultActivities)
            {
                // مطابقة متسامحة: نشاط موجود بصيغة اسم مختلفة
                // لا يُدخل ثانية فيصطدم بفهرس الاسم الفريد.
                if (existingActivities.Any(a =>
                        LicensePricingService.SameName(a.Name, activity)))
                    continue;
                var created = new LicenseActivity
                {
                    Name = activity, IsActive = true,
                    LastUpdated = DateTime.Now
                };
                db.LicenseActivities.Add(created);
                existingActivities.Add(created);
                added++;
            }
            if (added > 0)
            {
                try
                {
                    SaveFailureCleanup.SaveChangesOrClear(db);
                }
                catch
                {
                    db.ChangeTracker.Clear();
                    throw;
                }
            }

            // المدن والبنود والأسعار: نفس SQL ترحيل v02.18.10
            // idempotent وغير الطاغي، فيكتمل زرع الجديد حتى لو
            // فاتته الترحيلات لسبب ما، وإعادة التشغيل لا تكرر.
            db.Database.ExecuteSqlRaw(LicensePricingSeedService.SeedSql);
            return added;
        }
    }
}
