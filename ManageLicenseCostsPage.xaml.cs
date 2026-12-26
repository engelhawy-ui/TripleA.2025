using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// إدارة تكاليف التراخيص المرنة: مدن وأنشطة حرة، وجدول أسعار
    /// يربط مدينة+نشاط+بند بسعر وتاريخ سريان، ونسخ أسعار مدينة
    /// لأخرى. لا حذف: التعطيل فقط حتى لا تنكسر بيانات قديمة.
    /// </summary>
    public partial class ManageLicenseCostsPage : Page
    {
        private AppDbContext _context => DbContextManager.GetSharedContext();
        private int _editingPriceId;
        private int _editingCityId;
        private int _editingActivityId;
        private bool _addingPrice, _addingCity, _addingActivity;

        private sealed class PriceRow
        {
            public LicenseCostItem Item { get; set; } = new();
            public string CityName { get; set; } = string.Empty;
            public string ActivityName { get; set; } = string.Empty;
            public string StatusText => Item.IsActiveOrDefault ? "فعّال" : "معطّل";
        }

        public ManageLicenseCostsPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);
            EnableDirtyTracking();
            LoadAll();
            LoadIndicativeSettings();
            SetPriceFormEnabled(false);
            CityNameTextBox.IsReadOnly = true;
            ActivityNameTextBox.IsReadOnly = true;
            ResetTrackedDirty();
            ApplyButtonPermissions();
            ConfigureShellHosting(
                unsavedTitle: "تكاليف التراخيص",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () =>
                    System.Threading.Tasks.Task.FromResult(SaveForLeave()),
                discardUnsavedChanges: DiscardChanges,
                refreshOnActivate: RefreshOnActivate);
        }

        public bool HasUnsavedChanges => TrackedDirty;

        /// <summary>صلاحية إدارة الإعدادات لأزرار الصفحة.</summary>
        public bool CanManageSettings =>
            PermissionService.CanCurrentUser(AppPermission.ManageSettings);

        private bool RequireManageSettings() =>
            PermissionService.RequireOrWarn(
                AppPermission.ManageSettings, Window.GetWindow(this));

        private void ApplyButtonPermissions()
        {
            bool canManage = CanManageSettings;
            AddPriceButton.IsEnabled = canManage;
            EditPriceButton.IsEnabled = canManage;
            TogglePriceButton.IsEnabled = canManage;
            CopyCityPricesButton.IsEnabled = canManage;
            SaveCityButton.IsEnabled = canManage;
            SaveActivityButton.IsEnabled = canManage;
            SaveIndicativeButton.IsEnabled = canManage;
            ResetIndicativeButton.IsEnabled = canManage;
        }

        public void RefreshOnActivate()
        {
            ApplyButtonPermissions();
            if (!HasUnsavedChanges)
            {
                using (SuspendDirtyTracking())
                {
                    LoadAll();
                    LoadIndicativeSettings();
                }
                ResetTrackedDirty();
            }
        }

        // حفظ حارس المغادرة بحسب النموذج المفتوح: سعر مفعّل،
        // ثم مدينة/نشاط في تحرير، ثم التكاليف الاسترشادية.
        private bool SaveForLeave()
        {
            if (SavePriceButton.IsEnabled)
                return SavePrice();
            if (!CityNameTextBox.IsReadOnly)
                return SaveCity();
            if (!ActivityNameTextBox.IsReadOnly)
                return SaveActivity();
            return SaveIndicative();
        }

        private void DiscardChanges()
        {
            using (SuspendDirtyTracking())
            {
                SetPriceFormEnabled(false);
                CityNameTextBox.Text = string.Empty;
                CityNameTextBox.IsReadOnly = true;
                ActivityNameTextBox.Text = string.Empty;
                ActivityNameTextBox.IsReadOnly = true;
                LoadAll();
                LoadIndicativeSettings();
            }
            ResetTrackedDirty();
        }

        private List<LicenseCity> Cities() =>
            _context.LicenseCities.AsNoTracking().OrderBy(c => c.Name).ToList();
        private List<LicenseActivity> Activities() =>
            _context.LicenseActivities.AsNoTracking().OrderBy(a => a.Name).ToList();

        private void LoadAll()
        {
            var cities = Cities();
            var activities = Activities();
            var cityNames = cities.ToDictionary(c => c.Id, c => c.Name);
            var activityNames = activities.ToDictionary(a => a.Id, a => a.Name);
            PricesDataGrid.ItemsSource = _context.LicenseCostItems.AsNoTracking()
                .OrderBy(i => i.LicenseCityId).ThenBy(i => i.LicenseActivityId)
                .ThenBy(i => i.ItemName).ThenByDescending(i => i.EffectiveFrom)
                .ToList()
                .Select(i => new PriceRow
                {
                    Item = i,
                    CityName = i.LicenseCityId.HasValue && cityNames.TryGetValue(i.LicenseCityId.Value, out var cn) ? cn : "—",
                    ActivityName = i.LicenseActivityId.HasValue && activityNames.TryGetValue(i.LicenseActivityId.Value, out var an) ? an : "—"
                }).ToList();
            CitiesDataGrid.ItemsSource = cities;
            ActivitiesDataGrid.ItemsSource = activities;
            foreach (var combo in new[] { PriceCityComboBox, CopySourceCityComboBox, CopyTargetCityComboBox })
                combo.ItemsSource = cities.Where(c => c.IsActive).ToList();
            PriceActivityComboBox.ItemsSource = activities.Where(a => a.IsActive).ToList();
            ItemNameComboBox.ItemsSource = _context.LicenseCostItems.AsNoTracking()
                .Select(i => i.ItemName).Distinct().OrderBy(n => n).ToList();
        }

        private PriceRow? SelectedPrice => PricesDataGrid.SelectedItem as PriceRow;

        private void SetPriceFormEnabled(bool enabled)
        {
            PriceCityComboBox.IsEnabled = enabled;
            PriceActivityComboBox.IsEnabled = enabled;
            ItemNameComboBox.IsEnabled = enabled;
            UnitPriceTextBox.IsReadOnly = !enabled;
            EffectiveFromDatePicker.IsEnabled = enabled;
            PriceActiveCheckBox.IsEnabled = enabled;
            SavePriceButton.IsEnabled = enabled && CanManageSettings;
        }

        private void AddPrice_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            LoadAll();
            _addingPrice = true;
            _editingPriceId = 0;
            PriceCityComboBox.SelectedItem = LicensePricingService.FindDefaultCity(
                (PriceCityComboBox.ItemsSource as IEnumerable<LicenseCity>)
                    ?? Enumerable.Empty<LicenseCity>());
            PriceActivityComboBox.SelectedItem = (PriceActivityComboBox.ItemsSource as IEnumerable<LicenseActivity>)?
                .FirstOrDefault(a => LicensePricingService.SameName(a.Name, LicensePricingService.DefaultActivityName));
            ItemNameComboBox.Text = string.Empty;
            UnitPriceTextBox.Text = string.Empty;
            EffectiveFromDatePicker.SelectedDate = DateTime.Today;
            PriceActiveCheckBox.IsChecked = true;
            SetPriceFormEnabled(true);
        }

        private void EditPrice_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (SelectedPrice == null)
            {
                MessageBox.Show("اختر صف سعر لتعديله.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var item = SelectedPrice.Item;
            _addingPrice = false;
            _editingPriceId = item.Id;
            // مدينة/نشاط معطّلان يبقيان ظاهرين عند تعديل سعرهما
            PriceCityComboBox.ItemsSource = Cities()
                .Where(c => c.IsActive || c.Id == item.LicenseCityId).ToList();
            PriceActivityComboBox.ItemsSource = Activities()
                .Where(a => a.IsActive || a.Id == item.LicenseActivityId).ToList();
            PriceCityComboBox.SelectedItem = (PriceCityComboBox.ItemsSource as IEnumerable<LicenseCity>)?
                .FirstOrDefault(c => c.Id == item.LicenseCityId);
            PriceActivityComboBox.SelectedItem = (PriceActivityComboBox.ItemsSource as IEnumerable<LicenseActivity>)?
                .FirstOrDefault(a => a.Id == item.LicenseActivityId);
            ItemNameComboBox.Text = item.ItemName;
            UnitPriceTextBox.Text = DecimalText.FormatLossless(item.UnitPrice);
            EffectiveFromDatePicker.SelectedDate = item.EffectiveFromOrDefault;
            PriceActiveCheckBox.IsChecked = item.IsActiveOrDefault;
            SetPriceFormEnabled(true);
        }

        private void SavePrice_Click(object sender, RoutedEventArgs e)
        {
            SavePrice();
        }

        private bool SavePrice()
        {
            if (!RequireManageSettings()) return false;
            if (PriceCityComboBox.SelectedItem is not LicenseCity city
                || PriceActivityComboBox.SelectedItem is not LicenseActivity activity
                || string.IsNullOrWhiteSpace(ItemNameComboBox.Text)
                || !decimal.TryParse(UnitPriceTextBox.Text, out decimal price) || price < 0
                || EffectiveFromDatePicker.SelectedDate == null)
            {
                MessageBox.Show("اختر المدينة والنشاط، واكتب البند وسعرًا صحيحًا غير سالب وتاريخ السريان.",
                    "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            var candidate = new LicenseCostItem
            {
                ItemName = ItemNameComboBox.Text.Trim(),
                UnitPrice = price,
                LicenseCityId = city.Id,
                LicenseActivityId = activity.Id,
                EffectiveFrom = EffectiveFromDatePicker.SelectedDate.Value.Date,
                IsActive = PriceActiveCheckBox.IsChecked == true,
                LastUpdated = DateTime.Now
            };
            var all = _context.LicenseCostItems.AsNoTracking().ToList();
            if (LicensePricingService.IsDuplicateCombination(all, candidate, _editingPriceId))
            {
                MessageBox.Show("نفس التركيبة موجودة بالفعل: مدينة + نشاط + بند + تاريخ سريان. " +
                    "غيّر تاريخ السريان لسعر جديد، أو عدّل الصف الموجود.",
                    "تركيبة مكررة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                if (_addingPrice)
                {
                    _context.LicenseCostItems.Add(candidate);
                }
                else
                {
                    var row = _context.LicenseCostItems.Find(_editingPriceId);
                    if (row == null) return false;
                    row.ItemName = candidate.ItemName;
                    row.UnitPrice = candidate.UnitPrice;
                    row.LicenseCityId = candidate.LicenseCityId;
                    row.LicenseActivityId = candidate.LicenseActivityId;
                    row.EffectiveFrom = candidate.EffectiveFrom;
                    row.IsActive = candidate.IsActive;
                    row.LastUpdated = DateTime.Now;
                }
                SaveFailureCleanup.SaveChangesOrClear(_context);
                using (SuspendDirtyTracking())
                    LoadAll();
                SetPriceFormEnabled(false);
                ResetTrackedDirty();
                MessageBox.Show("تم حفظ السعر.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("حفظ السعر", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void TogglePrice_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (SelectedPrice == null)
            {
                MessageBox.Show("اختر صف سعر أولًا.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                var row = _context.LicenseCostItems.Find(SelectedPrice.Item.Id);
                if (row == null) return;
                row.IsActive = !row.IsActiveOrDefault;
                row.LastUpdated = DateTime.Now;
                SaveFailureCleanup.SaveChangesOrClear(_context);
                LoadAll();
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر تغيير حالة السعر", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelPrice_Click(object sender, RoutedEventArgs e) => SetPriceFormEnabled(false);

        private void CopyCityPrices_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (CopySourceCityComboBox.SelectedItem is not LicenseCity source
                || CopyTargetCityComboBox.SelectedItem is not LicenseCity target)
            {
                MessageBox.Show("اختر مدينة المصدر ومدينة الهدف.", "بيانات ناقصة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (source.Id == target.Id)
            {
                MessageBox.Show("مدينة المصدر والهدف واحدة؛ اختر مدينة هدف مختلفة.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var all = _context.LicenseCostItems.AsNoTracking().ToList();
            var report = LicensePricingService.AnalyzeCopyCityPrices(
                all, source.Id, target.Id, DateTime.Today);
            var planned = report.Planned;
            string futureNote = report.FutureSourceItems > 0
                ? $"\nتنبيه: في المصدر {report.FutureSourceItems} بندًا أحدث أسعاره " +
                  "مستقبلية السريان؛ النسخ يأخذ الساري اليوم فقط فلن تصل " +
                  "الأسعار المستقبلية إلى الهدف بهذا النسخ."
                : string.Empty;
            if (planned.Count == 0)
            {
                MessageBox.Show("لا توجد أسعار جديدة للنسخ: إما المصدر بلا أسعار سارية، أو الهدف عنده نفس التركيبات."
                    + futureNote,
                    "نسخ الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string shadowedNote = report.ShadowedPlannedItems > 0
                ? $"\nتنبيه: {report.ShadowedPlannedItems} من الأسعار المنسوخة مظللة في الهدف " +
                  "بأسعار أحدث سريانًا لنفس النشاط والبند، فلن تكون هي السارية اليوم."
                : string.Empty;
            if ((futureNote.Length > 0 || shadowedNote.Length > 0)
                && !SafeConfirm.Ask(
                    $"نسخ {planned.Count} سعرًا من «{source.Name}» إلى «{target.Name}»؟"
                    + futureNote + shadowedNote,
                    "نسخ الأسعار", yesText: "نعم، انسخ"))
                return;
            try
            {
                _context.LicenseCostItems.AddRange(planned);
                SaveFailureCleanup.SaveChangesOrClear(_context);
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر نسخ الأسعار", ex.InnerException ?? ex),
                    "نسخ الأسعار", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            LoadAll();
            MessageBox.Show($"تم نسخ {planned.Count} سعرًا من «{source.Name}» إلى «{target.Name}».",
                "نسخ الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void AddCity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            _addingCity = true; _editingCityId = 0;
            CityNameTextBox.Text = string.Empty; CityNameTextBox.IsReadOnly = false;
            CityNameTextBox.Focus();
        }
        private void EditCity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (CitiesDataGrid.SelectedItem is not LicenseCity city)
            {
                MessageBox.Show("اختر مدينة لتعديلها.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _addingCity = false; _editingCityId = city.Id;
            CityNameTextBox.Text = city.Name; CityNameTextBox.IsReadOnly = false;
        }
        private void SaveCity_Click(object sender, RoutedEventArgs e)
        {
            SaveCity();
        }

        private bool SaveCity()
        {
            if (!RequireManageSettings()) return false;
            string name = CityNameTextBox.Text.Trim();
            if (name.Length == 0) return false;
            if (_context.LicenseCities.AsNoTracking().Any(c => c.Id != _editingCityId
                    && LicensePricingService.SameName(c.Name, name)))
            {
                MessageBox.Show("مدينة بهذا الاسم موجودة بالفعل.", "مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                if (_addingCity)
                    _context.LicenseCities.Add(new LicenseCity { Name = name, IsActive = true, LastUpdated = DateTime.Now });
                else
                {
                    var city = _context.LicenseCities.Find(_editingCityId);
                    if (city == null) return false;
                    city.Name = name; city.LastUpdated = DateTime.Now;
                }
                SaveFailureCleanup.SaveChangesOrClear(_context);
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر حفظ المدينة", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            CityNameTextBox.IsReadOnly = true;
            using (SuspendDirtyTracking())
                LoadAll();
            ResetTrackedDirty();
            return true;
        }
        private void ToggleCity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (CitiesDataGrid.SelectedItem is not LicenseCity selected) return;
            try
            {
                var city = _context.LicenseCities.Find(selected.Id);
                if (city == null) return;
                city.IsActive = !city.IsActive; city.LastUpdated = DateTime.Now;
                SaveFailureCleanup.SaveChangesOrClear(_context);
                LoadAll();
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر تغيير حالة المدينة", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void CancelCity_Click(object sender, RoutedEventArgs e)
        {
            CityNameTextBox.Text = string.Empty; CityNameTextBox.IsReadOnly = true;
        }

        private void AddActivity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            _addingActivity = true; _editingActivityId = 0;
            ActivityNameTextBox.Text = string.Empty; ActivityNameTextBox.IsReadOnly = false;
            ActivityNameTextBox.Focus();
        }
        private void EditActivity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (ActivitiesDataGrid.SelectedItem is not LicenseActivity activity)
            {
                MessageBox.Show("اختر نشاطًا لتعديله.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _addingActivity = false; _editingActivityId = activity.Id;
            ActivityNameTextBox.Text = activity.Name; ActivityNameTextBox.IsReadOnly = false;
        }
        private void SaveActivity_Click(object sender, RoutedEventArgs e)
        {
            SaveActivity();
        }

        private bool SaveActivity()
        {
            if (!RequireManageSettings()) return false;
            string name = ActivityNameTextBox.Text.Trim();
            if (name.Length == 0) return false;
            if (_context.LicenseActivities.AsNoTracking().Any(a => a.Id != _editingActivityId
                    && LicensePricingService.SameName(a.Name, name)))
            {
                MessageBox.Show("نشاط بهذا الاسم موجود بالفعل.", "مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                if (_addingActivity)
                    _context.LicenseActivities.Add(new LicenseActivity { Name = name, IsActive = true, LastUpdated = DateTime.Now });
                else
                {
                    var activity = _context.LicenseActivities.Find(_editingActivityId);
                    if (activity == null) return false;
                    activity.Name = name; activity.LastUpdated = DateTime.Now;
                }
                SaveFailureCleanup.SaveChangesOrClear(_context);
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر حفظ النشاط", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            ActivityNameTextBox.IsReadOnly = true;
            using (SuspendDirtyTracking())
                LoadAll();
            ResetTrackedDirty();
            return true;
        }
        private void ToggleActivity_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            if (ActivitiesDataGrid.SelectedItem is not LicenseActivity selected) return;
            try
            {
                var activity = _context.LicenseActivities.Find(selected.Id);
                if (activity == null) return;
                activity.IsActive = !activity.IsActive; activity.LastUpdated = DateTime.Now;
                SaveFailureCleanup.SaveChangesOrClear(_context);
                LoadAll();
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تعذّر تغيير حالة النشاط", ex.InnerException ?? ex),
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void CancelActivity_Click(object sender, RoutedEventArgs e)
        {
            ActivityNameTextBox.Text = string.Empty; ActivityNameTextBox.IsReadOnly = true;
        }

        // ---------- تبويب التكاليف الاسترشادية ----------
        // النسب والقيم الثابتة لحساب «تكاليف استرشادية» محفوظة
        // في AppSettings؛ غيابها من ملف قديم = الافتراضي الموثق.
        private (TextBox Box, string Label, Func<AppSettings, decimal> Get,
            Action<AppSettings, decimal> Set, decimal Max)[] IndicativeFields() => new[]
        {
            (IndicativeCityWorksRateTextBox, "سعر متر أعمال الجهاز",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityWorksRatePerSqm),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityWorksRatePerSqm = v), 1000000m),
            (IndicativeCityFenceRateTextBox, "سعر متر طول السور",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityFenceRatePerMeter),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityFenceRatePerMeter = v), 1000000m),
            (IndicativeCityStampPercentTextBox, "دمغات الجهاز %",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityStampPercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityStampPercent = v), 100m),
            (IndicativeCityOccupancyPercentTextBox, "إشغال الجهاز %",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityOccupancyPercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityOccupancyPercent = v), 100m),
            (IndicativeCityIssuanceFeeTextBox, "رسم إصدار الجهاز",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityIssuanceFee),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityIssuanceFee = v), 1000000m),
            (IndicativeCitySpecificTaxTextBox, "ضريبة نوعية الجهاز",
                (Func<AppSettings, decimal>)(s => s.IndicativeCitySpecificTax),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCitySpecificTax = v), 1000000m),
            (IndicativeCityRoadOccupancyTextBox, "إشغال الطريق لكل م²",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityRoadOccupancyPerSqm),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityRoadOccupancyPerSqm = v), 1000000m),
            (IndicativeCityVatPercentTextBox, "ضريبة القيمة المضافة على الجهاز %",
                (Func<AppSettings, decimal>)(s => s.IndicativeCityVatPercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeCityVatPercent = v), 100m),
            (IndicativeInsuranceFactorTextBox, "معامل المجمعة التقديري",
                (Func<AppSettings, decimal>)(s => s.IndicativeInsuranceFactor),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeInsuranceFactor = v), 1m),
            (IndicativeInsuranceConstantTextBox, "ثابت المجمعة التقديري",
                (Func<AppSettings, decimal>)(s => s.IndicativeInsuranceConstant),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeInsuranceConstant = v), 1000000m),
            (IndicativeIndustrialIssuanceFeeTextBox, "رسم إصدار التنمية الصناعية",
                (Func<AppSettings, decimal>)(s => s.IndicativeIndustrialIssuanceFee),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeIndustrialIssuanceFee = v), 1000000m),
            (IndicativeIndustrialInspectionFeeTextBox, "رسم فحص التنمية الصناعية",
                (Func<AppSettings, decimal>)(s => s.IndicativeIndustrialInspectionFee),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeIndustrialInspectionFee = v), 1000000m),
            (IndicativeIndustrialInsurancePercentTextBox, "تأمين التنمية الصناعية %",
                (Func<AppSettings, decimal>)(s => s.IndicativeIndustrialInsurancePercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeIndustrialInsurancePercent = v), 100m),
            (IndicativeIndustrialStampPercentTextBox, "دمغات التنمية الصناعية %",
                (Func<AppSettings, decimal>)(s => s.IndicativeIndustrialStampPercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeIndustrialStampPercent = v), 100m),
            (IndicativeIndustrialVatPercentTextBox, "ضريبة القيمة المضافة على التنمية الصناعية %",
                (Func<AppSettings, decimal>)(s => s.IndicativeIndustrialVatPercent),
                (Action<AppSettings, decimal>)((s, v) => s.IndicativeIndustrialVatPercent = v), 100m),
        };

        private void FillIndicativeFields(AppSettings settings)
        {
            foreach (var field in IndicativeFields())
                field.Box.Text = DecimalText.FormatLossless(field.Get(settings));
            IndicativeIncludeIndustrialCheckBox.IsChecked =
                settings.IndicativeIncludeIndustrialInGrandTotal;
        }

        private void LoadIndicativeSettings() =>
            FillIndicativeFields(SettingsManager.CurrentSettings);

        private void ResetIndicative_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageSettings()) return;
            FillIndicativeFields(new AppSettings());
        }

        private static bool TryParseIndicativeNumber(string? text, out decimal value)
        {
            value = 0;
            string normalized = new((text ?? string.Empty).Trim()
                .Select(c => c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠'))
                    : c is >= '۰' and <= '۹' ? (char)('0' + (c - '۰'))
                    : c == '٫' ? '.' : c)
                .Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (normalized.Contains(',') && !normalized.Contains('.'))
                normalized = normalized.Replace(',', '.');
            return decimal.TryParse(normalized,
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        private void SaveIndicative_Click(object sender, RoutedEventArgs e)
        {
            SaveIndicative();
        }

        private bool SaveIndicative()
        {
            if (!RequireManageSettings()) return false;
            var fields = IndicativeFields();
            var values = new decimal[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                if (!TryParseIndicativeNumber(fields[i].Box.Text, out values[i])
                    || values[i] < 0 || values[i] > fields[i].Max)
                {
                    MessageBox.Show(
                        $"قيمة «{fields[i].Label}» غير صحيحة: اكتب رقمًا بين 0 و{fields[i].Max} " +
                        "(النقطة للكسور، مثل 0.45). لم يُحفظ شيء.",
                        "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Warning);
                    fields[i].Box.Focus();
                    fields[i].Box.SelectAll();
                    return false;
                }
            }
            // تحذير معقولية (معامل/VAT) قبل الحفظ: تأكيد صريح أو
            // رجوع للتصحيح — القيم نفسها لا تُعدَّل ولا تُقرَّب.
            var candidateSettings = new AppSettings();
            for (int i = 0; i < fields.Length; i++)
                fields[i].Set(candidateSettings, values[i]);
            var sanityWarnings = IndicativeLicenseCostsService.SanityWarnings(
                IndicativeLicenseCostsService.IndicativeSettings
                    .FromAppSettings(candidateSettings));
            if (sanityWarnings.Count > 0
                && !SafeConfirm.Ask(
                    "قيم تستحق المراجعة قبل الحفظ:\n• "
                    + string.Join("\n• ", sanityWarnings)
                    + "\n\nحفظها كما هي؟",
                    "تكاليف استرشادية", yesText: "نعم، احفظ كما هي"))
                return false;

            var settings = SettingsManager.CurrentSettings;
            var previous = fields.Select(f => f.Get(settings)).ToArray();
            bool previousIncludeIndustrial =
                settings.IndicativeIncludeIndustrialInGrandTotal;
            for (int i = 0; i < fields.Length; i++)
                fields[i].Set(settings, values[i]);
            settings.IndicativeIncludeIndustrialInGrandTotal =
                IndicativeIncludeIndustrialCheckBox.IsChecked == true;
            if (!SettingsManager.TrySaveSettings(out string? error))
            {
                for (int i = 0; i < fields.Length; i++)
                    fields[i].Set(settings, previous[i]);
                settings.IndicativeIncludeIndustrialInGrandTotal =
                    previousIncludeIndustrial;
                MessageBox.Show("لم تُحفظ التكاليف الاسترشادية:\n" + error,
                    "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            using (SuspendDirtyTracking())
                FillIndicativeFields(settings);
            ResetTrackedDirty();
            MessageBox.Show("تم حفظ نسب وقيم التكاليف الاسترشادية.",
                "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        private void IndicativeNumberTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c)
                || (c is >= '٠' and <= '٩')
                || ((c == '.' || c == ',' || c == '٫')
                    && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)
                    && !((TextBox)sender).Text.Contains(',', StringComparison.Ordinal)));
        }

        private void UnitPriceTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c)
                || (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (HasUnsavedChanges && !ConfirmDiscardIfDirtyClassic())
                return;
            if (TryRequestRoute(
                    SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Settings))
                return;
            var settingsPage = FindVisualParent<SettingsPage>(this);
            if (settingsPage != null)
            {
                settingsPage.SettingsTitleTextBlock.Visibility = Visibility.Visible;
                settingsPage.SettingsScrollViewer.Visibility = Visibility.Visible;
                settingsPage.SettingsActionButtonsPanel.Visibility = Visibility.Visible;
                settingsPage.SettingsFrame.Visibility = Visibility.Collapsed;
                settingsPage.SettingsFrame.Navigate(null);
                settingsPage.BackToSettingsButton.Visibility = Visibility.Collapsed;
            }
            else if (NavigationService != null && NavigationService.CanGoBack)
            {
                NavigationService.GoBack();
            }
        }

        private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject? parent = System.Windows.Media.VisualTreeHelper.GetParent(child);
            while (parent != null && parent is not T)
                parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
            return parent as T;
        }
    }
}
