using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// شاشة التدفق النقدي المتوقع 30/60/90 (بند 9). الصلاحية
    /// في الخدمة (CashFlowForecastService) والشاشة تُخفى من
    /// مركز التقارير عمن لا يملكها؛ فتحها مباشرة بلا صلاحية
    /// يرفض برسالة ولا يعرض أرقامًا.
    /// </summary>
    public partial class CashFlowForecastWindowContent : ReportsAdminContentBase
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
        private bool _suppressSelectionChanged;

        public CashFlowForecastWindowContent()
        {
            InitializeComponent();
            SetUnsavedChangesTitle("ضبط بند التدفق النقدي");
            // بوابة مركبة مطابقة للمسار والخدمة: تقارير + سجلات
            // مالية، برسالة الرفض العربية القائمة.
            GuardPermissionOnLoad(
                () => CashFlowForecastService.CanView(
                    CurrentUser.LoggedInUser?.Role),
                () => "التدفق النقدي المتوقع متاح لمن له صلاحية التقارير والسجلات المالية معًا.");
            EnableDirtyTracking(source =>
                source is System.Windows.DependencyObject element
                && (DatePickerBox.IsAncestorOf(element)
                    || CertaintyCombo.IsAncestorOf(element)
                    || ConfirmSuggestedCheck.IsAncestorOf(element)
                    || ExcludeReasonBox.IsAncestorOf(element)
                    || element == DatePickerBox
                    || element == CertaintyCombo
                    || element == ConfirmSuggestedCheck
                    || element == ExcludeReasonBox));
            ApplyButtonPermissions();
            Loaded += (_, _) =>
            {
                if (CashFlowForecastService.CanView(
                        CurrentUser.LoggedInUser?.Role))
                    Refresh();
            };
        }

        public override void RefreshOnActivate()
        {
            ApplyButtonPermissions();
            if (CashFlowForecastService.CanView(
                    CurrentUser.LoggedInUser?.Role)
                && !HasUnsavedChanges)
                Refresh();
        }

        private void ApplyButtonPermissions()
        {
            bool canEdit = CashFlowForecastService.CanEdit(
                CurrentUser.LoggedInUser?.Role);
            SaveItemButton.IsEnabled = canEdit;
            ExcludeButton.IsEnabled = canEdit;
            AddManualButton.IsEnabled = canEdit;
            ExportButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Export);
        }

        // حفظ حارس المغادرة = حفظ ضبط البند بلا استبعاد؛
        // التجاهل يعيد تعبئة البند المحدد كما هو محفوظ.
        public override System.Threading.Tasks.Task<bool>
            SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(
                SaveSelected(exclude: false));

        public override void DiscardUnsavedChanges()
        {
            // إعادة تعبئة من القاعدة لا من كائن البند في الذاكرة:
            // حفظ فاشل قد يكون عدّل الكائن قبل رفض الخدمة،
            // والتجاهل يجب أن يعرض المحفوظ فعلًا. بلا تحديد
            // يُمسح نموذج الضبط للافتراضي.
            ResetTrackedDirty();
            if (SelectedItem() != null
                && CashFlowForecastService.CanView(
                    CurrentUser.LoggedInUser?.Role))
            {
                Refresh();
            }
            else
            {
                using (SuspendDirtyTracking())
                {
                    DatePickerBox.SelectedDate = null;
                    ConfirmSuggestedCheck.IsChecked = false;
                    CertaintyCombo.SelectedIndex = 0;
                    ExcludeReasonBox.Text = string.Empty;
                }
            }
            ResetTrackedDirty();
        }

        private void Refresh()
        {
            try
            {
                using var context = AppDbContextFactory.Default.CreateDbContext();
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
                // التحديث (تفعيل/سيناريو/بند يدوي/حفظ) لا يفقد
                // البند المحدد ولا يدهس ضبطًا متسخًا في النموذج:
                // يعيد التحديد نفسه، ولا يعيد التعبئة إلا نظيفًا.
                var selected = SelectedItem();
                var rows = _items
                    .OrderBy(i => i.ExpectedDate ?? DateTime.MaxValue)
                    .Select(i => new Row { Item = i })
                    .ToList();
                _suppressSelectionChanged = true;
                try
                {
                    ItemsGrid.ItemsSource = rows;
                    if (selected != null)
                        // المرشح غير المحفوظ معرفه يتجدد كل تحميل،
                        // فيُطابَق بمصدره؛ المحفوظ/اليدوي بمعرفه.
                        ItemsGrid.SelectedItem = rows.FirstOrDefault(
                            r => r.Item.Id == selected.Id
                                || (selected.SourceKey != null
                                    && r.Item.SourceKind
                                        == selected.SourceKind
                                    && r.Item.SourceKey
                                        == selected.SourceKey));
                }
                finally
                {
                    _suppressSelectionChanged = false;
                }
                if (!HasUnsavedChanges)
                    FillSelectedItem();
            }
            catch (PermissionDeniedException ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("تحميل التدفق النقدي المتوقع", ex),
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("تحميل التدفق النقدي المتوقع",
                        ex.InnerException ?? ex),
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private CashFlowPlanItem? SelectedItem() =>
            (ItemsGrid.SelectedItem as Row)?.Item;

        private void ItemsGrid_SelectionChanged(
            object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChanged)
                return;
            // تبديل البند أثناء ضبط غير محفوظ لا يفقده صامتًا:
            // تجاهل/بقاء، والبقاء يعيد التحديد السابق كما كان.
            if (HasUnsavedChanges
                && !SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                    HostWindow,
                    "يوجد ضبط بند تدفق نقدي لم يُحفظ. تجاهله والانتقال للبند المحدد؟",
                    "تغييرات غير محفوظة",
                    yesText: "نعم، تجاهل", noText: "لا، البقاء"))
            {
                _suppressSelectionChanged = true;
                try
                {
                    ItemsGrid.SelectedItem =
                        e.RemovedItems.Count > 0 ? e.RemovedItems[0] : null;
                }
                finally
                {
                    _suppressSelectionChanged = false;
                }
                return;
            }
            FillSelectedItem();
        }

        private void FillSelectedItem()
        {
            var item = SelectedItem();
            if (item == null)
                return;
            using (SuspendDirtyTracking())
            {
                DatePickerBox.SelectedDate = item.ExpectedDate;
                ConfirmSuggestedCheck.IsChecked = false;
                ConfirmSuggestedCheck.IsEnabled = item.IsSuggestedDate;
                CertaintyCombo.SelectedIndex = (int)item.Certainty;
                ExcludeReasonBox.Text = item.ExcludeReason ?? string.Empty;
            }
            ResetTrackedDirty();
        }

        private bool SaveSelected(bool exclude)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return false;
            var item = SelectedItem();
            if (item == null)
            {
                AppDialogs.Show("اختر بندًا أولًا.",
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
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
                using var context = AppDbContextFactory.Default.CreateDbContext();
                CashFlowForecastService.SaveItem(context, item);
                ResetTrackedDirty();
                Refresh();
                return true;
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("حفظ ضبط البند",
                        ex.InnerException ?? ex),
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private void SaveItem_Click(object sender, RoutedEventArgs e) =>
            SaveSelected(exclude: false);

        private void Exclude_Click(object sender, RoutedEventArgs e) =>
            SaveSelected(exclude: true);

        private void AddManual_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return;
            var dialog = new CashFlowManualItemDialog { Owner = HostWindow };
            if (dialog.ShowDialog() != true || dialog.Item == null)
                return;
            try
            {
                using var context = AppDbContextFactory.Default.CreateDbContext();
                CashFlowForecastService.SaveItem(context, dialog.Item);
                Refresh();
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("إضافة بند يدوي",
                        ex.InnerException ?? ex),
                    "التدفق النقدي المتوقع",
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
                    AppPermission.Export, HostWindow))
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
                AppDialogs.Show(
                    ArabicError.Format("تصدير تقرير التدفق النقدي",
                        ex.InnerException ?? ex),
                    "التدفق النقدي المتوقع",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ExportAuditRecorder.TryRecord(auditContext,
                ExportAuditOutcome.Success, "Txt", dialog.FileName);
            AppDialogs.Show("اتصدّر التقرير.", "التدفق النقدي المتوقع",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Scenario_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                Refresh();
        }
    }
}
