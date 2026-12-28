// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SiteProjectDetailsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>صف عرض مصروف مشروع في تبويب المصروفات والأتعاب.</summary>
    public class ProjectExpenseRow
    {
        public SiteProjectExpense Expense { get; set; } = null!;
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string KindDisplay { get; set; } = string.Empty;
        public string PaidByDisplay { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string StageName { get; set; } = string.Empty;
        public bool IncludeInFeeBase { get; set; }
    }

    /// <summary>صف عرض أتعاب مرحلة نهائية في تبويب المصروفات والأتعاب.</summary>
    public class StageFeeRow
    {
        public int StageId { get; set; }
        public string StageName { get; set; } = string.Empty;
        public decimal ProgressPercentage { get; set; }
        public string FixedShareDisplay { get; set; } = "—";
        public decimal Accrued { get; set; }
        public bool IsInContractScope { get; set; }
        public string FixedFeeShareOverrideText { get; set; } = string.Empty;
    }
}
