using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.10: نسخ نموذج عميل، إنشاء «متميز N» من أقرب
    /// متميز، وزرع أول تشغيل (نماذج+تكاليف) للجديد فقط.
    /// </summary>
    public class ClientModelCopyDistinct21810Tests
    {
        private static ClientModelConfiguration Model(
            string name, decimal ground = 100) => new()
            {
                ModelName = name,
                DefaultGroundFloorArea = ground,
                DefaultRepeatedFloorArea = 110,
                DefaultMezzanineArea = 20,
                DefaultBasementArea = 90,
                DefaultRoofRoomsArea = 30,
                DefaultWaterTankArea = 10,
                DefaultFenceLength = 44,
                HasMezzanineFloor = true
            };

        [Fact]
        public void CopyModel_CopiesAllAreasAndFence()
        {
            var source = Model("ب", 134);
            var copy = ClientModelService.CopyModel(source, "نسخة من ب");
            Assert.Equal(0, copy.Id);
            Assert.Equal(source.DefaultGroundFloorArea, copy.DefaultGroundFloorArea);
            Assert.Equal(source.DefaultRepeatedFloorArea, copy.DefaultRepeatedFloorArea);
            Assert.Equal(source.DefaultMezzanineArea, copy.DefaultMezzanineArea);
            Assert.Equal(source.DefaultBasementArea, copy.DefaultBasementArea);
            Assert.Equal(source.DefaultRoofRoomsArea, copy.DefaultRoofRoomsArea);
            Assert.Equal(source.DefaultWaterTankArea, copy.DefaultWaterTankArea);
            Assert.Equal(source.DefaultFenceLength, copy.DefaultFenceLength);
            Assert.True(copy.HasMezzanineFloor);
        }

        [Fact]
        public void SuggestCopyName_NoCollision()
        {
            var existing = new List<ClientModelConfiguration>
            {
                Model("ب"), Model("نسخة من ب"), Model("متميز 800")
            };
            Assert.Equal("نسخة من ب (2)",
                ClientModelService.SuggestCopyName(existing[0], existing));
            Assert.Equal("متميز 800 (2)", ClientModelService.SuggestCopyName(
                Model("متميز 600"), existing, landArea: 800));
            Assert.Equal("متميز 600", ClientModelService.SuggestCopyName(
                Model("متميز"), existing, landArea: 600));
        }

        [Fact]
        public void EnsureDistinct_Existing800_LinkedDirectly()
        {
            var models = new List<ClientModelConfiguration>
            {
                Model("متميز 800", 400), Model("متميز 600", 300)
            };
            var (model, created) =
                ClientModelService.EnsureDistinctModel(models, 800);
            Assert.False(created);
            Assert.Equal("متميز 800", model!.ModelName);
            Assert.Equal(400, model.DefaultGroundFloorArea);
            Assert.Equal(2, models.Count);
        }

        [Fact]
        public void EnsureDistinct_Missing600_CreatedFromNearest_NoDuplicateOnRetry()
        {
            var models = new List<ClientModelConfiguration>
            {
                Model("أ"), Model("متميز 800", 400), Model("متميز 450", 220)
            };
            var (model, created) =
                ClientModelService.EnsureDistinctModel(models, 600);
            Assert.True(created);
            Assert.Equal("متميز 600", model!.ModelName);
            // الأقرب لمساحة 600 هو متميز 450 (فرق 150) لا 800 (فرق 200)
            Assert.Equal(220, model.DefaultGroundFloorArea);
            Assert.Equal(44, model.DefaultFenceLength);

            var (again, createdAgain) =
                ClientModelService.EnsureDistinctModel(models, 600);
            Assert.False(createdAgain);
            Assert.Same(model, again);
            Assert.Equal(4, models.Count);
            Assert.Single(models, m => m.ModelName == "متميز 600");
        }

        [Fact]
        public void EnsureDistinct_NoDistinctYet_ReturnsNullNoInvention()
        {
            var models = new List<ClientModelConfiguration>
            {
                Model("أ"), Model("ب"), Model("نموذج ج")
            };
            var (model, created) =
                ClientModelService.EnsureDistinctModel(models, 800);
            Assert.Null(model);
            Assert.False(created);
            Assert.Equal(3, models.Count);
        }

        private static AppDbContext NewDb(string path) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False").Options);

        [Fact]
        public void FirstRun_EmptyDatabase_SeededComplete_RerunNoDuplicate()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "triplea-firstrun-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                using (var db = NewDb(path))
                {
                    db.Database.Migrate();
                    DefaultDataSeeder.EnsureFirstRunDefaults(db, isNewDatabase: true);
                }
                using (var db = NewDb(path))
                {
                    // إعادة التشغيل: جديد مرة أخرى لا تكرر، وقائم لا يمس
                    DefaultDataSeeder.EnsureFirstRunDefaults(db, isNewDatabase: true);
                    DefaultDataSeeder.EnsureFirstRunDefaults(db, isNewDatabase: false);

                    var models = db.ClientModelConfigurations
                        .OrderBy(m => m.Id).ToList();
                    Assert.Equal(new[] { "أ", "ب", "نموذج ج", "أ1" },
                        models.Select(m => m.ModelName).ToArray());
                    Assert.Equal(134, models[1].DefaultGroundFloorArea);
                    Assert.Equal(52.91m, models[1].DefaultFenceLength);

                    Assert.Equal(7, db.LicenseCities.Count());
                    Assert.True(db.LicenseActivities.Count() >= 5);
                    Assert.Equal(98, db.LicenseCostItems.Count());
                }
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void ExistingDatabase_ManualEditNotOverridden()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "triplea-existing-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                using (var db = NewDb(path))
                {
                    db.Database.Migrate();
                    var model = db.ClientModelConfigurations.First();
                    model.ModelName = "نموذجي المعدّل";
                    model.DefaultGroundFloorArea = 999;
                    db.SaveChanges();
                }
                using (var db = NewDb(path))
                {
                    int added = DefaultDataSeeder.EnsureFirstRunDefaults(
                        db, isNewDatabase: false);
                    Assert.Equal(0, added);
                    var model = db.ClientModelConfigurations
                        .Single(m => m.ModelName == "نموذجي المعدّل");
                    Assert.Equal(999, model.DefaultGroundFloorArea);
                    Assert.DoesNotContain(db.ClientModelConfigurations.ToList(),
                        m => m.ModelName == "أ1");
                }
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
