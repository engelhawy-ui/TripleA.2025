// ShadowLedgerContent.xaml.cs
// شاشة الدفتر الظلّي والإقفال (قراءة فقط): تقرأ حركات
// الخزينة AsNoTracking وتبني لقطة ذاكرية بالمطابقة
// والميزان والدفتر والقوائم الجزئية ومعاينة قيد إقفال
// مسودة. لا زر حفظ/ترحيل/قفل في الشاشة أصلًا، فلا رقم
// يتغير منها. بصلاحيتي التقارير والسجلات المالية معًا
// كالتدفق النقدي، ومخفية عن الشريط الجانبي (بحث/رابط
// عميق) حتى لا تتغير الصورة المعتمدة بقرار ضمني.
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingBridge;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Accounting
{
    public partial class ShadowLedgerContent : ReportsAdminContentBase
    {
        private List<TreasuryTransaction> _movements = new();
        private ShadowLedgerScreenModel? _model;

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            NavigateToRoute(ShellRoutes.Home);

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يحق له فتح الدفتر الظلّي: تقارير + سجلات مالية معًا.</summary>
        public static bool CanViewShadowLedger(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ViewReports)
            && PermissionService.Can(
                role, AppPermission.ViewFinancialRecords);

        public ShadowLedgerContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("الدفتر الظلّي والإقفال");
            GuardPermissionOnLoad(
                () => CanViewShadowLedger(CurrentUser.LoggedInUser?.Role),
                () => "الدفتر الظلّي متاح لمن له صلاحيتا التقارير والسجلات المالية معًا.");
            AsOfPicker.SelectedDate = DateTime.Today;
            Loaded += (_, _) =>
            {
                if (CanViewShadowLedger(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewShadowLedger(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) =>
            Reload();

        private void Reload()
        {
            try
            {
                DateTime asOf = AsOfPicker.SelectedDate ?? DateTime.Today;
                using var context = DbContextManager.CreateContext();
                _movements = context.TreasuryTransactions
                    .AsNoTracking()
                    .Where(m => m.Date <= asOf.Date.AddDays(1).AddTicks(-1))
                    .OrderBy(m => m.Date)
                    .ThenBy(m => m.Id)
                    .ToList();
                _model = ShadowLedgerScreenLogic.Build(_movements, asOf);
                Render(_model);
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "بناء لقطة الدفتر الظلّي", ex.InnerException ?? ex);
            }
        }

        private void Render(ShadowLedgerScreenModel model)
        {
            var r = model.Reconciliation;
            SummaryText.Text =
                $"حتى {model.AsOf:yyyy-MM-dd}: {model.DraftEntryCount} قيدًا ظلّيًا، " +
                $"غير مربوط {model.UnmappedArabic.Count}، " +
                (r.IsExactMatch
                    ? "مطابقة تامة مع الرصيد الرسمي ✓"
                    : r.IsFullyExplained
                        ? "فرق مفسَّر بالكامل بغير المربوط"
                        : "⚠ فرق غير مفسَّر")
                + (model.GuardReport.HasBlockers
                    ? $" — ⛔ حراس: {model.GuardReport.BlockerCount} مانعًا"
                    : " — حراس بلا موانع");
            ReconciliationText.Text = string.Join(
                Environment.NewLine,
                new[]
                {
                    $"الرصيد الرسمي القائم: {ShadowLedgerScreenLogic.Money(r.OfficialBalance)}",
                    $"رصيد حسابات الخزينة في الدفتر الظلّي: {ShadowLedgerScreenLogic.Money(r.ShadowLedgerBalance)}",
                    $"الفرق (رسمي − ظلّي): {ShadowLedgerScreenLogic.Money(r.Difference)}",
                    $"أثر الحركات غير المربوطة: {ShadowLedgerScreenLogic.Money(r.UnmappedOfficialDelta)}",
                    $"فروق الحسابات — كاش {ShadowLedgerScreenLogic.Money(r.CashDifference)}، " +
                    $"بنك {ShadowLedgerScreenLogic.Money(r.BankDifference)}، " +
                    $"محفظة {ShadowLedgerScreenLogic.Money(r.WalletDifference)}، " +
                    $"عهد {ShadowLedgerScreenLogic.Money(r.CustodyDifference)}",
                    r.IsExactMatch
                        ? "✓ الدفتر الظلّي يعيد إنتاج الرصيد الرسمي حرفيًا."
                        : r.IsFullyExplained
                            ? "الفرق يساوي حرفيًا أثر غير المربوط — مفسَّر بالكامل، لا تسوية صامتة."
                            : "⚠ فرق غير مفسَّر — عيب يُراجع قبل أي اعتماد.",
                    r.TrialBalanceIsBalanced
                        ? "✓ ميزان المراجعة الظلّي متوازن."
                        : "⚠ ميزان المراجعة الظلّي غير متوازن.",
                }.Concat(r.PostingErrorsArabic.Select(
                    e => "قيد لم يُرحَّل ذاكريًا: " + e)));
            TrialTotalsText.Text = model.TrialBalanceTotalsText;
            TrialGrid.ItemsSource = model.TrialBalanceRows;
            IncomeTotalsText.Text = model.IncomeTotalsText;
            StatementsGrid.ItemsSource = model.IncomeRows
                .Concat(model.BalanceSheetRows).ToList();
            BalanceSheetTotalsText.Text = model.BalanceSheetTotalsText;
            ClosingGrid.ItemsSource = model.ClosingPreviewRows;
            ClosingBlockersText.Text =
                "معاينة مسودة فقط — لا حفظ ولا ترحيل ولا قفل فترة:" +
                Environment.NewLine +
                string.Join(Environment.NewLine,
                    model.ClosingBlockersArabic.Select(b => "• " + b));
            UnmappedText.Text = string.Join(
                Environment.NewLine,
                new[] { "حركات غير مربوطة (بلا مقابل مقرَّر):" }
                    .Concat(model.UnmappedArabic.Count > 0
                        ? model.UnmappedArabic.Select(u => "• " + u)
                        : new[] { "• لا شيء" })
                    .Concat(new[] { "", "حركات متخطاة بقصد معلن:" })
                    .Concat(model.SkippedArabic.Count > 0
                        ? model.SkippedArabic.Select(u => "• " + u)
                        : new[] { "• لا شيء" })
                    .Concat(new[] { "", "افتراضات المقابلات المستعملة:" })
                    .Concat(model.AssumptionsArabic.Count > 0
                        ? model.AssumptionsArabic.Select(u => "• " + u)
                        : new[] { "• لا شيء" }));

            GuardsText.Text = string.Join(
                Environment.NewLine,
                new[]
                {
                    $"حراس التحقق: موانع {model.GuardReport.BlockerCount}، " +
                    $"تنبيهات {model.GuardReport.WarningCount} — قراءة فقط، " +
                    "لا منع حفظ ولا فتح بوابات من الشاشة:",
                }
                .Concat(model.GuardReport.Findings.Select(f =>
                    (f.Severity == ShadowGuardSeverity.Blocker
                        ? "⛔ "
                        : f.Severity == ShadowGuardSeverity.Warning
                            ? "⚠ "
                            : "ℹ ")
                    + f.MessageArabic))
                .Concat(new[]
                {
                    "",
                    "عهد لدى الأفراد (من الرصيد الرسمي كما هي):",
                })
                .Concat(model.CustodyByPersonRows.Count > 0
                    ? model.CustodyByPersonRows.Select(c =>
                        $"• {c.Name}: {c.BalanceText}"
                        + (c.Note.Length > 0 ? " " + c.Note : ""))
                    : new[] { "• لا عهد" }));

            string? selected = (AccountCombo.SelectedItem as ComboBoxItem)
                ?.Tag as string;
            AccountCombo.ItemsSource = model.AccountBalanceRows
                .Select(row => new ComboBoxItem
                {
                    Content = $"{row.Code} — {row.Name} ({row.BalanceText})",
                    Tag = row.Code
                })
                .ToList();
            AccountCombo.SelectedItem = AccountCombo.Items
                .Cast<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == selected)
                ?? AccountCombo.Items.Cast<ComboBoxItem>().FirstOrDefault();
            RenderLedger();
            StatusText.Text = string.Join(" ", model.WarningsArabic);
        }

        private void AccountCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e) => RenderLedger();

        private void RenderLedger()
        {
            if (_model is null)
                return;
            string? code = (AccountCombo.SelectedItem as ComboBoxItem)
                ?.Tag as string;
            LedgerGrid.ItemsSource = code is null
                ? Array.Empty<ShadowLedgerLineRow>()
                : ShadowLedgerScreenLogic.LedgerLines(
                    _movements, code, _model.AsOf);
        }
    }
}
