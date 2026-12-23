using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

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
                : Item.SourceKind == CashFlowForecastService.SourceManual
                    ? "يدوي"
                    : "مرشح من مصدر قائم";
        }

        private List<CashFlowPlanItem> _items = new();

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
                var (opening, custody) =
                    CashFlowForecastService.LoadOpening(context);
                var result = CashFlowForecastLogic.Build(
                    _items, opening, custody, DateTime.Today,
                    ConfirmedOnlyCheck.IsChecked == true);
                OpeningText.Text =
                    $"الافتتاحي اليوم: {opening:N2} ج.م " +
                    $"(عهد منفصلة: {custody:N2}) — " +
                    $"أدنى رصيد: {result.LowestClosingBalance:N2} " +
                    $"في «{result.LowestBucketLabel}»";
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
                item.ExpectedDate = DatePickerBox.SelectedDate;
                // تاريخ يضبطه المستخدم بنفسه مثبت لا مقترح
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

        private void Scenario_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                Refresh();
        }
    }
}
