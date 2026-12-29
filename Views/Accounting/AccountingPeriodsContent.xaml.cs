// AccountingPeriodsContent.xaml.cs
// شاشة إدارة الفترات المحاسبية (نقطة Claude 1): تعرض
// شهور سنة بحالاتها الفعلية من AccountingPeriods (غياب
// صف = مفتوحة) وأحداث الفترة المحددة الإلحاقية، وتتيح
// الإقفال المبدئي والنهائي وإعادة الفتح عبر
// AccountingPeriodService وحدها — لا كتابة مباشرة في
// الجدول من الشاشة، فالتسلسل والمطابقة والسبب والمعتمِد
// الآخر والحارس المركزي كلها تفرض في طبقاتها. الإقفال
// النهائي بإقرار مطابقة صريح ببنوده الأربعة يُكتب نصه في
// سبب حدث الإقفال (لا مجمّع مطابقة تلقائي بعد).
// بصلاحية إقفال فترة محاسبية (مسؤول/مدير) للفتح
// والإقفال، وزر إعادة الفتح بصلاحيتها فوق ذلك.
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;
using PeriodEntity = SimpleAccountingAppNew.Models.AccountingPeriod;

namespace SimpleAccountingAppNew.Views.Accounting
{
    public partial class AccountingPeriodsContent
        : ReportsAdminContentBase
    {
        private int _year = DateTime.Today.Year;
        private IReadOnlyList<PeriodScreenRow> _rows =
            Array.Empty<PeriodScreenRow>();

        /// <summary>صف حدث فترة للعرض فقط.</summary>
        public sealed record EventRow(
            string OccurredText, string TransitionText,
            string RequestedBy, string ApprovedByText,
            string ReasonText);

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            NavigateToRoute(ShellRoutes.Home);

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يفتح الشاشة: صاحب صلاحية إقفال فترة محاسبية.</summary>
        public static bool CanViewPeriods(UserRole? role) =>
            PermissionService.Can(
                role, AppPermission.CloseAccountingPeriod);

        public AccountingPeriodsContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("إدارة الفترات المحاسبية");
            GuardPermissionOnLoad(
                () => CanViewPeriods(CurrentUser.LoggedInUser?.Role),
                () => "إدارة الفترات المحاسبية متاحة للمسؤول والمدير " +
                      "بصلاحية إقفال فترة محاسبية.");
            Loaded += (_, _) =>
            {
                if (CanViewPeriods(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewPeriods(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private PeriodScreenRow? Selected =>
            PeriodsGrid.SelectedItem as PeriodScreenRow;

        private void PreviousYearButton_Click(
            object sender, RoutedEventArgs e)
        {
            _year--;
            Reload();
        }

        private void NextYearButton_Click(
            object sender, RoutedEventArgs e)
        {
            _year++;
            Reload();
        }

        private void RefreshButton_Click(
            object sender, RoutedEventArgs e) => Reload();

        private void Reload()
        {
            try
            {
                YearText.Text = _year.ToString();
                using var context = DbContextManager.CreateContext();
                var service = new AccountingPeriodService(context);
                var recorded = service.List()
                    .Where(p => p.Year == _year).ToList();
                var selectedPeriod = Selected?.Period;
                _rows = PeriodScreenLogic.BuildYearRows(
                    _year, recorded);
                PeriodsGrid.ItemsSource = _rows;
                PeriodsGrid.SelectedItem = _rows.FirstOrDefault(
                    r => r.Period == selectedPeriod)
                    ?? _rows.FirstOrDefault(r =>
                        r.Period == PeriodKey.FromDate(DateTime.Today))
                    ?? _rows.FirstOrDefault();
                LoadApprovers(context);
                int closed = _rows.Count(r =>
                    r.State == AccountingPeriodState.Closed);
                int soft = _rows.Count(r =>
                    r.State == AccountingPeriodState.SoftClosed);
                SummaryText.Text =
                    $"سنة {_year}: مقفلة نهائيًا {closed}، " +
                    $"إقفال مبدئي {soft}، مفتوحة {12 - closed - soft}.";
                RefreshSelectionPanel(context);
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "قراءة الفترات المحاسبية",
                    ex.InnerException ?? ex);
            }
        }

        // معتمِدو إعادة الفتح: مستخدمون نشطون بصلاحيتها غير
        // المستخدم الحالي (لا اعتماد ذاتي تفرضه الخدمة أيضًا).
        private void LoadApprovers(AppDbContext context)
        {
            string? current = CurrentUser.LoggedInUser?.Username;
            var approvers = context.Users.AsNoTracking()
                .Where(u => u.IsActive)
                .Select(u => new { u.Username, u.Role })
                .ToList()
                .Where(u => PermissionService.Can(
                        u.Role, AppPermission.ReopenAccountingPeriod)
                    && !string.Equals(u.Username, current,
                        StringComparison.OrdinalIgnoreCase))
                .Select(u => u.Username)
                .OrderBy(name => name)
                .ToList();
            string? selected = ApproverBox.SelectedItem as string;
            ApproverBox.ItemsSource = approvers;
            ApproverBox.SelectedItem =
                approvers.Contains(selected ?? string.Empty)
                    ? selected : null;
        }

        private void PeriodsGrid_SelectionChanged(
            object sender, RoutedEventArgs e)
        {
            try
            {
                using var context = DbContextManager.CreateContext();
                RefreshSelectionPanel(context);
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "قراءة أحداث الفترة", ex.InnerException ?? ex);
            }
        }

        private void RefreshSelectionPanel(AppDbContext context)
        {
            var row = Selected;
            var role = CurrentUser.LoggedInUser?.Role;
            SelectedText.Text = row == null
                ? "اختر فترة من الجدول."
                : $"الفترة {row.PeriodLabel} — {row.StateLabel}";
            SoftCloseButton.IsEnabled = row?.CanSoftClose == true
                && PermissionService.Can(
                    role, AppPermission.CloseAccountingPeriod);
            CloseButton.IsEnabled = row?.CanClose == true
                && PermissionService.Can(
                    role, AppPermission.CloseAccountingPeriod);
            ReopenButton.IsEnabled = row?.CanReopen == true
                && PermissionService.Can(
                    role, AppPermission.ReopenAccountingPeriod);
            EventsGrid.ItemsSource = row == null
                ? Array.Empty<EventRow>()
                : LoadEvents(context, row.Period);
        }

        private static IReadOnlyList<EventRow> LoadEvents(
            AppDbContext context, PeriodKey period)
        {
            var periodId = context.AccountingPeriods.AsNoTracking()
                .Where(p => p.Year == period.Year
                    && p.Month == period.Month)
                .Select(p => (int?)p.Id)
                .FirstOrDefault();
            if (periodId == null)
                return Array.Empty<EventRow>();
            return context.AccountingPeriodEvents.AsNoTracking()
                .Where(e => e.PeriodId == periodId.Value)
                .OrderByDescending(e => e.OccurredAtUtc)
                .ToList()
                .Select(e => new EventRow(
                    e.OccurredAtUtc.ToLocalTime()
                        .ToString("yyyy-MM-dd HH:mm"),
                    $"{PeriodScreenLogic.StateLabel(e.FromStatus)} ← " +
                    PeriodScreenLogic.StateLabel(e.ToStatus),
                    e.RequestedBy,
                    string.IsNullOrWhiteSpace(e.ApprovedBy)
                        ? "—" : e.ApprovedBy,
                    string.IsNullOrWhiteSpace(e.Reason)
                        ? "—" : e.Reason))
                .ToList();
        }

        private string Actor =>
            CurrentUser.LoggedInUser?.Username ?? string.Empty;

        private void SoftCloseButton_Click(
            object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row == null) return;
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"إقفال الفترة {row.PeriodLabel} مبدئيًا؟ بعدها " +
                    "لا تُقبل داخلها إلا قيود تسوية معتمدة، ولا حذف " +
                    "فيها أبدًا، حتى الإقفال النهائي أو إعادة الفتح.",
                    "إقفال مبدئي", yesText: "نعم، إقفال مبدئي"))
                return;
            RunTransition("الإقفال المبدئي", service =>
                service.SoftClose(row.Period, Actor,
                    string.IsNullOrWhiteSpace(ReasonBox.Text)
                        ? null : ReasonBox.Text.Trim()));
        }

