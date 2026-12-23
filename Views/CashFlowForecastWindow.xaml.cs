using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// شاشة التدفق النقدي المتوقع 30/60/90 (بند 9). الصلاحية
    /// في الخدمة (CashFlowForecastService) والشاشة تُخفى من
    /// مركز التقارير عمن لا يملكها؛ فتحها مباشرة بلا صلاحية
    /// يرفض برسالة ولا يعرض أرقامًا.
    /// </summary>
    public partial class CashFlowForecastWindow : Window
    {
        private sealed class Row
        {
            public CashFlowPlanItem Item { get; init; } = new();
            public string Title => Item.Title;
            public decimal Amount => Item.Amount;
            public string DirectionText =>
                Item.Direction == CashFlowDirection.Inflow
                    ? "وارد" : "صادر";
            public string DateText => Item.ExpectedDate.HasValue
                ? Item.ExpectedDate.Value.ToString("yyyy-MM-dd")
                  + (Item.IsSuggestedDate ? " (مقترح غير مثبت)" : "")
                : "غير مؤرخ";
            public string CertaintyText => Item.Certainty switch
            {
                CashFlowCertainty.Confirmed => "مؤكد",
                CashFlowCertainty.Possible => "محتمل",
                _ => "متوقع"
            };
            public string StateText => Item.IsExcluded
                ? $"مستبعد: {Item.ExcludeReason}"
                : Item.IsSuggestedDate
                    ? $"مقترح غير مثبت: {Item.SuggestionBasis}"
                    : Item.SourceKind == CashFlowForecastService.SourceManual
                        ? "يدوي"
                        : "مرشح من مصدر قائم";
        }

        private List<CashFlowPlanItem> _items = new();
        private CashFlowForecastResult? _lastResult;

        public CashFlowForecastWindow()
        {
            InitializeComponent();
            Loaded += (_, _) => Refresh();
        }

        private void Refresh()
        {
            try
            {
                using var context = new AppDbContext();
                _items = CashFlowForecastService.LoadItems(context);
                var (opening, custody, official) =
                    CashFlowForecastService.LoadOpening(context);
                decimal? safetyFloor = decimal.TryParse(
                    SafetyFloorBox.Text, out decimal floor)
                    ? floor : null;
                var result = CashFlowForecastLogic.Build(
                    _items, opening, custody, DateTime.Today,
                    ConfirmedOnlyCheck.IsChecked == true, safetyFloor);
                _lastResult = result;
                OpeningText.Text =
                    $"رصيد الخزينة الرسمي: {official:N2} ج.م — " +
                    $"نقد حر افتتاحي: {opening:N2} " +
                    $"(عهد منفصلة: {custody:N2}) — " +
                    $"أدنى رصيد: {result.LowestClosingBalance:N2} " +
                    $"في الفترة {result.LowestBucketLabel}";
                WarningsText.Text = string.Join(
                    Environment.NewLine, result.DataQualityWarnings);
                BucketsGrid.ItemsSource = result.Buckets;
                ItemsGrid.ItemsSource = _items
                    .OrderBy(i => i.ExpectedDate ?? DateTime.MaxValue)
                    .Select(i => new Row { Item = i })
                    .ToList();
            }
            catch (PermissionDeniedException ex)
            {
                MessageBox.Show(ex.Message, "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "تعذر تحميل التدفق النقدي المتوقع: " + ex.Message,
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private CashFlowPlanItem? SelectedItem() =>
            (ItemsGrid.SelectedItem as Row)?.Item;

        private void ItemsGrid_SelectionChanged(
            object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var item = SelectedItem();
            if (item == null)
                return;
            DatePickerBox.SelectedDate = item.ExpectedDate;
            ConfirmSuggestedCheck.IsChecked = false;
            ConfirmSuggestedCheck.IsEnabled = item.IsSuggestedDate;
            CertaintyCombo.SelectedIndex = (int)item.Certainty;
            ExcludeReasonBox.Text = item.ExcludeReason ?? string.Empty;
        }

        private void SaveSelected(bool exclude)
        {
            var item = SelectedItem();
            if (item == null)
            {
                MessageBox.Show("اختر بندًا أولًا.",
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                bool dateChanged = item.ExpectedDate?.Date
                    != DatePickerBox.SelectedDate?.Date;
                item.ExpectedDate = DatePickerBox.SelectedDate;
                item.ConfirmSuggestedDate =
                    ConfirmSuggestedCheck.IsChecked == true;
                // علامة «مقترح» تسقط بتغيير التاريخ فعلًا أو
                // بتأكيد صريح فقط — تغيير اليقين وحده لا
                // يؤكد تاريخًا لم يبص عليه المستخدم (سند 2111)
                if (dateChanged || item.ConfirmSuggestedDate)
                    item.IsSuggestedDate = false;
                item.Certainty = (CashFlowCertainty)Math.Max(
                    0, CertaintyCombo.SelectedIndex);
                item.IsExcluded = exclude;
                item.ExcludeReason = exclude
                    ? ExcludeReasonBox.Text.Trim() : null;
                using var context = new AppDbContext();
                CashFlowForecastService.SaveItem(context, item);
                Refresh();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveItem_Click(object sender, RoutedEventArgs e) =>
            SaveSelected(exclude: false);

        private void Exclude_Click(object sender, RoutedEventArgs e) =>
            SaveSelected(exclude: true);

        private void AddManual_Click(object sender, RoutedEventArgs e)
        {
            // بند يدوي بسيط: بيان ومبلغ من مربع سبب الاستبعاد
            // لا يليق؛ نطلبها برسالة إدخال مخصصة أدناه.
            var dialog = new CashFlowManualItemDialog { Owner = this };
            if (dialog.ShowDialog() != true || dialog.Item == null)
                return;
            try
            {
                using var context = new AppDbContext();
                CashFlowForecastService.SaveItem(context, dialog.Item);
                Refresh();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) =>
            Refresh();

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            // صلاحية تصدير صريحة وحدث في سجل التصدير، لا
            // كتابة ملف مباشرة (سند 2111)
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Export, this))
                return;
            if (_lastResult == null)
                Refresh();
            if (_lastResult == null)
                return;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "نص (*.txt)|*.txt",
                FileName = $"تدفق-نقدي-{DateTime.Today:yyyy-MM-dd}.txt"
            };
            var auditContext = new ExportAuditContext(
                ExportAuditAction.Export,
                "تقرير تدفق نقدي", "التدفق النقدي المتوقع 30/60/90");
            if (dialog.ShowDialog() != true)
            {
                ExportAuditRecorder.TryRecord(auditContext,
                    ExportAuditOutcome.Cancelled, "Txt", string.Empty);
                return;
            }
            var lines = new List<string>
            {
                "التدفق النقدي المتوقع 30/60/90 — TRIPLE.A",
                $"تاريخ التوليد: {_lastResult.GeneratedAt:yyyy-MM-dd}",
                $"نقد حر افتتاحي: {_lastResult.OpeningBalance:N2} — عهد منفصلة: {_lastResult.CustodyBalance:N2}",
                ""
            };
            foreach (var bucket in _lastResult.Buckets)
                lines.Add(
                    $"{bucket.Label}: وارد {bucket.Inflow:N2}، " +
                    $"صادر {bucket.Outflow:N2}، صافي {bucket.Net:N2}، " +
                    $"ختامي {bucket.ClosingBalance:N2}");
            lines.Add("");
            lines.Add($"غير مؤرخ/مقترح غير مثبت: {_lastResult.Undated.Count} بندًا");
            foreach (var item in _lastResult.Undated)
                lines.Add($"- {item.Title}: {item.Amount:N2}" +
                    (item.IsSuggestedDate
                        ? $" (مقترح {item.ExpectedDate:yyyy-MM-dd} — {item.SuggestionBasis})"
                        : ""));
            lines.Add($"فات تاريخه: {_lastResult.Overdue.Count} بندًا");
            lines.Add("");
            lines.AddRange(_lastResult.DataQualityWarnings);
            try
            {
                System.IO.File.WriteAllLines(
                    dialog.FileName, lines, System.Text.Encoding.UTF8);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(auditContext,
                    ExportAuditOutcome.Failure, "Txt",
                    dialog.FileName, error: ex.Message);
                MessageBox.Show("تعذر تصدير التقرير: " + ex.Message,
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ExportAuditRecorder.TryRecord(auditContext,
                ExportAuditOutcome.Success, "Txt", dialog.FileName);
            MessageBox.Show("اتصدّر التقرير.", "التدفق النقدي المتوقع",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Scenario_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                Refresh();
        }
    }
}
