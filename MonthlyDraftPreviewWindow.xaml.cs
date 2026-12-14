using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// [بند 16] معاينة مسودة شهرية قبل أي إدخال: اختيار وتعديل
    /// لكل صف، حظر المكرر/المدفوع ظاهر في عمود الحالة، ولا إدخال
    /// إلا بتأكيد صريح هنا ثم إدخال المستدعي بالنموذج الأصلي.
    /// إغلاق النافذة بعد تعديل يسأل عن إلغاء المسودة (حارس
    /// تغييرات المعاينة) حتى لا تضيع تعديلات بضغطة خطأ.
    /// </summary>
    public partial class MonthlyDraftPreviewWindow : Window
    {
        private readonly List<MonthlyDraftRow> _rows;
        private readonly IReadOnlyList<OfficeExpense> _existingInTargetMonth;
        private readonly MonthlyDraftKind _kind;
        private readonly Func<IReadOnlyList<MonthlyDraftRow>, List<string>> _balanceWarnings;
        private bool _dirty;
        private bool _confirmed;
        private bool _refreshing;

        public string[] PaymentMethods => MonthlyDraftService.PaymentMethods;

        public MonthlyDraftPreviewWindow(
            string title,
            string subtitle,
            List<MonthlyDraftRow> rows,
            IReadOnlyList<OfficeExpense> existingInTargetMonth,
            MonthlyDraftKind kind,
            Func<IReadOnlyList<MonthlyDraftRow>, List<string>> balanceWarnings)
        {
            InitializeComponent();
            DataContext = this;
            Title = title;
            TitleText.Text = title;
            SubtitleText.Text = subtitle;
            _rows = rows;
            _existingInTargetMonth = existingInTargetMonth;
            _kind = kind;
            _balanceWarnings = balanceWarnings;
            // الفئة ثابتة في المسودتين (تغييرها يكسر كشف التكرار/
            // الراتب)، ومستلم الراتب اسم الموظف ثابت للسبب نفسه؛
            // التعديل في الوصف والمبلغ والتاريخ وطريقة الدفع
            // (والمستلم في تكرار المصروفات).
            if (kind == MonthlyDraftKind.Salary)
                ReceiverColumn.IsReadOnly = true;
            DraftGrid.ItemsSource = _rows;
            foreach (var row in _rows)
                row.PropertyChanged += Row_PropertyChanged;
            UpdateSummary();
        }

        private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_refreshing) return;
            // تغيّرات الحالة/الحظر ناتجة عن إعادة الفحص نفسها، لا تعديل مستخدم
            if (e.PropertyName is nameof(MonthlyDraftRow.StatusText)
                or nameof(MonthlyDraftRow.IsBlocked)
                or nameof(MonthlyDraftRow.CanSelect))
                return;
            _dirty = true;
            if (e.PropertyName is nameof(MonthlyDraftRow.Description)
                or nameof(MonthlyDraftRow.Amount)
                or nameof(MonthlyDraftRow.Category)
                or nameof(MonthlyDraftRow.Receiver)
                or nameof(MonthlyDraftRow.PaymentMethod))
            {
                RefreshFlags();
            }
            UpdateSummary();
        }

        private void RefreshFlags()
        {
            _refreshing = true;
            try
            {
                MonthlyDraftService.RefreshDuplicateFlags(
                    _rows, _existingInTargetMonth, _kind);
            }
            finally
            {
                _refreshing = false;
            }
        }

        private void UpdateSummary()
        {
            var selected = _rows.Where(r => r.IsSelected).ToList();
            int blocked = _rows.Count(r => r.IsBlocked);
            SelectionSummaryText.Text =
                $"المختار للإدخال: {selected.Count} صف — الإجمالي {selected.Sum(r => r.Amount):N2} ج.م" +
                (blocked > 0 ? $"  •  محظور: {blocked}" : string.Empty);
            ConfirmButton.IsEnabled = selected.Count > 0;
        }

        private void DraftGrid_CellEditEnding(
            object sender, DataGridCellEditEndingEventArgs e)
        {
            // التعديل النصي يصل للصف عند انتهاء التحرير؛ إعادة الفحص
            // بعدها مباشرة حتى تظهر حالة التكرار الجديدة
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshFlags();
                UpdateSummary();
            }));
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            DraftGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            DraftGrid.CommitEdit(DataGridEditingUnit.Row, true);
            RefreshFlags();
            UpdateSummary();

            var errors = MonthlyDraftService.ValidateSelection(_rows);
            if (errors.Count > 0)
            {
                MessageBox.Show(string.Join("\n", errors),
                    "لا يمكن الإدخال بعد", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var selected = _rows.Where(r => r.IsSelected).ToList();
            var warnings = _balanceWarnings(_rows);
            string message =
                $"سيُدخل {selected.Count} صف بإجمالي {selected.Sum(r => r.Amount):N2} ج.م " +
                "مصروفاتٍ بمرايا خزينة كالحفظ العادي.\n\n" +
                string.Join("\n", selected.Select(r =>
                    $"• {r.Description} — {r.Amount:N2} ج.م — {r.Date:yyyy-MM-dd} — {r.PaymentMethod}"));
            if (warnings.Count > 0)
                message += "\n\n⚠️ رصيد غير كافٍ:\n" + string.Join("\n", warnings) +
                           "\nسيُسجَّل رغم ذلك إن وافقت (كما في الحفظ الفردي).";
            message += "\n\nهل تؤكد الإدخال؟";

            if (MessageBox.Show(message, "تأكيد صريح قبل الإدخال",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            _confirmed = true;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_dirty && !_confirmed && DialogResult != false)
            {
                var answer = MessageBox.Show(
                    "عدّلت في المسودة ولم تُدخلها. إلغاء المسودة وإغلاق المعاينة؟",
                    "مسودة غير مُدخلة", MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                    e.Cancel = true;
            }
            base.OnClosing(e);
        }
    }
}
