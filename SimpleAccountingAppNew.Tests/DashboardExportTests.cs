using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// [بند 14] تصدير/طباعة لوحة صباح المكتب (DashboardPage بعد
    /// حذف تكرار تحليل التقارير المتقدمة منها): المستند يعكس
    /// بطاقات الحالة والعهد والتنبيهات بقيم مكتوبة النوع، ولا
    /// يحمل أقسام تحليل دخل/مصروفات/شهري/فئات. بيانات اصطناعية.
    /// </summary>
    public class DashboardExportTests
    {
        private static readonly DateTime Today = new(2026, 12, 14);
        private static readonly DateTime IssuedAt = new(2026, 12, 14, 9, 0, 0);

        private static MorningBoardSnapshot SampleSnapshot() =>
            MorningBoardBuilder.Build(
                new[]
                {
                    new TreasuryTransaction
                    {
                        Date = Today, Type = TransactionType.Income, Amount = 5000m,
                        FromAccount = "خارجي", ToAccount = "كاش"
                    },
                    new TreasuryTransaction
                    {
                        Date = Today, Type = TransactionType.PettyCash, Amount = 600m,
                        FromAccount = "كاش", ToAccount = "عهدة إسلام"
                    },
                },
                new[]
                {
                    new Transaction
                    {
                        ClientId = 1, Type = TransactionType.Expense,
                        Amount = 1200m, Date = Today
                    }
                },
                new[] { new SupplierBalanceInput(1, 9000m, 2500m) },
                new[]
                {
                    new SmartAlert(
                        SmartAlertKind.LicenseStalled, NotificationPriority.High,
                        "ترخيص واقف: طلب تجريبي", "آخر حركة منذ 40 يوم.",
                        null, Today.AddDays(-40), "آخر حركة")
                },
                Today);

        private static ReportDocument BuildSample(MorningBoardSnapshot? snapshot = null) =>
            MorningBoardReportBuilder.Build(
                snapshot ?? SampleSnapshot(),
                officeName: "مكتب تجريبي", logoPath: null, issuedAt: IssuedAt);

        private static SummarySection Summary(ReportDocument doc) =>
            doc.Sections.OfType<SummarySection>().Single();

        private static ReportValue Metric(ReportDocument doc, string label) =>
            Summary(doc).Metrics.Single(m => m.Label == label).Value;

        [Fact]
        public void Build_CardsTyped_NoAnalysisSections()
        {
            var doc = BuildSample();

            Assert.Empty(doc.Validate());
            Assert.Equal(MorningBoardReportBuilder.ReportTitle, doc.Header.Title);
            Assert.Contains("2026-12-14", doc.Header.PeriodText);

            // خزينة 5000 (كاش 4400 + عهدة 600 داخلة في الإجمالي)
            Assert.Equal((ReportValueKind.Money, 5000m),
                (Metric(doc, "رصيد الخزينة الرسمي (كاش + بنك + محفظة + عهد)").Kind,
                 Metric(doc, "رصيد الخزينة الرسمي (كاش + بنك + محفظة + عهد)").Number));
            Assert.Equal(4400m, Metric(doc, "منه: كاش").Number);
            Assert.Equal(600m,
                Metric(doc, "منه: عهد لدى الأفراد (1 عهدة غير مصفاة — داخلة في الرصيد لا فوقه)").Number);
            Assert.Equal(1200m,
                Metric(doc, "مستحقات العملاء (1 عميل برصيد سالب)").Number);
            Assert.Equal(6500m,
                Metric(doc, "مستحق الموردين (1 مورد له رصيد مستحق)").Number);
            Assert.Equal((ReportValueKind.Number, 1m),
                (Metric(doc, "تراخيص متوقفة").Kind, Metric(doc, "تراخيص متوقفة").Number));

            // جدولا العهد والتنبيهات فقط — لا تحليل مكرر من التقارير المتقدمة
            var tables = doc.Sections.OfType<TableSection>().ToList();
            Assert.Equal(
                new[] { "العهد المفتوحة لدى الأفراد", "التنبيهات الحية (مستحقات/عقود/تراخيص)" },
                tables.Select(t => t.Title).ToArray());
            Assert.DoesNotContain(doc.Sections, s =>
                s.Title.Contains("شهري") || s.Title.Contains("فئة") ||
                s.Title.Contains("أعلى العملاء") || s.Title.Contains("أحدث المعاملات"));

            var custodyRow = tables[0].Rows[0];
            Assert.Equal("عهدة إسلام", custodyRow.Cells[0].Text);
            Assert.Equal(600m, custodyRow.Cells[1].Number);
            var alertRow = tables[1].Rows[0];
            Assert.Equal("ترخيص واقف", alertRow.Cells[0].Text);
            Assert.Equal(ReportValueKind.Date, alertRow.Cells[4].Kind);
        }

        [Fact]
        public void Build_EmptyBoard_ZeroCardsAndExplicitEmptyTables()
        {
            var empty = MorningBoardBuilder.Build(
                Array.Empty<TreasuryTransaction>(),
                Array.Empty<Transaction>(),
                Array.Empty<SupplierBalanceInput>(),
                Array.Empty<SmartAlert>(),
                Today);
            var doc = BuildSample(empty);

            Assert.Empty(doc.Validate());
            Assert.Equal(0m,
                Metric(doc, "رصيد الخزينة الرسمي (كاش + بنك + محفظة + عهد)").Number);
            foreach (var table in doc.Sections.OfType<TableSection>())
            {
                Assert.Empty(table.Rows);
                Assert.False(string.IsNullOrWhiteSpace(table.EmptyText));
            }
        }
    }
}
