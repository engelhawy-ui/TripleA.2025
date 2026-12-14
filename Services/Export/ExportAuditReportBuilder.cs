using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// تقرير سجل تدقيق التصدير والطباعة والإيصالات على نواة التصدير
    /// نفسها: نفس الصفوف المعروضة في الشاشة (لقطة واحدة) تخرج
    /// Excel/HTML/PDF/CSV بنفس المحتوى. تصدير السجل نفسه عملية
    /// تصدير تُسجَّل بدورها بعد إتمامه، فلا يظهر سطرها داخل الملف
    /// المصدَّر بل في السجل بعده.
    /// </summary>
    public static class ExportAuditReportBuilder
    {
        public static ReportDocument Build(
            IReadOnlyList<ExportAuditEntry> entries,
            string officeName,
            string? logoPath,
            string? userName,
            IReadOnlyList<string>? appliedFilters = null,
            DateTime? issuedAt = null)
        {
            entries ??= Array.Empty<ExportAuditEntry>();
            var success = entries.Count(e => e.Outcome == ExportAuditOutcome.Success);
            var failure = entries.Count(e => e.Outcome == ExportAuditOutcome.Failure);
            var cancelled = entries.Count(e => e.Outcome == ExportAuditOutcome.Cancelled);

            var table = new TableSection
            {
                Title = "عمليات التصدير والطباعة والإيصالات",
                SheetName = "سجل التدقيق",
                EmptyText = "لا توجد عمليات مسجلة مطابقة للفلاتر المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("time", "الوقت", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("user", "المستخدم", ReportValueKind.Text, 18),
                    new("action", "العملية", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("outcome", "النتيجة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("document", "المستند", ReportValueKind.Text, 26),
                    new("entity", "الطرف", ReportValueKind.Text, 24),
                    new("period", "الفترة", ReportValueKind.Text, 18),
                    new("reference", "مرجع", ReportValueKind.Text, 16),
                    new("format", "الصيغة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("destination", "الوجهة", ReportValueKind.Text, 44, ReportAlignment.Left),
                    new("error", "ملاحظة/سبب", ReportValueKind.Text, 30)
                }
            };

            foreach (var e in entries)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(e.TimestampText),
                    ReportValue.FromText(e.UserText),
                    ReportValue.FromText(e.ActionText),
                    ReportValue.FromText(e.OutcomeText),
                    ReportValue.FromText(DocumentText(e)),
                    ReportValue.FromText(e.EntityText == "—" ? null : e.EntityText),
                    ReportValue.FromText(e.PeriodText),
                    ReportValue.FromText(e.Reference),
                    ReportValue.FromText(e.Format),
                    ReportValue.FromText(e.Destination),
                    ReportValue.FromText(e.Error)));
            }

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = logoPath,
                    ReportType = "سجل_تدقيق_التصدير",
                    Title = "سجل تدقيق التصدير والطباعة والإيصالات",
                    PeriodText = PeriodText(entries),
                    AppliedFilters = appliedFilters?.ToList() ?? new List<string>(),
                    IssuedAt = issuedAt ?? DateTime.Now,
                    UserName = userName
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "ملخص السجل المعروض",
                        SheetName = "سجل التدقيق",
                        Metrics = new List<SummaryMetric>
                        {
                            new("إجمالي العمليات", ReportValue.FromNumber(entries.Count),
                                SummaryEmphasis.Total),
                            new("ناجحة", ReportValue.FromNumber(success), SummaryEmphasis.Income),
                            new("فاشلة", ReportValue.FromNumber(failure), SummaryEmphasis.Expense),
                            new("ملغاة", ReportValue.FromNumber(cancelled))
                        }
                    },
                    table,
                    new TextSection
                    {
                        Title = "ملاحظات",
                        SheetName = "سجل التدقيق",
                        Paragraphs = new List<string>
                        {
                            "السجل محلي على هذا الجهاز (ملف في مجلد بيانات المستخدم) ولا يسافر مع قاعدة البيانات المتزامنة؛ عمليات أجهزة أخرى في سجلاتها المحلية.",
                            "كل سطر موقّع ببصمة سابقه (سلسلة SHA-256)؛ التحقق من سلامة السلسلة من شاشة السجل.",
                            "تصدير هذا التقرير نفسه سُجّل في السجل بعد إتمامه، فلا يظهر سطره داخل هذا الملف."
                        }
                    }
                }
            };
        }

        private static string DocumentText(ExportAuditEntry e)
            => string.IsNullOrWhiteSpace(e.Title) || e.Title == e.DocumentType
                ? e.DocumentType
                : $"{e.DocumentType} — {e.Title}";

        private static string? PeriodText(IReadOnlyList<ExportAuditEntry> entries)
        {
            if (entries.Count == 0)
                return null;
            var min = entries.Min(e => e.Timestamp);
            var max = entries.Max(e => e.Timestamp);
            return min.Date == max.Date
                ? min.ToString("yyyy-MM-dd")
                : $"{min:yyyy-MM-dd} إلى {max:yyyy-MM-dd}";
        }
    }
}
