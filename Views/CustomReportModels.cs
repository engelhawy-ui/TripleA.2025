// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من CustomReportWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public class TransactionViewModel
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = "";
        public string FromAccount { get; set; } = "";
        public string ToAccount { get; set; } = "";
        public string Category { get; set; } = "";
        public decimal Amount { get; set; }
        public string Type { get; set; } = "";
        public bool IsExpense { get; set; }
        public decimal Balance { get; set; }
    }

    /// <summary>فلاتر التقرير المخصص كما اختيرت لحظة الضغط.</summary>
    public sealed class CustomReportFilters
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string ReportType { get; set; } = CustomReportExportBuilder.GeneralReportType;
        public string Account { get; set; } = CustomReportExportBuilder.AllAccounts;
        public string Category { get; set; } = CustomReportExportBuilder.AllCategories;
    }

    /// <summary>صف محسوب واحد: حركة واتجاهها ورصيدها الجاري.</summary>
    public sealed class CustomReportRow
    {
        public TreasuryTransaction Transaction { get; init; } = null!;
        public string Direction { get; init; } = "";
        public string Category { get; init; } = "";

        /// <summary>المبلغ كمقدار موجب؛ الاتجاه في Direction.</summary>
        public decimal Amount { get; init; }

        /// <summary>الرصيد الجاري بعد هذه الحركة، بادئًا من الافتتاحي الحقيقي.</summary>
        public decimal RunningBalance { get; init; }
    }

    /// <summary>نتيجة حساب التقرير المخصص من لقطة واحدة.</summary>
    public sealed class CustomReportResult
    {
        public List<CustomReportRow> Rows { get; init; } = new();

        /// <summary>رصيد ما قبل الفترة بنفس الفلاتر والتصنيف — لا يبدأ من صفر.</summary>
        public decimal OpeningBalance { get; init; }
        public decimal TotalIncome { get; init; }
        public decimal TotalExpense { get; init; }
        public decimal TotalTransfers { get; init; }
        public int TransferCount { get; init; }
        /// <summary>صافي الحركة = الختامي − الافتتاحي بنفس
        /// تعريف الرصيد (حساب حقيقي أو حسب النوع).</summary>
        public decimal NetMovement { get; init; }
        public decimal ClosingBalance { get; init; }

        // مصدر الفرق الوحيد عن تعريف التقارير المتقدمة (النظرة
        // العامة) داخل الصفوف المعروضة، بمبلغيه صراحة.
        public decimal IssueCommitmentTotal { get; init; }
        public decimal OtherTotal { get; init; }
    }
}
