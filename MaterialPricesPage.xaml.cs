using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// أسعار خامات قابلة للتعديل (سعر ووحدة وتاريخ تحديث ومصدر اختياري)
    /// فوق دفتر الأسعار القائم price-book.json — بلا جدول قاعدة بيانات
    /// جديد وبلا أي سعر مخترع: البذور أسماء ووحدات بسعر فارغ حتى
    /// يدخله المستخدم. وتبويب حاسبة تسعير استرشادي لقطعة/مرحلة
    /// بكميات يدخلها المستخدم، بتنبيه صريح أنها ليست عرض سعر.
    /// </summary>
    public partial class MaterialPricesPage : Page
    {
        private readonly PriceBookService _priceBook = new();
        private List<PriceRow> _priceRows = new();
        private List<CalcRow> _calcRows = new();
        private MaterialPricingLogic.Result? _lastResult;
        private bool _loading;

        public MaterialPricesPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);
            EnableDirtyTracking();
            Reload();
            ResetTrackedDirty();
            ApplyButtonPermissions();
            ConfigureShellHosting(
                unsavedTitle: "أسعار الخامات",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () =>
                    System.Threading.Tasks.Task.FromResult(SaveForLeave()),
                discardUnsavedChanges: DiscardChanges,
                refreshOnActivate: RefreshOnActivate);
        }

        public bool HasUnsavedChanges => TrackedDirty;

        public bool CanManageSettings =>
            PermissionService.CanCurrentUser(AppPermission.ManageSettings);

        private bool RequireManageSettings() =>
            PermissionService.RequireOrWarn(
                AppPermission.ManageSettings, Window.GetWindow(this));

        private void ApplyButtonPermissions()
        {
            bool canManage = CanManageSettings;
            SaveItemButton.IsEnabled = canManage;
            AddItemButton.IsEnabled = canManage;
            DeleteItemButton.IsEnabled =
                canManage && SelectedRow?.Item.IsCustom == true;
        }

        public void RefreshOnActivate()
        {
            ApplyButtonPermissions();
            if (!HasUnsavedChanges)
            {
                Reload(SelectedRow?.Item.Key);
                ResetTrackedDirty();
            }
        }

        // حفظ حارس المغادرة: تعديل خامة محددة يُحفظ بمسار الزر؛
        // كميات الحاسبة وحدها لا تُحفظ أصلًا فلا ادعاء حفظ لها.
        private bool SaveForLeave()
        {
            if (SelectedRow != null && SaveItem())
                return true;
            if (SelectedRow == null)
            {
                Warn("كميات الحاسبة الاسترشادية لا تُحفظ. اختر التجاهل للمغادرة دونها، أو حدّد خامة واحفظ تعديلها أولًا.");
                return false;
            }
            return false;
        }

        private void DiscardChanges()
        {
            _loading = true;
            foreach (var row in _calcRows) row.QuantityText = "";
            _loading = false;
            Reload(SelectedRow?.Item.Key);
            ResetTrackedDirty();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // بلا تأكيد كلاسيكي جديد: حارس مغادرة Shell هو
            // الحارس مستضافًا، والكلاسيكي كما كان.
            NavigateToRouteOrClassicAction(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home,
                null, () => SettingsHomeNavigation.GoHome(this));
        }

        private sealed class PriceRow
        {
            public PriceBookService.PriceBookItem Item { get; init; } = new();
            public string NameAr => Item.NameAr;
            public string UnitAr => Item.UnitAr;
            public string PriceText => Item.LastPrice > 0
                ? Item.LastPrice.ToString("N2", CultureInfo.InvariantCulture)
                : "—";
            public string UpdatedText => Item.UpdatedText;
            public string SourceText => string.IsNullOrWhiteSpace(Item.Source)
                ? "—" : Item.Source;
            public string StatusText => Item.StatusText;
        }

        private sealed class CalcRow : INotifyPropertyChanged
        {
            private string _quantityText = "";
            private string _lineTotalText = "—";
            public PriceBookService.PriceBookItem Item { get; init; } = new();
            public Action? QuantityChanged { get; set; }
            public string NameAr => Item.NameAr;
            public string UnitAr => Item.UnitAr;
            public string PriceText => Item.LastPrice > 0
                ? Item.LastPrice.ToString("N2", CultureInfo.InvariantCulture)
                : "لا سعر بعد";
            public string UpdatedText => Item.UpdatedText;
            public string QuantityText
            {
                get => _quantityText;
                set
                {
                    if (_quantityText == value) return;
                    _quantityText = value ?? "";
                    OnPropertyChanged();
                    QuantityChanged?.Invoke();
                }
            }
            public string LineTotalText
            {
                get => _lineTotalText;
                set
                {
                    if (_lineTotalText == value) return;
                    _lineTotalText = value;
                    OnPropertyChanged();
                }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnPropertyChanged([CallerMemberName] string? name = null) =>
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private void Reload(string? selectKey = null)
        {
            _loading = true;
            try
            {
                var quantities = _calcRows
                    .Where(r => !string.IsNullOrWhiteSpace(r.QuantityText))
                    .ToDictionary(r => r.Item.Key, r => r.QuantityText);
                var items = _priceBook.GetAll().ToList();
                _priceRows = items.Select(i => new PriceRow { Item = i }).ToList();
                ApplySearch();
                _calcRows = items.Select(i => new CalcRow
                {
                    Item = i,
                    QuantityChanged = () =>
                    {
                        if (!_loading) MarkTrackedDirty();
                        Recalculate();
                    }
                }).ToList();
                foreach (var row in _calcRows)
                    if (quantities.TryGetValue(row.Item.Key, out string? q))
                        row.QuantityText = q;
                CalcGrid.ItemsSource = _calcRows;
                int priced = items.Count(i => i.LastPrice > 0);
                PricesStatusText.Text =
                    $"{items.Count} خامة — بسعر مدخل: {priced}، بلا سعر بعد: {items.Count - priced}";
                if (selectKey != null)
                {
                    var row = _priceRows.FirstOrDefault(r => r.Item.Key == selectKey);
                    if (row != null)
                    {
                        PricesGrid.SelectedItem = row;
                        PricesGrid.ScrollIntoView(row);
                    }
                }
            }
            finally { _loading = false; }
            FillFormFromSelection();
            Recalculate();
        }

        private void ApplySearch()
        {
            string q = (SearchBox.Text ?? "").Trim();
            PricesGrid.ItemsSource = q.Length == 0
                ? _priceRows
                : _priceRows.Where(r => r.NameAr.Contains(q,
                    StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loading) ApplySearch();
        }

        private PriceRow? SelectedRow => PricesGrid.SelectedItem as PriceRow;

        private void PricesGrid_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (!_loading) FillFormFromSelection();
        }

        private void FillFormFromSelection()
        {
            // تعبئة برمجية من التحديد ليست تعديل مستخدم.
            using var suspend = SuspendDirtyTracking();
            var item = SelectedRow?.Item;
            NameBox.Text = item?.NameAr ?? "";
            UnitBox.Text = item?.UnitAr ?? "";
            PriceBox.Text = item is { LastPrice: > 0 }
                ? item.LastPrice.ToString("0.####", CultureInfo.InvariantCulture)
                : "";
            SourceBox.Text = item?.Source ?? "";
            UpdatedDatePicker.SelectedDate =
                item is { UpdatedAt: var d } && d != default ? d : DateTime.Today;
            DeleteItemButton.IsEnabled =
                CanManageSettings && item?.IsCustom == true;
        }

        private bool TryReadForm(out string name, out string unit,
            out double price, out string source, out DateTime? updatedAt)
        {
            name = (NameBox.Text ?? "").Trim();
            unit = (UnitBox.Text ?? "").Trim();
            source = (SourceBox.Text ?? "").Trim();
            price = 0;
            updatedAt = UpdatedDatePicker.SelectedDate;
            if (name.Length == 0 || unit.Length == 0)
            {
                Warn("اكتب اسم الخامة ووحدتها أولًا.");
                return false;
            }
            if (!MaterialPricingLogic.TryParseDecimal(PriceBox.Text,
                    out decimal parsed, emptyIsZero: true) || parsed < 0)
            {
                Warn("السعر غير صحيح: اكتب رقمًا موجبًا أو اتركه فارغًا إن لم يُدخل سعر بعد.");
                PriceBox.Focus();
                return false;
            }
            price = (double)parsed;
            if (price > 0 && updatedAt.HasValue &&
                updatedAt.Value.Date > DateTime.Today)
            {
                Warn("تاريخ تحديث السعر لا يكون في المستقبل.");
                return false;
            }
            return true;
        }

        private void SaveItem_Click(object sender, RoutedEventArgs e)
        {
            SaveItem();
        }

        private bool SaveItem()
        {
            if (!RequireManageSettings()) return false;
            var item = SelectedRow?.Item;
            if (item == null)
            {
                Warn("اختر خامة من الجدول أولًا، أو استخدم «إضافة كخامة جديدة».");
                return false;
            }
            if (!TryReadForm(out string name, out string unit,
                    out double price, out string source, out DateTime? updatedAt))
                return false;
            if (!_priceBook.UpdateItem(item.Key, name, unit, price, source,
                    price > 0 ? updatedAt ?? DateTime.Today : null))
            {
                Warn("تعذّر الحفظ: تحقق من الصلاحية والبيانات ثم أعد المحاولة.");
                return false;
            }
            Reload(item.Key);
            ResetTrackedDirty();
            ToastNotificationWindow.ShowSuccess("أسعار الخامات",
                price > 0
                    ? $"حُفظ سعر «{name}» بتاريخ تحديثه ومصدره."
                    : $"حُفظ «{name}» بلا سعر — لن يدخل التسعير حتى يُدخل سعره.");
            return true;
        }

        private void AddItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (!TryReadForm(out string name, out string unit,
                    out double price, out string source, out DateTime? updatedAt))
                return;
            bool duplicate = _priceBook.GetAll().Any(i =>
                string.Equals(i.NameAr.Trim(), name,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(i.UnitAr.Trim(), unit,
                    StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                Warn($"«{name}» ({unit}) موجودة أصلًا — عدّل سعرها من الجدول بدل تكرارها.");
                return;
            }
            var created = _priceBook.AddCustomItem(name, unit, price, source,
                price > 0 ? updatedAt ?? DateTime.Today : null);
            if (created == null)
            {
                Warn("تعذّرت الإضافة: تحقق من الصلاحية والبيانات ثم أعد المحاولة.");
                return;
            }
            SearchBox.Text = "";
            Reload(created.Key);
            ToastNotificationWindow.ShowSuccess("أسعار الخامات",
                $"أُضيفت «{name}» إلى قائمة الخامات.");
        }

        private void DeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            var item = SelectedRow?.Item;
            if (item == null) { Warn("اختر الخامة المخصصة أولًا."); return; }
            if (!item.IsCustom)
            {
                Warn("البنود الأساسية لا تُحذف؛ صفّر سعرها إن لم تستخدمها.");
                return;
            }
            var answer = MessageBox.Show(
                $"حذف «{item.NameAr}» ({item.UnitAr}) من قائمة الخامات؟",
                "أسعار الخامات", MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            if (!_priceBook.DeleteCustomItem(item.Key))
            {
                Warn("تعذّر الحذف: تحقق من الصلاحية ثم أعد المحاولة.");
                return;
            }
            Reload();
        }

        private void CalcInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loading) Recalculate();
        }

        private void Calculate_Click(object sender, RoutedEventArgs e) =>
            Recalculate();

        private void ClearQuantities_Click(object sender, RoutedEventArgs e)
        {
            _loading = true;
            foreach (var row in _calcRows) row.QuantityText = "";
            _loading = false;
            Recalculate();
        }

        private void Recalculate()
        {
            if (CalcSummaryText == null) return;
            var problems = new List<string>();
            decimal contingency = ParseOptional(ContingencyBox.Text,
                "نسبة الاحتياطي/الهالك", problems);
            decimal other = ParseOptional(OtherCostsBox.Text,
                "المصروفات الأخرى", problems);
            decimal? area = null;
            if (!string.IsNullOrWhiteSpace(AreaBox.Text))
            {
                if (MaterialPricingLogic.TryParseDecimal(AreaBox.Text,
                        out decimal parsedArea) && parsedArea > 0)
                    area = parsedArea;
                else
                    problems.Add("المساحة غير صحيحة: اكتب رقمًا أكبر من صفر أو اتركها فارغة.");
            }

            var lines = new List<MaterialPricingLogic.LineInput>();
            foreach (var row in _calcRows)
            {
                row.LineTotalText = "—";
                if (string.IsNullOrWhiteSpace(row.QuantityText)) continue;
                if (!MaterialPricingLogic.TryParseDecimal(row.QuantityText,
                        out decimal qty))
                {
                    problems.Add($"كمية «{row.NameAr}» غير صحيحة.");
                    continue;
                }
                lines.Add(new MaterialPricingLogic.LineInput(
                    row.Item.Key, row.Item.NameAr, row.Item.UnitAr,
                    (decimal)row.Item.LastPrice, qty,
                    row.Item.UpdatedAt == default ? null : row.Item.UpdatedAt,
                    row.Item.IsSeed && row.Item.LastPrice > 0,
                    row.Item.Source ?? ""));
            }

            if (problems.Count > 0)
            {
                _lastResult = null;
                CalcSummaryText.Text =
                    "راجع الإدخال أولًا — لا إجمالي حتى تصح القيم.";
                CalcWarningsText.Text = string.Join("\n",
                    problems.Select(p => "• " + p));
                return;
            }

            var result = MaterialPricingLogic.Calculate(
                lines, contingency, other, area);
            _lastResult = result;
            foreach (var line in result.Lines)
            {
                var row = _calcRows.FirstOrDefault(
                    r => r.Item.Key == line.Input.Key);
                if (row != null)
                    row.LineTotalText = line.Input.UnitPrice > 0
                        ? line.LineTotal.ToString("N2",
                            CultureInfo.InvariantCulture)
                        : "بلا سعر";
            }

            if (result.Lines.Count == 0)
            {
                CalcSummaryText.Text =
                    "أدخل كمية لبند واحد على الأقل ليظهر التسعير الاسترشادي فورًا.";
                CalcWarningsText.Text = MaterialPricingLogic.Disclaimer;
                return;
            }

            string summary =
                $"إجمالي الخامات: {Money(result.Subtotal)} ج.م";
            if (result.ContingencyPercent > 0)
                summary += $" + احتياطي/هالك {result.ContingencyPercent:0.####}% " +
                           $"({Money(result.ContingencyAmount)} ج.م)";
            if (result.OtherCosts > 0)
                summary += $" + مصروفات أخرى {Money(result.OtherCosts)} ج.م";
            summary += $"\nالإجمالي الاسترشادي: {Money(result.GrandTotal)} ج.م";
            if (result.PerSqm.HasValue)
                summary += $" — للمتر المربع: {Money(result.PerSqm.Value)} ج.م/م²";
            if (!result.IsComplete)
                summary += "\n⚠ النتيجة ناقصة: بنود بلا سعر أو مشاكل إدخال — " +
                           "لا تعتمد الإجمالي قبل استكمالها.";
            CalcSummaryText.Text = summary;

            var notes = result.Warnings.Concat(result.Problems)
                .Select(w => "• " + w).ToList();
            notes.Add(MaterialPricingLogic.Disclaimer);
            CalcWarningsText.Text = string.Join("\n", notes);
        }

        private static decimal ParseOptional(string? text, string label,
            List<string> problems)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0m;
            if (MaterialPricingLogic.TryParseDecimal(text, out decimal value) &&
                value >= 0)
                return value;
            problems.Add($"{label} غير صحيحة: اكتب رقمًا موجبًا أو اتركها فارغة.");
            return 0m;
        }

        private void CopySummary_Click(object sender, RoutedEventArgs e)
        {
            Recalculate();
            if (_lastResult == null || _lastResult.Lines.Count == 0)
            {
                Warn("أدخل كميات صحيحة أولًا حتى يوجد ملخص يُنسخ.");
                return;
            }
            string text = MaterialPricingLogic.BuildSummary(
                CalcTitleBox.Text, _lastResult);
            try
            {
                Clipboard.SetText(text);
                ToastNotificationWindow.ShowSuccess("تسعير استرشادي",
                    "نُسخ الملخص — وفيه تنبيه أنه استرشادي لا عرض سعر.");
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "نسخ الملخص", ex);
            }
        }

        private static string Money(decimal v) =>
            v.ToString("N2", CultureInfo.InvariantCulture);

        private void Warn(string message) => MessageBox.Show(message,
            "أسعار الخامات والتسعير الاسترشادي",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
