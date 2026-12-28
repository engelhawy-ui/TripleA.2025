// SiteReportDocumentBuilder.Financial.cs
// جزء من SiteReportDocumentBuilder: القسم المالي — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class SiteReportDocumentBuilder
    {
        private static void AddFinancial(
            ReportDocument document, SiteReportData data,
            bool includeClientBalance = true)
        {
            if (includeClientBalance && data.Client != null)
            {
                // نفس تسوية تقرير العميل: مقبوضات ومصروفات ورصيد
                // حساب ثم تكاليف المشروع وأتعابه والصافي، بتعريف
                // واحد في التقريرين.
                document.Sections.Add(
                    ClientProjectReportBuilder.ClientBalanceSection(data));
            }

            if (data.ProjectCosts != null)
            {
                var costs = data.ProjectCosts;
                // أصفار «لا شيء مسجل بعد» تُشرح أو تُحذف، لا تُعرض
                // متتالية بلا معنى (عرض فقط، بلا تغيير محاسبي).
                var costMetrics = new List<SummaryMetric>();
                if (!costs.FeesLoadFailed && costs.ProjectCosts == 0m
                    && costs.ClientDirectCosts == 0m
                    && costs.ClientDirectPayableCosts == 0m
                    && costs.PassThroughPaidByOffice == 0m
                    && costs.AccruedFees == 0m)
                {
                    costMetrics.Add(Text("تكاليف المشروع وأتعاب الإشراف",
                        "لا توجد تكاليف مشروع أو مبالغ مدفوعة نيابةً أو " +
                        "أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير، " +
                        "فلا إجمالي لتحمل العميل بعد."));
                }
                else
                {
                if (costs.ProjectCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric("تكاليف المشروع",
                        ReportValue.FromMoney(costs.ProjectCosts),
                        SummaryEmphasis.Expense));
                }
                else
                {
                    costMetrics.Add(Text("تكاليف المشروع",
                        "لا تكاليف مشروع مسجلة حتى تاريخ التقرير"));
                }
                if (costs.ClientDirectCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric("منها دفعها العميل مباشرة",
                        ReportValue.FromMoney(costs.ClientDirectCosts)));
                }
                if (costs.ClientDirectPayableCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "منها سيدفعها العميل مباشرة للمورد — غير مسددة بعد",
                        ReportValue.FromMoney(costs.ClientDirectPayableCosts)));
                }
                if (costs.OfficePurchaseCosts != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "منها مشتريات مكتب نيابةً عن العميل",
                        ReportValue.FromMoney(costs.OfficePurchaseCosts)));
                }
                if (costs.PassThroughPaidByOffice != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        "دفعها المكتب نيابةً عن العميل في هذا المشروع " +
                        "(خارج تكاليف المشروع، قابلة للاسترداد)",
                        ReportValue.FromMoney(costs.PassThroughPaidByOffice)));
                }
                if (costs.FeesLoadFailed)
                {
                    // لا إجمالي تحمل ناقص يُقرأ كاملًا: الأتعاب مجهولة هنا
                    // ويُصرَّح بفشل تحميلها في قسم الأتعاب والتحذيرات.
                    costMetrics.Add(new SummaryMetric(
                        "أتعاب إشراف مستحقة",
                        ReportValue.FromText("تعذّر تحميلها — راجع عقد الإشراف")));
                }
                else if (costs.AccruedFees != 0m)
                {
                    costMetrics.Add(new SummaryMetric(
                        costs.HasSupervisionContract
                            ? "أتعاب إشراف مستحقة"
                            : "أتعاب إشراف مستحقة (لا عقد إشراف مرتبط)",
                        ReportValue.FromMoney(costs.AccruedFees)));
                    costMetrics.Add(new SummaryMetric(
                        ClientProjectReportBuilder.TotalClientBorneLabel(costs),
                        ReportValue.FromMoney(costs.TotalClientBorne),
                        SummaryEmphasis.Total));
                }
                else
                {
                    costMetrics.Add(Text("أتعاب إشراف مستحقة",
                        costs.HasSupervisionContract
                            ? "لا أتعاب إشراف مستحقة مسجلة حتى تاريخ التقرير"
                            : "لا عقد إشراف مرتبط، فلا أتعاب مستحقة مسجلة"));
                    costMetrics.Add(new SummaryMetric(
                        ClientProjectReportBuilder.TotalClientBorneLabel(costs),
                        ReportValue.FromMoney(costs.TotalClientBorne),
                        SummaryEmphasis.Total));
                }
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "تكاليف المشروع وتحمل العميل",
                    SheetName = "تكاليف المشروع",
                    Metrics = costMetrics
                });

                if (costs.Warnings.Count > 0)
                {
                    document.Sections.Add(new TextSection
                    {
                        Title = "تنبيهات تكاليف المشروع",
                        SheetName = "تكاليف المشروع",
                        Paragraphs = costs.Warnings.ToList()
                    });
                }
            }

            if (data.Fees != null)
            {
                var fees = data.Fees;
                var feeMetrics = new List<SummaryMetric>();
                AddText(feeMetrics, "عقد الإشراف", fees.ContractNumber);
                AddText(feeMetrics, "نوع الأتعاب", fees.KindText);
                if (fees.AccruedFees == 0m && fees.CollectedFees == 0m
                    && fees.RemainingFees == 0m)
                {
                    feeMetrics.Add(Text("أتعاب الإشراف",
                        "لا أتعاب إشراف مستحقة أو محصّلة مسجلة حتى تاريخ التقرير."));
                }
                else
                {
                    feeMetrics.Add(new SummaryMetric("إجمالي الأتعاب المستحقة",
                        ReportValue.FromMoney(fees.AccruedFees), SummaryEmphasis.Total));
                    if (fees.CollectedFees != 0m)
                    {
                        feeMetrics.Add(new SummaryMetric("المحصّل",
                            ReportValue.FromMoney(fees.CollectedFees),
                            SummaryEmphasis.Income));
                    }
                    else
                    {
                        feeMetrics.Add(Text("المحصّل",
                            "لا أتعاب محصّلة مسجلة حتى تاريخ التقرير"));
                    }
                    feeMetrics.Add(new SummaryMetric("المتبقي",
                        ReportValue.FromMoney(fees.RemainingFees),
                        SummaryEmphasis.Total));
                    // تقرير المشروع الداخلي بلا قسم رصيد/صافي:
                    // التعريف فقط، ولا ادعاء صافي غير معروض.
                    feeMetrics.Add(ClientProjectReportBuilder
                        .RemainingFeesNote(
                            includeClientBalance
                            && ClientProjectReportBuilder.NetIsComputed(data)));
                }
                document.Sections.Add(new SummarySection
                {
                    Title = "أتعاب الإشراف",
                    Metrics = feeMetrics
                });

                var stageRows = fees.StageRows.Where(r => r.Accrued != 0m).ToList();
                if (stageRows.Count > 0)
                {
                    var table = new TableSection
                    {
                        Title = "الأتعاب المستحقة لكل مرحلة",
                        SheetName = "أتعاب الإشراف",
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
                    document.Sections.Add(table);
                }

                var itemRows = fees.ItemRows.Where(r =>
                    r.Accrued != 0m || r.Collected != 0m || r.Remaining != 0m).ToList();
                if (itemRows.Count > 0)
                {
                    var itemTable = new TableSection
                    {
                        Title = "الأتعاب مفصّلة ببنودها",
                        SheetName = "أتعاب الإشراف",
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
                    document.Sections.Add(itemTable);
                }

                if (fees.HasRecoverable
                    && (fees.RecoverablePaid != 0m
                        || fees.RecoverableCollected != 0m
                        || fees.RecoverableRemaining != 0m))
                {
                    document.Sections.Add(new SummarySection
                    {
                        Title = "مبالغ مدفوعة نيابةً عن العميل (إجمالي عقد الإشراف)",
                        Metrics = new List<SummaryMetric>
                        {
                            new("مدفوع نيابةً عن العميل (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverablePaid)),
                            new("المسترد", ReportValue.FromMoney(fees.RecoverableCollected),
                                SummaryEmphasis.Income),
                            new("المتبقي (إجمالي العقد)",
                                ReportValue.FromMoney(fees.RecoverableRemaining),
                                SummaryEmphasis.Total),
                            ClientProjectReportBuilder.RecoverableScopeNote(
                                includeClientBalance
                                && ClientProjectReportBuilder.NetIsComputed(data))
                        }
                    });
                }
            }
            else if (data.FeesLoadFailed)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "أتعاب الإشراف",
                    Paragraphs = new List<string>
                    {
                        "تعذّر تحميل بيانات أتعاب الإشراف لهذا التقرير — راجع عقد الإشراف وحاول مجددًا."
                    }
                });
            }
            else if (!(includeClientBalance && data.Client != null)
                     && data.ProjectCosts == null)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "التدفق المالي",
                    Paragraphs = new List<string>
                    {
                        "لا توجد بيانات مالية متاحة لهذا المشروع (لا عميل مرتبط ولا عقد إشراف)."
                    }
                });
            }
        }
    }
}
