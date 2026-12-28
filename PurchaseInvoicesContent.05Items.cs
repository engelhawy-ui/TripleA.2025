// تصفير النموذج وحالة التحكم والمرفقات وبنود الفاتورة واستيراد Excel.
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

        private void ResetForm()
        {
            HidePriceSuggestion();
            _dirty.Disarm();
            _pendingLinkNotes.Clear();
            UnsubscribeFromItems(SelectedPurchaseInvoice);
            SelectedPurchaseInvoice = new PurchaseInvoice();
            _isAddingNewInvoice = false;
            _isEditMode = false;
            PurchaseInvoicesDataGrid.SelectedItem = null;
            UpdateControlStates(false);
            InvoiceImage.Source = null;
            InvoiceImage.Visibility = Visibility.Collapsed;
        }

        private void UpdateControlStates(bool isEditing)
        {
            IsEditable = isEditing;
            IsSavable = isEditing;
            IsCancellable = isEditing;
            IsEditEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;
            IsDeleteEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;

            if (PurchaseInvoicesDataGrid != null)
                PurchaseInvoicesDataGrid.IsEnabled = !isEditing;

            // البحث معطّل أثناء الإضافة/التعديل حتى لا تسحب الفلترة
            // التحديد من تحت فاتورة تُحرَّر
            if (InvoiceSearchBox != null)
                InvoiceSearchBox.IsEnabled = !isEditing;
            if (ClearInvoiceSearchButton != null)
                ClearInvoiceSearchButton.IsEnabled = !isEditing;

            if (InvoiceItemsDataGrid != null)
            {
                InvoiceItemsDataGrid.IsReadOnly = !isEditing;
                InvoiceItemsDataGrid.CanUserAddRows = isEditing;
                InvoiceItemsDataGrid.CanUserDeleteRows = isEditing;
            }
        }

        private void AttachFile_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|PDF files (*.pdf)|*.pdf|All files (*.*)|*.*"
            };

            if (ofd.ShowDialog() != true) return;

            try
            {
                var fileInfo = new FileInfo(ofd.FileName);
                if (fileInfo.Length > 10 * 1024 * 1024)
                {
                    AppDialogs.Show("حجم المرفق أكبر من 10 ميجابايت. المرفقات تُحفظ داخل قاعدة البيانات وتؤثر على المزامنة، فاختر نسخة أصغر.",
                        "مرفق كبير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                byte[] data = File.ReadAllBytes(ofd.FileName);
                SelectedPurchaseInvoice.AttachmentData = data;
                SelectedPurchaseInvoice.AttachmentFilename = Path.GetFileName(ofd.FileName);
                SelectedPurchaseInvoice.AttachmentType = Path.GetExtension(ofd.FileName).ToLower() == ".pdf" ? "PDF" : "Image";
                _dirty.MarkDirty();

                if (SelectedPurchaseInvoice.AttachmentType == "Image")
                {
                    using var ms = new MemoryStream(data);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    InvoiceImage.Source = bitmap;
                    InvoiceImage.Visibility = Visibility.Visible;
                }
                else
                {
                    InvoiceImage.Source = null;
                    InvoiceImage.Visibility = Visibility.Collapsed;
                }

                AppDialogs.Show("تم إرفاق الملف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إرفاق ملف الفاتورة", ex.InnerException ?? ex);
            }
        }


        private void ViewImage_Click(object sender, RoutedEventArgs e)
        {
            // المرفق يُحمَّل لفاتورة واحدة عند عرضه فقط (بند 20) —
            // قائمة الفواتير لا تسحب أي BLOB.
            if (SelectedPurchaseInvoice != null
                && (SelectedPurchaseInvoice.AttachmentData == null
                    || SelectedPurchaseInvoice.AttachmentData.Length == 0)
                && SelectedPurchaseInvoice.ID > 0
                && !string.IsNullOrWhiteSpace(SelectedPurchaseInvoice.AttachmentFilename))
            {
                var attachment = _context.PurchaseInvoices
                    .AsNoTracking()
                    .Where(pi => pi.ID == SelectedPurchaseInvoice.ID)
                    .Select(pi => new { pi.AttachmentData, pi.AttachmentType, pi.AttachmentFilename })
                    .FirstOrDefault();
                if (attachment != null)
                {
                    SelectedPurchaseInvoice.AttachmentData = attachment.AttachmentData;
                    SelectedPurchaseInvoice.AttachmentType = attachment.AttachmentType;
                    SelectedPurchaseInvoice.AttachmentFilename = attachment.AttachmentFilename;
                }
            }

            if (SelectedPurchaseInvoice?.AttachmentData == null || SelectedPurchaseInvoice.AttachmentData.Length == 0)
            {
                AppDialogs.Show("لا يوجد ملف مرفق.", "معلومات", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                string tempPath = Path.Combine(AppProfile.TempRoot, Path.GetFileName(SelectedPurchaseInvoice.AttachmentFilename ?? "tempfile"));
                File.WriteAllBytes(tempPath, SelectedPurchaseInvoice.AttachmentData);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tempPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "عرض ملف الفاتورة", ex.InnerException ?? ex);
            }
        }

        private void AddItemButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null)
            {
                AppDialogs.Show("يرجى تحديد أو إنشاء فاتورة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsEditable)
            {
                AppDialogs.Show("يرجى الدخول في وضع التعديل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedPurchaseInvoice.Items is not ObservableCollection<PurchaseInvoiceItem> obs)
            {
                obs = new ObservableCollection<PurchaseInvoiceItem>(SelectedPurchaseInvoice.Items ?? new List<PurchaseInvoiceItem>());
                SelectedPurchaseInvoice.Items = obs;
            }

            var newItem = new PurchaseInvoiceItem
            {
                PurchaseInvoiceId = SelectedPurchaseInvoice.ID
            };

            obs.Add(newItem);
            newItem.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
            _dirty.MarkDirty();
            CalculateTotalAmount();
        }

        private void DeleteInvoiceItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.DataContext is not PurchaseInvoiceItem item) return;

            if (SelectedPurchaseInvoice?.Items is ObservableCollection<PurchaseInvoiceItem> obs)
            {
                if (item.ID > 0)
                {
                    _context.Entry(item).State = EntityState.Deleted;
                }

                obs.Remove(item);
                item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                _dirty.MarkDirty();
                CalculateTotalAmount();
            }
        }

        private void ImportFromExcelButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null)
            {
                AppDialogs.Show("يرجى تحديد أو إنشاء فاتورة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsEditable)
            {
                AppDialogs.Show("يرجى الدخول في وضع التعديل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var ofd = new OpenFileDialog
            {
                Filter = "Excel files (*.xlsx)|*.xlsx",
                Title = "اختر ملف Excel لاستيراد البنود"
            };

            if (ofd.ShowDialog() != true) return;

            try
            {
                using var workbook = new XLWorkbook(ofd.FileName);
                var worksheet = workbook.Worksheet(1);

                if (SelectedPurchaseInvoice.Items is not ObservableCollection<PurchaseInvoiceItem> obs)
                {
                    obs = new ObservableCollection<PurchaseInvoiceItem>(SelectedPurchaseInvoice.Items ?? new List<PurchaseInvoiceItem>());
                    SelectedPurchaseInvoice.Items = obs;
                }

                int rowCount = 0;
                int startRow = 2; // افتراض أن البيانات تبدأ من الصف الثاني (الصف الأول للعناوين)

                var lastRowUsed = worksheet.LastRowUsed();
                if (lastRowUsed == null)
                {
                    AppDialogs.Show("ملف Excel فارغ.", "استيراد", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                for (int row = startRow; row <= lastRowUsed.RowNumber(); row++)
                {
                    try
                    {
                        var generalItem = worksheet.Cell(row, 1).GetString();
                        var description = worksheet.Cell(row, 2).GetString();
                        var unit = worksheet.Cell(row, 3).GetString();

                        decimal quantity = 0;
                        if (worksheet.Cell(row, 4).TryGetValue(out decimal qtyValue))
                            quantity = qtyValue;

                        decimal unitPrice = 0;
                        if (worksheet.Cell(row, 5).TryGetValue(out decimal priceValue))
                            unitPrice = priceValue;

                        if (string.IsNullOrWhiteSpace(generalItem) && quantity == 0 && unitPrice == 0)
                            continue;

                        var newItem = new PurchaseInvoiceItem
                        {
                            PurchaseInvoiceId = SelectedPurchaseInvoice.ID,
                            GeneralItem = generalItem,
                            ItemDescription = description,
                            Unit = unit,
                            Quantity = quantity,
                            UnitPrice = unitPrice
                        };

                        obs.Add(newItem);
                        newItem.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
                        rowCount++;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"خطأ في الصف {row}: {ex.Message}");
                    }
                }

                CalculateTotalAmount();
                AppDialogs.Show($"تم استيراد {rowCount} بند بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "استيراد ملف Excel", ex.InnerException ?? ex);
            }
        }
    }
}
