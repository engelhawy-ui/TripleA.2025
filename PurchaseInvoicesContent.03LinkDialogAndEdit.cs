// حوار اختيار الربط والتحديد والإضافة والتعديل والحذف وغلاف الحفظ.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows.Input;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew
{
    partial class PurchaseInvoicesContent
    {

        /// <summary>
        /// حوار اختيار صغير (RTL) لعقد النسبة/مشروع الموقع عند تعددهما
        /// فعلًا. يعيد الخيار المحدد، أو null إن ألغى المستخدم.
        /// </summary>
        private LinkChoiceOption? ShowLinkChoiceDialog(
            string title, string prompt, List<LinkChoiceOption> options)
        {
            var list = new ListBox
            {
                ItemsSource = options,
                DisplayMemberPath = nameof(LinkChoiceOption.Display),
                Margin = new Thickness(12, 6, 12, 6),
                MinHeight = 120,
                MaxHeight = 320
            };
            if (options.Count > 0) list.SelectedIndex = 0;

            var okButton = new Button
            {
                Content = "اختيار",
                MinWidth = 110,
                Height = 36,
                Margin = new Thickness(4),
                Padding = new Thickness(14, 6, 14, 6),
                IsDefault = true
            };
            var cancelButton = new Button
            {
                Content = "إلغاء",
                MinWidth = 110,
                Height = 36,
                Margin = new Thickness(4),
                Padding = new Thickness(14, 6, 14, 6),
                IsCancel = true
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 12)
            };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = prompt,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 12, 12, 0)
            });
            panel.Children.Add(list);
            panel.Children.Add(buttons);

            var dialog = new Window
            {
                Title = title,
                Content = panel,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false
            };
            LinkChoiceOption? result = null;
            okButton.Click += (_, _) =>
            {
                result = list.SelectedItem as LinkChoiceOption;
                dialog.DialogResult = result != null;
            };
            list.MouseDoubleClick += (_, _) =>
            {
                result = list.SelectedItem as LinkChoiceOption;
                if (result != null) dialog.DialogResult = true;
            };
            return dialog.ShowDialog() == true ? result : null;
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // عند اختيار العميل أثناء التحرير: ربط خلفي فوري للوحيد؛
            // التعدد لا يزعج بحوار هنا، يُسأل عنه عند الحفظ.
            if (!IsEditable || SelectedPurchaseInvoice == null)
                return;
            int? clientId = e.AddedItems.OfType<Client>().FirstOrDefault()?.ID;
            if (clientId.HasValue)
                SelectedPurchaseInvoice.ClientId = clientId;
            if (SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office
                && clientId.HasValue)
                EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes, clientId);
            RefreshFeeItemOptions();
        }

        private void PayerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var payer = e.AddedItems.OfType<PurchaseInvoicePayerOption>().FirstOrDefault()?.Value
                ?? SelectedPurchaseInvoice?.Payer
                ?? PurchaseInvoicePayer.Office;
            if (SelectedPurchaseInvoice != null && IsEditable)
            {
                if (payer == PurchaseInvoicePayer.ClientDirectPaid)
                    SelectedPurchaseInvoice.IsPaid = true;
                else if (payer == PurchaseInvoicePayer.ClientDirectPayable)
                    SelectedPurchaseInvoice.IsPaid = false;
                OnPropertyChanged(nameof(SelectedPurchaseInvoice));

                // التحويل إلى دفع مباشر: ربط خلفي فوري للوحيد إن وُجد عميل.
                if (payer != PurchaseInvoicePayer.Office &&
                    SelectedPurchaseInvoice.ClientId.HasValue)
                {
                    // الدافع في النموذج قد لا يكون حُدّث بالربط بعد؛
                    // نضبطه هنا حتى يعمل الربط على الحالة الجديدة.
                    SelectedPurchaseInvoice.Payer = payer;
                    EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes);
                }
                RefreshFeeItemOptions();
            }
        }

        private void PurchaseInvoicesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _isAddingNewInvoice = false;
            _isEditMode = false;
            _dirty.Disarm();
            UpdateControlStates(false);
        }

        private void AddNewInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            _pendingLinkNotes.Clear();
            _isAddingNewInvoice = true;
            _isEditMode = false;

            SelectedPurchaseInvoice = new PurchaseInvoice
            {
                InvoiceNumber = GenerateInvoiceNumber(),
                Items = new ObservableCollection<PurchaseInvoiceItem>(),
                InvoiceDate = DateTime.Today,
                Payer = PurchaseInvoicePayer.Office,
                IsApproved = true,
                IsPaid = false
            };

            UpdateControlStates(true);
            _dirty.Arm();
        }

        private void EditInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            if (SelectedPurchaseInvoice == null || SelectedPurchaseInvoice.ID == 0)
            {
                AppDialogs.Show("الرجاء تحديد فاتورة لتعديلها.", "تعديل فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _context.Entry(SelectedPurchaseInvoice).State = EntityState.Detached;

            var invoiceToEdit = _context.PurchaseInvoices
                .Include(pi => pi.Items)
                .FirstOrDefault(pi => pi.ID == SelectedPurchaseInvoice.ID);

            if (invoiceToEdit != null)
            {
                if (invoiceToEdit.Items is not ObservableCollection<PurchaseInvoiceItem>)
                {
                    invoiceToEdit.Items = new ObservableCollection<PurchaseInvoiceItem>(invoiceToEdit.Items ?? Enumerable.Empty<PurchaseInvoiceItem>());
                }

                _pendingLinkNotes.Clear();
                _isAddingNewInvoice = false;
                _isEditMode = true;
                _loadedItemInvoiceIds.Add(invoiceToEdit.ID);
                SelectedPurchaseInvoice = invoiceToEdit;
                UpdateControlStates(true);
                // التسليح بعد تعبئة الحقول من الفاتورة المحمّلة
                _dirty.Arm();
            }
            else
            {
                AppDialogs.Show("لا يمكن العثور على الفاتورة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteInvoice_Click(object sender, RoutedEventArgs e)
        {
            // الحذف Admin/Manager فقط بقرار الأدوار (كان Accountant
            // يمر هنا سابقًا؛ التعليق القديم لم يطابق الكود أصلًا)
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;

            if (SelectedPurchaseInvoice == null || SelectedPurchaseInvoice.ID == 0)
            {
                AppDialogs.Show("الرجاء تحديد فاتورة لحذفها.", "حذف فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var linkedPayments = _context.SupplierPayments
                .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                .ToList();
            string deleteWarning = $"هل أنت متأكد من حذف الفاتورة رقم {SelectedPurchaseInvoice.InvoiceNumber}؟";
            decimal accruedFee = _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                            a.SourceId == SelectedPurchaseInvoice.ID)
                .Sum(a => (decimal?)a.Amount) ?? 0m;
            if (accruedFee != 0m)
            {
                deleteWarning += $"\n\nسيُعكس استحقاق أتعاب إشراف صافي قدره {accruedFee:N2} ج.م بصفوف عكسية في سجل الاستحقاق، وستُحذف مرآته من رصيد العميل قبل حذف الفاتورة.";
            }
            if (linkedPayments.Count > 0)
            {
                deleteWarning += $"\n\nتنبيه: توجد {linkedPayments.Count} دفعة مرتبطة بهذه الفاتورة بإجمالي {linkedPayments.Sum(sp => sp.Amount):N2} ج.م." +
                                 "\nلن تُحذف الدفعات (حركات خزينة حقيقية)، لكن سيُلغى ربطها بالفاتورة وستبقى محسوبة على المورد.";
            }
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask(deleteWarning, "تأكيد الحذف", yesText: "نعم، احذف"))
                return;

            // نفس فصل الحفظ: قبل الالتزام فشلٌ = تراجع نظيف،
            // وبعده الحذف مسجل فلا Rollback على معاملة منتهية
            // («has completed») يخفي السبب؛ تحديث الشاشة بعده.
            bool committed = false;
            int deletedInvoiceId = 0;
            try
            {
                using var transaction = _context.Database.BeginTransaction();
                try
                {
                    var invoiceToDelete = _context.PurchaseInvoices
                        .Include(pi => pi.Items)
                        .FirstOrDefault(pi => pi.ID == SelectedPurchaseInvoice.ID);

                    if (invoiceToDelete != null)
                    {
                        // عكس الاستحقاق وحذف مرآة الأتعاب (وأي CostOfPurchase)
                        // قبل حذف الفاتورة، داخل Transaction نفسها، حتى لا
                        // يبقى مستحق أو مرآة يتيمة إن فشل أي جزء لاحق.
                        var invoiceSnapshot = new PurchaseInvoice
                        {
                            ID = invoiceToDelete.ID,
                            InvoiceNumber = invoiceToDelete.InvoiceNumber,
                            InvoiceDate = invoiceToDelete.InvoiceDate,
                            ClientId = invoiceToDelete.ClientId,
                            TotalAmount = invoiceToDelete.TotalAmount,
                            Payer = invoiceToDelete.Payer,
                            IsApproved = invoiceToDelete.IsApproved,
                            ApprovedAt = invoiceToDelete.ApprovedAt,
                            SupervisionContractId = invoiceToDelete.SupervisionContractId,
                            FeeItemId = invoiceToDelete.FeeItemId,
                            SiteProjectId = invoiceToDelete.SiteProjectId,
                            AppliedFeePercentage = invoiceToDelete.AppliedFeePercentage
                        };
                        await new ClientDirectPurchaseService(_context)
                            .PrepareDeleteAsync(invoiceSnapshot, App.CurrentUsername);

                        // إلغاء اشتراك الأحداث لمنع تسرب الذاكرة
                        if (invoiceToDelete.Items != null)
                        {
                            foreach (var item in invoiceToDelete.Items)
                            {
                                item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                            }
                        }

                        var transactions = _context.Transactions
                            .Where(t => t.PurchaseInvoiceId == invoiceToDelete.ID)
                            .ToList();
                        _context.Transactions.RemoveRange(transactions);

                        // إلغاء ربط الدفعات بدل تركها يتيمة أو كسر العلاقة
                        foreach (var payment in _context.SupplierPayments
                                     .Where(sp => sp.PurchaseInvoiceId == invoiceToDelete.ID))
                        {
                            payment.PurchaseInvoiceId = null;
                            payment.PurchaseInvoice = null;
                        }

                        _context.PurchaseInvoices.Remove(invoiceToDelete);
                        _context.SaveChanges();

                        deletedInvoiceId = invoiceToDelete.ID;
                        transaction.Commit();
                        committed = true;
                    }
                }
                catch
                {
                    if (!committed)
                    {
                        bool transactionStillOpen =
                            _context.Database.CurrentTransaction != null;
                        if (transactionStillOpen)
                        {
                            try
                            {
                                transaction.Rollback();
                            }
                            catch (Exception rollbackEx)
                            {
                                App.LogException(rollbackEx,
                                    "PurchaseInvoiceDeleteRollback");
                            }
                            // سياق ثابت طويل العمر: تنظيف المتعقّب
                            // بعد التراجع فلا يُكتب حذف فاشل مع
                            // حفظ لاحق
                            _context.DiscardPendingChanges();
                        }
                    }
                    throw;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حذف فاتورة المشتريات", ex.InnerException ?? ex);
                return;
            }

            if (!committed)
                return;
            try
            {
                _loadedItemInvoiceIds.Remove(deletedInvoiceId);
                LoadPurchaseInvoices();
                ResetForm();
                AppDialogs.Show("تم حذف الفاتورة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PurchaseInvoiceDeletePostCommit");
                AppDialogs.Show(
                    "تم حذف الفاتورة بنجاح، لكن تعذّر تحديث الشاشة بعد الحذف. أعد فتح صفحة فواتير المشتريات للتحقق.",
                    "تم الحذف", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void SaveInvoice_Click(object sender, RoutedEventArgs e) =>
            await SaveInvoiceAsync();

        private async System.Threading.Tasks.Task<bool> SaveInvoiceAsync()
        {
            // حفظ جديد Create وقائم Edit بنفس دلالة بقية
            // الصفحات؛ كان الحفظ بلا بوابة داخلية
            if (!PermissionService.RequireOrWarn(
                    _isAddingNewInvoice
                        ? AppPermission.Create : AppPermission.Edit,
                    Window.GetWindow(this)))
                return false;
            if (_isSaving)
                return false;
            _isSaving = true;
            SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, false);
            CancelEditButton.SetCurrentValue(IsEnabledProperty, false);
            try
            {
                return await SaveInvoiceInnerAsync();
            }
            finally
            {
                _isSaving = false;
                // SetCurrentValue يحفظ ربط IsEnabled القائم
                // (IsSavable/IsCancellable): بعد نجاح الحفظ وإعادة
                // ضبط النموذج تبقى معطلة، وبعد رفض تحقق تعود مفعّلة
                SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, IsSavable);
                CancelEditButton.SetCurrentValue(IsEnabledProperty, IsCancellable);
            }
        }
    }
}
