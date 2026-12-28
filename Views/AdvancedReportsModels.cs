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
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>حركة خزينة واحدة من اللقطة (مصدر بطاقات النظرة العامة).</summary>
    public sealed class AdvancedTreasuryRow
    {
        public DateTime Date { get; set; }
        public TransactionType Type { get; set; }
        public decimal Amount { get; set; }
        public string? Description { get; set; }

        /// <summary>شخصي/مسحوبات شركاء: صادر نقدي لا مصروف تشغيل.</summary>
        public bool IsNonOperatingOutflow { get; set; }
    }

    /// <summary>معاملة واحدة من اللقطة (مصدر التحليلات والرسوم والعملاء).</summary>
    public sealed class AdvancedTransactionRow
    {
        public DateTime Date { get; set; }
        public TransactionType Type { get; set; }
        public decimal Amount { get; set; }
        public int? ClientId { get; set; }
        public string? ClientName { get; set; }
    }

    /// <summary>فاتورة مشتريات واحدة من اللقطة (مصدر الموردين وتفاصيل الفواتير).</summary>
    public sealed class AdvancedInvoiceRow
    {
        public DateTime Date { get; set; }
        public string? InvoiceNumber { get; set; }
        public int SupplierId { get; set; }
        public string? SupplierName { get; set; }
        public bool IsPaid { get; set; }

        /// <summary>دافع الفاتورة: Office افتراضيًا (بيانات/اختبارات
        /// سابقة)، وClientDirect* توثيقي خارج مديونية المكتب.</summary>
        public PurchaseInvoicePayer Payer { get; set; } = PurchaseInvoicePayer.Office;
        public string? Notes { get; set; }
        public decimal TotalAmount { get; set; }
    }

    /// <summary>
    /// لقطة فترة واحدة: التواريخ للعرض (شاملة الطرفين) والصفوف كما
    /// أعيد استعلامها لحظة الضغط. Compute يرشّح بالفترة مجددًا حتى لا
    /// يتسلل صف خارجها إلى أي قسم.
    /// </summary>
    public sealed class AdvancedReportsSnapshot
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public List<AdvancedTreasuryRow> TreasuryRows { get; set; } = new();
        public List<AdvancedTransactionRow> TransactionRows { get; set; } = new();
        public List<AdvancedInvoiceRow> InvoiceRows { get; set; } = new();

        public DateTime FromInclusive => FromDate.Date;
        public DateTime ToInclusiveEnd => ToDate.Date.AddDays(1).AddTicks(-1);
    }

    /// <summary>كل أقسام الشاشة محسوبة من لقطة واحدة.</summary>
    public sealed class AdvancedReportsAnalytics
    {
        // بطاقات النظرة العامة — حركات الخزينة
        public decimal SummaryIncome { get; set; }
        public decimal SummaryExpense { get; set; }
        public decimal SummaryNet => SummaryIncome - SummaryExpense;

        /// <summary>صادر خزينة غير تشغيلي بالفترة (شخصي + مسحوبات شركاء) — خارج SummaryExpense.</summary>
        public decimal SummaryNonOperatingOutflow { get; set; }
        public int SummaryTransactionCount { get; set; }

        // للعلم فقط — لا يُضاف للمصروفات. فواتير المكتب وحدها؛
        // فواتير العميل المباشرة في الإجمالي التوثيقي التالي.
        public decimal PurchaseInvoicesTotal { get; set; }
        public decimal ClientDirectInvoicesTotal { get; set; }
        public int ClientDirectInvoiceCount { get; set; }
        public int InvoiceCount { get; set; }

        /// <summary>مرآة أتعاب إشراف مستحقة في معاملات الفترة —
        /// توثيقية خارج الدخل والمصروفات.</summary>
        public decimal SupervisionFeeMirrorTotal { get; set; }
        public int TransactionCount { get; set; }

        public List<MonthlyAnalysisData> Monthly { get; set; } = new();
        public List<CategoryData> Categories { get; set; } = new();
        public decimal CategoryTotal { get; set; }
        public List<TopClientData> TopClients { get; set; } = new();
        public int TopClientsTotalCount { get; set; }
        public List<TopSupplierData> TopSuppliers { get; set; } = new();
        public int TopSuppliersTotalCount { get; set; }

        public List<AdvancedTreasuryRow> TreasuryDetail { get; set; } = new();
        public List<AdvancedInvoiceRow> InvoiceDetail { get; set; } = new();
    }

    // Data classes for binding
    public class MonthlyData
    {
        public string Month { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class CategoryData
    {
        public string Category { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public double Percentage { get; set; }
    }

    public class TopClientData
    {
        public string ClientName { get; set; } = string.Empty;
        public int TransactionCount { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal TotalAmount { get; set; } // income - expense
    }

    public class TopSupplierData
    {
        public string SupplierName { get; set; } = string.Empty;
        public int PaymentCount { get; set; }
        public decimal TotalAmount { get; set; }
    }

    public class MonthlyAnalysisData
    {
        public string Month { get; set; } = string.Empty;
        public int Year { get; set; }
        public int MonthNumber { get; set; }
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
        public double ProfitPercentage { get; set; }
        public int TransactionCount { get; set; }
    }
}
