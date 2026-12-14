using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيل «الإشعارات» بنواة التصدير الموحدة — بيانات
    /// اصطناعية فقط، بلا قاعدة حقيقية ولا واجهة. اللقطة يجب أن تحترم
    /// فلتر وبحث وترتيب الشاشة لحظة الضغط، لا تصدير الكل.
    /// </summary>
    public class NotificationsExportTests
    {
        private static readonly DateTime IssuedAt = new(2026, 12, 13, 18, 30, 0);

        private static Notification N(
            int id, string title, string message,
            NotificationPriority priority = NotificationPriority.Medium,
            bool isRead = false, DateTime? createdAt = null,
            NotificationType type = NotificationType.General) => new()
            {
                Id = id,
                Title = title,
                Message = message,
                Type = type,
                Priority = priority,
                IsRead = isRead,
                CreatedAt = createdAt ?? new DateTime(2026, 12, 1, 9, 0, 0).AddDays(id)
            };

        /// <summary>بترتيب تحميل الشاشة: غير المقروء أولًا ثم الأحدث.</summary>
        private static List<Notification> SampleAll() => new()
        {
            N(3, "عجز خزينة تجريبي", "الخزينة تحتاج تغذية",
                NotificationPriority.Critical, isRead: false,
                new DateTime(2026, 12, 10, 8, 15, 30), NotificationType.TreasuryShortage),
            N(2, "تذكير عام", "رسالة عادية فيها كلمة مفتاحية",
                NotificationPriority.Low, isRead: false,
                new DateTime(2026, 12, 9, 10, 0, 0)),
            N(1, "معاملة متأخرة تجريبية", "معاملة لم تُغلق",
                NotificationPriority.High, isRead: true,
                new DateTime(2026, 12, 11, 12, 45, 5), NotificationType.TransactionDelayed),
            N(4, "بند متوسط", "رسالة متوسطة",
                NotificationPriority.Medium, isRead: true,
                new DateTime(2026, 12, 8, 7, 30, 0), NotificationType.WorkflowStepDelayed),
        };

        private static ReportDocument BuildSample(
            IReadOnlyList<Notification>? rows = null,
            int total = 4,
            NotificationExportFilter filter = NotificationExportFilter.All,
            string search = "",
            NotificationExportSort sort = NotificationExportSort.ScreenOrder) =>
            NotificationsReportBuilder.Build(
                rows ?? SampleAll(), total, filter, search, sort,
                officeName: "مكتب تجريبي", logoPath: null, issuedAt: IssuedAt);

        private static TableSection Table(ReportDocument doc) =>
            doc.Sections.OfType<TableSection>().Single();

        private static int ColumnIndex(TableSection table, string key) =>
            table.Columns.FindIndex(c => c.Key == key);

        // ---------- فلتر/بحث/ترتيب الشاشة ----------

        [Fact]
        public void ApplyView_FiltersMatchScreenRadios()
        {
            var all = SampleAll();

            Assert.Equal(new[] { 3, 2, 1, 4 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
            Assert.Equal(new[] { 3, 2 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.Unread, "", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
            // زر «عاجل» = High + Critical
            Assert.Equal(new[] { 3, 1 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.HighPriority, "", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
            // زر «عادي» = Medium + Low كما تطبقه الشاشة فعلًا
            Assert.Equal(new[] { 2, 4 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.MediumPriority, "", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
        }

        [Fact]
        public void ApplyView_SearchCoversTitleAndMessageOnly_LikeScreen()
        {
            var all = SampleAll();
            all[3].Comment = "تعليق فيه سرّبحث";

            Assert.Equal(new[] { 3 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "خزينة", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
            Assert.Equal(new[] { 2 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "مفتاحية", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
            // التعليق خارج نطاق بحث الشاشة — اللقطة لا توسّعه صامتًا
            Assert.Empty(NotificationsReportBuilder.ApplyView(
                all, NotificationExportFilter.All, "سرّبحث", NotificationExportSort.ScreenOrder));
        }

        [Fact]
        public void ApplyView_SortsMatchScreenCombo_AndScreenOrderIsKeptByDefault()
        {
            var all = SampleAll();

            Assert.Equal(new[] { 1, 3, 2, 4 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "", NotificationExportSort.Newest)
                    .Select(n => n.Id));
            Assert.Equal(new[] { 4, 2, 3, 1 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "", NotificationExportSort.Oldest)
                    .Select(n => n.Id));
            Assert.Equal(new[] { 3, 1, 4, 2 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "", NotificationExportSort.Priority)
                    .Select(n => n.Id));
            Assert.Equal(new[] { 3, 2, 1, 4 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "", NotificationExportSort.ScreenOrder)
                    .Select(n => n.Id));
        }

        [Fact]
        public void Snapshot_FilterSearchSortCombined_ExportsOnlyMatchingInOrder()
        {
            var rows = NotificationsReportBuilder.ApplyView(
                SampleAll(), NotificationExportFilter.HighPriority, "تجريبي",
                NotificationExportSort.Oldest);
            var doc = BuildSample(rows, total: 4,
                filter: NotificationExportFilter.HighPriority,
                search: "تجريبي", sort: NotificationExportSort.Oldest);

            var table = Table(doc);
            // الأقدم أولًا بين العاجل المطابق للبحث فقط — لا الكل
            Assert.Equal(new[] { 3m, 1m },
                table.Rows.Select(r => r.Cells[ColumnIndex(table, "id")].Number!.Value));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("عاجل"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("تجريبي"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الأقدم أولًا"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("2 من إجمالي 4"));
        }

        // ---------- حقول كاملة وأنواع مكتوبة ----------

        [Fact]
        public void Build_IncludesEveryModelField_IncludingCommentAndReminder()
        {
            var full = N(9, "عنوان كامل", "رسالة كاملة",
                NotificationPriority.High, isRead: true,
                new DateTime(2026, 12, 12, 14, 20, 40), NotificationType.ContractExpiring);
            full.ReadAt = new DateTime(2026, 12, 12, 15, 1, 2);
            full.Comment = "تعليق المستخدم التجريبي";
            full.ReminderDate = new DateTime(2026, 12, 20, 9, 30, 0);
            full.IsReminderSent = true;
            full.RelatedEntityType = "Contract";
            full.RelatedEntityId = 77;
            full.ActionButtonText = "فتح العقد";
            full.ActionUrl = "triplea://contracts/77";
            full.TargetUser = "مستخدم تجريبي";
            full.AdditionalData = "{\"k\":1}";
            full.IsDesktopNotificationSent = true;
            full.DesktopNotificationSentAt = new DateTime(2026, 12, 12, 14, 21, 0);

            var doc = BuildSample(new List<Notification> { full }, total: 1);
            var table = Table(doc);
            var row = table.Rows.Single();

            string Text(string key) => row.Cells[ColumnIndex(table, key)].Text ?? string.Empty;
            ReportValue Cell(string key) => row.Cells[ColumnIndex(table, key)];

            // كل حقول النموذج ممثلة بأعمدة
            Assert.Equal(23, table.Columns.Count);
            Assert.Equal(9m, Cell("id").Number);
            Assert.Equal(ReportValueKind.Number, Cell("id").Kind);
            Assert.Equal("عنوان كامل", Text("title"));
            Assert.Equal("رسالة كاملة", Text("message"));
            Assert.Contains("عقد منتهي", Text("type"));
            Assert.Contains("(10)", Text("type"));      // رمز النوع محفوظ
            Assert.Contains("عاجل", Text("priority"));
            Assert.Contains("(3)", Text("priority"));   // رمز الأولوية محفوظ
            Assert.Equal("مقروء", Text("isRead"));

            Assert.Equal(ReportValueKind.Date, Cell("createdAt").Kind);
            Assert.Equal(new DateTime(2026, 12, 12, 14, 20, 40), Cell("createdAt").Date);
            Assert.Equal("14:20:40", Text("createdTime")); // الوقت لا يضيع
            Assert.Equal(new DateTime(2026, 12, 12, 15, 1, 2), Cell("readAt").Date);
            Assert.Equal("15:01:02", Text("readTime"));

            Assert.Equal("تعليق المستخدم التجريبي", Text("comment"));
            Assert.Equal(ReportValueKind.Date, Cell("reminderDate").Kind);
            Assert.Equal(new DateTime(2026, 12, 20, 9, 30, 0), Cell("reminderDate").Date);
            Assert.Equal("09:30:00", Text("reminderTime"));
            Assert.Equal("نعم", Text("isReminderSent"));

            Assert.Equal("Contract", Text("relatedEntityType"));
            Assert.Equal(77m, Cell("relatedEntityId").Number);
            Assert.Equal("فتح العقد", Text("actionButtonText"));
            Assert.Equal("triplea://contracts/77", Text("actionUrl"));
            Assert.Equal("مستخدم تجريبي", Text("targetUser"));
            Assert.Equal("{\"k\":1}", Text("additionalData"));
            Assert.Equal("نعم", Text("isDesktopNotificationSent"));
            Assert.Equal(new DateTime(2026, 12, 12, 14, 21, 0),
                Cell("desktopNotificationSentAt").Date);
            Assert.Equal("14:21:00", Text("desktopNotificationSentTime"));

            Assert.Empty(doc.Validate());
        }

        [Fact]
        public void Build_NullableFieldsAreEmptyCells_NotInventedValues()
        {
            var bare = N(5, "بلا إضافات", "رسالة");
            var table = Table(BuildSample(new List<Notification> { bare }, total: 1));
            var row = table.Rows.Single();

            foreach (var key in new[]
                     {
                         "readAt", "readTime", "comment", "reminderDate", "reminderTime",
                         "relatedEntityType", "relatedEntityId", "actionButtonText",
                         "actionUrl", "targetUser", "additionalData",
                         "desktopNotificationSentAt", "desktopNotificationSentTime"
                     })
            {
                Assert.Equal(ReportValueKind.Empty,
                    row.Cells[ColumnIndex(table, key)].Kind);
            }
            Assert.Equal("لا", row.Cells[ColumnIndex(table, "isReminderSent")].Text);
            Assert.Equal("غير مقروء", row.Cells[ColumnIndex(table, "isRead")].Text);
        }

        [Fact]
        public void Build_HeaderAndFileNameCarryFilterSearchCountAndDate()
        {
            var rows = NotificationsReportBuilder.ApplyView(
                SampleAll(), NotificationExportFilter.Unread, "خزينة",
                NotificationExportSort.Newest);
            var doc = BuildSample(rows, total: 4,
                filter: NotificationExportFilter.Unread, search: "خزينة",
                sort: NotificationExportSort.Newest);

            Assert.Equal("الإشعارات", doc.Header.Title);
            Assert.Equal("مكتب تجريبي", doc.Header.OfficeName);
            Assert.Equal(NotificationsReportBuilder.PeriodText, doc.Header.PeriodText);
            Assert.Equal(IssuedAt, doc.Header.IssuedAt);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("غير المقروء فقط"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("«خزينة»"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الأحدث أولًا"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("1 من إجمالي 4"));

            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("غير_مقروء", fileName);
            Assert.Contains("خزينة", fileName);
            Assert.Contains("1_إشعار", fileName);
            Assert.Contains("2026-12-13", fileName);
            Assert.EndsWith(".xlsx", fileName);
        }

        [Fact]
        public void Build_SummaryCountsComeFromSnapshotRows()
        {
            var doc = BuildSample();
            var summary = doc.Sections.OfType<SummarySection>().Single();
            var byLabel = summary.Metrics.ToDictionary(m => m.Label, m => m.Value.Number);

            Assert.Equal(4m, byLabel["عدد الإشعارات في التقرير"]);
            Assert.Equal(2m, byLabel["غير المقروء في التقرير"]);
            Assert.Equal(2m, byLabel["العاجل في التقرير"]);
            Assert.Equal(4m, byLabel["إجمالي الإشعارات قبل الفلتر"]);
        }

        // ---------- حالة فارغة ----------

        [Fact]
        public async Task Build_EmptySnapshot_CarriesExplicitMessage_InDocumentAndCsv()
        {
            var doc = BuildSample(new List<Notification>(), total: 4,
                filter: NotificationExportFilter.Unread, search: "لا يوجد");
            var table = Table(doc);

            Assert.Empty(table.Rows);
            Assert.Contains("لا توجد إشعارات مطابقة", table.EmptyText);
            Assert.Contains("لا يوجد", table.EmptyText);
            Assert.Empty(doc.Validate());

            var path = Path.Combine(Path.GetTempPath(),
                $"notifications-empty-test-{Guid.NewGuid():N}.csv");
            try
            {
                var result = await new ExportService()
                    .GenerateAsync(doc, ExportFormat.Csv, path);
                Assert.True(result.Success, result.ErrorMessage);
                var text = await File.ReadAllTextAsync(path);
                Assert.Contains(table.EmptyText, text);
                Assert.Contains("0 من إجمالي 4", text);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // ---------- حقن الصيغ عبر كاتب النواة ----------

        [Fact]
        public async Task Export_Csv_NeutralizesFormulaInjectionInTitleMessageAndComment()
        {
            var rows = new List<Notification>
            {
                N(1, "=2+2", "+SUM(A1:A2)"),
                N(2, "@cmd", "-2+3"),
            };
            rows[0].Comment = "=HYPERLINK(\"x\")";
            var doc = BuildSample(rows, total: 2);

            var path = Path.Combine(Path.GetTempPath(),
                $"notifications-injection-test-{Guid.NewGuid():N}.csv");
            try
            {
                var result = await new ExportService()
                    .GenerateAsync(doc, ExportFormat.Csv, path);
                Assert.True(result.Success, result.ErrorMessage);
                var text = await File.ReadAllTextAsync(path);

                Assert.Contains("'=2+2", text);
                Assert.Contains("'+SUM(A1:A2)", text);
                Assert.Contains("'@cmd", text);
                Assert.Contains("'-2+3", text);
                Assert.Contains("'=HYPERLINK", text);
                // لا خلية تبدأ بصيغة حية في أول سطر بيانات
                Assert.DoesNotContain("\n=2+2", text);
                Assert.DoesNotContain("\n@cmd", text);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task Export_Excel_TypedIdAndDateCells_AndFormulaTextStaysText()
        {
            var rows = new List<Notification>
            {
                N(42, "=2+2", "رسالة", NotificationPriority.High, isRead: false,
                    new DateTime(2026, 12, 12, 14, 20, 40))
            };
            rows[0].ReminderDate = new DateTime(2026, 12, 20, 9, 30, 0);
            var doc = BuildSample(rows, total: 1);

            var path = Path.Combine(Path.GetTempPath(),
                $"notifications-excel-test-{Guid.NewGuid():N}.xlsx");
            try
            {
                var result = await new ExportService()
                    .GenerateAsync(doc, ExportFormat.Excel, path);
                Assert.True(result.Success, result.ErrorMessage);

                using var workbook = new XLWorkbook(path);
                var sheet = workbook.Worksheets.Single();
                var cells = sheet.CellsUsed().ToList();

                // نص يبدأ بـ = يبقى نصًا لا صيغة حية
                Assert.DoesNotContain(cells, c => c.HasFormula);
                Assert.Contains(cells, c => c.GetString() == "=2+2");

                // الرقم والتاريخ قيم حقيقية مكتوبة النوع
                Assert.Contains(cells, c =>
                    c.DataType == XLDataType.Number && c.GetDouble() == 42d);
                Assert.Contains(cells, c =>
                    c.DataType == XLDataType.DateTime
                    && c.GetDateTime() == new DateTime(2026, 12, 12, 14, 20, 40));
                Assert.Contains(cells, c =>
                    c.DataType == XLDataType.DateTime
                    && c.GetDateTime() == new DateTime(2026, 12, 20, 9, 30, 0));

                var allText = string.Join("\n", cells.Select(c => c.GetString()));
                Assert.Contains("تاريخ الإصدار", allText);
                Assert.Contains("14:20:40", allText);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
