using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plot278ClientReportConciseTests
    {
        private static SiteReportData CompletedScope()
        {
            var stages = Enumerable.Range(1, 18).Select(i => new SiteReportStage
            {
                Id = i,
                StageName = i == 5 ? "سقف البدروم والردود" :
                    i == 9 ? "مباني البدروم والسور" : $"مرحلة {i}",
                Status = "مكتملة",
                ProgressPercentage = 100m,
                Weight = 1m,
                PlannedStartDate = new DateTime(2025, 12, 1).AddDays((i - 1) * 14),
                PlannedEndDate = new DateTime(2025, 12, 14).AddDays((i - 1) * 14),
                ActualStartDate = new DateTime(2025, 12, 1).AddDays((i - 1) * 14),
                ActualEndDate = new DateTime(2025, 12, 14).AddDays((i - 1) * 14)
            }).ToList();
            return new SiteReportData
            {
                ProjectName = "مشروع قطعة 278 — مجاورة 1 — حي 33",
                ProjectCode = "SP-278-33",
                Status = "متوقفة",
                ProgressPercentage = 100m,
                PlannedStartDate = new DateTime(2025, 12, 1),
                PlannedEndDate = new DateTime(2026, 7, 30),
                SiteAddress = "قطعة 278، مجاورة 1، الحي 33",
                WorkNature = "تنفيذ هيكل خرساني ومباني بدروم وسور وعزل قواعد",
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميلة تجريبية", PieceNumber = "278",
                    DistrictNumber = "33", NeighborhoodNumber = "1",
                    FloorsText = "البدروم + الدور الأرضي + ثلاثة أدوار متكررة + غرف السطح + الردود + السور",
                    Balance = 0.01m, IncomeTotal = 4836836.63m
                },
                Fees = new SiteReportFees { KindText = "نسبة 4.5%", AccruedFees = 208284.82m },
                ProjectCosts = new SiteReportProjectCosts
                {
                    ProjectCosts = 4561034.58m,
                    PassThroughPaidByOffice = 67517.22m,
                    AccruedFees = 208284.82m,
                    FeesOnClientAccount = 208284.82m,
                    CostsOnClientAccount = 4628551.80m,
                    HasSupervisionContract = true
                },
                Stages = stages
            };
        }

        [Fact]
        public void CompletedScope_NoPlanned778OrFutureDelivery()
        {
            var data = CompletedScope();
            // تاريخ أثناء الجدول كان يعطي 14/18 = 77.78% تقويميًا
            var a = SiteTimelineAnalyzer.Analyze(data, new DateTime(2026, 5, 12));
            Assert.True(a.ScopeCompleted);
            Assert.Equal(100m, a.ActualProgress);
            Assert.Equal(100m, a.PlannedProgress);
            Assert.Null(a.PlannedDelivery);
            Assert.Null(a.ExpectedDelivery);
            Assert.Contains("مكتمل النطاق المسجل", a.StatusText);
            Assert.Contains("لا أعمال متبقية", a.ScheduleSentence);
        }

        [Fact]
        public void ClientReport_ConciseOnce_NoAddressRepeatNoDuplicateAccounts()
        {
            var document = new ReportDocument();
            ClientProjectReportBuilder.Build(document, CompletedScope(),
                new SiteReportOptions { IncludeFinancial = true, IncludeAttachments = true },
                new DateTime(2026, 5, 12));
            var summaries = document.Sections.OfType<SummarySection>().ToList();
            var allLabels = summaries.SelectMany(s => s.Metrics.Select(m => m.Label)).ToList();
            Assert.DoesNotContain("عنوان الموقع", allLabels);
            Assert.DoesNotContain("الإنجاز المخطط حتى اليوم", allLabels);
            Assert.DoesNotContain(allLabels, l => l.Contains("التسليم المتوقع"));
            Assert.Single(summaries, s => s.Title == "حسابات المشروع");
            Assert.DoesNotContain(summaries, s =>
                s.Title.Contains("تحمل العميل") || s.Title == "أتعاب الإشراف");
            var accounts = summaries.Single(s => s.Title == "حسابات المشروع");
            Assert.Equal(4836836.63m, accounts.Metrics.Single(
                m => m.Label == "مقبوضات العميل").Value.Number);
            Assert.Equal(-4628551.80m, accounts.Metrics.Single(
                m => m.Label == "تكاليف المشروع").Value.Number);
            var feeMetric = accounts.Metrics.Single(
                m => m.Label.Contains("أتعاب الإشراف"));
            Assert.Equal("أتعاب الإشراف والتنفيذ (4.5% من إجمالي التكلفة)",
                feeMetric.Label);
            Assert.Equal(-208284.82m, feeMetric.Value.Number);
            Assert.Equal(0.01m, accounts.Metrics.Single(
                m => m.Label.StartsWith("الرصيد")).Value.Number);
        }

        [Fact]
        public void FloorsText_SetbacksAndFence_NotMezzanine()
        {
            var client = new Client
            {
                BasementCount = 1, GroundFloor = 1, RepeatedFloors = 3,
                RoofRooms = 1, HasMezzanineFloor = true
            };
            var stages = new List<SiteProjectStage>
            {
                new() { StageName = "سقف البدروم والردود" },
                new() { StageName = "مباني البدروم والسور" }
            };
            Assert.Equal(
                "البدروم + الدور الأرضي + ثلاثة أدوار متكررة + غرف السطح + الردود + السور",
                SiteReportService.BuildFloorsText(client, stages, "هيكل خرساني"));
        }

        [Fact]
        public void UniqueSubsetSum_SplitMiningEntries_Matches4000()
        {
            var entries = new List<Transaction>
            {
                new() { ID = 1, Amount = 2500m },
                new() { ID = 2, Amount = 500m },
                new() { ID = 3, Amount = 1000m },
                new() { ID = 4, Amount = 700m }
            };
            var subset = SiteReportService.UniqueSubsetSum(entries, 4000m);
            Assert.NotNull(subset);
            Assert.Equal(4000m, subset!.Sum(t => t.Amount));
            Assert.Equal(3, subset.Count);
        }

        [Fact]
        public void ResolvePhotoPath_FindsByNameInsideClientFolder()
        {
            var root = Path.Combine(Path.GetTempPath(),
                "triplea-photo-" + Guid.NewGuid().ToString("N"));
            var folder = Path.Combine(root, "عميلة", "صور موقع قطعة 278", "01-الحفر");
            Directory.CreateDirectory(folder);
            var photo = Path.Combine(folder, "01-الحفر-2019-06-19-01.jpg");
            File.WriteAllBytes(photo, new byte[] { 1, 2, 3 });
            try
            {
                var resolved = SiteReportService.ResolvePhotoPath(
                    @"F:\old\missing.jpg", null, Path.GetFileName(photo),
                    "عميلة", "C-10", root);
                Assert.Equal(photo, resolved);
            }
            finally { Directory.Delete(root, recursive: true); }
        }
    }
}
