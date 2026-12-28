// اقتراحات دفتر الأسعار والإجمالي ورقم الفاتورة وتصديرها وطباعتها والتنقل.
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

        private void PurchaseInvoiceItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            _dirty.MarkDirty();
            if (e.PropertyName is nameof(PurchaseInvoiceItem.Quantity) or nameof(PurchaseInvoiceItem.UnitPrice))
            {
                CalculateTotalAmount();
            }
            if (sender is PurchaseInvoiceItem item
                && e.PropertyName is nameof(PurchaseInvoiceItem.GeneralItem)
                    or nameof(PurchaseInvoiceItem.UnitPrice))
            {
                EvaluatePriceBookSuggestion(item);
            }
        }

        private void InvoiceItemsDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            // الوصف/الوحدة لا يُشعران PropertyChanged؛ التقييم بعد
            // اعتماد قيمة الخلية حتى يقرأ القيم النهائية.
            if (e.Row.Item is PurchaseInvoiceItem item)
                Dispatcher.BeginInvoke(new Action(() => EvaluatePriceBookSuggestion(item)));
        }

        // ───────────────────────────────────────────────
        //  دفتر الأسعار يغذي الفواتير (بند 21)
        // ───────────────────────────────────────────────

        /// <summary>
        /// اقتراح سعر دفتر الأسعار لبند فاتورة قيد الإدخال. لا يُكتب
        /// أي سعر صامتًا: الشريط يعرض البند والسعر والوحدة وحالة
        /// السعر، والتطبيق بنقرة التأكيد فقط. بند له سعر مدخل لا
        /// يُقترح عليه حتى لا يُستبدل إدخال المستخدم.
        /// </summary>
        private void EvaluatePriceBookSuggestion(PurchaseInvoiceItem? item)
        {
            if (!IsEditable || item == null || item.UnitPrice > 0
                || _pendingBookUpdates.Count > 0)
            {
                if (_pendingBookUpdates.Count == 0)
                    HidePriceSuggestion();
                return;
            }

            PriceBookService.PriceBookItem? match;
            try
            {
                match = PriceBookInvoiceLogic.Match(
                    PriceBook.GetAll(), item.GeneralItem, item.ItemDescription, item.Unit);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PriceBookInvoiceSuggestion");
                HidePriceSuggestion();
                return;
            }

            if (match == null || match.LastPrice <= 0
                || _dismissedSuggestionKey == SuggestionKey(item, match))
            {
                HidePriceSuggestion();
                return;
            }

            _suggestedItem = item;
            _suggestedBookItem = match;
            string unit = string.IsNullOrWhiteSpace(match.UnitAr) ? "وحدة" : match.UnitAr;
            string freshness = match.IsSeed
                ? "سعر إرشادي أولي لم يؤكد بفاتورة بعد"
                : $"آخر سعر مؤكد بتاريخ {match.UpdatedAt:yyyy-MM-dd}";
            PriceSuggestionText.Text =
                $"سعر دفتر الأسعار لبند «{match.NameAr}»: {match.LastPrice:N2} ج/{unit} ({freshness}). " +
                "استخدامه سعرًا لهذا البند؟ لن يتغير شيء إلا بنقرة التأكيد.";
            ApplyPriceSuggestionButton.Content = "استخدام سعر الدفتر";
            PriceSuggestionBorder.Visibility = Visibility.Visible;
        }

        private static string SuggestionKey(
            PurchaseInvoiceItem item, PriceBookService.PriceBookItem bookItem) =>
            PurchaseInvoicesPageLogic.SuggestionKey(item, bookItem);

        /// <summary>
        /// بعد حفظ فاتورة: اقتراح تحديث دفتر الأسعار من بنودها إن
        /// كانت هذه الفاتورة هي آخر فاتورة مطابقة لكل بند. فشل
        /// الاقتراح لا يمس حفظ الفاتورة الذي تم.
        /// </summary>
        private void PreparePriceBookUpdateSuggestions(
            int invoiceId, List<PurchaseInvoiceItem> savedItems)
        {
            _pendingBookUpdates = new List<PriceBookUpdateSuggestion>();
            if (!PermissionService.CanCurrentUser(AppPermission.Edit))
                return;
            try
            {
                var bookItems = PriceBook.GetAll();
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in savedItems)
                {
                    var match = PriceBookInvoiceLogic.Match(
                        bookItems, item.GeneralItem, item.ItemDescription, item.Unit);
                    if (match == null || !keys.Add(match.Key))
                        continue;
                    var suggestion = PriceBookInvoiceLogic.SuggestUpdateFromLastInvoice(
                        _context, match);
                    if (suggestion != null && suggestion.InvoiceId == invoiceId)
                        _pendingBookUpdates.Add(suggestion);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PriceBookUpdateSuggestion");
                _pendingBookUpdates.Clear();
            }
        }

        private void ShowPendingPriceBookUpdates()
        {
            if (_pendingBookUpdates.Count == 0)
                return;
            _suggestedItem = null;
            _suggestedBookItem = null;
            var lines = _pendingBookUpdates.Take(3).Select(u =>
            {
                string unit = string.IsNullOrWhiteSpace(u.UnitAr) ? "وحدة" : u.UnitAr;
                string current = u.CurrentIsSeed
                    ? $"الإرشادي {u.CurrentBookPrice:N2} ج/{unit}"
                    : $"{u.CurrentBookPrice:N2} ج/{unit}";
                return $"«{u.NameAr}»: {current} ← {u.InvoicePrice:N2} ج/{unit} " +
                       $"من فاتورة {u.InvoiceNumber} بتاريخ {u.InvoiceDate:yyyy-MM-dd}" +
                       (string.IsNullOrWhiteSpace(u.SupplierName) ? "" : $" ({u.SupplierName})");
            });
            string text = "تحديث دفتر الأسعار من آخر فاتورة مطابقة؟\n"
                + string.Join("\n", lines);
            if (_pendingBookUpdates.Count > 3)
                text += $"\nو{_pendingBookUpdates.Count - 3} بند آخر.";
            text += "\nلن يتحدث الدفتر إلا بنقرة التأكيد.";
            PriceSuggestionText.Text = text;
            ApplyPriceSuggestionButton.Content = _pendingBookUpdates.Count == 1
                ? "تحديث سعر الدفتر"
                : $"تحديث {_pendingBookUpdates.Count} أسعار";
            PriceSuggestionBorder.Visibility = Visibility.Visible;
        }

        private void ApplyPriceSuggestion_Click(object sender, RoutedEventArgs e)
        {
            // تحديث الدفتر من فاتورة محفوظة
            if (_pendingBookUpdates.Count > 0)
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                    return;
                int updated = 0;
                foreach (var suggestion in _pendingBookUpdates)
                {
                    if (PriceBook.SetPrice(suggestion.Key,
                            (double)suggestion.InvoicePrice,
                            suggestion.NameAr, suggestion.UnitAr,
                            suggestion.SourceText))
                        updated++;
                }
                _pendingBookUpdates.Clear();
                HidePriceSuggestion();
                if (updated > 0)
                    AppDialogs.Show(
                        $"تم تحديث {updated} سعر في دفتر الأسعار من آخر فاتورة مطابقة.",
                        "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    AppDialogs.Show(
                        "لم يُحفظ تحديث دفتر الأسعار. تحقق من صلاحية التعديل ومن إمكانية الكتابة في مجلد بيانات البرنامج، ثم أعد المحاولة.",
                        "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تطبيق سعر الدفتر على بند قيد الإدخال
            if (!IsEditable || _suggestedItem == null || _suggestedBookItem == null)
                return;
            _suggestedItem.UnitPrice = (decimal)_suggestedBookItem.LastPrice;
            _dirty.MarkDirty();
            CalculateTotalAmount();
            HidePriceSuggestion();
        }

        private void DismissPriceSuggestion_Click(object sender, RoutedEventArgs e)
        {
            if (_suggestedItem != null && _suggestedBookItem != null)
                _dismissedSuggestionKey = SuggestionKey(_suggestedItem, _suggestedBookItem);
            _pendingBookUpdates.Clear();
            HidePriceSuggestion();
        }

        private void HidePriceSuggestion()
        {
            if (PriceSuggestionBorder != null)
                PriceSuggestionBorder.Visibility = Visibility.Collapsed;
            _suggestedItem = null;
            _suggestedBookItem = null;
        }

        private void CalculateTotalButton_Click(object sender, RoutedEventArgs e)
        {
            CalculateTotalAmount();
        }

        private void CalculateTotalAmount()
        {
            if (SelectedPurchaseInvoice?.Items != null)
            {
                decimal total = PurchaseInvoicesPageLogic.ItemsTotal(
                    SelectedPurchaseInvoice.Items);

                SelectedPurchaseInvoice.TotalAmount = total;
                OnPropertyChanged(nameof(SelectedPurchaseInvoice));
            }
        }

        private string GenerateInvoiceNumber() =>
            // أكبر لاحقة رقمية بين كل أرقام PI- (لا آخر فاتورة فقط،
            // حتى لا يتكرر الرقم بعد حذف أو إدخال يدوي) — الاستعلام
            // هنا كما كان، والتحليل والأكبر في الخدمة النقية
            PurchaseInvoicesPageLogic.NextInvoiceNumber(
                _context.PurchaseInvoices
                    .Where(p => p.InvoiceNumber.StartsWith("PI-"))
                    .Select(p => p.InvoiceNumber)
                    .ToList());


        private bool _invoiceExportBusy;

        /// <summary>
        /// لقطة الفاتورة الحالية للتصدير/الطباعة، أو null بعد رسالة عربية.
        /// تعديلات غير محفوظة لا تخرج صامتة: تأكيد صريح أن الملف يعكس
        /// الشاشة الحالية لا المحفوظ في قاعدة البيانات.
        /// </summary>
        private ReportDocument? BuildSelectedInvoiceDocument()
        {
            if (SelectedPurchaseInvoice == null ||
                (SelectedPurchaseInvoice.ID == 0 && !IsEditable))
            {
                AppDialogs.Show("اختر فاتورة شراء أولاً من القائمة.", "تصدير الفاتورة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (!IsEditable)
                LoadSelectedInvoiceItems(SelectedPurchaseInvoice);
            bool unsaved = IsEditable || SelectedPurchaseInvoice.ID == 0;
            if (unsaved && !SimpleAccountingAppNew.Services.SafeConfirm.Ask("هذه الفاتورة في وضع التحرير أو لم تُحفظ بعد.\n" + "الملف سيعكس البيانات الظاهرة على الشاشة الآن، وقد يختلف عن المحفوظ في قاعدة البيانات.\n\nمتابعة؟", "تعديلات غير محفوظة"))
                return null;

            string? supplierName = SelectedPurchaseInvoice.SupplierOrContractor?.Name
                ?? SuppliersList.FirstOrDefault(s => s.ID == SelectedPurchaseInvoice.SupplierOrContractorId)?.Name
                ?? (string.IsNullOrWhiteSpace(SupplierComboBox.Text) ? null : SupplierComboBox.Text.Trim());
            // بلا رجوع لنص القائمة: نصها اسم عرض مميز بالقطعة
            // والكود لا اسم العميل وحده
            string? clientName = SelectedPurchaseInvoice.Client?.OwnerName
                ?? ClientsList.FirstOrDefault(c => c.ID == SelectedPurchaseInvoice.ClientId)?.OwnerName;

            decimal? paidAmount = null;
            if (SelectedPurchaseInvoice.ID > 0)
            {
                try
                {
                    paidAmount = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .Sum(sp => (decimal?)sp.Amount) ?? 0m;
                }
                catch
                {
                    paidAmount = null; // حالة الدفع من IsPaid عند تعذر قراءة الدفعات
                }
            }

            return PurchaseInvoiceReportBuilder.Build(
                SelectedPurchaseInvoice, supplierName, clientName, paidAmount,
                DateTime.Now, CompanyInfoService.CompanyName,
                CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                App.CurrentUsername, unsaved);
        }

        private async void ExportInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceExportBusy) return;
            var document = BuildSelectedInvoiceDocument();
            if (document == null) return;
            _invoiceExportBusy = true;
            try
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document,
                    new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf },
                    Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير الفاتورة", ex.InnerException ?? ex);
            }
            finally { _invoiceExportBusy = false; }
        }

        private void PrintInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceExportBusy) return;
            var document = BuildSelectedInvoiceDocument();
            if (document == null) return;
            _invoiceExportBusy = true;
            try
            {
                // تعميم الطباعة: نفس مستند التصدير إلى نافذة
                // المعاينة/الطباعة الموحدة (معاينة، اختيار طابعة
                // ونسخ واتجاه، وحفظ PDF/HTML/Excel منها)، وسياق
                // تدقيق Print من المستند نفسه داخل المساعد.
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة الفاتورة", ex.InnerException ?? ex);
            }
            finally { _invoiceExportBusy = false; }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            RequestRoute("home");
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(Window.GetWindow(this)))
                return;
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}
