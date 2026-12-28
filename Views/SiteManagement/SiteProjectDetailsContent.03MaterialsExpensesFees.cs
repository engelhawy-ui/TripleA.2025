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
        private async void DeleteAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس قبل التأكيد وأي أثر: حذف المرفقات للمدير فقط
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Delete, HostWindow)) return;
            var button = sender as Button;
            if (button != null && button.Tag is int attachmentId)
            {
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من حذف هذا المرفق؟", "تأكيد الحذف", yesText: "نعم، احذف");
                if (result)
                {
                    try
                    {
                        // عبر الخدمة حتى يُحذف الملف المصغّر أيضًا لا الملف الأصلي فقط.
                        // المعاينة لا تقفل الملف (محوّل OnLoad)، والخدمة تفحص
                        // القفل قبل أي حذف وتعيد ما بقي على القرص بصدق.
                        var deletion = await _attachmentService.DeleteAttachmentAsync(attachmentId);
                        // تحديث القائمة فورًا قبل أي رسالة: البطاقة تختفي
                        // إن حُذف السجل، وتبقى إن رُفض الحذف لقفل الملف.
                        await LoadProjectAsync();
                        if (deletion.FullyDeleted)
                        {
                            AppDialogs.Show("تم حذف المرفق بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else
                        {
                            AppDialogs.Show(
                                "حُذف سجل المرفق، لكن بقي على القرص:\n" +
                                string.Join("\n", deletion.RemainingFiles.Select(
                                    r => $"{r.Path}\n({r.Reason})")),
                                "حذف جزئي", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        // القائمة تعكس الواقع فورًا حتى عند الرفض/الفشل
                        // (كان الفشل يترك بطاقة لسجل محذوف أو العكس).
                        await LoadProjectAsync();
                        ArabicError.Show(HostWindow, "حذف المرفق", ex.InnerException ?? ex);
                    }
                }
            }
        }

        // ===================== تبويب مصروفات المشروع والأتعاب [W3] =====================

        private async Task LoadExpensesAndFeesAsync()
        {
            try
            {
                // قيم جديدة دائمًا: نوافذ الإدخال تحفظ عبر سياقات أخرى
                _tabContext.ChangeTracker.Clear();

                var expenses = await _expenseService.GetProjectExpensesAsync(_projectId);
                ExpensesDataGrid.ItemsSource = expenses.Select(e => new ProjectExpenseRow
                {
                    Expense = e,
                    Date = e.Date,
                    Description = e.Description,
                    Category = e.Category,
                    KindDisplay = e.ExpenseKind == SiteExpenseKind.PassThrough ? "مبالغ نيابةً عن العميل" : "تكلفة مشروع",
                    PaidByDisplay = e.PaidBy == SiteExpensePaidBy.ClientDirect ? "العميل بنفسه" : "المكتب",
                    Amount = e.Amount,
                    StageName = e.Stage?.StageName ?? "—",
                    IncludeInFeeBase = e.IncludeInFeeBase
                }).ToList();

                ExpensesSummaryText.Text = $"إجمالي مصروفات المشروع: {expenses.Sum(e => e.Amount):N2}  |  عدد المصروفات: {expenses.Count}";

                SupervisionFeeSummary? summary = null;
                System.Collections.Generic.Dictionary<int, decimal> fixedShares = new();
                if (_project.SupervisionContractId.HasValue)
                {
                    try
                    {
                        summary = await _feeService.GetContractFeeSummaryAsync(_project.SupervisionContractId.Value);
                        string kindDisplay = summary.Kind switch
                        {
                            SupervisionContractKind.Percentage => "نسبة مئوية",
                            SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                            SupervisionContractKind.Service => "خدمة",
                            _ => "غير محدد"
                        };
                        FeesSummaryText.Text =
                            $"عقد الإشراف: {kindDisplay}  |  المتفق عليه: {(summary.AgreedFees.HasValue ? summary.AgreedFees.Value.ToString("N2") : "—")}" +
                            $"  |  المستحق حتى الآن: {summary.AccruedFees:N2}  |  المحصّل: {summary.CollectedFees:N2}  |  المتبقي: {summary.RemainingFees:N2}" +
                            $"  |  مدفوع نيابةً عن العميل: {summary.RecoverablePaid:N2}  |  مسترد منه: {summary.RecoverableCollected:N2}  |  متبقٍ للاسترداد: {summary.RecoverableRemaining:N2}";

                        if (summary.Kind == SupervisionContractKind.FixedAmount && summary.AgreedFees.HasValue)
                        {
                            fixedShares = _feeService.ComputeFixedShares(_project, summary.AgreedFees.Value);
                        }
                    }
                    catch (Exception ex)
                    {
                        FeesSummaryText.Text = ArabicError.Format("تحميل ملخص أتعاب عقد الإشراف", ex.InnerException ?? ex);
                    }
                }
                else
                {
                    FeesSummaryText.Text = "لا يوجد عقد إشراف مرتبط بهذا المشروع — المصروفات تُسجَّل دون أي استحقاق أتعاب";
                }

                var leafStages = SupervisionFeeService.GetLeafStages(_project.Stages).OrderBy(s => s.SortOrder).ToList();
                StageFeesDataGrid.ItemsSource = leafStages.Select(s => new StageFeeRow
                {
                    StageId = s.Id,
                    StageName = s.StageName,
                    ProgressPercentage = s.ProgressPercentage,
                    FixedShareDisplay = fixedShares.TryGetValue(s.Id, out var share) ? share.ToString("N2") : "—",
                    Accrued = summary != null && summary.AccruedPerStage.TryGetValue(s.Id, out var accrued) ? accrued : 0m,
                    IsInContractScope = s.IsInContractScope,
                    FixedFeeShareOverrideText = s.FixedFeeShareOverride?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty
                }).ToList();

                // مقارنة التقديري بالفعلي لكل مرحلة (بند 3): الفعلي
                // من مصروفات المشروع المرتبطة بالمراحل كما هي، بلا
                // أي تغيير في البيانات، وتنبيه واضح عند الاقتراب/التجاوز.
                // التقديري المعدل بأوامر التغيير المعتمدة فقط (بند 7)
                System.Collections.Generic.Dictionary<int, decimal>
                    approvedChangeOrders;
                using (var coContext = new AppDbContext())
                {
                    approvedChangeOrders = await new ChangeOrderService(
                        coContext).ApprovedNetByStageAsync(_projectId);
                }
                var budget = StageBudgetLogic.Build(
                    _project.Stages, expenses, approvedChangeOrders);
                StageBudgetDataGrid.ItemsSource = budget.Rows;
                StageBudgetAlertText.Text = budget.AlertText;
                // رموز الثيم لا ألوان فاتحة صلبة: نص التنبيه
                // يتبع الثيم، فخلفية فاتحة ثابتة كانت تجعله
                // فاتحًا على فاتح في الداكن.
                StageBudgetAlertBorder.Background =
                    SimpleAccountingAppNew.Services.ThemeService.Brush(
                        budget.OverBudgetCount > 0
                            ? "UiDangerSoftBrush"
                            : budget.NearLimitCount > 0
                                ? "UiWarningSoftBrush"
                                : "UiSurfaceAltBrush");
                StageBudgetAlertBorder.BorderBrush =
                    SimpleAccountingAppNew.Services.ThemeService.Brush(
                        budget.OverBudgetCount > 0
                            ? "UiDangerBrush"
                            : budget.NearLimitCount > 0
                                ? "UiWarningBrush"
                                : "UiBorderBrush");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحميل مصروفات المشروع", ex.InnerException ?? ex);
            }
        }

        private async void OpenMaterialWindowAsync(MaterialWindowMode mode)
        {
            int? reservationId = null;
            if (mode != MaterialWindowMode.Create)
            {
                if (MaterialsDataGrid.SelectedItem is not MaterialReservationBalance selected)
                {
                    AppDialogs.Show("اختر حجز خامة أولًا", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                reservationId = selected.ReservationId;
            }
            var window = new MaterialReservationWindow(_projectId, mode, reservationId)
                { Owner = HostWindow };
            if (window.ShowDialog() == true)
                await LoadProjectAsync();
        }

        private void AddMaterialReservationButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Create);

        private void MaterialPaymentButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Payment);

        private void MaterialReceiptButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Receipt);

        private void MaterialConsumeButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Consume);

        private void MaterialReceiveConsumeButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.ReceiveAndConsume);

        private void MaterialWasteButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Waste);

        private void MaterialReturnButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Return);

        private async void MaterialReportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var report = await _materialService.BuildProjectReportAsync(_projectId);
                new MaterialReportWindow(report) { Owner = HostWindow }.ShowDialog();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تقرير حجوزات الخامات", ex.InnerException ?? ex);
            }
        }

        private async void AddExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new SiteExpenseWindow(_projectId) { Owner = HostWindow };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                AppDialogs.Show("الرجاء اختيار مصروف للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new SiteExpenseWindow(_projectId, selected.Expense) { Owner = HostWindow };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس قبل التأكيد وعكس الاستحقاق: حذف المصروفات للمدير فقط
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Delete, HostWindow)) return;
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                AppDialogs.Show("الرجاء اختيار مصروف للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المصروف «{selected.Description}» بمبلغ {selected.Amount:N2}؟\nسيتم عكس أي استحقاق أتعاب مترتب عليه تلقائيًا.", "تأكيد الحذف", yesText: "نعم، احذف");
            if (!result) return;

            try
            {
                await _expenseService.DeleteExpenseAsync(selected.Expense.Id);
                AppDialogs.Show("تم حذف المصروف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف المصروف", ex.InnerException ?? ex);
            }
        }

        private async void StageScopeCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_isSavingStageFee) return;
            if (sender is not CheckBox checkBox || checkBox.Tag is not int stageId) return;

            _isSavingStageFee = true;
            try
            {
                bool inScope = checkBox.IsChecked ?? true;
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == stageId);
                if (stage != null && stage.IsInContractScope != inScope)
                {
                    stage.IsInContractScope = inScope;
                    await _tabContext.SaveChangesAsync();
                    // مصالحة الاستحقاقات: إخراج مرحلة من النطاق يصفّي استحقاقها، وإعادتها تعيد حسابه
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ نطاق المرحلة", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }

        private async void StageFeesDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _inlineEditInProgress = false;
            if (_isSavingStageFee) return;
            if (e.Column.Header?.ToString() != "نصيب يدوي") return;
            if (e.Row.Item is not StageFeeRow row) return;
            if (e.EditingElement is not TextBox textBox) return;

            string text = textBox.Text?.Trim() ?? string.Empty;
            decimal? newOverride = null;
            if (!string.IsNullOrEmpty(text))
            {
                if (!decimal.TryParse(text, out decimal parsed) || parsed < 0)
                {
                    AppDialogs.Show("النصيب اليدوي يجب أن يكون رقمًا صحيحًا (أو فارغًا لإلغائه والعودة للتوزيع بالوزن)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Cancel = true;
                    _inlineEditInProgress = true;
                    return;
                }
                newOverride = parsed;
            }

            _isSavingStageFee = true;
            try
            {
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == row.StageId);
                if (stage != null && stage.FixedFeeShareOverride != newOverride)
                {
                    stage.FixedFeeShareOverride = newOverride;
                    await _tabContext.SaveChangesAsync();
                    // الأنصبة المجمّدة للمراحل المستحقة لا تتغير بأثر رجعي؛ المصالحة تطبّق النطاق والتصفية فقط
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ النصيب اليدوي", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }

        private async void StageBudgetDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _inlineEditInProgress = false;
            if (_isSavingStageBudget) return;
            if (e.Column.Header?.ToString() != "الميزانية التقديرية") return;
            if (e.Row.Item is not StageBudgetRow row) return;
            if (e.EditingElement is not TextBox textBox) return;

            string text = textBox.Text?.Trim() ?? string.Empty;
            decimal? newBudget = null;
            if (!string.IsNullOrEmpty(text))
            {
                if (!decimal.TryParse(text, out decimal parsed) || parsed < 0)
                {
                    AppDialogs.Show("الميزانية التقديرية يجب أن تكون رقمًا صحيحًا غير سالب (أو فارغة لإلغائها)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Cancel = true;
                    _inlineEditInProgress = true;
                    return;
                }
                newBudget = parsed;
            }

            _isSavingStageBudget = true;
            try
            {
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == row.StageId);
                if (stage != null && stage.EstimatedBudget != newBudget)
                {
                    stage.EstimatedBudget = newBudget;
                    stage.LastUpdatedAt = DateTime.UtcNow;
                    await _tabContext.SaveChangesAsync();
                }
                // إعادة التحميل تعيد حساب الفعلي والانحراف والتنبيه فورًا
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ الميزانية التقديرية", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageBudget = false;
            }
        }
    }
}
