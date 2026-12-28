// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierPaymentsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>لقطة مدفوعات موردين لحظة التصدير بعد اختيار النطاق (بيانات صرفة قابلة للاختبار).</summary>
    public sealed class SupplierPaymentsSnapshot
    {
        public string OfficeName { get; set; } = string.Empty;
        public string? LogoPath { get; set; }
        public List<SupplierPayment> Payments { get; set; } = new();

        /// <summary>وصف النطاق المختار صراحة: محددة/مفلتر/الكل.</summary>
        public string ScopeDescription { get; set; } = string.Empty;

        /// <summary>فترة النطاق المختار كما ستظهر في الترويسة واسم الملف.</summary>
        public string PeriodText { get; set; } = string.Empty;

        /// <summary>عدد كل المدفوعات قبل تضييق النطاق.</summary>
        public int TotalPaymentsCount { get; set; }

        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? UserName { get; set; }
    }

    /// <summary>
    /// بناء مستند كشف مدفوعات الموردين لنواة التصدير: ملخص بعدد الصفوف
    /// وإجمالي ظاهر، وجدول المدفوعات بمجموع حي في Excel. منطق نقي بلا
    /// قاعدة بيانات ولا واجهة حتى يُختبر ببيانات اصطناعية.
    /// </summary>
    public static class SupplierPaymentsReportBuilder
    {
        public static ReportDocument Build(SupplierPaymentsSnapshot snapshot)
        {
            var payments = snapshot.Payments;
            decimal total = payments.Sum(p => p.Amount);

            // اسم الجهة في الترويسة/اسم الملف فقط إن كانت كل الصفوف لمورد واحد
            var supplierNames = payments
                .Select(p => p.SupplierOrContractor?.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct()
                .ToList();

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName,
                    LogoPath = snapshot.LogoPath,
                    // عدد الصفوف في اسم الملف أيضًا حتى لا يلتبس كشفان بنفس الفترة
                    ReportType = $"كشف مدفوعات موردين - {payments.Count} صف",
                    Title = "كشف مدفوعات الموردين",
                    EntityName = supplierNames.Count == 1 ? supplierNames[0] : null,
                    PeriodText = snapshot.PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"النطاق: {snapshot.ScopeDescription}",
                        $"عدد الصفوف: {payments.Count} من {snapshot.TotalPaymentsCount}",
                        $"الفترة: {snapshot.PeriodText}"
                    },
                    IssuedAt = snapshot.IssuedAt,
                    UserName = snapshot.UserName
                }
            };

            document.Sections.Add(new SummarySection
            {
                Title = "ملخص الكشف",
                SheetName = "ملخص الكشف",
                Metrics = new List<SummaryMetric>
                {
                    new("النطاق", ReportValue.FromText(snapshot.ScopeDescription)),
                    new("عدد الصفوف",
                        ReportValue.FromNumber(payments.Count)),
                    new("إجمالي مبالغ الصفوف المصدَّرة",
                        ReportValue.FromMoney(total), SummaryEmphasis.Total)
                }
            });

            var table = new TableSection
            {
                Title = "مدفوعات الموردين",
                SheetName = "مدفوعات الموردين",
                EmptyText = "لا توجد مدفوعات في النطاق المختار.",
                Columns = new List<ReportColumn>
                {
                    new("code", "كود الدفعة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("supplier", "المورد/المقاول", ReportValueKind.Text, 28),
                    new("client", "العميل", ReportValueKind.Text, 26),
                    new("invoice", "الفاتورة المرتبطة", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("date", "تاريخ الدفع", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("method", "طريقة الدفع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 30)
                }
            };

            foreach (var payment in payments)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(payment.TransactionNumber),
                    ReportValue.FromText(payment.SupplierOrContractor?.Name ?? "غير محدد"),
                    ReportValue.FromText(
                        SupplierPaymentClientAttribution.ClientDisplayName(payment)),
                    ReportValue.FromText(payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"),
                    ReportValue.FromMoney(payment.Amount),
                    ReportValue.FromDate(payment.PaymentDate),
                    ReportValue.FromText(
                        string.IsNullOrWhiteSpace(payment.PaymentMethod)
                            ? "غير محدد"
                            : payment.PaymentMethod),
                    ReportValue.FromText(payment.Notes)));
            }

            if (payments.Count > 0)
            {
                // خلية المبلغ فارغة ليبني Excel صيغة SUM حية على صفوف البيانات؛
                // وباقي الصيغ تعرض المجموع المحسوب من الصفوف نفسها.
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("المجموع"),
                    ReportValue.FromText(
                        $"عدد الصفوف: {payments.Count} من {snapshot.TotalPaymentsCount}"),
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.FromText($"النطاق: {snapshot.ScopeDescription}")));
            }

            document.Sections.Add(table);
            return document;
        }
    }
}