        private void CloseButton_Click(
            object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row == null) return;
            var attestation = new PreCloseAttestation(
                AttestTreasuryBox.IsChecked == true,
                AttestBankBox.IsChecked == true,
                AttestSubledgersBox.IsChecked == true,
                AttestNoDraftsBox.IsChecked == true);
            if (!attestation.CanClose)
            {
                StatusText.Text =
                    "الإقفال النهائي يحتاج إقرار بنود المطابقة " +
                    "الأربعة كلها أولًا — لم يُقفل أي شيء.";
                return;
            }
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"إقفال الفترة {row.PeriodLabel} نهائيًا بإقرار " +
                    "المطابقة الموثّق باسمك؟ بعدها لا ترحيل ولا " +
                    "تعديل ولا حذف داخلها، وإعادة الفتح بسبب " +
                    "ومعتمِد آخر وبترتيب عكسي للفترات اللاحقة.",
                    "إقفال نهائي", yesText: "نعم، إقفال نهائي"))
                return;
            RunTransition("الإقفال النهائي", service =>
                service.Close(row.Period, Actor,
                    reconciliationCanClose: true,
                    reconciliationBlockers: 0,
                    reason: attestation.ReasonText(ReasonBox.Text)));
        }

        private void ReopenButton_Click(
            object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row == null) return;
            string reason = ReasonBox.Text.Trim();
            string? approver = ApproverBox.SelectedItem as string;
            if (reason.Length == 0 || approver == null)
            {
                StatusText.Text =
                    "إعادة الفتح تحتاج سببًا مكتوبًا ومعتمِدًا آخر " +
                    "مختارًا — لم يُفتح أي شيء.";
                return;
            }
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"إعادة فتح الفترة {row.PeriodLabel} باعتماد " +
                    $"{approver}؟ تعود إلى إقفال مبدئي لا مفتوحة " +
                    "كاملة، ويُحفظ السبب والمعتمِد في حدث الفترة.",
                    "إعادة فتح فترة", yesText: "نعم، إعادة الفتح"))
                return;
            RunTransition("إعادة الفتح", service =>
                service.Reopen(row.Period, Actor, approver, reason));
        }

        private void RunTransition(
            string actionLabel,
            Func<AccountingPeriodService, PeriodEntity> transition)
        {
            try
            {
                using var context = DbContextManager.CreateContext();
                var service = new AccountingPeriodService(context);
                var period = transition(service);
                ReasonBox.Clear();
                AttestTreasuryBox.IsChecked = false;
                AttestBankBox.IsChecked = false;
                AttestSubledgersBox.IsChecked = false;
                AttestNoDraftsBox.IsChecked = false;
                Reload();
                StatusText.Text =
                    $"تم {actionLabel} للفترة " +
                    $"{period.Year:0000}-{period.Month:00} — " +
                    $"الحالة الآن: " +
                    $"{PeriodScreenLogic.StateLabel(period.Status)}، " +
                    "وسُجّل الانتقال في أحداث الفترة والتدقيق.";
            }
            catch (Exception ex)
            {
                // رفض الخدمة/الحارس يصل بنصه العربي كما هو
                // (تسلسل/مطابقة/معتمِد/صلاحية) بلا إعادة صياغة
                // تخفي سببه، والحالة المعروضة تُحدَّث من القاعدة.
                Reload();
                StatusText.Text = ArabicError.Format(
                    actionLabel, ex.InnerException ?? ex);
            }
        }
    }
}
