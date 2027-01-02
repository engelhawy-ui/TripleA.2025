using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.17.00 «عناصر القوالب»: خريطة قاعدة بيانات لعناصر قوالب
    /// Excel/Word بدل القاموس الثابت، كتالوج حقول بمفاتيح ثابتة
    /// (حقول جديدة: كود العميل/الوكيل/المهنة/النموذج خامًا/
    /// الأعداد/أبعاد الأرض/بيانات المهندس والمكتب/تاريخ اليوم)،
    /// نوع «نص ثابت»، منع التكرار، صيغة [نص عربي]، استبدال
    /// بالأطول أولًا بلا تسلسل، ومسح قالب معروف/مجهول.
    /// بيانات اصطناعية وقاعدة ذاكرة فقط — لا قاعدة حقيقية.
    /// </summary>
    [Collection("PermissionService")]
    public class TemplatePlaceholders21700Tests
    {
        private static Client SyntheticClient() => new()
        {
            ClientCode = "C-999",
            OwnerName = "عميل تجريبي",
            AgentName = "وكيل تجريبي",
            Profession = "مهندس تجريبي",
            IDCardNumber = "00000000000000",
            Address = "عنوان تجريبي",
            CityAndGovernorate = "العاشر من رمضان",
            PhoneNumber = "01000000000",
            Model = "ب",
            PieceNumber = "123",
            NeighborhoodNumber = "1",
            DistrictNumber = "33",
            PieceCity = "العاشر من رمضان",
            PieceGovernorate = "الشرقية",
            LandArea = 209,
            LandLength = 20,
            LandWidth = 10,
            BasementCount = 1,
            GroundFloor = 1,
            HasMezzanineFloor = true,
            RepeatedFloors = 3,
            RoofRooms = 1,
            HasWaterTank = true,
            Engineer = new Engineer
            {
                Name = "مهندس تجريبي",
                SyndicateRegistration = "999",
                EngineeringRegistry = "888",
                Email = "eng@example.com",
                TaxCardNumber = "123-456-789",
                OfficeAddress = "عنوان مكتب المهندس التجريبي",
            },
        };

        private static ClientModelConfiguration SyntheticModel() => new()
        {
            ModelName = "ب",
            DefaultBasementArea = 100,
            DefaultGroundFloorArea = 120,
            DefaultMezzanineArea = 20,
            DefaultRepeatedFloorArea = 110,
            DefaultRoofRoomsArea = 30,
            DefaultWaterTankArea = 10,
            DefaultFenceLength = 40,
        };

        private static List<LicenseCostItem> SyntheticItems() => new()
        {
            new() { ItemName = "مسطح البدروم", UnitPrice = 1000 },
            new() { ItemName = "مسطح الدور الارضي", UnitPrice = 500 },
            new() { ItemName = "مسطح الميزانين", UnitPrice = 300 },
            new() { ItemName = "مسطح الدور المتكرر", UnitPrice = 400 },
            new() { ItemName = "غرف السطح", UnitPrice = 200 },
            new() { ItemName = "الخزان الارضي", UnitPrice = 150 },
            new() { ItemName = "طول السور", UnitPrice = 50 },
        };

        private static AppSettings SyntheticSettings() => new()
        {
            CompanyName = "مكتب تجريبي",
            CompanyAddress = "عنوان المكتب التجريبي",
            CompanyPhone = "01000000001",
            OfficeWhatsApp = "01000000002",
            OfficeWebsite = "https://example.com",
            CompanyEmail = "office@example.com",
        };

        private static AppDbContext InMemoryDb()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            return new AppDbContext(options);
        }

        private static string TempPath(string extension) =>
            Path.Combine(Path.GetTempPath(),
                $"TemplatePlaceholders21700_{Guid.NewGuid():N}{extension}");

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { /* تنظيف اختبار فقط */ }
        }

        // ---------- الافتراضية والكتالوج ----------

        [Fact]
        public void DefaultMappings_AreTheHistorical43PlusLicense9_UniqueAndValid()
        {
            var defaults = TemplatePlaceholderCatalog.DefaultMappings();
            Assert.Equal(52, defaults.Count);
            Assert.Equal(52, defaults.Select(m => m.PlaceholderText)
                .Distinct(StringComparer.Ordinal).Count());
            Assert.All(defaults, m =>
            {
                Assert.True(m.IsEnabled);
                Assert.True(m.IsDefault);
                Assert.Null(TemplatePlaceholderCatalog.ValidatePlaceholderText(
                    m.PlaceholderText, out _));
                Assert.NotNull(TemplatePlaceholderCatalog.Find(m.FieldKey));
            });
            // الأخطاء الإملائية التاريخية محفوظة لأن قوالب المستخدم تحملها
            Assert.Contains(defaults, m => m.PlaceholderText == "[النموزج]");
            Assert.Contains(defaults, m => m.PlaceholderText == "[المجاوة]");
            Assert.Contains(defaults, m => m.PlaceholderText == "[مسلحة البدروم]");
        }

        [Fact]
        public void Catalog_HasNewFields_AndNoSecret()
        {
            string[] expectedKeys =
            {
                "client.code", "client.agentName", "client.profession",
                "client.modelRaw", "building.basementCount",
                "building.repeatedFloorsCount", "building.roofRoomsCount",
                "land.length", "land.width", "land.storedArea",
                "engineer.email", "engineer.taxCardNumber",
                "engineer.officeAddress", "office.name", "office.address",
                "office.phone", "office.whatsApp", "office.website",
                "date.today", TemplatePlaceholderCatalog.ConstantFieldKey,
            };
            foreach (string key in expectedKeys)
                Assert.NotNull(TemplatePlaceholderCatalog.Find(key));

            // لا سر في الكتالوج أبدًا: كلمة سر البوابة وبيانات دخولها خارجة قصدًا
            Assert.All(TemplatePlaceholderCatalog.Fields, field =>
            {
                Assert.DoesNotContain("password", field.Key,
                    StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("urban", field.Key,
                    StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("كلمة سر", field.DisplayName);
                Assert.DoesNotContain("بوابة", field.DisplayName);
            });
            Assert.Equal(TemplatePlaceholderCatalog.Fields.Count,
                TemplatePlaceholderCatalog.Fields.Select(f => f.Key)
                    .Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void BuildFieldValues_CoversEveryCatalogFieldExceptConstant()
        {
            var values = ClientTemplateFiles.BuildFieldValues(
                SyntheticClient(), SyntheticModel(), SyntheticItems(),
                SyntheticSettings(), new DateTime(2026, 12, 16));
            foreach (var field in TemplatePlaceholderCatalog.Fields
                         .Where(f => f.Key != TemplatePlaceholderCatalog.ConstantFieldKey))
                Assert.True(values.ContainsKey(field.Key),
                    $"حقل الكتالوج {field.Key} بلا قيمة محسوبة");
        }

        [Fact]
        public void BuildFieldValues_NewFieldsCarryClientEngineerOfficeAndToday()
        {
            var values = ClientTemplateFiles.BuildFieldValues(
                SyntheticClient(), SyntheticModel(), SyntheticItems(),
                SyntheticSettings(), new DateTime(2026, 12, 16));

            Assert.Equal("C-999", values["client.code"]);
            Assert.Equal("وكيل تجريبي", values["client.agentName"]);
            Assert.Equal("مهندس تجريبي", values["client.profession"]);
            Assert.Equal("ب", values["client.modelRaw"]);
            Assert.Equal("1", values["building.basementCount"]);
            Assert.Equal("3", values["building.repeatedFloorsCount"]);
            Assert.Equal("1", values["building.roofRoomsCount"]);
            Assert.StartsWith("20", values["land.length"]);
            Assert.EndsWith("م", values["land.length"]);
            Assert.StartsWith("10", values["land.width"]);
            Assert.StartsWith("209", values["land.storedArea"]);
            Assert.EndsWith("م2", values["land.storedArea"]);
            Assert.Equal("eng@example.com", values["engineer.email"]);
            Assert.Equal("123-456-789", values["engineer.taxCardNumber"]);
            Assert.Equal("عنوان مكتب المهندس التجريبي", values["engineer.officeAddress"]);
            Assert.Equal("مكتب تجريبي", values["office.name"]);
            Assert.Equal("عنوان المكتب التجريبي", values["office.address"]);
            Assert.Equal("01000000001", values["office.phone"]);
            Assert.Equal("01000000002", values["office.whatsApp"]);
            Assert.Equal("https://example.com", values["office.website"]);
            Assert.Equal("2026/12/16", values["date.today"]);
        }

        [Fact]
        public void BuildFieldValues_PlaceholderOfficeSettings_ExportEmpty()
        {
            // قيم الإعدادات المؤقتة المزروعة لا تخرج في مستند رسمي
            var values = ClientTemplateFiles.BuildFieldValues(
                SyntheticClient(), SyntheticModel(), SyntheticItems(),
                new AppSettings(), new DateTime(2026, 12, 16));
            Assert.Equal(string.Empty, values["office.name"]);
            Assert.Equal(string.Empty, values["office.address"]);
        }

        // ---------- بناء الاستبدالات من الخريطة ----------

        [Fact]
        public void BuildReplacements_DefaultMap_MatchesHistorical43PlusLicense9()
        {
            var replacements = ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), SyntheticItems());
            Assert.Equal(52, replacements.Count);
            Assert.Equal("عميل تجريبي", replacements["[اسم المالك]"]);
            Assert.Equal("نموذج ب", replacements["[النموزج]"]);
        }

        [Fact]
        public void BuildReplacements_CustomConstantAndDisabledRows()
        {
            var mappings = new List<TemplatePlaceholderMapping>
            {
                new() { PlaceholderText = "[كود العميل]", FieldKey = "client.code", IsEnabled = true },
                new()
                {
                    PlaceholderText = "[جهة التقديم]",
                    FieldKey = TemplatePlaceholderCatalog.ConstantFieldKey,
                    ConstantValue = "جهاز مدينة العاشر من رمضان",
                    IsEnabled = true,
                },
                new() { PlaceholderText = "[اسم الوكيل]", FieldKey = "client.agentName", IsEnabled = false },
            };
            var replacements = ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), SyntheticItems(),
                mappings, SyntheticSettings(), new DateTime(2026, 12, 16));

            Assert.Equal("C-999", replacements["[كود العميل]"]);
            Assert.Equal("جهاز مدينة العاشر من رمضان", replacements["[جهة التقديم]"]);
            // المعطَّل لا يُستبدل فيبقى في القالب ويوقفه الحارس
            Assert.False(replacements.ContainsKey("[اسم الوكيل]"));
        }

        [Fact]
        public void BuildReplacements_UnknownFieldKey_BlocksWithArabicMessage()
        {
            var mappings = new List<TemplatePlaceholderMapping>
            {
                new() { PlaceholderText = "[شيء]", FieldKey = "future.field", IsEnabled = true },
            };
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems(), mappings));
            Assert.Contains("[شيء]", ex.Message);
            Assert.Contains("عناصر القوالب", ex.Message);
        }

        [Fact]
        public void BuildReplacements_DuplicateOrBadFormat_Blocks()
        {
            var duplicate = new List<TemplatePlaceholderMapping>
            {
                new() { PlaceholderText = "[اسم المالك]", FieldKey = "client.ownerName", IsEnabled = true },
                new() { PlaceholderText = "[اسم المالك]", FieldKey = "client.code", IsEnabled = true },
            };
            Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems(), duplicate));

            var badFormat = new List<TemplatePlaceholderMapping>
            {
                new() { PlaceholderText = "اسم المالك", FieldKey = "client.ownerName", IsEnabled = true },
            };
            Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems(), badFormat));
        }

        [Fact]
        public void ApplyReplacements_LongestFirst_AndNoCascadeIntoInsertedValues()
        {
            var replacements = new Dictionary<string, string>
            {
                ["[اسم]"] = "قصير",
                ["[اسم المالك]"] = "عميل تجريبي",
                ["[ثابت]"] = "[اسم المالك]",
            };
            // الأطول يفوز عند نفس الموضع
            Assert.Equal("عميل تجريبي / قصير",
                ClientTemplateFiles.ApplyReplacements("[اسم المالك] / [اسم]", replacements));
            // القيمة المدخلة لا تُعاد معالجتها
            Assert.Equal("[اسم المالك]",
                ClientTemplateFiles.ApplyReplacements("[ثابت]", replacements));
        }

        // ---------- التحقق والزرع والاستعادة ----------

        [Theory]
        [InlineData("[اسم المالك]", true)]
        [InlineData(" [اسم المالك] ", true)]
        [InlineData("اسم المالك", false)]
        [InlineData("[owner name]", false)]
        [InlineData("[ اسم المالك]", false)]
        [InlineData("[اسم [المالك]]", false)]
        [InlineData("[]", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void ValidatePlaceholderText_EnforcesArabicBracketFormat(
            string? text, bool valid)
        {
            string? error = TemplatePlaceholderCatalog
                .ValidatePlaceholderText(text, out string normalized);
            Assert.Equal(valid, error == null);
            if (valid) Assert.Equal("[اسم المالك]", normalized);
        }

        [Fact]
        public void ValidateMapping_DuplicateText_ArabicMessage()
        {
            var existing = TemplatePlaceholderCatalog.DefaultMappings();
            var candidate = new TemplatePlaceholderMapping
            {
                PlaceholderText = "[اسم المالك]",
                FieldKey = "client.code",
            };
            string? error = TemplatePlaceholderCatalog
                .ValidateMapping(candidate, existing);
            Assert.NotNull(error);
            Assert.Contains("موجود بالفعل", error);
        }

        [Fact]
        public void EnsureSeeded_FirstRunSeeds52_ThenNeverReseeds()
        {
            using var db = InMemoryDb();
            Assert.Equal(52, TemplatePlaceholderCatalog.EnsureSeeded(db));
            Assert.Equal(52, db.TemplatePlaceholderMappings.Count());
            Assert.Equal(0, TemplatePlaceholderCatalog.EnsureSeeded(db));

            // حذف المستخدم لافتراضي قصدًا لا يُفرض عليه من جديد
            var row = db.TemplatePlaceholderMappings
                .First(m => m.PlaceholderText == "[الحي]");
            db.TemplatePlaceholderMappings.Remove(row);
            db.SaveChanges();
            Assert.Equal(0, TemplatePlaceholderCatalog.EnsureSeeded(db));
            Assert.Equal(51, db.TemplatePlaceholderMappings.Count());
        }

        [Fact]
        public void RestoreDefaults_ReaddsAndResets_KeepsCustomRows()
        {
            using var db = InMemoryDb();
            TemplatePlaceholderCatalog.EnsureSeeded(db);
            var deleted = db.TemplatePlaceholderMappings
                .First(m => m.PlaceholderText == "[الحي]");
            db.TemplatePlaceholderMappings.Remove(deleted);
            var changed = db.TemplatePlaceholderMappings
                .First(m => m.PlaceholderText == "[اسم المالك]");
            changed.FieldKey = "client.code";
            changed.IsEnabled = false;
            changed.IsDefault = false;
            db.TemplatePlaceholderMappings.Add(new TemplatePlaceholderMapping
            {
                PlaceholderText = "[عنصر خاص]",
                FieldKey = TemplatePlaceholderCatalog.ConstantFieldKey,
                ConstantValue = "قيمة خاصة",
                IsEnabled = true,
                SortOrder = 500,
            });
            db.SaveChanges();

            var (added, reset) = TemplatePlaceholderCatalog.RestoreDefaults(db);
            Assert.Equal(1, added);
            Assert.Equal(1, reset);
            var restored = db.TemplatePlaceholderMappings
                .First(m => m.PlaceholderText == "[اسم المالك]");
            Assert.Equal("client.ownerName", restored.FieldKey);
            Assert.True(restored.IsEnabled);
            Assert.True(db.TemplatePlaceholderMappings
                .Any(m => m.PlaceholderText == "[الحي]"));
            var custom = db.TemplatePlaceholderMappings
                .First(m => m.PlaceholderText == "[عنصر خاص]");
            Assert.Equal("قيمة خاصة", custom.ConstantValue);
        }

        // ---------- مسح قالب ----------

        [Fact]
        public void ScanTemplateFile_Xlsx_ClassifiesKnownDisabledUnknown()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    var sheet = workbook.Worksheets.Add("الأولى");
                    sheet.Cell("A1").Value = "[اسم المالك] - [عنصر مجهول]";
                    sheet.Cell("A2").Value = "[اسم الوكيل]";
                    workbook.SaveAs(path);
                }
                var mappings = new List<TemplatePlaceholderMapping>
                {
                    new() { PlaceholderText = "[اسم المالك]", FieldKey = "client.ownerName", IsEnabled = true },
                    new() { PlaceholderText = "[اسم الوكيل]", FieldKey = "client.agentName", IsEnabled = false },
                };
                var result = ClientTemplateFiles.ScanTemplateFile(path, mappings);
                Assert.Equal(new[] { "[اسم المالك]" }, result.KnownPlaceholders);
                Assert.Equal(new[] { "[اسم الوكيل]" }, result.DisabledPlaceholders);
                Assert.Equal(new[] { "[عنصر مجهول]" }, result.UnknownPlaceholders);
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void ScanTemplateFile_Docx_Classifies_AndPdfRejected()
        {
            string path = TempPath(".docx");
            try
            {
                OpenXmlWordService.CreateRtlA4Document(path, new[]
                {
                    new WordParagraphSpec("المالك: [اسم المالك] وكوده [كود العميل]"),
                });
                var mappings = new List<TemplatePlaceholderMapping>
                {
                    new() { PlaceholderText = "[اسم المالك]", FieldKey = "client.ownerName", IsEnabled = true },
                };
                var result = ClientTemplateFiles.ScanTemplateFile(path, mappings);
                Assert.Equal(new[] { "[اسم المالك]" }, result.KnownPlaceholders);
                Assert.Equal(new[] { "[كود العميل]" }, result.UnknownPlaceholders);

                var ex = Assert.Throws<InvalidOperationException>(() =>
                    ClientTemplateFiles.ScanTemplateFile(
                        TempPath(".pdf"), mappings));
                Assert.Contains("PDF", ex.Message);
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void FillExcelTemplate_DisabledPlaceholderRemaining_Blocks()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    workbook.Worksheets.Add("الأولى")
                        .Cell("A1").Value = "[اسم المالك] / [اسم الوكيل]";
                    workbook.SaveAs(path);
                }
                var mappings = new List<TemplatePlaceholderMapping>
                {
                    new() { PlaceholderText = "[اسم المالك]", FieldKey = "client.ownerName", IsEnabled = true },
                    new() { PlaceholderText = "[اسم الوكيل]", FieldKey = "client.agentName", IsEnabled = false },
                };
                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems(), mappings);
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    ClientTemplateFiles.FillExcelTemplate(path, replacements));
                Assert.Contains("[اسم الوكيل]", ex.Message);
                Assert.Contains("عناصر القوالب", ex.Message);
            }
            finally { TryDelete(path); }
        }

        // ---------- الترحيل والواجهة (فحص محتوى: لا تشغيل WPF هنا) ----------

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        [Fact]
        public void Migration_CreatesTableWithUniquePlaceholderIndex()
        {
            string root = RepoRoot();
            string migration = File.ReadAllText(Path.Combine(root,
                "Migrations", "20261217120000_AddTemplatePlaceholderMappings.cs"));
            Assert.Contains("CreateTable", migration);
            Assert.Contains("\"TemplatePlaceholderMappings\"", migration);
            Assert.Contains("IX_TemplatePlaceholderMappings_PlaceholderText", migration);
            Assert.Contains("unique: true", migration);

            // ترتيب الترحيلات زمني بالاسم: ترحيل عناصر القوالب
            // في موضعه الصحيح من السلسلة، دون تثبيت اسم آخر
            // ترحيل (ترحيلات لاحقة مشروعة لا تكسر الاختبار)
            string[] migrations = Directory.GetFiles(
                    Path.Combine(root, "Migrations"), "*.cs")
                .Select(Path.GetFileName)
                .Where(n => n != null && !n.EndsWith(".Designer.cs")
                            && char.IsDigit(n[0]))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            int templateMigration = Array.IndexOf(migrations,
                "20261217120000_AddTemplatePlaceholderMappings.cs");
            Assert.True(templateMigration > 0,
                "ترحيل عناصر القوالب غائب أو في أول السلسلة");
            Assert.Equal(migrations,
                migrations.OrderBy(n => n, StringComparer.Ordinal).ToArray());

            foreach (string snapshotName in new[]
                     {
                         "AppDbContextModelSnapshot.cs",
                         "20261217120000_AddTemplatePlaceholderMappings.Designer.cs",
                     })
            {
                string snapshot = File.ReadAllText(
                    Path.Combine(root, "Migrations", snapshotName));
                Assert.Contains(
                    "SimpleAccountingAppNew.TemplatePlaceholderMapping", snapshot);
                // المصمم القديم بلا مخطط، واللقطة الحالية
                // تولّد (string)null صراحة؛ الصيغتان مقبولتان
                Assert.Matches(
                    new Regex(
                        @"b\.ToTable\(""TemplatePlaceholderMappings"""
                        + @"(?:\s*,\s*\(string\)null)?\)"),
                    snapshot);
            }
        }

        [Fact]
        public void TemplatePlaceholdersRoute_InSidebar_AndPageIsGuarded()
        {
            string root = RepoRoot();
            // زر عناصر القوالب داخل الإعدادات حُذف بقرار توحيد
            // الوجهات في القائمة الجانبية؛ الوجهة نفسها باقية
            string settingsXaml = File.ReadAllText(
                Path.Combine(root, "SettingsPage.xaml"));
            Assert.DoesNotContain("ManageTemplatePlaceholdersButton", settingsXaml);
            string registry = File.ReadAllText(Path.Combine(root,
                "Services", "Navigation", "ShellRouteRegistry.cs"));
            Assert.Contains("ManageTemplatePlaceholders", registry);
            Assert.Contains("عناصر القوالب", registry);

            string pageCode = File.ReadAllText(Path.Combine(root,
                "ManageTemplatePlaceholdersPage.xaml.cs"));
            Assert.Contains("GuardPagePermissionOnLoad(AppPermission.ManageSettings)",
                pageCode);
            Assert.Contains("ScanTemplateFile", pageCode);
            Assert.Contains("RestoreDefaults", pageCode);
        }
    }
}
