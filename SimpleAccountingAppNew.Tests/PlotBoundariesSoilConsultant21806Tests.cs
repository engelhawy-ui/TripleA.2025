using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.06: حدود القطعة الأربع ومحضر الاستلام واستشاري
    /// التربة — حقول اختيارية في بيانات القطعة، رقم استشاري
    /// للمهندس، وعناصر قالب تسعة تملأ طلب الترخيص أوتوماتيك.
    /// بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class PlotBoundariesSoilConsultant21806Tests
    {
        private static Client SyntheticClient() => new()
        {
            ClientCode = "C-998",
            OwnerName = "عميل تجريبي",
            Model = "ب",
            NorthBoundary = "شارع",
            SouthBoundary = "جار",
            EastBoundary = "جار",
            WestBoundary = "شارع جانبي",
            HandoverReportNumber = "565",
            HandoverReportDate = new DateTime(2017, 5, 24),
            SoilConsultantEngineer = new Engineer
            {
                Name = "استشاري تربة تجريبي",
                SyndicateRegistration = "5/1133",
                ConsultantNumber = "1/3318",
            },
        };

        [Fact]
        public void Catalog_HasNineNewFields_AndDefaultMappings()
        {
            string[] keys =
            {
                "land.northBoundary", "land.southBoundary",
                "land.eastBoundary", "land.westBoundary",
                "land.handoverReportNumber", "land.handoverReportDate",
                "soilConsultant.name",
                "soilConsultant.syndicateRegistration",
                "soilConsultant.consultantNumber",
            };
            foreach (string key in keys)
                Assert.NotNull(TemplatePlaceholderCatalog.Find(key));

            var defaults = TemplatePlaceholderCatalog.DefaultMappings();
            Assert.Equal(52, defaults.Count);
            foreach (string key in keys)
                Assert.Contains(defaults, m => m.FieldKey == key && m.IsEnabled);
        }

        [Fact]
        public void BuildFieldValues_CarriesBoundariesHandoverAndSoilConsultant()
        {
            var values = ClientTemplateFiles.BuildFieldValues(
                SyntheticClient(), null, new List<LicenseCostItem>(),
                new AppSettings(), new DateTime(2026, 12, 17));

            Assert.Equal("شارع", values["land.northBoundary"]);
            Assert.Equal("جار", values["land.southBoundary"]);
            Assert.Equal("جار", values["land.eastBoundary"]);
            Assert.Equal("شارع جانبي", values["land.westBoundary"]);
            Assert.Equal("565", values["land.handoverReportNumber"]);
            Assert.Equal("24/5/2017", values["land.handoverReportDate"]);
            Assert.Equal("استشاري تربة تجريبي", values["soilConsultant.name"]);
            Assert.Equal("5/1133", values["soilConsultant.syndicateRegistration"]);
            Assert.Equal("1/3318", values["soilConsultant.consultantNumber"]);
        }

        [Fact]
        public void BuildFieldValues_EmptyOptionalFields_ExportEmpty()
        {
            var values = ClientTemplateFiles.BuildFieldValues(
                new Client { OwnerName = "عميل" }, null,
                new List<LicenseCostItem>(), new AppSettings(),
                new DateTime(2026, 12, 17));

            Assert.Equal(string.Empty, values["land.northBoundary"]);
            Assert.Equal(string.Empty, values["land.handoverReportNumber"]);
            Assert.Equal(string.Empty, values["land.handoverReportDate"]);
            Assert.Equal(string.Empty, values["soilConsultant.name"]);
            Assert.Equal(string.Empty, values["soilConsultant.consultantNumber"]);
        }

        [Fact]
        public void FillExcelTemplate_ReplacesLicensePlaceholders()
        {
            string path = Path.Combine(Path.GetTempPath(),
                $"PlotBoundaries21806_{Guid.NewGuid():N}.xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    var sheet = workbook.Worksheets.Add("طلب ترخيص");
                    sheet.Cell("A1").Value = "[الحد الشمالي] [الحد القبلي] [الحد الشرقي] [الحد الغربي]";
                    sheet.Cell("A2").Value = "[رقم محضر الاستلام] [تاريخ محضر الاستلام]";
                    sheet.Cell("A3").Value = "م/ [اسم استشاري التربة] [رقم قيد استشاري التربة] [رقم استشاري التربة]";
                    workbook.SaveAs(path);
                }

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), null, new List<LicenseCostItem>(),
                    TemplatePlaceholderCatalog.DefaultMappings(),
                    new AppSettings(), new DateTime(2026, 12, 17));
                ClientTemplateFiles.FillExcelTemplate(path, replacements);

                using var filled = new XLWorkbook(path);
                var filledSheet = filled.Worksheet("طلب ترخيص");
                Assert.Equal("شارع جار جار شارع جانبي", filledSheet.Cell("A1").GetString());
                Assert.Equal("565 24/5/2017", filledSheet.Cell("A2").GetString());
                Assert.Equal("م/ استشاري تربة تجريبي 5/1133 1/3318",
                    filledSheet.Cell("A3").GetString());
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch { /* تنظيف اختبار فقط */ }
            }
        }

        [Fact]
        public void Migration_AddsColumnsForeignKeyAndNineMappings()
        {
            string root = FindRepoRoot();
            string migration = File.ReadAllText(Path.Combine(root, "Migrations",
                "20261217170000_AddPlotBoundariesHandoverSoilConsultant.cs"));
            foreach (string column in new[]
            {
                "NorthBoundary", "SouthBoundary", "EastBoundary",
                "WestBoundary", "HandoverReportNumber",
                "HandoverReportDate", "SoilConsultantEngineerId",
                "ConsultantNumber",
            })
                Assert.Contains(column, migration);
            Assert.Contains("FK_Clients_Engineers_SoilConsultantEngineerId", migration);
            Assert.Contains("INSERT OR IGNORE INTO TemplatePlaceholderMappings", migration);
            Assert.Contains("[اسم استشاري التربة]", migration);

            string snapshot = File.ReadAllText(Path.Combine(root, "Migrations",
                "AppDbContextModelSnapshot.cs"));
            Assert.Contains("SoilConsultantEngineer", snapshot);
            Assert.Contains("ConsultantNumber", snapshot);
        }

        [Fact]
        public void ClientAndEngineerFields_PersistInDatabase()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            using var db = new AppDbContext(options);
            var soil = new Engineer
            {
                Name = "استشاري تربة تجريبي",
                SyndicateRegistration = "5/1133",
                ConsultantNumber = "1/3318",
            };
            db.Engineers.Add(soil);
            db.SaveChanges();

            var client = SyntheticClient();
            client.SoilConsultantEngineer = null;
            client.SoilConsultantEngineerId = soil.Id;
            db.Clients.Add(client);
            db.SaveChanges();

            var loaded = db.Clients
                .Include(c => c.SoilConsultantEngineer)
                .Single(c => c.ClientCode == "C-998");
            Assert.Equal("شارع", loaded.NorthBoundary);
            Assert.Equal("565", loaded.HandoverReportNumber);
            Assert.Equal(new DateTime(2017, 5, 24), loaded.HandoverReportDate);
            Assert.Equal("1/3318", loaded.SoilConsultantEngineer!.ConsultantNumber);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(dir.FullName,
                       "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
