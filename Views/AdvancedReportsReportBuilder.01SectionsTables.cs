// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AdvancedReportsWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public static partial class AdvancedReportsReportBuilder
    {
        private static SummarySection BuildSummarySection(AdvancedReportsAnalytics analytics) => new()
        {
            Title = "نظرة عامة — ملخص حركات الخزينة",
            SheetName = "نظرة عامة",
            Metrics = new List<SummaryMetric>
            {
                new("إجمالي الإيرادات — حركات الخزينة",
                    ReportValue.FromMoney(analytics.SummaryIncome), SummaryEmphasis.Income),
                new("إجمالي المصروفات التشغيلية — حركات الخزينة (بلا شخصي/مسحوبات شركاء)",
                    ReportValue.FromMoney(analytics.SummaryExpense), SummaryEmphasis.Expense),
                new("صادر غير تشغيلي — حركات الخزينة (شخصي + مسحوبات شركاء، نقدي لا مصروف تشغيل)",
                    ReportValue.FromMoney(analytics.SummaryNonOperatingOutflow)),
                new("صافي الربح التشغيلي — حركات الخزينة (الإيرادات − المصروفات التشغيلية؛ غير التشغيلي خارج)",
                    ReportValue.FromMoney(analytics.SummaryNet), SummaryEmphasis.Total),
                new("عدد حركات الخزينة في الفترة",
                    ReportValue.FromNumber(analytics.SummaryTransactionCount)),
                new("عدد المعاملات في الفترة (مصدر التحليلات والرسوم)",
                    ReportValue.FromNumber(analytics.TransactionCount)),
                new("عدد فواتير المشتريات في الفترة",
                    ReportValue.FromNumber(analytics.InvoiceCount)),
                new("إجمالي فواتير مشتريات المكتب — للعلم فقط، غير مضاف للمصروفات حتى لا يُحتسب مرتين",
                    ReportValue.FromMoney(analytics.PurchaseInvoicesTotal)),
                new($"فواتير دفعها العميل مباشرة ({analytics.ClientDirectInvoiceCount} فاتورة) — توثيقية خارج تكلفة المكتب ومديونية المورد",
                    ReportValue.FromMoney(analytics.ClientDirectInvoicesTotal)),
                new("أتعاب إشراف مستحقة — مرآة توثيقية خارج الدخل والمصروفات (الدخل هو المحصّل فقط)",
                    ReportValue.FromMoney(analytics.SupervisionFeeMirrorTotal))
            }
        };

        private static TextSection BuildDefinitionsSection() => new()
        {
            Title = "مصادر الأرقام وتعريفاتها",
            SheetName = "نظرة عامة",
            Paragraphs = new List<string>
            {
                "بطاقات النظرة العامة من حركات الخزينة في الفترة: " +
                "الإيرادات أنواع وارد/إيداع/دفع عميل، والمصروفات التشغيلية أنواع مصروف/سحب/دفع مورد/" +
                "مصروف مكتب/تكلفة مشتريات/صندوق عهدة بعد استبعاد الشخصي ومسحوبات الشركاء " +
                "(صادر غير تشغيلي بسطر مستقل)، والصافي التشغيلي الفرق بين الإيرادات والمصروفات التشغيلية.",
                "التحليل الشهري وملخص الفئات والرسوم من المعاملات " +
                "بنفس مجموعتي الأنواع؛ لذلك قد تختلف إجمالياتها عن " +
                "بطاقات حركات الخزينة — اختلاف مصدر مُصرَّح به، لا خطأ جمع. " +
                TopClientsDefinition,
                "بطاقات الخزينة مصروفاتها تشغيلية: الشخصي ومسحوبات الشركاء " +
                "خارجها ويظهران سطر صادر غير تشغيلي، ويبقيان صادرًا نقديًا " +
                "في دفتر الحركات ورصيد الخزينة الرسمي.",
                "أهم الموردين وتفاصيل الفواتير من فواتير المشتريات " +
                "بتاريخ الفاتورة؛ إجمالي فواتير المكتب للعلم ولا يُضاف لأي مصروفات لأن " +
                "فواتير المكتب مرتبطة بمعاملات تكلفة مشتريات ومدفوعات موردين محسوبة أصلًا. " +
                "فواتير دفعها العميل مباشرة ليست تكلفة مكتب ولا مديونية مورد: خارج " +
                "الإجمالي وأهم الموردين، وتظهر في التفاصيل بحالتها (مسددة من العميل " +
                "أو مستحقة على العميل للمورد) وبإجمالي توثيقي مستقل. مرآة أتعاب " +
                "الإشراف المستحقة في المعاملات ليست دخلًا ولا مصروفًا — الدخل هو " +
                "الأتعاب المحصّلة فقط.",
                "السلسلة الشهرية كاملة من شهر البداية لشهر النهاية والأشهر بلا " +
                "معاملات بأصفار. نسبة الربح الشهرية = الصافي ÷ الإيرادات، وتظهر " +
                "صفرًا عند غياب إيرادات الشهر. نسبة الفئة = مبلغها ÷ إجمالي " +
                "مصروفات المعاملات في الفترة.",
                $"أهم العملاء أعلى {TopLimit} حسب إيراد العميل المحصّل " +
                "(وارد + دفع عميل فقط، من ذوي إيراد موجب)، " +
                $"وأهم الموردين أعلى {TopLimit} حسب إجمالي فواتير المكتب لهم؛ العدد الكلي " +
                "قبل القصّ مذكور في ترويسة التقرير."
            }
        };

        private static TableSection BuildMonthlyTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "التحليل الشهري المفصل (المعاملات) — بيانات رسم التحليل المالي الشهري",
                SheetName = "التحليل الشهري",
                EmptyText = "لا توجد أشهر في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("month", "الشهر", ReportValueKind.Text, 20),
                    new("income", "الإيرادات", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("expense", "مصروفات تشغيلية", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("net", "الصافي التشغيلي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("profitPct", "نسبة الربح", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("count", "عدد المعاملات", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var month in analytics.Monthly)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(month.Month),
                    ReportValue.FromMoney(month.Income),
                    ReportValue.FromMoney(month.Expense),
                    ReportValue.FromMoney(month.NetProfit),
                    ReportValue.FromPercent((decimal)month.ProfitPercentage / 100m),
                    ReportValue.FromNumber(month.TransactionCount)));
            }
            if (analytics.Monthly.Count > 0)
            {
                var totalIncome = analytics.Monthly.Sum(m => m.Income);
                var totalNet = analytics.Monthly.Sum(m => m.NetProfit);
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText($"الإجمالي ({analytics.Monthly.Count} شهر)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromPercent(totalIncome > 0 ? totalNet / totalIncome : 0m),
                    ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildCategoryTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "ملخص الفئات — مصروفات تشغيلية (المعاملات) — بيانات رسم توزيع المصروفات التشغيلية",
                SheetName = "ملخص الفئات",
                EmptyText = "لا توجد مصروفات تشغيلية في المعاملات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("category", "الفئة", ReportValueKind.Text, 30),
                    new("amount", "المبلغ", ReportValueKind.Money, 20, ReportAlignment.Center, isSummable: true),
                    new("pct", "النسبة من المصروفات التشغيلية (المعاملات)", ReportValueKind.Percent, 24, ReportAlignment.Center)
                }
            };
            foreach (var category in analytics.Categories)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(category.Category),
                    ReportValue.FromMoney(category.Amount),
                    ReportValue.FromPercent((decimal)category.Percentage)));
            }
            if (analytics.Categories.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty,
                    ReportValue.FromPercent(analytics.CategoryTotal > 0 ? 1m : 0m)));
            }
            return table;
        }

        private static TableSection BuildTopClientsTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = $"أهم العملاء حسب إيراد العميل المحصّل — وارد + دفع عميل (أعلى {TopLimit})",
                SheetName = "أهم العملاء",
                // قد توجد معاملات عملاء (إيداع مثلًا) بلا إيراد محصّل:
                // نص الفراغ يسمي التعريف لا ينفي وجود المعاملات.
                EmptyText = "لا يوجد عملاء بإيراد محصّل (وارد/دفع عميل) في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("client", "اسم العميل", ReportValueKind.Text, 34),
                    new("count", "عدد المعاملات", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true),
                    new("income", "إيراد العميل المحصّل", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("expense", "مصروفات تشغيلية مرتبطة", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("net", "الصافي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var client in analytics.TopClients)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(client.ClientName),
                    ReportValue.FromNumber(client.TransactionCount),
                    ReportValue.FromMoney(client.TotalIncome),
                    ReportValue.FromMoney(client.TotalExpense),
                    ReportValue.FromMoney(client.TotalAmount)));
            }
            if (analytics.TopClients.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"إجمالي المعروضين ({analytics.TopClients.Count} من {analytics.TopClientsTotalCount} عميل)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildTopSuppliersTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = $"أهم الموردين حسب فواتير المكتب (أعلى {TopLimit})",
                SheetName = "أهم الموردين",
                EmptyText = "لا توجد فواتير مكتب في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("supplier", "اسم المورد", ReportValueKind.Text, 34),
                    new("count", "عدد الفواتير", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true),
                    new("total", "إجمالي الفواتير", ReportValueKind.Money, 20, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var supplier in analytics.TopSuppliers)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(supplier.SupplierName),
                    ReportValue.FromNumber(supplier.PaymentCount),
                    ReportValue.FromMoney(supplier.TotalAmount)));
            }
            if (analytics.TopSuppliers.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"إجمالي المعروضين ({analytics.TopSuppliers.Count} من {analytics.TopSuppliersTotalCount} مورد)"),
                    ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildTreasuryDetailTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "تفاصيل حركات الخزينة في الفترة (مصدر بطاقات النظرة العامة)",
                SheetName = "حركات الخزينة",
                EmptyText = "لا توجد حركات خزينة في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("direction", "الاتجاه", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center),
                    new("desc", "الوصف", ReportValueKind.Text, 44)
                }
            };
            foreach (var row in analytics.TreasuryDetail)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(row.Date),
                    ReportValue.FromText(ArabicTypeName(row.Type)),
                    ReportValue.FromText(
                        FinancialSummaryService.IsSupervisionFeeMirrorType(row.Type)
                            ? "مرآة أتعاب — خارج الدخل والمصروفات والخزينة"
                            : row.IsNonOperatingOutflow
                                ? "صادر غير تشغيلي (شخصي/مسحوبات شركاء — خارج المصروفات التشغيلية والصافي)"
                            : IsIncomeType(row.Type) ? "وارد"
                            : IsExpenseType(row.Type) ? "منصرف تشغيلي"
                            : "أخرى — خارج مجموعتي الإيرادات والمصروفات التشغيلية"),
                    ReportValue.FromMoney(row.Amount),
                    ReportValue.FromText(row.Description)));
            }
            if (analytics.TreasuryDetail.Count > 0)
            {
                table.Rows.Add(ReportRow.Note(
                    $"عدد حركات الخزينة: {analytics.SummaryTransactionCount} — " +
                    "المبالغ بلا إشارة والاتجاه في عموده؛ إجماليات الوارد والمنصرف " +
                    "في قسم «نظرة عامة»."));
            }
            return table;
        }

        private static TableSection BuildInvoiceDetailTable(AdvancedReportsAnalytics analytics)
            => BuildInvoiceDetailTable(
                analytics,
                analytics.InvoiceDetail
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office).ToList(),
                "تفاصيل فواتير المشتريات في الفترة (فواتير المكتب — مصدر أهم الموردين)",
                "لا توجد فواتير مكتب في الفترة المختارة.");

        private static TableSection BuildClientDirectInvoiceDetailTable(
            AdvancedReportsAnalytics analytics)
            => BuildInvoiceDetailTable(
                analytics,
                analytics.InvoiceDetail
                    .Where(pi => pi.Payer != PurchaseInvoicePayer.Office).ToList(),
                "فواتير دفعها العميل مباشرة في الفترة (توثيقية — خارج تكلفة المكتب ومديونية المورد)",
                "لا توجد فواتير عميل مباشرة في الفترة المختارة.");

        private static TableSection BuildInvoiceDetailTable(
            AdvancedReportsAnalytics analytics,
            List<AdvancedInvoiceRow> rows,
            string title,
            string emptyText)
        {
            var table = new TableSection
            {
                Title = title,
                SheetName = "فواتير المشتريات",
                EmptyText = emptyText,
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("number", "رقم الفاتورة", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("supplier", "المورد", ReportValueKind.Text, 30),
                    new("paid", "حالة السداد", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 34),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var invoice in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(invoice.Date),
                    ReportValue.FromText(invoice.InvoiceNumber),
                    ReportValue.FromText(invoice.SupplierName),
                    ReportValue.FromText(InvoiceStatusText(invoice)),
                    ReportValue.FromText(invoice.Notes),
                    ReportValue.FromMoney(invoice.TotalAmount)));
            }
            if (rows.Count > 0)
            {
                bool clientDirect = rows[0].Payer != PurchaseInvoicePayer.Office;
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(clientDirect
                        ? $"الإجمالي التوثيقي ({rows.Count} فاتورة عميل مباشرة) — خارج تكلفة المكتب ومديونية المورد"
                        : $"الإجمالي ({rows.Count} فاتورة مكتب) — للعلم، غير مضاف للمصروفات"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        /// <summary>
        /// حالة سداد الفاتورة بلا إيهام بمديونية مكتب: غير المسددة من
        /// فواتير المكتب وحدها دين مكتب، والمستحقة من فواتير العميل
        /// المباشرة على العميل للمورد.
        /// </summary>
        public static string InvoiceStatusText(AdvancedInvoiceRow invoice) =>
            invoice.Payer switch
            {
                PurchaseInvoicePayer.ClientDirectPaid =>
                    "مسددة من العميل مباشرة",
                PurchaseInvoicePayer.ClientDirectPayable =>
                    "مستحقة على العميل للمورد",
                _ => invoice.IsPaid ? "مسددة" : "غير مسددة (على المكتب)"
            };
    }
}
