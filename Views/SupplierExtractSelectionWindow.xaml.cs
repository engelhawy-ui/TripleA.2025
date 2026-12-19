using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// اختيار بنود مستخلص المقاول: فواتير المقاول الظاهرة في كشف
    /// حساب المورد بالفترة والعميل/المشروع المختارين فيه، بندًا
    /// واحدًا أو أكثر، مع تحديد الكل/إلغاء التحديد وإجماليات
    /// المحدد لحظيًا. النافذة اختيار فقط: لا تحفظ ولا ترحّل شيئًا،
    /// والإصدار يعيد البنود المختارة لصفحة الكشف لبناء المستند
    /// وطباعته/تصديره بمسارات النواة القائمة.
    /// </summary>
    public partial class SupplierExtractSelectionWindow : Window
    {
        private readonly ObservableCollection<SupplierExtractLine> _lines;

        public SupplierExtractSelectionWindow(
            IReadOnlyList<SupplierExtractLine> lines,
            string supplierName,
            string? clientFilterName,
            string periodText)
        {
            InitializeComponent();
            _lines = new ObservableCollection<SupplierExtractLine>(lines);
            LinesDataGrid.ItemsSource = _lines;
            SubtitleText.Text =
                $"المقاول/المورد: {supplierName} — " +
                $"العميل/المشروع: {clientFilterName ?? "كل العملاء"} — " +
                $"الفترة: {periodText}";
            foreach (var line in _lines)
                line.PropertyChanged += Line_PropertyChanged;
            UpdateTotals();
        }

        /// <summary>البنود المختارة عند الإصدار (DialogResult = true).</summary>
        public IReadOnlyList<SupplierExtractLine> SelectedLines =>
            _lines.Where(line => line.IsSelected).ToList();

        private void Line_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SupplierExtractLine.IsSelected))
                UpdateTotals();
        }

        private void UpdateTotals()
        {
            var totals = SupplierExtractLogic.Totals(_lines);
            TotalsText.Text =
                $"المحدد: {totals.Count} بند — " +
                $"إجمالي القيمة: {totals.Value:N2} ج.م — " +
                $"المدفوع منها: {totals.Paid:N2} ج.م — " +
                $"المتبقي: {totals.Remaining:N2} ج.م";
            IssueButton.IsEnabled = totals.Count > 0;
        }

        private void SelectAllButton_Click(object sender, RoutedEventArgs e)
            => SupplierExtractLogic.SetAllSelected(_lines, true);

        private void ClearSelectionButton_Click(object sender, RoutedEventArgs e)
            => SupplierExtractLogic.SetAllSelected(_lines, false);

        private void IssueButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedLines.Count == 0)
            {
                MessageBox.Show("اختر بندًا واحدًا على الأقل لإصدار المستخلص.",
                    "مستخلص مقاول", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
            => DialogResult = false;
    }
}
