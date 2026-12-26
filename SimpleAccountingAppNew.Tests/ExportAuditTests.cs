using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات سجل تدقيق التصدير والطباعة والإيصالات على بيانات
    /// اصطناعية وملفات مؤقتة فقط: تصدير يُكتب في السجل ويُقرأ، فشل
    /// التسجيل لا يعطّل التصدير، طباعة لا تُسجَّل مرتين، سلسلة
    /// البصمات تكشف التعديل، واستعلام الشاشة وفلترته.
    /// </summary>
    public class ExportAuditTests
    {
        private sealed class ThrowingSink : IExportAuditSink
        {
            public void Record(ExportAuditEntry entry)
                => throw new IOException("فشل تسجيل اصطناعي للاختبار");
        }

        private static ReportDocument SampleDocument() => new()
        {
            Header = new ReportHeader
            {
                OfficeName = "مكتب تجريبي",
                ReportType = "كشف_حساب_عميل",
                Title = "كشف حساب عميل",
                EntityName = "عميل اصطناعي",
                EntityCode = "C-999",
                PeriodText = "01/01/2026 - 31/01/2026",
                IssuedAt = new DateTime(2026, 1, 31, 10, 30, 0),
                UserName = "مستخدم اصطناعي"
            },
            Sections = new List<ReportSection>
            {
                new TableSection
                {
                    Title = "الحركات",
                    Columns = new List<ReportColumn>
                    {
                        new("desc", "البيان"),
                        new("amount", "المبلغ", ReportValueKind.Money)
                    },
                    Rows = new List<ReportRow>
                    {
                        ReportRow.Data(ReportValue.FromText("دفعة اصطناعية"),
                            ReportValue.FromMoney(1000m))
                    }
                }
            }
        };

        private static string TempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(),
                "TripleA_AuditTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Fact]
        public async Task Export_IsRecordedAndReadableWithContext()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                var service = new ExportService(auditSink: log);
                var target = Path.Combine(dir, "كشف.html");

                var result = await service.GenerateAsync(
                    SampleDocument(), ExportFormat.Html, target);

                Assert.True(result.Success, result.ErrorMessage);
                var entries = log.Query();
                var entry = Assert.Single(entries);
                Assert.Equal(ExportAuditAction.Export, entry.Action);
                Assert.Equal(ExportAuditOutcome.Success, entry.Outcome);
                Assert.Equal("كشف_حساب_عميل", entry.DocumentType);
                Assert.Equal("عميل اصطناعي", entry.EntityName);
                Assert.Equal("C-999", entry.EntityCode);
                Assert.Equal("01/01/2026 - 31/01/2026", entry.PeriodText);
                Assert.Equal("Html", entry.Format);
                Assert.Equal(result.FilePath, entry.Destination);
                Assert.False(string.IsNullOrEmpty(entry.Hash));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task AuditFailure_DoesNotBreakExport()
        {
            var dir = TempDir();
            try
            {
                var service = new ExportService(auditSink: new ThrowingSink());
                var target = Path.Combine(dir, "كشف.html");

                var result = await service.GenerateAsync(
                    SampleDocument(), ExportFormat.Html, target);

                Assert.True(result.Success, result.ErrorMessage);
                Assert.True(File.Exists(result.FilePath));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task FailedExport_IsRecordedAsFailure()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                var service = new ExportService(auditSink: log);

                // Word غير مسجلة في الخدمة الافتراضية: فشل صريح يُسجَّل.
                var result = await service.GenerateAsync(
                    SampleDocument(), ExportFormat.Word, Path.Combine(dir, "كشف.docx"));

                Assert.False(result.Success);
                var entry = Assert.Single(log.Query());
                Assert.Equal(ExportAuditOutcome.Failure, entry.Outcome);
                Assert.Equal("Word", entry.Format);
                Assert.False(string.IsNullOrWhiteSpace(entry.Error));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task PrintIntermediate_SuccessIsNotRecordedTwice()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                var service = new ExportService(auditSink: log);
                var document = SampleDocument();
                var context = ExportAuditRecorder.FromDocument(
                    document, ExportAuditAction.Print);

                var result = await service.GenerateAsync(
                    document, ExportFormat.Pdf, Path.Combine(dir, "print.pdf"),
                    auditContext: context);

                Assert.True(result.Success, result.ErrorMessage);
                // نجاح التوليد للطباعة لا يُسجَّل وحده؛ التسجيل عند
                // نتيجة الإرسال للطابعة في ShellPrintService.
                Assert.Empty(log.Query());
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task PrintIntermediate_FailureIsRecordedAsPrintFailure()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                var service = new ExportService(auditSink: log);
                var document = SampleDocument();
                document.Sections.Clear(); // مستند بلا أقسام: التوليد يفشل
                var context = ExportAuditRecorder.FromDocument(
                    document, ExportAuditAction.Print);

                var result = await service.GenerateAsync(
                    document, ExportFormat.Pdf, Path.Combine(dir, "print.pdf"),
                    auditContext: context);

                Assert.False(result.Success);
                var entry = Assert.Single(log.Query());
                Assert.Equal(ExportAuditAction.Print, entry.Action);
                Assert.Equal(ExportAuditOutcome.Failure, entry.Outcome);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void PrintFailure_IsRecordedAndStillThrows()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                ShellPrintService.AuditSinkOverride = log;
                try
                {
                    var context = new ExportAuditContext(
                        ExportAuditAction.ReceiptPrint, "إيصال_استلام", "إيصال استلام",
                        entityName: "عميل اصطناعي", reference: "R-1");
                    Assert.Throws<FileNotFoundException>(() =>
                        ShellPrintService.PrintFile(
                            Path.Combine(dir, "غير-موجود.pdf"), 2, context));
                }
                finally { ShellPrintService.AuditSinkOverride = null; }

                var entry = Assert.Single(log.Query());
                Assert.Equal(ExportAuditAction.ReceiptPrint, entry.Action);
                Assert.Equal(ExportAuditOutcome.Failure, entry.Outcome);
                Assert.Equal(2, entry.Copies);
                Assert.Equal("R-1", entry.Reference);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void HashChain_VerifiesAndDetectsTampering()
        {
            var dir = TempDir();
            try
            {
                var path = Path.Combine(dir, "audit.jsonl");
                var log = new ExportAuditLog(path);
                var context = new ExportAuditContext(
                    ExportAuditAction.Export, "كشف_حساب_عميل", "كشف حساب عميل",
                    entityName: "عميل اصطناعي");
                ExportAuditRecorder.TryRecord(context, ExportAuditOutcome.Success,
                    "Excel", Path.Combine(dir, "a.xlsx"), sink: log);
                ExportAuditRecorder.TryRecord(context, ExportAuditOutcome.Success,
                    "Pdf", Path.Combine(dir, "a.pdf"), sink: log);

                var (ok, checkedCount, problem) = log.VerifyChain();
                Assert.True(ok, problem);
                Assert.Equal(2, checkedCount);

                // تعديل لاحق في سطر مسجل يكسر بصمته.
                var text = File.ReadAllText(path).Replace("عميل اصطناعي", "عميل آخر");
                File.WriteAllText(path, text);
                var (okAfter, _, problemAfter) = log.VerifyChain();
                Assert.False(okAfter);
                Assert.False(string.IsNullOrWhiteSpace(problemAfter));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void Query_NewestFirstWithSearchAndFilters()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                var older = new ExportAuditEntry
                {
                    Timestamp = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero),
                    Username = "viewer",
                    UserRole = "Viewer",
                    Action = ExportAuditAction.Export,
                    Outcome = ExportAuditOutcome.Success,
                    DocumentType = "كشف_حساب_مورد",
                    Title = "كشف حساب مورد",
                    EntityName = "مورد اصطناعي",
                    Format = "Excel",
                    Destination = Path.Combine(dir, "supplier.xlsx")
                };
                var newer = new ExportAuditEntry
                {
                    Timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero),
                    Username = "admin",
                    UserRole = "Admin",
                    Action = ExportAuditAction.ReceiptPrint,
                    Outcome = ExportAuditOutcome.Failure,
                    DocumentType = "إيصال_استلام",
                    Title = "إيصال استلام",
                    EntityName = "عميل اصطناعي",
                    Reference = "R-9",
                    Format = "Pdf",
                    Destination = "الطابعة الافتراضية",
                    Error = "لا توجد طابعة"
                };
                log.Record(older);
                log.Record(newer);

                var all = log.Query();
                Assert.Equal(2, all.Count);
                Assert.Equal("R-9", all[0].Reference); // الأحدث أولًا

                Assert.Single(log.Query(search: "مورد اصطناعي"));
                Assert.Single(log.Query(action: ExportAuditAction.ReceiptPrint));
                Assert.Single(log.Query(outcome: ExportAuditOutcome.Failure));
                Assert.Empty(log.Query(search: "غير موجود"));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void CorruptLine_IsSkippedNotFatal()
        {
            var dir = TempDir();
            try
            {
                var path = Path.Combine(dir, "audit.jsonl");
                var log = new ExportAuditLog(path);
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "تقرير", "تقرير"),
                    ExportAuditOutcome.Success, "Csv",
                    Path.Combine(dir, "a.csv"), sink: log);
                File.AppendAllText(path, "سطر تالف ليس JSON\n");

                var entries = log.ReadAll(out var corrupt);
                Assert.Single(entries);
                Assert.Equal(1, corrupt);
                Assert.False(log.VerifyChain().Ok);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task AuditReport_ExportsThroughSameCore()
        {
            var dir = TempDir();
            try
            {
                var log = new ExportAuditLog(Path.Combine(dir, "audit.jsonl"));
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export,
                        "كشف_حساب_عميل", "كشف حساب عميل", entityName: "عميل اصطناعي"),
                    ExportAuditOutcome.Success, "Excel",
                    Path.Combine(dir, "a.xlsx"),
                    headerUserName: "مستخدم اصطناعي", sink: log);

                var document = ExportAuditReportBuilder.Build(
                    log.Query(), "مكتب تجريبي", null, "مستخدم اصطناعي",
                    new List<string> { "بدون فلاتر" });
                Assert.Empty(document.Validate());

                // تصدير تقرير السجل عبر النواة نفسها؛ وسطر هذا
                // التصدير يُسجَّل في نفس السجل بعده.
                var service = new ExportService(auditSink: log);
                var result = await service.GenerateAsync(
                    document, ExportFormat.Csv, Path.Combine(dir, "audit.csv"));
                Assert.True(result.Success, result.ErrorMessage);
                var csv = File.ReadAllText(result.FilePath!);
                Assert.Contains("عميل اصطناعي", csv);
                Assert.Contains("سجل تدقيق التصدير", csv);

                var entries = log.Query();
                Assert.Equal(2, entries.Count);
                Assert.Equal("سجل_تدقيق_التصدير", entries[0].DocumentType);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void AuditWindow_IsAdminAndManagerOnly()
        {
            Assert.True(ExportAuditWindowContent.CanViewAuditLog(UserRole.Admin));
            Assert.True(ExportAuditWindowContent.CanViewAuditLog(UserRole.Manager));
            Assert.False(ExportAuditWindowContent.CanViewAuditLog(UserRole.Accountant));
            Assert.False(ExportAuditWindowContent.CanViewAuditLog(UserRole.Employee));
            Assert.False(ExportAuditWindowContent.CanViewAuditLog(UserRole.Viewer));
            Assert.False(ExportAuditWindowContent.CanViewAuditLog(null));
        }
    }
}
