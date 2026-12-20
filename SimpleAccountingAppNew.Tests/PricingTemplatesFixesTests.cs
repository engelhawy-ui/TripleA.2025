using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات التسعير/القوالب: تنظيف ChangeTracker عند فشل
    /// الحفظ، علامة زرع عناصر دائمة، مسح Word runs متصلة، اسم
    /// ورقة Excel غير معبأ، عنصر أطول من 60، معقولية معامل/VAT
    /// وعرض بلا تقريب فاقد، علم ميزانين مشتق، لقطات dedupe بنوع
    /// موحد لا تمنع حذف عميل، مدينة افتراضية بلاحقة محافظة،
    /// ونسخ أسعار ينبه للمستقبلي والمظلل. بيانات اصطناعية فقط.
    /// </summary>
    public class PricingTemplatesFixesTests
    {
        private static AppDbContext InMemoryDb() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private static string TempPath(string extension) =>
            Path.Combine(Path.GetTempPath(),
                "triplea-pricing-" + Guid.NewGuid().ToString("N") + extension);

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { /* تنظيف اختبار فقط */ }
        }

        // ---------- تنظيف ChangeTracker عند فشل الحفظ ----------

        [Fact]
        public void SaveChangesOrClear_Failure_ClearsTrackerSoNextSaveIsClean()
        {
            using var db = InMemoryDb();
            db.TemplatePlaceholderMappings.Add(new TemplatePlaceholderMapping
            {
                PlaceholderText = "[اسم المالك]",
                FieldKey = "client.ownerName",
            });
            db.SaveChanges();

            // صف مكرر النص يفشل على القيد الفريد (InMemory يفرضه؟)
            // — إن لم يفرضه نرمي فشلًا عبر كيان بلا مفتاح صالح:
            // نستخدم حفظًا يفشل فعلًا بإضافة نفس الكيان مرتين.
            var duplicate = new TemplatePlaceholderMapping
            {
                PlaceholderText = "[اسم الوكيل]",
                FieldKey = "client.agentName",
            };
            db.TemplatePlaceholderMappings.Add(duplicate);
            db.TemplatePlaceholderMappings.Add(duplicate);
            // الإضافة الثانية لنفس الكيان لا ترمي؛ الفشل الحقيقي:
            // تعديل كيان محذوف من القاعدة يرمي تعارض تزامن.
            db.ChangeTracker.Clear();
            var ghost = new TemplatePlaceholderMapping
            {
                Id = 999,
                PlaceholderText = "[شبح]",
                FieldKey = "client.code",
            };
            db.TemplatePlaceholderMappings.Update(ghost);
            Assert.ThrowsAny<Exception>(() =>
                SaveFailureCleanup.SaveChangesOrClear(db));
            Assert.Empty(db.ChangeTracker.Entries()
                .Where(e => e.State != EntityState.Unchanged));

            // الحفظ التالي نظيف: لا يُعاد الشبح الفاشل صامتًا
            db.TemplatePlaceholderMappings.Add(new TemplatePlaceholderMapping
            {
                PlaceholderText = "[اسم الوكيل]",
                FieldKey = "client.agentName",
            });
            SaveFailureCleanup.SaveChangesOrClear(db);
            Assert.Equal(2, db.TemplatePlaceholderMappings.Count());
            Assert.False(db.TemplatePlaceholderMappings
                .Any(m => m.PlaceholderText == "[شبح]"));
        }

        // ---------- علامة زرع العناصر الدائمة ----------

        [Fact]
        public void EnsureSeeded_DeleteAll_NeverReseeds()
        {
            using var db = InMemoryDb();
            Assert.Equal(52, TemplatePlaceholderCatalog.EnsureSeeded(db));
            db.TemplatePlaceholderMappings.RemoveRange(
                db.TemplatePlaceholderMappings.ToList());
            db.SaveChanges();
            Assert.Equal(0, db.TemplatePlaceholderMappings.Count());
            Assert.Equal(0, TemplatePlaceholderCatalog.EnsureSeeded(db));
            Assert.Equal(0, db.TemplatePlaceholderMappings.Count());
            Assert.Empty(TemplatePlaceholderCatalog.LoadMappings(db));
        }

        [Fact]
        public void EnsureSeeded_ExistingRowsWithoutMarker_WritesMarkerOnly()
        {
            using var db = InMemoryDb();
            db.TemplatePlaceholderMappings.Add(new TemplatePlaceholderMapping
            {
                PlaceholderText = "[عنصر خاص]",
                FieldKey = TemplatePlaceholderCatalog.ConstantFieldKey,
                ConstantValue = "قيمة",
            });
            db.SaveChanges();
            Assert.Equal(0, TemplatePlaceholderCatalog.EnsureSeeded(db));
            Assert.Single(db.TemplatePlaceholderMappings.ToList());
            Assert.True(db.AppMetaEntries.Any(
                e => e.Key == TemplatePlaceholderCatalog.SeedMarkerKey));
        }

        [Fact]
        public void EnsureSeeded_EstablishedDbEmptyTable_DoesNotResurrectDeleted()
        {
            using var db = InMemoryDb();
            db.Clients.Add(new Client
            {
                ClientCode = "C-1", OwnerName = "عميل تجريبي",
            });
            db.SaveChanges();
            // جدول عناصر فارغ في قاعدة قائمة = حذف مقصود قبل العلامة
            Assert.Equal(0, TemplatePlaceholderCatalog.EnsureSeeded(db));
            Assert.Equal(0, db.TemplatePlaceholderMappings.Count());
            Assert.True(db.AppMetaEntries.Any(
                e => e.Key == TemplatePlaceholderCatalog.SeedMarkerKey));
            // الاستعادة اليدوية الصريحة تبقى متاحة
            var (added, _) = TemplatePlaceholderCatalog.RestoreDefaults(db);
            Assert.Equal(52, added);
        }

        // ---------- مسح Word runs متصلة ----------

        private static string CreateDocxWithSplitRuns()
        {
            string path = TempPath(".docx");
            using var archive = new ZipArchive(
                new FileStream(path, FileMode.Create), ZipArchiveMode.Create);
            void AddEntry(string name, string content)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
            AddEntry("[Content_Types].xml",
                "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            AddEntry("_rels/.rels",
                "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            // العنصر مقسم على ثلاثة runs، وفقرة ثانية بعنصر مجهول مقسم
            AddEntry("word/document.xml",
                "<?xml version=\"1.0\"?>" +
                "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
                "<w:p><w:r><w:t>المالك: [اسم </w:t></w:r><w:r><w:t>الما</w:t></w:r><w:r><w:t>لك]</w:t></w:r></w:p>" +
                "<w:p><w:r><w:t>[عنصر </w:t></w:r><w:r><w:t>مجهول]</w:t></w:r></w:p>" +
                "</w:body></w:document>");
            return path;
        }

        [Fact]
        public void ScanDocx_SplitRuns_PlaceholdersSeenWhole()
        {
            string path = CreateDocxWithSplitRuns();
            try
            {
                var mappings = new List<TemplatePlaceholderMapping>
                {
                    new() { PlaceholderText = "[اسم المالك]",
                            FieldKey = "client.ownerName", IsEnabled = true },
                };
                var result = ClientTemplateFiles.ScanTemplateFile(path, mappings);
                Assert.Equal(new[] { "[اسم المالك]" }, result.KnownPlaceholders);
                Assert.Equal(new[] { "[عنصر مجهول]" }, result.UnknownPlaceholders);
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void FillWord_SplitRunUnknown_BlocksInsteadOfSilentPass()
        {
            string path = CreateDocxWithSplitRuns();
            try
            {
                var replacements = new Dictionary<string, string>
                {
                    ["[اسم المالك]"] = "مالك تجريبي",
                };
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    ClientTemplateFiles.FillWordTemplate(path, replacements));
                Assert.Contains("[عنصر مجهول]", ex.Message);
            }
            finally { TryDelete(path); }
        }

        // ---------- اسم ورقة Excel + عنصر أطول من 60 ----------

        [Fact]
        public void ScanXlsx_SheetNamePlaceholder_IsUnsupportedNotKnown()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    var sheet = workbook.Worksheets.Add("ورقة1");
                    sheet.Cell("A1").Value = "نص عادي";
                    workbook.SaveAs(path);
                }
                // Excel يمنع القوسين في اسم الورقة، لكن ملفًا من
                // أداة أخرى قد يحملهما: يُحقن في workbook.xml
                string crafted = path + ".tmp.xlsx";
                using (var source = new ZipArchive(
                    new FileStream(path, FileMode.Open), ZipArchiveMode.Read))
                using (var target = new ZipArchive(
                    new FileStream(crafted, FileMode.Create), ZipArchiveMode.Create))
                {
                    foreach (var entry in source.Entries)
                    {
                        var copy = target.CreateEntry(entry.FullName);
                        using var input = entry.Open();
                        using var output = copy.Open();
                        if (entry.FullName == "xl/workbook.xml")
                        {
                            string xml = new StreamReader(input).ReadToEnd()
                                .Replace("ورقة1", "[اسم المالك]");
                            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(xml);
                            output.Write(bytes, 0, bytes.Length);
                        }
                        else input.CopyTo(output);
                    }
                }
                File.Move(crafted, path, true);
                var mappings = new List<TemplatePlaceholderMapping>
                {
                    new() { PlaceholderText = "[اسم المالك]",
                            FieldKey = "client.ownerName", IsEnabled = true },
                };
                var result = ClientTemplateFiles.ScanTemplateFile(path, mappings);
                Assert.Empty(result.KnownPlaceholders);
                Assert.Contains(result.UnsupportedPlaceholders,
                    f => f.Placeholder == "[اسم المالك]"
                         && f.Location == ClientTemplateFiles.SheetNameLocation);
                Assert.Throws<InvalidOperationException>(() =>
                    ClientTemplateFiles.FillExcelTemplate(path,
                        new Dictionary<string, string>
                        {
                            ["[اسم المالك]"] = "مالك تجريبي",
                        }));
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void OverlongPlaceholder_DetectedAndBlocksFill()
        {
            string overlong = "[" + new string('ع', 61) + "]";
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    workbook.Worksheets.Add("الأولى").Cell("A1").Value =
                        "قيمة " + overlong;
                    workbook.SaveAs(path);
                }
                var result = ClientTemplateFiles.ScanTemplateFile(
                    path, new List<TemplatePlaceholderMapping>());
                Assert.Contains(result.UnsupportedPlaceholders,
                    f => f.Placeholder == overlong
                         && f.Location == ClientTemplateFiles.OverlongLocation);
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    ClientTemplateFiles.FillExcelTemplate(path,
                        new Dictionary<string, string>()));
                Assert.Contains("60", ex.Message);
            }
            finally { TryDelete(path); }
        }

        // ---------- معقولية معامل/VAT + عرض بلا فقد ----------

        [Fact]
        public void SanityWarnings_DefaultsClean_FractionVatAndHugeFactorWarn()
        {
            var defaults = IndicativeLicenseCostsService
                .IndicativeSettings.Defaults;
            Assert.Empty(IndicativeLicenseCostsService
                .SanityWarnings(defaults));

            var fractionVat = defaults with { CityVatPercent = 0.14m };
            Assert.Contains(IndicativeLicenseCostsService
                .SanityWarnings(fractionVat), w => w.Contains("14"));

            var hugeFactor = defaults with { InsuranceFactor = 0.3486m };
            Assert.Contains(IndicativeLicenseCostsService
                .SanityWarnings(hugeFactor), w => w.Contains("0.003486"));

            // قيم التنمية الصناعية الافتراضية لا تُمس ولا تحذير عليها
            Assert.DoesNotContain(IndicativeLicenseCostsService
                .SanityWarnings(defaults), w => w.Contains("التنمية"));
        }

        [Fact]
        public void FormatLossless_RoundTripsExactValue()
        {
            foreach (decimal value in new[]
                     { 0m, 14m, 0.003486m, 0.0034861234m, 1234.5678m, 52.91m })
            {
                string text = DecimalText.FormatLossless(value);
                Assert.Equal(value, decimal.Parse(text,
                    System.Globalization.CultureInfo.InvariantCulture));
            }
            Assert.Equal("0.003486", DecimalText.FormatLossless(0.003486m));
            Assert.Equal("0", DecimalText.FormatLossless(0m));
        }

        // ---------- علم ميزانين مشتق ----------

        [Fact]
        public void MezzanineFlag_DerivedFromArea_ZeroAreaZeroesFlag()
        {
            Assert.True(ClientModelService.DeriveHasMezzanine(20m));
            Assert.False(ClientModelService.DeriveHasMezzanine(0m));

            var staleFlag = new ClientModelConfiguration
            {
                ModelName = "ب",
                DefaultMezzanineArea = 0m,
                HasMezzanineFloor = true,
            };
            Assert.False(ClientModelService
                .CopyModel(staleFlag, "نسخة").HasMezzanineFloor);

            var missingFlag = new ClientModelConfiguration
            {
                ModelName = "ج",
                DefaultMezzanineArea = 15m,
                HasMezzanineFloor = false,
            };
            Assert.True(ClientModelService
                .CopyModel(missingFlag, "نسخة").HasMezzanineFloor);
        }

        // ---------- لقطات: kind موحد + dedupe + لا تمنع حذف عميل ----------

        private static LicenseCostCalculationSnapshot Snapshot(
            string kind, decimal total = 1000m) => new()
            {
                ClientId = 7,
                ClientCode = "C-7",
                OwnerName = "مالك تجريبي",
                CityName = "العاشر من رمضان، الشرقية",
                ActivityName = "سكني",
                ModelName = "ب",
                TotalCost = total,
                LinesJson = "{\"kind\":\"" + kind + "\",\"lines\":[]}",
            };

        [Fact]
        public void SnapshotKind_Unified_LegacyArrayIsTemplate()
        {
            Assert.Equal(LicenseSnapshotService.TemplateKind,
                LicenseSnapshotService.KindOf("[{\"item\":\"سور\"}]"));
            Assert.Equal(LicenseSnapshotService.IndicativeKind,
                LicenseSnapshotService.KindOf("{\"kind\":\"indicative\"}"));
            Assert.Equal(LicenseSnapshotService.TemplateKind,
                LicenseSnapshotService.KindOf(null));
        }

        [Fact]
        public void SaveIfChanged_DedupesIdentical_KeepsChangedAndOtherKind()
        {
            using var db = InMemoryDb();
            Assert.True(LicenseSnapshotService.SaveIfChanged(
                db, Snapshot(LicenseSnapshotService.TemplateKind)));
            Assert.False(LicenseSnapshotService.SaveIfChanged(
                db, Snapshot(LicenseSnapshotService.TemplateKind)));
            Assert.Equal(1, db.LicenseCostCalculationSnapshots.Count());

            Assert.True(LicenseSnapshotService.SaveIfChanged(
                db, Snapshot(LicenseSnapshotService.IndicativeKind)));
            Assert.True(LicenseSnapshotService.SaveIfChanged(
                db, Snapshot(LicenseSnapshotService.TemplateKind, 2000m)));
            Assert.Equal(3, db.LicenseCostCalculationSnapshots.Count());
        }

        [Fact]
        public void Snapshots_DoNotBlockClientDelete_AndDetachKeepsHistory()
        {
            using var db = InMemoryDb();
            var client = new Client
            {
                ClientCode = "C-7", OwnerName = "مالك تجريبي",
            };
            db.Clients.Add(client);
            db.SaveChanges();
            var snapshot = Snapshot(LicenseSnapshotService.TemplateKind);
            snapshot.ClientId = client.ID;
            db.LicenseCostCalculationSnapshots.Add(snapshot);
            db.SaveChanges();

            var links = PeopleDeletionGuard.ClientLinks(db, client.ID);
            Assert.False(links.Any);

            Assert.Equal(1, PeopleDeletionGuard
                .DetachClientSnapshots(db, client.ID));
            db.Clients.Remove(client);
            db.SaveChanges();
            var kept = db.LicenseCostCalculationSnapshots.Single();
            Assert.Null(kept.ClientId);
            Assert.Equal("C-7", kept.ClientCode);
        }

        // ---------- مدينة افتراضية بلاحقة محافظة ----------

        [Fact]
        public void DefaultCity_MatchesGovernorateSuffix()
        {
            var cities = new List<LicenseCity>
            {
                new() { Id = 1, Name = "الحسينية، الشرقية" },
                new() { Id = 2, Name = "العاشر من رمضان، الشرقية" },
            };
            Assert.Equal(2, LicensePricingService
                .FindDefaultCity(cities)?.Id);
            Assert.Equal(2, LicensePricingService
                .FindCityByName(cities, "العاشر من رمضان")?.Id);
            // اسم أطول بلا فاصل محافظة لا يطابق مدينة أخرى
            Assert.Null(LicensePricingService.FindCityByName(
                cities, "العاشر من رمضان الجديدة"));
        }

        // ---------- نسخ أسعار: مستقبلي ومظلل ----------

        private static LicenseCostItem Row(
            int id, int city, int activity, string name, decimal price,
            DateTime? from = null) => new()
            {
                Id = id,
                LicenseCityId = city,
                LicenseActivityId = activity,
                ItemName = name,
                UnitPrice = price,
                EffectiveFrom = from ?? new DateTime(2026, 1, 1),
                IsActive = true,
            };

        [Fact]
        public void CopyReport_WarnsFutureSourceAndShadowedPlanned()
        {
            var today = new DateTime(2026, 12, 20);
            var rows = new List<LicenseCostItem>
            {
                // مصدر: بند سارٍ + بند أحدثه مستقبلي
                Row(1, 1, 1, "تكاليف الدور الأرضي", 1000),
                Row(2, 1, 1, "تكاليف السور", 250,
                    new DateTime(2027, 6, 1)),
                // هدف: سعر أحدث سريانًا للأرضي يظلل المنسوخ الأقدم
                Row(3, 2, 1, "تكاليف الدور الأرضي", 900,
                    new DateTime(2026, 6, 1)),
            };
            var report = LicensePricingService.AnalyzeCopyCityPrices(
                rows, 1, 2, today);
            Assert.Equal(1, report.FutureSourceItems);
            Assert.Single(report.Planned);
            Assert.Equal(1, report.ShadowedPlannedItems);
        }

        [Fact]
        public void CopyReport_CleanCopyNoWarnings()
        {
            var rows = new List<LicenseCostItem>
            {
                Row(1, 1, 1, "تكاليف الدور الأرضي", 1000),
            };
            var report = LicensePricingService.AnalyzeCopyCityPrices(
                rows, 1, 2, new DateTime(2026, 12, 20));
            Assert.Single(report.Planned);
            Assert.Equal(0, report.FutureSourceItems);
            Assert.Equal(0, report.ShadowedPlannedItems);
        }
    }
}
