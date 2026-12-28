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
    partial class SiteProjectDetailsContent
    {
        private async void OpenSnagButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int noteId)
            {
                var window = new SnagWindow(_projectId, noteId)
                    { Owner = HostWindow };
                if (window.ShowDialog() == true)
                    await LoadProjectAsync();
            }
        }

        private async void SnagClientReportButton_Click(
            object sender, RoutedEventArgs e) =>
            await GenerateSnagReportAsync(forClient: true);

        private async void SnagInternalReportButton_Click(
            object sender, RoutedEventArgs e) =>
            await GenerateSnagReportAsync(forClient: false);

        private async Task GenerateSnagReportAsync(bool forClient)
        {
            try
            {
                using var snagContext = new AppDbContext();
                var service = new SnagService(snagContext);
                SnagReport report;
                try
                {
                    report = await service.GenerateReportAsync(
                        _projectId, forClient, roundType: null,
                        includePhotos: true, blockerOverrideReason: null,
                        SnagActor.FromSession());
                }
                catch (SnagBlockerOverrideRequiredException ex)
                {
                    // مانع مفتوح: تحذير بتجاوز موثق لا منع صلب
                    string? reason = SnagPrompt.Ask(HostWindow,
                        "تحذير بنود مانعة مفتوحة",
                        SnagLogic.BlockerWarning(ex.BlockersOpen) + "\n\nسبب التجاوز الموثق (يُحفظ في التقرير والتدقيق):",
                        required: true);
                    if (reason == null)
                        return;
                    report = await service.GenerateReportAsync(
                        _projectId, forClient, roundType: null,
                        includePhotos: true, blockerOverrideReason: reason,
                        SnagActor.FromSession());
                }
                AppDialogs.Show(HostWindow!,
                    $"وُلّد تقرير التسليم وحُفظ داخل قاعدة البيانات " +
                    $"(يسافر مع المزامنة): {report.ItemCount} بند، " +
                    $"مفتوح {report.OpenCount}، مانع مفتوح " +
                    $"{report.BlockerOpenCount}.\n" +
                    "من «التقارير المحفوظة والتوقيع» صدّر نسخته للطباعة " +
                    "واحفظ مسح توقيع العميل عليه.",
                    "قائمة التسليم", MessageBoxButton.OK,
                    MessageBoxImage.Information);
                await LoadSnagsAsync();
                await LoadChangeOrdersAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "توليد تقرير قائمة التسليم",
                    ex.InnerException ?? ex);
            }
        }

        private void SnagReportsButton_Click(object sender, RoutedEventArgs e)
        {
            new SnagReportsWindow(_projectId) { Owner = HostWindow }
                .ShowDialog();
        }

        // ---------- أوامر التغيير (بند 7) ----------

        private System.Collections.Generic.List<ChangeOrderListItem>
            _changeOrderItems = new();

        private async Task LoadChangeOrdersAsync()
        {
            try
            {
                if (ChangeOrderStateFilterComboBox.Items.Count == 0)
                {
                    ChangeOrderStateFilterComboBox.ItemsSource =
                        new[] { "كل الحالات" }
                            .Concat(ChangeOrderStates.All).ToList();
                    ChangeOrderStateFilterComboBox.SelectedIndex = 0;
                }
                using var coContext = new AppDbContext();
                var service = new ChangeOrderService(coContext);
                _changeOrderItems = await service.ListAsync(_projectId);
                var summary = ChangeOrderLogic.Summarize(
                    _changeOrderItems.Select(i => (
                        i.Derived.State, i.Totals.Net,
                        i.Order.DurationEffectDays,
                        i.Derived.HasConflictingApprovals)).ToList());
                int totalDurationDays = _changeOrderItems
                    .Sum(i => i.Order.DurationEffectDays ?? 0);
                ChangeOrderSummaryText.Text = summary.Total == 0
                    ? "لا أوامر تغيير بعد. أي عمل إضافي أو معدّل يُوثّق هنا بسعر ومدة وأتعاب ويُعتمد من العميل كتابةً قبل التنفيذ."
                    : $"إجمالي الأوامر {summary.Total} | " +
                      $"معلّق بانتظار الاعتماد {summary.Pending} " +
                      $"(صافي {summary.PendingNet:N2} ج.م) | " +
                      $"صافي المعتمد {summary.ApprovedNet:N2} ج.م | " +
                      $"أثر المدة الكلي {totalDurationDays} يوم | " +
                      $"أثر مدة المعتمد {summary.ApprovedDurationDays} يوم" +
                      (summary.ConflictCount > 0
                          ? $"\n⚠ {summary.ConflictCount} أمر باعتمادين متزامنين يحتاج حسمًا"
                          : string.Empty);
                ApplyChangeOrderFilter();
            }
            catch (Exception ex)
            {
                ChangeOrderSummaryText.Text =
                    "تعذر تحميل أوامر التغيير: " +
                    ArabicError.Format("تحميل أوامر التغيير",
                        ex.InnerException ?? ex);
            }
        }

        private void ApplyChangeOrderFilter()
        {
            string? filter =
                ChangeOrderStateFilterComboBox.SelectedItem as string;
            string search =
                ChangeOrderSearchTextBox?.Text?.Trim() ?? string.Empty;
            ChangeOrderItemsControl.ItemsSource = _changeOrderItems
                .Where(i => string.IsNullOrWhiteSpace(filter)
                            || filter == "كل الحالات"
                            || i.Derived.State == filter)
                .Where(i => search.Length == 0
                            || i.SummaryLine.Contains(search)
                            || i.Order.Title.Contains(search))
                .ToList();
        }

        private void ChangeOrderStateFilter_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            ApplyChangeOrderFilter();

        private void ChangeOrderSearch_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyChangeOrderFilter();

        private async void AddChangeOrderButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new ChangeOrderWindow(_projectId)
                { Owner = HostWindow };
            window.ShowDialog();
            await LoadProjectAsync();
        }

        private async void OpenChangeOrderButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int orderId)
            {
                var window = new ChangeOrderWindow(
                    _projectId, orderId) { Owner = HostWindow };
                window.ShowDialog();
                await LoadProjectAsync();
            }
        }

        // ---------- مستخلصات مقاولين BOQ (بند 8) ----------

        private System.Collections.Generic.List<BoqAgreementListItem>
            _boqAgreementItems = new();

        private async Task LoadBoqAgreementsAsync()
        {
            try
            {
                using var boqContext = new AppDbContext();
                var service = new ContractorBoqService(boqContext);
                _boqAgreementItems =
                    (await service.ListAgreementsAsync(_projectId))
                    .ToList();
                BoqSummaryText.Text = _boqAgreementItems.Count == 0
                    ? "لا اتفاقات مقاول بجدول كميات بعد. الاتفاق بشروط احتجاز ودفعة صريحة وبنود مسعّرة، والمستخلص قياس تراكمي باعتماد وفاتورة مستقلة بالإجمالي واحتجاز منفصل."
                    : $"اتفاقات {_boqAgreementItems.Count} | " +
                      $"مستحق الآن {_boqAgreementItems.Sum(i => i.Summary.PayableNowBeforePayments):N2} ج.م | " +
                      $"مسدد مربوط {_boqAgreementItems.Sum(i => i.Summary.CertificatePaymentsAllocatedAmount):N2} | " +
                      $"متبقٍّ الآن {_boqAgreementItems.Sum(i => i.Summary.RemainingPayableNowAmount):N2} | " +
                      $"محتجَز باقٍ {_boqAgreementItems.Sum(i => i.Summary.RetentionHeldAmount):N2} ج.م";
                ApplyBoqFilter();
            }
            catch (Exception ex)
            {
                BoqSummaryText.Text =
                    "تعذر تحميل مستخلصات المقاولين: " +
                    ArabicError.Format("تحميل مستخلصات المقاولين",
                        ex.InnerException ?? ex);
            }
        }

        private void ApplyBoqFilter()
        {
            string search =
                BoqSearchTextBox?.Text?.Trim() ?? string.Empty;
            BoqAgreementItemsControl.ItemsSource = _boqAgreementItems
                .Where(i => search.Length == 0
                            || i.SummaryLine.Contains(search)
                            || i.Agreement.Title.Contains(search)
                            || i.ContractorName.Contains(search))
                .ToList();
        }

        private void BoqSearch_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyBoqFilter();

        private async void AddBoqAgreementButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new ContractorBoqWindow(_projectId)
                { Owner = HostWindow };
            window.ShowDialog();
            await LoadProjectAsync();
        }

        private async void OpenBoqAgreementButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int agreementId)
            {
                var window = new ContractorBoqWindow(
                    _projectId, agreementId) { Owner = HostWindow };
                window.ShowDialog();
                await LoadProjectAsync();
            }
        }

        private async void EditNoteButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int noteId)
            {
                var editNoteWindow = new AddNoteWindow(_projectId, noteId);
                if (editNoteWindow.ShowDialog() == true)
                {
                    await LoadProjectAsync();
                }
            }
        }

        /// <summary>علامة إظهار الصورة في تقرير العميل — اختيار صريح يحل محل التلقائي.</summary>
        private async void PhotoShowInReportCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox checkBox || checkBox.Tag is not int attachmentId)
                return;
            try
            {
                var attachment = await _context.SiteAttachments
                    .FirstOrDefaultAsync(a => a.Id == attachmentId);
                if (attachment == null) return;
                attachment.ShowInClientReport = checkBox.IsChecked;
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ اختيار الصورة", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Edit, HostWindow))
                return;
            var editWindow = new CreateSiteProjectWindow(_project);
            if (editWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Edit, HostWindow))
                return;
            bool unarchive = _project.IsArchived;
            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(unarchive ? "إلغاء أرشفة هذا المشروع وإعادته لقائمة المواقع؟" : "هل أنت متأكد من أرشفة هذا المشروع؟ سيختفي من قائمة المواقع (يمكن إظهاره بخيار «إظهار المؤرشفة»).", "تأكيد");
            if (result)
            {
                try
                {
                    if (unarchive)
                    {
                        var project = await _context.SiteProjects.FindAsync(_projectId);
                        if (project != null)
                        {
                            project.IsArchived = false;
                            project.ArchivedAt = null;
                            project.UpdatedAt = DateTime.UtcNow;
                            await _context.SaveChangesAsync();
                        }
                    }
                    else
                    {
                        await _projectService.ArchiveProjectAsync(_projectId);
                    }
                    AppDialogs.Show(unarchive ? "تم إلغاء الأرشفة بنجاح" : "تم أرشفة المشروع بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadProjectAsync();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "أرشفة المشروع أو إلغاء أرشفته", ex.InnerException ?? ex);
                }
            }
        }

        private void ProjectPartnersButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PartnersContent.RequireManager(HostWindow))
                return;
            // الشركاء مفلترين بالمشروع الحالي (تبويب العضوية)
            RequestRoute(W4RouteRequestedEventArgs.ForProject(
                    W4RouteKeys.Partners, _projectId));
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            // تقارير المواقع مع تحديد المشروع الحالي بالمعرّف
            RequestRoute(W4RouteRequestedEventArgs.ForProject(
                    W4RouteKeys.SiteReports, _projectId));
        }

        private void OpenAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            string? filePath = null;

            // محاولة الحصول على مسار الملف من أي عنصر
            if (sender is Button button && button.Tag is string buttonPath)
            {
                filePath = buttonPath;
            }
            else if (sender is Border border && border.Tag is string borderPath)
            {
                filePath = borderPath;
            }
            else if (sender is Image image && image.Tag is string imagePath)
            {
                filePath = imagePath;
            }

            if (string.IsNullOrEmpty(filePath))
                return;

            try
            {
                if (!System.IO.File.Exists(filePath))
                {
                    AppDialogs.Show("الملف غير موجود على القرص — قد يكون نُقل أو حُذف. أعد إرفاقه أو تحقق من مكانه.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // مرفق قديم خارج القائمة البيضاء (تنفيذي/سكربت/
                // ماكرو/رابط/أرشيف/HTML/SVG): لا يُفتح ولا
                // يُشغَّل بـUseShellExecute أبدًا — تنزيل فقط
                // (نسخ لملف يختاره المستخدم) بعد تحذير صريح.
                // الفحص على مسار القرص نفسه الذي كان سيُنفَّذ،
                // لا على اسم العرض في القاعدة.
                if (!SiteAttachmentService.IsSafeToOpen(filePath))
                {
                    string displayName = System.IO.Path.GetFileName(filePath);
                    if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{displayName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "لذلك لن يفتحه البرنامج أو يشغّله حمايةً للجهاز.\n\n" + "هل تريد تنزيله فقط إلى ملف تختاره؟ لا تشغّله إلا إن كنت " + "متأكدًا تمامًا من مصدره.", "تحذير: مرفق غير آمن للفتح"))
                        return;

                    var saveDialog = new Microsoft.Win32.SaveFileDialog
                    {
                        // اسم مقترح بلا بادئة Guid التخزين إن وُجدت
                        FileName = displayName.Length > 37 &&
                                   displayName[36] == '_' &&
                                   Guid.TryParse(displayName[..36], out _)
                            ? displayName[37..]
                            : displayName,
                        Title = "تنزيل المرفق"
                    };
                    if (saveDialog.ShowDialog() != true)
                        return;
                    System.IO.File.Copy(filePath, saveDialog.FileName, overwrite: true);
                    AppDialogs.Show("نُزّل المرفق بنجاح. لم يشغّله البرنامج.",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح الملف", ex.InnerException ?? ex);
            }
        }
    }
}
