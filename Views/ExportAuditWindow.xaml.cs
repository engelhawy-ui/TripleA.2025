// ExportAuditWindow.xaml.cs
// شاشة سجل تدقيق التصدير والطباعة والإيصالات: عرض الأحدث أولًا مع
// بحث وفلترة أساسية، وتصدير المعروض عبر نواة التصدير نفسها، وتحقق
// من سلسلة بصمات السجل. الشاشة نفسها سطح جديد حساس (يكشف من صدّر
// ماذا) فهي للمسؤول والمدير فقط؛ هذا لا يغيّر صلاحية التصدير/
// الطباعة القائمة لأي دور — قرار تقييد Viewer نفسه ما زال بيد
// المستخدم ولم يُتخذ هنا صامتًا.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    public partial class ExportAuditWindowContent : ReportsAdminContentBase
    {
        private readonly ExportAuditLog _log = ExportAuditLog.Default;
        private IReadOnlyList<ExportAuditEntry> _shown = Array.Empty<ExportAuditEntry>();
        private bool _exporting;

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يحق له فتح شاشة السجل: المسؤول والمدير فقط
        /// (عبر خدمة الصلاحيات المركزية).</summary>
        public static bool CanViewAuditLog(UserRole? role)
            => PermissionService.Can(role, AppPermission.ViewExportAudit);

        public ExportAuditWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("سجل تدقيق التصدير");
            GuardPermissionOnLoad(
                () => CanViewAuditLog(CurrentUser.LoggedInUser?.Role),
                () => "سجل تدقيق التصدير والطباعة متاح للمسؤول والمدير فقط.");

            ActionCombo.Items.Add(new ComboBoxItem { Content = "كل العمليات", Tag = null });
            foreach (var action in Enum.GetValues<ExportAuditAction>())
                ActionCombo.Items.Add(new ComboBoxItem
                {
                    Content = ExportAuditLabels.Action(action),
                    Tag = action
                });
            ActionCombo.SelectedIndex = 0;

            OutcomeCombo.Items.Add(new ComboBoxItem { Content = "كل النتائج", Tag = null });
            foreach (var outcome in Enum.GetValues<ExportAuditOutcome>())
                OutcomeCombo.Items.Add(new ComboBoxItem
                {
                    Content = ExportAuditLabels.Outcome(outcome),
                    Tag = outcome
                });
            OutcomeCombo.SelectedIndex = 0;

            Loaded += (_, _) =>
            {
                if (CanViewAuditLog(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewAuditLog(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private ExportAuditAction? SelectedAction =>
            (ActionCombo.SelectedItem as ComboBoxItem)?.Tag as ExportAuditAction?;

        private ExportAuditOutcome? SelectedOutcome =>
            (OutcomeCombo.SelectedItem as ComboBoxItem)?.Tag as ExportAuditOutcome?;

        private void Reload()
        {
            try
            {
                _shown = _log.Query(
                    search: SearchBox.Text,
                    action: SelectedAction,
                    outcome: SelectedOutcome,
                    limit: 1000);
                AuditGrid.ItemsSource = _shown;
                var corrupt = 0;
                var total = _log.ReadAll(out corrupt).Count;
                StatusText.Text =
                    $"المعروض {_shown.Count} من إجمالي {total} عملية مسجلة على هذا الجهاز. " +
                    $"ملف السجل: {_log.FilePath}" +
                    (corrupt > 0 ? $" — تحذير: {corrupt} سطر تالف في الملف." : string.Empty) +
                    " السجل محلي لهذا الجهاز ولا يسافر مع قاعدة البيانات المتزامنة.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format("قراءة سجل التدقيق", ex.InnerException ?? ex);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) => Reload();

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exporting) return;
            _exporting = true;
            if (sender is Button exportButton) exportButton.IsEnabled = false;
            try
            {
                var filters = new List<string>();
                if (!string.IsNullOrWhiteSpace(SearchBox.Text))
                    filters.Add($"بحث: {SearchBox.Text.Trim()}");
                if (SelectedAction.HasValue)
                    filters.Add($"العملية: {ExportAuditLabels.Action(SelectedAction.Value)}");
                if (SelectedOutcome.HasValue)
                    filters.Add($"النتيجة: {ExportAuditLabels.Outcome(SelectedOutcome.Value)}");
                if (filters.Count == 0)
                    filters.Add("بدون فلاتر (أحدث 1000 عملية)");

                var document = ExportAuditReportBuilder.Build(
                    _shown,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    CurrentUser.LoggedInUser?.Username ?? App.CurrentUsername,
                    filters);
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: HostWindow);
                // تصدير السجل نفسه سُجّل؛ حدّث العرض ليظهر سطره.
                Reload();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير سجل التدقيق", ex.InnerException ?? ex, "خطأ في التصدير");
            }
            finally
            {
                _exporting = false;
                if (sender is Button exportButtonDone) exportButtonDone.IsEnabled = true;
            }
        }

        private void VerifyButton_Click(object sender, RoutedEventArgs e)
        {
            var (ok, checkedCount, problem) = _log.VerifyChain();
            MessageBox.Show(
                ok
                    ? $"سلسلة بصمات السجل سليمة: {checkedCount} سطرًا متصلًا بلا تعديل أو حذف مكشوف."
                    : $"مشكلة في سلامة السجل بعد فحص {checkedCount} سطرًا:\n{problem}",
                "التحقق من سلامة السجل",
                MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
    }
}
