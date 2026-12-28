// خيارات الربط ومعالجات الإدخال الرقمي والمعادلات والاشتراك في البنود.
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

        /// <summary>خيار في حوار اختيار عقد النسبة/مشروع الموقع عند تعددهما.</summary>
        private sealed class LinkChoiceOption
        {
            public LinkChoiceOption(int? id, string display)
            {
                Id = id;
                Display = display;
            }

            public int? Id { get; }
            public string Display { get; }
        }

        // ───────────────────────────────────────────────
        //      تعديل: حل مشكلة الكتابة والكسور والنقرة الواحدة
        // ───────────────────────────────────────────────

        // ضغطة واحدة للكتابة في أي خانة بند (البند العام
        // والوصف والوحدة والكمية والسعر): النقرة الأولى كانت
        // تختار الخلية فقط فتلزم ضغطة ثانية، وخانة البند العام
        // (قالب فيه TextBox) لم تأخذ تركيز لوحة المفاتيح أصلًا.
        private void InvoiceItemsDataGrid_PreviewMouseLeftButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            if (sender is not DataGrid dg || dg.IsReadOnly)
                return;
            DependencyObject? node = e.OriginalSource as DependencyObject;
            DataGridCell? cell = null;
            while (node != null)
            {
                if (node is Button)
                    return;
                if (node is DataGridCell c) { cell = c; break; }
                node = VisualTreeHelper.GetParent(node);
            }
            if (cell == null || cell.IsReadOnly || cell.IsEditing)
                return;
            if (!cell.IsFocused)
                cell.Focus();
            dg.CurrentCell = new DataGridCellInfo(cell);
            dg.BeginEdit();
            // بعد بدء التحرير ركّز خانة الكتابة نفسها وحدّد
            // محتواها، فيكتب المستخدم فورًا من نفس الضغطة.
            dg.Dispatcher.BeginInvoke(new Action(() =>
            {
                TextBox? tb = FindVisualChildren<TextBox>(cell)
                    .FirstOrDefault();
                if (tb != null && !tb.IsKeyboardFocused)
                {
                    tb.Focus();
                    tb.SelectAll();
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void GeneralItem_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && SelectedPurchaseInvoice?.Items != null)
            {
                // البحث عن آخر بند غير فارغ
                var lastItem = SelectedPurchaseInvoice.Items
                    .Where(i => !string.IsNullOrWhiteSpace(i.GeneralItem))
                    .LastOrDefault();

                if (lastItem != null && !string.IsNullOrWhiteSpace(lastItem.GeneralItem))
                {
                    // إذا لم يكن النص فارغاً، لا نستبدله
                    if (string.IsNullOrWhiteSpace(tb.Text))
                    {
                        tb.Text = lastItem.GeneralItem;
                        tb.SelectAll();
                    }
                }
            }
        }

        private void QuantityPrice_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                tb.SelectAll();
            }
        }

        private void NumericWithFormulaPreview(object sender, TextCompositionEventArgs e)
        {
            // السماح بالأرقام والرموز الحسابية فقط (+, -, *, /, ., =, ,،)
            string allowedChars = "0123456789+-*/.=،";
            foreach (char c in e.Text)
            {
                if (!allowedChars.Contains(c))
                {
                    e.Handled = true;
                    return;
                }
            }
        }

        private void QuantityPrice_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox tb || tb.Text.Length == 0) return;

            string raw = tb.Text.Trim();

            // تحويل الفاصلة العربية لنقطة فوراً لدعم الحسابات
            if (raw.Contains('،'))
            {
                int caretPos = tb.CaretIndex;
                tb.Text = raw.Replace('،', '.');
                tb.CaretIndex = caretPos;
                // لا نحدث المصدر هنا، ننتظر LostFocus
            }
        }

        private void QuantityPrice_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox tb)
            {
                // تحديث Binding يدوياً
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                // حساب الإجمالي
                CalculateTotalAmount();
                // الانتقال للخلية التالية
                var request = new TraversalRequest(FocusNavigationDirection.Next);
                tb.MoveFocus(request);
                e.Handled = true;
            }
        }

        private void QuantityPrice_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                string raw = tb.Text.Trim();

                // حساب المعادلات إذا بدأت بـ =
                if (raw.StartsWith("=") && raw.Length > 1)
                {
                    try
                    {
                        string expr = raw.Substring(1).Replace('،', '.');
                        var dt = new DataTable();
                        var result = dt.Compute(expr, null);

                        if (result != null && decimal.TryParse(result.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                        {
                            tb.Text = val.ToString("0.###");
                            // تحديث المصدر (Binding) يدوياً للتأكد من وصول القيمة للموديل
                            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                            // حساب الإجمالي فوراً
                            CalculateTotalAmount();
                        }
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حساب المعادلة المدخلة", ex.InnerException ?? ex, "خطأ حسابي");
                    }
                }
                // حساب العمليات الحسابية المباشرة (بدون =)
                else if (raw.Contains("+") || raw.Contains("-") || raw.Contains("*") || raw.Contains("/"))
                {
                    try
                    {
                        var dt = new DataTable();
                        var result = dt.Compute(raw, null);

                        if (result != null && decimal.TryParse(result.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                        {
                            tb.Text = val.ToString("0.###");
                            // تحديث المصدر (Binding) يدوياً للتأكد من وصول القيمة للموديل
                            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                            // حساب الإجمالي فوراً
                            CalculateTotalAmount();
                        }
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حساب القيمة المدخلة", ex.InnerException ?? ex, "خطأ حسابي");
                    }
                }
                else
                {
                    // تحويل النص العادي لرقم للتحقق من صحة التنسيق
                    if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                    {
                        tb.Text = val.ToString("0.###");
                        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                        // حساب الإجمالي فوراً
                        CalculateTotalAmount();
                    }
                }
            }
        }

        // ───────────────────────────────────────────────
        //          باقي دوال الصفحة (كما هي تماماً)
        // ───────────────────────────────────────────────

        private void SubscribeToItems(PurchaseInvoice? invoice)
        {
            if (invoice?.Items is ObservableCollection<PurchaseInvoiceItem> items)
            {
                foreach (var item in items)
                {
                    item.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
                }
            }
        }

        private void UnsubscribeFromItems(PurchaseInvoice? invoice)
        {
            if (invoice?.Items is ObservableCollection<PurchaseInvoiceItem> items)
            {
                foreach (var item in items)
                {
                    item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                }
            }
        }
    }
}
