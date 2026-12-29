// OverrunApprovalsContent.xaml.cs
// شاشة اعتمادات تجاوز الرصيد وحدودها (نقطة Claude 8):
// جدول الاعتمادات المستقل الإلحاقي قراءة فقط (لا تعديل
// ولا حذف من الشاشة ولا من الحارس المركزي)، وضبط الحد
// السالب الصلب للخزينة والعهدة في إعدادات البرنامج
// القائمة (AppSettings.Overrun*) بتحقق
// OverrunApprovalService.ValidateFloors — صفر أو سالب
// فقط وحد العهدة لا يرخى عن العام. بصلاحية اعتماد تجاوز
// الرصيد (مسؤول/مدير) للفتح والحفظ معًا، والإنفاذ على
// الحركات باقٍ في OverrunPolicyService كما هو.
using System.Globalization;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Accounting
{
    public partial class OverrunApprovalsContent
        : ReportsAdminContentBase
    {
        /// <summary>صف اعتماد للعرض فقط بأرقام منسقة.</summary>
        public sealed record ApprovalRow(
            string OccurredText, string MovementLabel,
            string MovementAmountText, string MaxOverrunText,
            string ApproverUsername, string ReasonCategory,
            string ReasonText, string ChecksSummary);

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            NavigateToRoute(ShellRoutes.Home);

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يفتح الشاشة ويضبط الحدود: صاحب صلاحية اعتماد التجاوز.</summary>
        public static bool CanViewApprovals(UserRole? role) =>
            PermissionService.Can(
                role, AppPermission.ApproveBalanceOverrun);

        public OverrunApprovalsContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("اعتمادات تجاوز الرصيد وحدودها");
            GuardPermissionOnLoad(
                () => CanViewApprovals(CurrentUser.LoggedInUser?.Role),
                () => "اعتمادات تجاوز الرصيد وحدودها متاحة للمسؤول " +
                      "والمدير بصلاحية اعتماد تجاوز الرصيد.");
            Loaded += (_, _) =>
            {
                if (CanViewApprovals(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewApprovals(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private void RefreshButton_Click(
            object sender, RoutedEventArgs e) => Reload();

        private void Reload()
        {
            try
            {
                var (floor, custodyFloor) =
                    OverrunPolicyService.ConfiguredFloors();
                TreasuryFloorBox.Text =
                    floor.ToString("0.##", CultureInfo.InvariantCulture);
                CustodyFloorBox.Text =
                    custodyFloor.ToString(
                        "0.##", CultureInfo.InvariantCulture);
                SaveFloorsButton.IsEnabled = CanViewApprovals(
                    CurrentUser.LoggedInUser?.Role);

                using var context = DbContextManager.CreateContext();
                var approvals =
                    OverrunApprovalService.ListRecent(context);
                ApprovalsGrid.ItemsSource = approvals
                    .Select(a => new ApprovalRow(
                        a.OccurredAtUtc.ToLocalTime()
                            .ToString("yyyy-MM-dd HH:mm"),
                        a.MovementLabel,
                        $"{a.MovementAmount:N2} ج.م",
                        $"{a.MaxOverrunAmount:N2} ج.م",
                        a.ApproverUsername,
                        a.ReasonCategory,
                        a.ReasonText,
                        a.ChecksSummary))
                    .ToList();
                SummaryText.Text =
                    $"الحد الحالي: خزينة {floor:N2} ج.م، " +
                    $"عهدة {custodyFloor:N2} ج.م. " +
                    $"اعتمادات مسجلة معروضة: {approvals.Count} " +
                    "(الأحدث أولًا، حتى 200).";
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "قراءة اعتمادات تجاوز الرصيد",
                    ex.InnerException ?? ex);
            }
        }

        private void SaveFloorsButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!CanViewApprovals(CurrentUser.LoggedInUser?.Role))
            {
                StatusText.Text = PermissionService.DeniedMessage(
                    CurrentUser.LoggedInUser?.Role,
                    AppPermission.ApproveBalanceOverrun);
                return;
            }
            if (!TryParseFloor(TreasuryFloorBox.Text, out decimal floor)
                || !TryParseFloor(
                    CustodyFloorBox.Text, out decimal custodyFloor))
            {
                StatusText.Text =
                    "الحدان رقمان بصيغة ‎-10000 أو 0 — راجع " +
                    "الإدخال، لم يُحفظ أي تغيير.";
                return;
            }
            var errors = OverrunApprovalService.ValidateFloors(
                floor, custodyFloor);
            if (errors.Count > 0)
            {
                StatusText.Text = string.Join(" ", errors) +
                    " لم يُحفظ أي تغيير.";
                return;
            }
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"حفظ حدّي التجاوز: خزينة {floor:N2} ج.م " +
                    $"وعهدة {custodyFloor:N2} ج.م؟ يسريان فورًا " +
                    "على كل اعتماد تجاوز تالٍ، وما تحت الحد " +
                    "يُرفض حتى على المسؤول.",
                    "حفظ حدود التجاوز", yesText: "نعم، حفظ الحدود"))
                return;
            try
            {
                var settings = AppSettings.LoadSettings();
                OverrunApprovalService.ApplyFloors(
                    settings, floor, custodyFloor);
                AppSettings.SaveSettings(settings);
                Reload();
                StatusText.Text =
                    $"حُفظ حدّا التجاوز: خزينة {floor:N2} ج.م، " +
                    $"عهدة {custodyFloor:N2} ج.م.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "حفظ حدود تجاوز الرصيد",
                    ex.InnerException ?? ex);
            }
        }

        // أرقام عربية/إنجليزية بعلامة سالب اختيارية وفاصلة
        // آلاف اختيارية؛ لا صيغ عملة ولا نسب.
        private static bool TryParseFloor(
            string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string normalized = text.Trim()
                .Replace(",", string.Empty)
                .Replace("٬", string.Empty)
                .Replace("٫", ".")
                .Replace("−", "-");
            for (int i = 0; i <= 9; i++)
                normalized = normalized.Replace(
                    (char)('٠' + i), (char)('0' + i));
            return decimal.TryParse(normalized,
                NumberStyles.AllowLeadingSign
                    | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value);
        }
    }
}
