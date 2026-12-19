using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// اختيار بنود مستخلص المقاول: فواتير المقاول الظاهرة في كشف
    /// حساب المورد بالفترة والعميل/المشروع المختارين فيه، بندًا
    /// واحدًا أو أكثر، مع تحديد الكل/إلغاء التحديد وإجماليات
    /// المحدد لحظيًا، وخيارات تعليق الضمان (افتراضي 5%، صفر
    /// يلغيه) واسترداد الدفعة المقدمة والخصومات الأخرى/الضرائب
    /// بمبالغ اختيارية. النافذة اختيار فقط: لا تحفظ ولا ترحّل
    /// شيئًا، والإصدار يعيد البنود المختارة والخيارات لصفحة الكشف
    /// لبناء المستند وطباعته/تصديره بمسارات النواة القائمة.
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

        /// <summary>
        /// خيارات التعليق والاستقطاعات كما تحققت عند الإصدار
        /// (DialogResult = true)؛ قبلها الافتراضية.
        /// </summary>
        public SupplierExtractOptions Options { get; private set; }
            = SupplierExtractOptions.Default;

        private void Line_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SupplierExtractLine.IsSelected))
                UpdateTotals();
        }

        private void OptionsBox_TextChanged(object sender, TextChangedEventArgs e)
            => UpdateTotals();

        private bool TryReadOptions(out SupplierExtractOptions options,
            out string? error)
            => SupplierExtractLogic.TryParseOptions(
                RetentionPercentBox.Text,
                AdvanceRecoveryBox.Text,
                OtherDeductionsBox.Text,
                out options, out error);

        private void UpdateTotals()
        {
            // حدث تغيير نص الخانات قد ينطلق أثناء تحميل XAML قبل
            // اكتمال العناصر وإسناد البنود؛ الحارس لزمن الإنشاء
            // فقط حتى لا ينهار فتح النافذة.
            if (_lines == null || TotalsText == null || IssueButton == null)
                return;
            var totals = SupplierExtractLogic.Totals(_lines);
            string text =
                $"المحدد: {totals.Count} بند — " +
                $"إجمالي القيمة: {totals.Value:N2} ج.م — " +
                $"المدفوع سابقًا: {totals.Paid:N2} ج.م";
            if (totals.Count > 0)
            {
                if (TryReadOptions(out var options, out var error))
                {
                    var calculation = SupplierExtractLogic.Calculate(
                        SelectedLines, options);
                    if (options.RetentionPercent > 0m)
                        text +=
                            $" — تعليق {options.RetentionPercent:0.##}%: " +
                            $"{calculation.RetentionAmount:N2} ج.م";
                    text +=
                        $" — المستحق صرفه الآن: {calculation.DueNow:N2} ج.م";
                }
                else
                {
                    text += $" — ⚠ {error}";
                }
            }
            TotalsText.Text = text;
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
            if (!TryReadOptions(out var options, out var error))
            {
                MessageBox.Show(error, "مستخلص مقاول",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Options = options;
            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
            => DialogResult = false;
    }
}
