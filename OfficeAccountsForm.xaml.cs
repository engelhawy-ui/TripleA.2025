using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول OfficeAccountsContent: يحافظ على نقطة الدخول
    /// الحالية (OfficeAccountsForm) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class OfficeAccountsForm : Window
    {
        public OfficeAccountsContent PageContent { get; }

        public OfficeAccountsForm(int? preselectedExpenseId = null)
        {
            InitializeComponent();
            PageContent = new OfficeAccountsContent(preselectedExpenseId);
            Content = PageContent;
        }

        // تمريرات رفيعة لأعضاء انتقلت إلى المحتوى، حتى تبقى
        // مراجع الاختبارات/المستدعين القائمة على الاسم الكلاسيكي
        internal const string DefaultExpenseTypeFilter =
            OfficeAccountsContent.DefaultExpenseTypeFilter;

        internal static bool CanSeePersonalExpenses(UserRole? role) =>
            OfficeAccountsContent.CanSeePersonalExpenses(role);

        internal static string EffectiveExpenseTypeFilter(
            UserRole? role, string? selected) =>
            OfficeAccountsContent.EffectiveExpenseTypeFilter(role, selected);

        internal static bool CanSeeSalaryExpenses(UserRole? role) =>
            OfficeAccountsContent.CanSeeSalaryExpenses(role);

        internal static bool IsAmountTextInputAllowed(
            string? current, string? input,
            int selectionStart, int selectionLength) =>
            OfficeAccountsContent.IsAmountTextInputAllowed(
                current, input, selectionStart, selectionLength);
    }
}
