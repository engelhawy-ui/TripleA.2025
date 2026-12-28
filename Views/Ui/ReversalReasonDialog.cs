using System.Windows;

namespace SimpleAccountingAppNew.Views.Ui
{
    /// <summary>
    /// سبب عكس حركة مالية (نقطة Claude 2): الحذف النهائي
    /// انتهى، فزر «حذف» في الشاشات المالية يطلب سببًا
    /// إلزاميًا ثم يعكس بصف مقابل مرتبط بتاريخ اليوم.
    /// إلغاء الحوار أو سبب فارغ = لا عكس ولا حذف.
    /// </summary>
    internal static class ReversalReasonDialog
    {
        public static string? Ask(Window? owner, string description)
        {
            var dialog = new OfficeInputDialog(
                "عكس حركة مالية",
                new[]
                {
                    ("Reason",
                     $"سبب عكس {description} (إلزامي، يظهر في سجل التدقيق):",
                     (string?)null, (string[]?)null, false, true)
                })
            {
                Owner = owner
            };
            if (dialog.ShowDialog() != true) return null;
            string reason = dialog.Text("Reason");
            if (string.IsNullOrWhiteSpace(reason))
            {
                AppDialogs.Show(
                    "سبب العكس إلزامي؛ لم يُعكس شيء ولم يُحذف شيء.",
                    "عكس حركة مالية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            return reason;
        }

        public static string Actor() =>
            CurrentUser.LoggedInUser?.Username
            ?? throw new InvalidOperationException(
                "لا توجد جلسة مستخدم؛ العكس يتطلب منفّذًا مسجلًا.");
    }
}
