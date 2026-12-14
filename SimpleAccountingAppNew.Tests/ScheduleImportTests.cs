using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات استيراد الجدول الزمني v02.15.02 — منطق نقي وبيانات
    /// اصطناعية في الذاكرة: مطابقة أعمدة عربية/إنجليزية، أخطاء صفوف،
    /// تحديث بلا تكرار بالكود ثم الاسم، MS Project XML، وعدم مساس
    /// النسبة/الحالة/الفعلي إلا بخيار صريح.
    /// </summary>
    public class ScheduleImportTests
    {
        private static AppDbContext NewContext() => new(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private static SiteProject SeedProject(AppDbContext ctx)
        {
            var project = new SiteProject
            {
                ProjectCode = "PRJ-TEST",
                ProjectName = "مشروع اختبار",
                ClientId = 1,
                SiteAddress = "عنوان اختبار",
                ProjectTypeId = 1,
                Status = "قيد التنفيذ"
            };
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            return project;
        }

        private static ScheduleRawTable ArabicTable() => new()
        {
            Kind = ScheduleSourceKind.Excel,
            FileName = "test.xlsx",
            Headers = new List<string>
            {
                "المرحلة", "الكود", "البدء المخطط", "الانتهاء المخطط",
                "المدة (أيام)", "الوزن ٪", "المرحلة السابقة"
            },
            Rows = new List<List<string?>>
            {
                new() { "الحفر والأساسات", "A100", "2027-01-03", "2027-02-02", "30", "25", null },
                new() { "الهيكل الخرساني", "A200", "2027-02-03", null, "60", "45", "A100" },
                new() { "التشطيبات", "A300", "2027-04-05", "2027-05-20", null, "30", "A200" }
            }
        };

        [Fact]
        public void SuggestMapping_ArabicHeaders_MapsAllTemplateFields()
        {
            var mapping = SiteScheduleImportService.SuggestMapping(ArabicTable().Headers);
            Assert.Equal(0, mapping[ScheduleField.StageName]);
            Assert.Equal(1, mapping[ScheduleField.StageCode]);
            Assert.Equal(2, mapping[ScheduleField.PlannedStart]);
            Assert.Equal(3, mapping[ScheduleField.PlannedEnd]);
            Assert.Equal(4, mapping[ScheduleField.DurationDays]);
            Assert.Equal(5, mapping[ScheduleField.Weight]);
            Assert.Equal(6, mapping[ScheduleField.Predecessor]);
            Assert.Equal(-1, mapping[ScheduleField.Progress]);
        }

        [Fact]
        public void SuggestMapping_EnglishHeaders_ActualBeforePlanned()
        {
            var headers = new List<string>
            {
                "Task Name", "ID", "Start", "Finish", "Duration",
                "Weight %", "Predecessors", "% Complete", "Actual Start", "Actual Finish"
            };
            var mapping = SiteScheduleImportService.SuggestMapping(headers);
            Assert.Equal(0, mapping[ScheduleField.StageName]);
            Assert.Equal(1, mapping[ScheduleField.StageCode]);
            Assert.Equal(2, mapping[ScheduleField.PlannedStart]);
            Assert.Equal(3, mapping[ScheduleField.PlannedEnd]);
            Assert.Equal(4, mapping[ScheduleField.DurationDays]);
            Assert.Equal(5, mapping[ScheduleField.Weight]);
            Assert.Equal(6, mapping[ScheduleField.Predecessor]);
            Assert.Equal(7, mapping[ScheduleField.Progress]);
            Assert.Equal(8, mapping[ScheduleField.ActualStart]);
            Assert.Equal(9, mapping[ScheduleField.ActualEnd]);
        }

        [Fact]
        public void BuildRows_DerivesMissingEndAndDuration()
        {
            using var ctx = NewContext();
            var service = new SiteScheduleImportService(ctx);
            var table = ArabicTable();
            var rows = service.BuildRows(table,
                SiteScheduleImportService.SuggestMapping(table.Headers));
            Assert.All(rows, r => Assert.False(r.HasErrors, r.ErrorsText));
            // الانتهاء = البدء + المدة (نفس دلالة تقرير العميل)
            Assert.Equal(new DateTime(2027, 4, 4), rows[1].PlannedEnd);
            Assert.Equal(45, rows[2].DurationDays);
        }

        [Fact]
        public void BuildRows_ArabicErrors_ForMissingReversedAndDuplicate()
        {
            using var ctx = NewContext();
            var service = new SiteScheduleImportService(ctx);
            var table = ArabicTable();
            table.Rows = new List<List<string?>>
            {
                new() { "بلا تواريخ", "B1", null, null, null, "10", null },
                new() { "معكوسة", "B2", "2027-03-01", "2027-02-01", null, "10", null },
                new() { "معكوسة", "B3", "2027-03-01", "2027-04-01", null, "10", null },
                new() { "تاريخ تالف", "B4", "ليس تاريخًا", "2027-04-01", null, "10", null }
            };
            var rows = service.BuildRows(table,
                SiteScheduleImportService.SuggestMapping(table.Headers));
            Assert.Contains(rows[0].Errors, e => e.Contains("ناقصان"));
            Assert.Contains(rows[1].Errors, e => e.Contains("معكوسة"));
            Assert.Contains(rows[2].Errors, e => e.Contains("مكرر"));
            Assert.Contains(rows[3].Errors, e => e.Contains("غير مفهوم"));
        }

        [Fact]
        public async Task Apply_AddsThenReimportUpdatesWithoutDuplication()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx);
            var service = new SiteScheduleImportService(ctx);
            var table = ArabicTable();
            var mapping = SiteScheduleImportService.SuggestMapping(table.Headers);

            var first = await service.ApplyAsync(project.Id,
                service.BuildRows(table, mapping), new ScheduleImportOptions());
            Assert.Equal(3, first.Added);
            Assert.Equal(0, first.Updated);
            Assert.Equal(3, await ctx.SiteProjectStages.CountAsync());

            // إعادة الاستيراد مع تغيير اسم مرحلة وبقاء كودها + تمديد تاريخ
            table.Rows[1][0] = "الهيكل الخرساني والمباني";
            table.Rows[1][4] = "75";
            var second = await service.ApplyAsync(project.Id,
                service.BuildRows(table, mapping), new ScheduleImportOptions());
            Assert.Equal(0, second.Added);
            Assert.Equal(3, second.Updated);
            Assert.Equal(3, await ctx.SiteProjectStages.CountAsync());
            var renamed = await ctx.SiteProjectStages.SingleAsync(s => s.StageCode == "A200");
            Assert.Equal("الهيكل الخرساني والمباني", renamed.StageName);
            Assert.Equal(new DateTime(2027, 4, 19), renamed.PlannedEndDate);
            Assert.Equal("A100", renamed.PredecessorCodes);
        }

        [Fact]
        public async Task Apply_DoesNotTouchProgressStatusOrActual_UnlessExplicit()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx);
            ctx.SiteProjectStages.Add(new SiteProjectStage
            {
                ProjectId = project.Id,
                StageName = "الحفر والأساسات",
                StageCode = "A100",
                Status = "قيد التنفيذ",
                ProgressPercentage = 40m,
                Weight = 25m,
                ActualStartDate = new DateTime(2027, 1, 5)
            });
            ctx.SaveChanges();

            var service = new SiteScheduleImportService(ctx);
            var table = ArabicTable();
            table.Headers.Add("نسبة الإنجاز");
            table.Headers.Add("البدء الفعلي");
            foreach (var row in table.Rows) { row.Add("90"); row.Add("2027-01-01"); }
            var mapping = SiteScheduleImportService.SuggestMapping(table.Headers);
            var rows = service.BuildRows(table, mapping);

            await service.ApplyAsync(project.Id, rows, new ScheduleImportOptions());
            var stage = await ctx.SiteProjectStages.SingleAsync(s => s.StageCode == "A100");
            Assert.Equal(40m, stage.ProgressPercentage);
            Assert.Equal("قيد التنفيذ", stage.Status);
            Assert.Equal(new DateTime(2027, 1, 5), stage.ActualStartDate);

            await service.ApplyAsync(project.Id, service.BuildRows(table, mapping),
                new ScheduleImportOptions { ApplyProgressAndStatus = true, ApplyActualDates = true });
            stage = await ctx.SiteProjectStages.SingleAsync(s => s.StageCode == "A100");
            Assert.Equal(90m, stage.ProgressPercentage);
            Assert.Equal(new DateTime(2027, 1, 1), stage.ActualStartDate);
        }

        [Fact]
        public async Task Apply_ErrorRowsBlockUnlessExplicitlyExcluded()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx);
            var service = new SiteScheduleImportService(ctx);
            var table = ArabicTable();
            table.Rows.Add(new List<string?>
                { "صف خاطئ", "X1", "2027-05-01", "2027-04-01", null, "5", null });
            var mapping = SiteScheduleImportService.SuggestMapping(table.Headers);
            var rows = service.BuildRows(table, mapping);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApplyAsync(project.Id, rows, new ScheduleImportOptions()));
            Assert.Equal(0, await ctx.SiteProjectStages.CountAsync());

            rows[^1].Include = false; // استبعاد صريح كما في المعاينة
            var result = await service.ApplyAsync(project.Id, rows, new ScheduleImportOptions());
            Assert.Equal(3, result.Added);
            Assert.Equal(1, result.Skipped);
        }

        private const string MsProjectSample = """
            <?xml version="1.0" encoding="UTF-8"?>
            <Project xmlns="http://schemas.microsoft.com/project">
              <Tasks>
                <Task><UID>0</UID><ID>0</ID><Name>المشروع</Name><Summary>1</Summary></Task>
                <Task><UID>10</UID><ID>1</ID><Name>الأعمال الإنشائية</Name><Summary>1</Summary>
                  <Start>2027-01-03T08:00:00</Start><Finish>2027-04-04T17:00:00</Finish>
                  <Duration>PT720H</Duration><PercentComplete>20</PercentComplete></Task>
                <Task><UID>11</UID><ID>2</ID><Name>الحفر والأساسات</Name><Summary>0</Summary>
                  <Start>2027-01-03T08:00:00</Start><Finish>2027-02-02T17:00:00</Finish>
                  <Duration>PT240H</Duration><PercentComplete>100</PercentComplete>
                  <ActualStart>2027-01-03T08:00:00</ActualStart>
                  <ActualFinish>2027-02-01T17:00:00</ActualFinish></Task>
                <Task><UID>12</UID><ID>3</ID><Name>الهيكل الخرساني</Name><Summary>0</Summary>
                  <Start>2027-02-03T08:00:00</Start><Finish>2027-04-04T17:00:00</Finish>
                  <Duration>P60D</Duration><PercentComplete>30</PercentComplete>
                  <PredecessorLink><PredecessorUID>11</PredecessorUID><Type>1</Type></PredecessorLink></Task>
              </Tasks>
            </Project>
            """;

        [Fact]
        public async Task MsProjectXml_TasksPredecessorsAndSummaryChoice()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
            await File.WriteAllTextAsync(path, MsProjectSample);
            try
            {
                using var ctx = NewContext();
                var project = SeedProject(ctx);
                var service = new SiteScheduleImportService(ctx);
                var table = service.ReadFile(path);
                Assert.Equal(ScheduleSourceKind.MsProjectXml, table.Kind);
                Assert.Equal(3, table.Rows.Count); // الجذر UID=0 متجاهل
                Assert.Single(table.SummaryRowIndexes);

                var mapping = SiteScheduleImportService.SuggestMapping(table.Headers);
                var rows = service.BuildRows(table, mapping);
                var concrete = rows.Single(r => r.StageName == "الهيكل الخرساني");
                Assert.Equal("2", concrete.Predecessor); // UID 11 تُرجم لكود ID=2
                Assert.Equal(60, concrete.DurationDays);
                Assert.Equal(30m, rows.Single(r => r.StageCode == "3").Progress);
                Assert.Equal(30, rows.Single(r => r.StageCode == "2").DurationDays); // PT240H

                var result = await service.ApplyAsync(project.Id, rows, new ScheduleImportOptions());
                Assert.Equal(2, result.Added);   // الملخص متجاهل افتراضيًا
                Assert.Equal(1, result.Skipped);

                var withSummary = await service.ApplyAsync(project.Id,
                    service.BuildRows(table, mapping),
                    new ScheduleImportOptions { IncludeSummaryTasks = true });
                Assert.Equal(1, withSummary.Added);
                Assert.Equal(2, withSummary.Updated);
                Assert.Equal(3, await ctx.SiteProjectStages.CountAsync());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void CsvAndTemplate_RoundTrip()
        {
            var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(dir);
            try
            {
                using var ctx = NewContext();
                var service = new SiteScheduleImportService(ctx);

                var templatePath = Path.Combine(dir, "template.xlsx");
                service.ExportTemplate(templatePath);
                var template = service.ReadFile(templatePath);
                Assert.Equal(
                    SiteScheduleImportService.TemplateHeaders.ToList(), template.Headers);
                var templateRows = service.BuildRows(template,
                    SiteScheduleImportService.SuggestMapping(template.Headers));
                Assert.Equal(3, templateRows.Count);
                Assert.All(templateRows, r => Assert.False(r.HasErrors, r.ErrorsText));

                var csvPath = Path.Combine(dir, "schedule.csv");
                File.WriteAllText(csvPath,
                    "المرحلة;الكود;البدء المخطط;المدة (أيام);الوزن ٪\n" +
                    "\"مرحلة; بفاصلة\";C1;2027-01-03;30;100\n");
                var csv = service.ReadFile(csvPath);
                var csvRows = service.BuildRows(csv,
                    SiteScheduleImportService.SuggestMapping(csv.Headers));
                Assert.Single(csvRows);
                Assert.Equal("مرحلة; بفاصلة", csvRows[0].StageName);
                Assert.Equal(new DateTime(2027, 2, 2), csvRows[0].PlannedEnd);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }
    }
}
