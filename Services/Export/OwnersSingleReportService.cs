using System.IO;
using System.Windows;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// تقارير اتحاد ملاك مفردة مفصلة فوق محرك الطباعة
    /// والتصدير الموحد نفسه (ReportDocument ثم Excel/PDF/
    /// CSV وطباعة PDF عبر ShellPrintService، بصلاحيتي
    /// Print/Export وتدقيق الإخراج المركزيين — لا مسار
    /// طباعة جانبي):
    /// (1) إيصال تحصيل مرقّم واحد من لقطته المحفوظة حرفيًا
    /// (توزيعه على المطالبات بصناديقها، ودفعه المقدم،
    /// وختم عكسه إن عُكس) — لا إعادة حساب عند الطباعة.
    /// (2) كشف وحدة واحدة من جداول الاتحاد القائمة (موقف
    /// كلي مطابق لجدول مواقف الوحدات، ومطالباتها وسداداتها
    /// سطرًا سطرًا؛ الملغاة والمعكوسة في جداول منفصلة
    /// موسومة خارج المجاميع حتى تطابق مجاميع الكشف موقف
    /// الوحدة تمامًا). البناء نقي قابل للاختبار دون واجهة؛
    /// الإخراج في OwnersSingleReportOutput.
    /// </summary>
    public static class OwnersSingleReportBuilder
    {
        public static ReportDocument BuildReceiptDocument(
            OwnersReceiptSnapshot receipt,
            string? associationName, string? unitLabel,
            string? officeName, string? userName, DateTime issuedAt,
            string? stamp = null)
        {
            if (receipt == null)
                throw new OwnersUnionFundException(
                    "اختر إيصالًا من الجدول لطباعته أو تصديره.");
            if (string.IsNullOrWhiteSpace(receipt.Number))
                throw new OwnersUnionFundException(
                    "الإيصال المختار بلا رقم — لا يُطبع إيصال بلا رقم.");
            if (receipt.Amount <= 0m)
                throw new OwnersUnionFundException(
                    "مبلغ الإيصال المختار غير موجب — لا يُطبع.");

            string unit = string.IsNullOrWhiteSpace(unitLabel)
                ? receipt.UnitId : unitLabel.Trim();
            var filters = new List<string>
            {
                $"رقم الإيصال: {receipt.Number}",
                $"تاريخ التحصيل: {receipt.Date:yyyy-MM-dd}",
                $"الوحدة: {unit}",
                "المصدر: لقطة الإيصال المحفوظة كما صدرت"
            };
            if (!string.IsNullOrWhiteSpace(receipt.Method))
                filters.Add($"طريقة السداد: {receipt.Method.Trim()}");
            if (!string.IsNullOrWhiteSpace(receipt.Reference))
                filters.Add($"مرجع السداد: {receipt.Reference.Trim()}");
            if (receipt.IsReversed)
                filters.Add(
                    $"معكوس برقم {receipt.ReversalNumber} بتاريخ " +
                    $"{receipt.ReversalDate:yyyy-MM-dd} — " +
                    $"السبب: {receipt.ReversalReason}");
            if (!string.IsNullOrWhiteSpace(stamp))
                filters.Add(stamp.Trim());

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    ReportType = "إيصال_تحصيل_اتحاد_ملاك",
                    Title = $"إيصال تحصيل اتحاد ملاك رقم {receipt.Number}"
                        + (receipt.IsReversed ? " (معكوس)" : string.Empty),
                    EntityName = string.IsNullOrWhiteSpace(associationName)
                        ? unit : $"{associationName.Trim()} — {unit}",
                    EntityCode = receipt.Number,
                    PeriodText = $"تاريخ التحصيل {receipt.Date:yyyy-MM-dd}",
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                }
            };

            decimal allocated = receipt.Allocations.Sum(a => a.Amount);
            var metrics = new List<SummaryMetric>
            {
                new("المبلغ المحصّل",
                    ReportValue.FromMoney(receipt.Amount),
                    SummaryEmphasis.Total),
                new("الموزع على مطالبات",
                    ReportValue.FromMoney(allocated),
                    SummaryEmphasis.Income)
            };
            if (receipt.AdvanceOriginalAmount > 0m)
            {
                metrics.Add(new SummaryMetric(
                    $"دفع مقدم أصلي ({receipt.AdvanceFundName})",
                    ReportValue.FromMoney(receipt.AdvanceOriginalAmount)));
                metrics.Add(new SummaryMetric(
                    "متبقي الدفع المقدم الآن",
                    ReportValue.FromMoney(receipt.AdvanceRemaining)));
            }
            document.Sections.Add(new SummarySection
            {
                Title = "ملخص الإيصال",
                Metrics = metrics
            });

            var allocations = new TableSection
            {
                Title = "توزيع الإيصال على المطالبات (أقدم مطالبة أولًا)",
                EmptyText = "لا مطالبات مفتوحة وقت التحصيل — " +
                    "المبلغ كله دفع مقدم محفوظ للوحدة.",
                Columns = new List<ReportColumn>
                {
                    new("claim", "المطالبة", ReportValueKind.Text, 34),
                    new("fund", "الصندوق", ReportValueKind.Text, 22),
                    new("date", "تاريخ التخصيص", ReportValueKind.Date, 16),
                    new("source", "المصدر", ReportValueKind.Text, 20),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        isSummable: true),
                    new("status", "الحالة", ReportValueKind.Text, 16)
                }
            };
            foreach (var a in receipt.Allocations)
            {
                allocations.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(a.ClaimTitle),
                    ReportValue.FromText(a.FundName),
                    ReportValue.FromDate(a.AllocationDate),
                    ReportValue.FromText(
                        a.Source == OwnersAllocationSource.Advance
                            ? "من دفع مقدم سابق" : "نقد الإيصال"),
                    ReportValue.FromMoney(a.Amount),
                    ReportValue.FromText(a.IsReversed ? "معكوس" : "قائم")));
            }
            if (receipt.Allocations.Count > 0)
            {
                allocations.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty));
            }
            document.Sections.Add(allocations);

            var notes = new List<string>
            {
                "رقم الإيصال لا يُعاد استخدامه بعد عكسه أبدًا؛ " +
                "العكس برقم مستقل وسبب مكتوب ويبقى الإيصال ظاهرًا."
            };
            if (receipt.AdvanceOriginalAmount > 0m
                && receipt.Allocations.Any(a =>
                    a.Source == OwnersAllocationSource.Advance))
            {
                notes.Add(
                    "تخصيصات «من دفع مقدم سابق» طُبقت لاحقًا من " +
                    "دفع هذا الإيصال المقدم، فمجموع التوزيع مع " +
                    "الدفع المقدم الأصلي قد يزيد على مبلغ الإيصال " +
                    "بمقدار ما طُبق — لا ازدواج تحصيل.");
            }
            if (!string.IsNullOrWhiteSpace(stamp))
                notes.Add(stamp.Trim());
            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات",
                Paragraphs = notes
            });
            document.Sections.Add(new SignatureSection
            {
                Title = "الاعتماد",
                SignatureLabel = "توقيع المحصّل",
                StampLabel = "ختم الاتحاد/المكتب"
            });
            document.ThrowIfInvalid();
            return document;
        }

        public static ReportDocument BuildUnitStatementDocument(
            OwnersUnitStatement statement,
            string? officeName, string? userName, DateTime issuedAt)
        {
            if (statement == null)
                throw new OwnersUnionException(
                    "اختر وحدة من جدول مواقف الوحدات لكشفها.");
            var b = statement.Balance;
            string unit = string.IsNullOrWhiteSpace(b.OwnerName)
                ? b.UnitCode : $"{b.UnitCode} — {b.OwnerName.Trim()}";

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    ReportType = "كشف_وحدة_اتحاد_ملاك",
                    Title = $"كشف وحدة اتحاد ملاك — {unit}",
                    EntityName = $"{statement.AssociationName} — {unit}",
                    EntityCode = b.UnitCode,
                    PeriodText =
                        $"الموقف حتى {statement.AsOf:yyyy-MM-dd}",
                    AppliedFilters = new List<string>
                    {
                        $"الاتحاد: {statement.AssociationName}",
                        $"الوحدة: {unit}",
                        $"الحالة: {b.Status}",
                        $"المساحة: {b.AreaSqm:#,##0.00} م² — " +
                        $"المعامل: {b.Coefficient:0.####}",
                        "المصدر: جداول الاتحاد القائمة (مطالبات وسدادات)"
                    },
                    IssuedAt = issuedAt,
                    UserName = userName
                }
            };

            var metrics = new List<SummaryMetric>
            {
                new("إجمالي المطالبات",
                    ReportValue.FromMoney(b.TotalCharged)),
                new("المسدد", ReportValue.FromMoney(b.TotalPaid),
                    SummaryEmphasis.Income),
                new("المتبقي", ReportValue.FromMoney(b.Remaining),
                    SummaryEmphasis.Total),
                new($"المتأخر ({b.OverdueCount} قسط)",
                    ReportValue.FromMoney(b.OverdueAmount),
                    SummaryEmphasis.Expense)
            };
            if (b.NextDueDate is DateTime next)
            {
                metrics.Add(new SummaryMetric(
                    $"أقرب استحقاق {next:yyyy-MM-dd}",
                    ReportValue.FromMoney(b.NextDueAmount)));
            }
            document.Sections.Add(new SummarySection
            {
                Title = "موقف الوحدة الكلي",
                Metrics = metrics
            });

            document.Sections.Add(LinesTable(
                "مطالبات الوحدة وأقساطها",
                statement.Lines.Where(l => !l.IsCancelled).ToList(),
                "لا مطالبات صادرة على هذه الوحدة بعد."));
            var cancelled = statement.Lines
                .Where(l => l.IsCancelled).ToList();
            if (cancelled.Count > 0)
            {
                document.Sections.Add(LinesTable(
                    "مطالبات ملغاة (خارج مجاميع الكشف)",
                    cancelled, string.Empty));
            }

            document.Sections.Add(PaymentsTable(
                "سدادات الوحدة",
                statement.Payments
                    .Where(p => !p.IsReversed && !p.OnCancelledCharge)
                    .ToList(),
                "لا سدادات مسجلة على هذه الوحدة بعد."));
            var excluded = statement.Payments
                .Where(p => p.IsReversed || p.OnCancelledCharge)
                .ToList();
            if (excluded.Count > 0)
            {
                document.Sections.Add(PaymentsTable(
                    "سدادات خارج المسدد (معكوسة أو على مطالبة ملغاة)",
                    excluded, string.Empty));
            }

            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات",
                Paragraphs = new List<string>
                {
                    "المتبقي = إجمالي المطالبات الصادرة − المسدد " +
                    "القائم؛ المطالبات الملغاة والسدادات المعكوسة " +
                    "ظاهرة في جداولها الموسومة ولا تدخل المجاميع.",
                    "هذا الكشف من جداول الاتحاد القائمة وحدها؛ " +
                    "صناديق تبويب الحوكمة تصنيف فوق رصيد الاتحاد " +
                    "لا مال ثانٍ."
                }
            });
            document.Sections.Add(new SignatureSection
            {
                Title = "الاعتماد",
                SignatureLabel = "توقيع المسؤول",
                StampLabel = "ختم الاتحاد/المكتب"
            });
            document.ThrowIfInvalid();
            return document;
        }

        private static TableSection LinesTable(
            string title, IReadOnlyList<OwnersUnitStatementLine> lines,
            string emptyText)
        {
            var table = new TableSection
            {
                Title = title,
                EmptyText = emptyText,
                Columns = new List<ReportColumn>
                {
                    new("title", "المطالبة", ReportValueKind.Text, 34),
                    new("period", "الفترة", ReportValueKind.Text, 18),
                    new("due", "الاستحقاق", ReportValueKind.Date, 16),
                    new("amount", "النصيب", ReportValueKind.Money, 18,
                        isSummable: true),
                    new("paid", "المسدد", ReportValueKind.Money, 18,
                        isSummable: true),
                    new("remaining", "المتبقي", ReportValueKind.Money, 18,
                        isSummable: true),
                    new("status", "الحالة", ReportValueKind.Text, 20)
                }
            };
            foreach (var l in lines)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(l.ChargeTitle),
                    ReportValue.FromText(l.PeriodLabel),
                    ReportValue.FromDate(l.DueDate),
                    ReportValue.FromMoney(l.Amount),
                    ReportValue.FromMoney(l.Paid),
                    ReportValue.FromMoney(l.Remaining),
                    ReportValue.FromText(l.Status)));
            }
            if (lines.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection PaymentsTable(
            string title,
            IReadOnlyList<OwnersUnitStatementPayment> payments,
            string emptyText)
        {
            var table = new TableSection
            {
                Title = title,
                EmptyText = emptyText,
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 16),
                    new("charge", "المطالبة", ReportValueKind.Text, 34),
                    new("method", "الطريقة", ReportValueKind.Text, 18),
                    new("reference", "مرجع", ReportValueKind.Text, 20),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        isSummable: true),
                    new("status", "الحالة", ReportValueKind.Text, 28)
                }
            };
            foreach (var p in payments)
            {
                string status = p.IsReversed
                    ? "معكوس" + (string.IsNullOrWhiteSpace(p.ReversalReason)
                        ? string.Empty : $" — {p.ReversalReason.Trim()}")
                    : p.OnCancelledCharge
                        ? "على مطالبة ملغاة" : "قائم";
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(p.PaidAt),
                    ReportValue.FromText(p.ChargeTitle),
                    ReportValue.FromText(p.Method),
                    ReportValue.FromText(p.Reference),
                    ReportValue.FromMoney(p.Amount),
                    ReportValue.FromText(status)));
            }
            if (payments.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty));
            }
            return table;
        }
    }

    /// <summary>
    /// إخراج تقرير اتحاد مفرد (إيصال/كشف وحدة) بنفس قواعد
    /// تقارير الأقسام الموحدة: صلاحية Print للطباعة وExport
    /// للتصدير تفرضان هنا ومركزيًا في ExportService/
    /// ShellPrintService، وتدقيق الإخراج بسياق المستند
    /// ورقمه، وPDF مؤقت للطباعة يُحذف بعدها.
    /// </summary>
    public static class OwnersSingleReportOutput
    {
        public static ReportDocument ReceiptDocument(
            OwnersReceiptSnapshot receipt, string? associationName,
            string? unitLabel, string? stamp = null) =>
            OwnersSingleReportBuilder.BuildReceiptDocument(
                receipt, associationName, unitLabel,
                CompanyInfoService.CompanyName,
                CurrentUser.LoggedInUser?.Username, DateTime.Now, stamp);

        public static ReportDocument UnitStatementDocument(
            OwnersUnitStatement statement) =>
            OwnersSingleReportBuilder.BuildUnitStatementDocument(
                statement, CompanyInfoService.CompanyName,
                CurrentUser.LoggedInUser?.Username, DateTime.Now);

        public static async Task<SectionReportOutputResult> PrintAsync(
            ReportDocument document, string documentType,
            string? reference = null)
        {
            if (!PermissionService.CanCurrentUser(AppPermission.Print))
            {
                return SectionReportOutputResult.Fail(
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole,
                        AppPermission.Print));
            }
            var audit = new ExportAuditContext(
                ExportAuditAction.Print, documentType,
                document.Header.Title, document.Header.EntityName,
                document.Header.EntityCode, document.Header.PeriodText,
                reference);
            string directory = Path.Combine(
                AppProfile.TempRoot, "owners-single-reports");
            string target = Path.Combine(directory,
                $"{Guid.NewGuid():N}.pdf");
            try
            {
                var generated = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, target,
                        auditContext: audit)
                    .ConfigureAwait(false);
                if (!generated.Success
                    || string.IsNullOrWhiteSpace(generated.FilePath))
                {
                    return SectionReportOutputResult.Fail(
                        generated.ErrorMessage
                        ?? "تعذر توليد ملف الطباعة.");
                }
                ShellPrintService.PrintFile(
                    generated.FilePath, copies: 1, auditContext: audit);
                return SectionReportOutputResult.Ok();
            }
            catch (Exception ex)
            {
                return SectionReportOutputResult.Fail(
                    "تعذرت الطباعة: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                }
                catch
                {
                    // مؤقت يتيم أفضل من إخفاء نتيجة الطباعة.
                }
            }
        }

        public static async Task<SectionReportOutputResult> ExportAsync(
            ReportDocument document, string documentType,
            Window? owner, string? reference = null)
        {
            if (!PermissionService.CanCurrentUser(AppPermission.Export))
            {
                return SectionReportOutputResult.Fail(
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole,
                        AppPermission.Export));
            }
            var audit = new ExportAuditContext(
                ExportAuditAction.Export, documentType,
                document.Header.Title, document.Header.EntityName,
                document.Header.EntityCode, document.Header.PeriodText,
                reference);
            var result = await new ExportService()
                .ShowSaveDialogAndExportAsync(
                    document,
                    new[]
                    {
                        ExportFormat.Excel, ExportFormat.Pdf,
                        ExportFormat.Csv
                    },
                    owner: owner, auditContext: audit);
            return result.Success || result.Cancelled
                ? SectionReportOutputResult.Ok()
                : SectionReportOutputResult.Fail(
                    result.ErrorMessage ?? "تعذر التصدير.");
        }
    }
}
