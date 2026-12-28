// ClientProjectReportBuilder.Appendix.cs
// جزء من ClientProjectReportBuilder: ملحق الأتعاب والحسابات — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        /// <summary>
        /// تفصيل أتعاب الإشراف الكامل في الملحق فقط: ملخص
        /// المستحق والمحصّل والمتبقي، والأتعاب لكل مرحلة،
        /// وبنودها (تشطيب/فرش ومشتريات) بنسبها ومستحقها
        /// ومحصّلها ومتبقيها، ونيابة إجمالي العقد بنطاقها.
        /// الأساسي يعرض إجمالي الأتعاب المستحقة مرة واحدة في
        /// «حسابات المشروع» فلا يتكرر التفصيل فيه؛ وبند بلا
        /// حركة (فرش في مشروع هيكل مثلًا) لا يُعرض كأنه جزء
        /// من حساب العميل، وغياب أي حركة يعني لا أقسام أصلًا
        /// (فراغ الأتعاب مشروح في الأساسي).
        /// </summary>
        internal static List<ReportSection> AppendixFeesSections(
            SiteReportData data)
        {
            var sections = new List<ReportSection>();
            var fees = data.Fees;
            if (fees == null)
                return sections;
            var itemRows = fees.ItemRows.Where(r =>
                r.Accrued != 0m || r.Collected != 0m
                || r.Remaining != 0m).ToList();
            var stageRows = fees.StageRows
                .Where(r => r.Accrued != 0m).ToList();
            var hasRecoverable = fees.HasRecoverable
                && (fees.RecoverablePaid != 0m
                    || fees.RecoverableCollected != 0m
                    || fees.RecoverableRemaining != 0m);
            var hasFees = fees.AccruedFees != 0m
                          || fees.CollectedFees != 0m
                          || fees.RemainingFees != 0m
                          || itemRows.Count > 0 || stageRows.Count > 0;
            if (!hasFees && !hasRecoverable)
                return sections;

            if (hasFees)
            {
                var metrics = new List<SummaryMetric>();
                AddText(metrics, "عقد الإشراف", fees.ContractNumber);
                AddText(metrics, "نوع الأتعاب", fees.KindText);
                metrics.Add(new SummaryMetric("إجمالي الأتعاب المستحقة",
                    ReportValue.FromMoney(fees.AccruedFees),
                    SummaryEmphasis.Total));
                if (fees.CollectedFees != 0m)
                {
                    metrics.Add(new SummaryMetric("المحصّل",
                        ReportValue.FromMoney(fees.CollectedFees),
                        SummaryEmphasis.Income));
                }
                else
                {
                    metrics.Add(Text("المحصّل",
                        "لا أتعاب محصّلة مسجلة حتى تاريخ التقرير"));
                }
                metrics.Add(new SummaryMetric("المتبقي",
                    ReportValue.FromMoney(fees.RemainingFees),
                    SummaryEmphasis.Total));
                // تحصيل صفر مع مقبوضات قائمة لا يعني أن العميل
                // لم يدفع: دفعاته على حسابه العام ولم تُخصَّص
                // مقابل أتعاب هذا العقد، فالمتبقي قبل التخصيص
                // وصافي الأساسي يحتسب مقبوضاته كلها. لا تخصيص
                // يُنشأ من التقرير.
                var income = data.Client?.IncomeTotal ?? 0m;
                if (fees.CollectedFees == 0m && fees.AccruedFees != 0m
                    && income != 0m)
                {
                    metrics.Add(Text("لماذا المحصّل صفر؟",
                        $"مقبوضات العميل المسجلة على حسابه العام " +
                        $"{income:N2} ج.م ولم تُخصَّص منها دفعة مقابل " +
                        "أتعاب عقد الإشراف، فالمحصّل هنا صفر والمتبقي " +
                        "قبل أي تخصيص؛ صافي قسم «حسابات المشروع» " +
                        "يحتسب المقبوضات كلها مقابل التكاليف والأتعاب."));
                }
                else if (fees.CollectedFees != 0m && income != 0m
                         && income != fees.CollectedFees)
                {
                    metrics.Add(Text("المحصّل والمقبوضات",
                        $"المحصّل أعلاه هو المخصَّص مقابل أتعاب هذا " +
                        $"العقد فقط؛ إجمالي مقبوضات العميل على حسابه " +
                        $"العام {income:N2} ج.م وتسويتها في قسم " +
                        "«حسابات المشروع»."));
                }
                metrics.Add(RemainingFeesNote(NetIsComputed(data)));
                if (fees.SharedContract)
                {
                    metrics.Add(Text("تنبيه",
                        "عقد الإشراف مشترك بين أكثر من مشروع؛ أرقام " +
                        "الأتعاب أعلاه إجمالي العقد كله لا هذا " +
                        "المشروع وحده."));
                }
                sections.Add(new SummarySection
                {
                    Title = "تفصيل أتعاب الإشراف",
                    SheetName = "الحسابات",
                    Metrics = metrics
                });
            }

            if (stageRows.Count > 0)
            {
                var table = new TableSection
                {
                    Title = "الأتعاب المستحقة لكل مرحلة",
                    SheetName = "الحسابات",
                    EmptyText = "لا توجد أتعاب مستحقة لمراحل بعد.",
                    Columns = new List<ReportColumn>
                    {
                        new("stage", "المرحلة", ReportValueKind.Text, 38),
                        new("accrued", "أتعاب مستحقة", ReportValueKind.Money, 22,
                            ReportAlignment.Center, isSummable: true)
                    }
                };
                foreach (var row in stageRows)
                {
                    table.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(row.StageName),
                        ReportValue.FromMoney(row.Accrued)));
                }
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                    ReportValue.Empty));
                sections.Add(table);
            }

            if (itemRows.Count > 0)
            {
                var itemTable = new TableSection
                {
                    Title = "الأتعاب مفصّلة ببنودها",
                    SheetName = "الحسابات",
                    EmptyText = "لا بنود أتعاب بعد.",
                    Columns = new List<ReportColumn>
                    {
                        new("item", "بند الأتعاب", ReportValueKind.Text, 30),
                        new("pct", "النسبة %", ReportValueKind.Number, 16,
                            ReportAlignment.Center),
                        new("accrued", "مستحق", ReportValueKind.Money, 20,
                            ReportAlignment.Center, isSummable: true),
                        new("collected", "محصّل", ReportValueKind.Money, 20,
                            ReportAlignment.Center, isSummable: true),
                        new("remaining", "متبقٍّ", ReportValueKind.Money, 20,
                            ReportAlignment.Center, isSummable: true)
                    }
                };
                foreach (var row in itemRows)
                {
                    itemTable.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(row.Name),
                        ReportValue.FromNumber(row.Percentage),
                        ReportValue.FromMoney(row.Accrued),
                        ReportValue.FromMoney(row.Collected),
                        ReportValue.FromMoney(row.Remaining)));
                }
                itemTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي الأتعاب المستحقة"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
                sections.Add(itemTable);
            }

            if (hasRecoverable)
            {
                sections.Add(new SummarySection
                {
                    Title = "مبالغ مدفوعة نيابةً عن العميل (إجمالي عقد الإشراف)",
                    SheetName = "الحسابات",
                    Metrics = new List<SummaryMetric>
                    {
                        new("مدفوع نيابةً عن العميل (إجمالي العقد)",
                            ReportValue.FromMoney(fees.RecoverablePaid)),
                        new("المسترد",
                            ReportValue.FromMoney(fees.RecoverableCollected),
                            SummaryEmphasis.Income),
                        new("المتبقي (إجمالي العقد)",
                            ReportValue.FromMoney(fees.RecoverableRemaining),
                            SummaryEmphasis.Total),
                        RecoverableScopeNote(NetIsComputed(data))
                    }
                });
            }
            return sections;
        }

        /// <summary>
        /// الملحق الفني والتوثيقي بعد الأساسي بصفحة جديدة:
        /// المراحل كلها، الشريط الزمني، الصور المصنفة كلها
        /// بشبكة عمودين (التاريخية منفصلة أولًا)، وتفصيل
        /// التكاليف بالفئة والمرحلة والأتعاب ببنودها. لا
        /// ملحق فارغًا.
        /// </summary>
        private static void AddAppendix(
            ReportDocument document, SiteReportData data,
            SiteReportOptions options, SiteTimelineAnalytics analytics,
            DateTime today, DateTime periodStart)
        {
            var appendix = new List<ReportSection>();
            AddIfPresentTo(appendix, TimelineTable(data, today, analytics));
            var timelinePng = analytics.HasPlannedSchedule
                ? TimelinePng.Render(data, today) : null;
            if (timelinePng != null)
            {
                appendix.Add(new ImageSection
                {
                    Title = "الشريط الزمني: مخطط مقابل فعلي",
                    IncludeInExcel = false,
                    KeepWithNext = true,
                    MaxHeightPt = 430,
                    PngBytes = timelinePng,
                    Caption = TimelineCaption(data, today),
                    EmptyText = "لا توجد تواريخ مخططة كافية لرسم الشريط الزمني.",
                    DataTableNote = "الشريط الزمني يظهر صورة في PDF وHTML وWord؛ بياناته جدول «الجدول الزمني للمراحل»."
                });
            }
            if (options.IncludeAttachments)
            {
                foreach (var section in AppendixPhotoSections(data, periodStart))
                    appendix.Add(section);
            }
            if (options.IncludeFinancial && data.ProjectCosts != null)
            {
                AddBreakdownTo(appendix, "تفصيل تكاليف المشروع بالفئة",
                    data.ProjectCosts.ByCategory, pageBreakBefore: true);
                AddBreakdownTo(appendix, "تفصيل تكاليف المشروع بالمرحلة",
                    data.ProjectCosts.ByStage);
            }
            if (options.IncludeFinancial)
            {
                foreach (var section in AppendixFeesSections(data))
                    appendix.Add(section);
            }
            if (appendix.Count == 0)
                return;
            document.Sections.Add(NoExcel(new TextSection
            {
                Title = "الملحق الفني والتوثيقي",
                PageBreakBefore = true,
                Paragraphs = new List<string>
                {
                    "هذا الملحق جزء من التقرير نفسه ويوثّق تفاصيله: " +
                    "أ — المراحل كلها بتواريخها المخططة والفعلية، " +
                    "ب — الشريط الزمني، ج — السجل المصور الكامل " +
                    "مرتبطًا بالمراحل وتواريخ الالتقاط، " +
                    "د — تفصيل التكاليف بالفئة والمرحلة والأتعاب " +
                    "ببنودها عند توفرها. " +
                    "لا معلومة مؤثرة في فهم الموقف المالي أو " +
                    "التنفيذي محجوبة هنا عن التقرير الأساسي."
                }
            }));
            document.Sections.AddRange(appendix);
        }

        private static void AddIfPresentTo(
            List<ReportSection> sections, ReportSection? section)
        {
            if (section != null)
                sections.Add(section);
        }

        private static void AddBreakdownTo(
            List<ReportSection> sections, string title,
            List<(string Label, decimal Amount)> rows,
            bool pageBreakBefore = false)
        {
            var present = rows.Where(r => r.Amount != 0m).ToList();
            if (present.Count > 0)
            {
                var table = BreakdownTable(title, present);
                table.PageBreakBefore = pageBreakBefore;
                sections.Add(table);
            }
        }
    }
}
