using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// إدارة تكاليف التراخيص المرنة: مدن وأنشطة حرة، وجدول أسعار
    /// يربط مدينة+نشاط+بند بسعر وتاريخ سريان، ونسخ أسعار مدينة
    /// لأخرى. لا حذف: التعطيل فقط حتى لا تنكسر بيانات قديمة.
    /// </summary>
    public partial class ManageLicenseCostsPage : Page
    {
        private readonly AppDbContext _context;
        private int _editingPriceId;
        private int _editingCityId;
        private int _editingActivityId;
        private bool _addingPrice, _addingCity, _addingActivity;

        private sealed class PriceRow
        {
            public LicenseCostItem Item { get; set; } = new();
            public string CityName { get; set; } = string.Empty;
            public string ActivityName { get; set; } = string.Empty;
            public string StatusText => Item.IsActive ? "فعّال" : "معطّل";
        }

        public ManageLicenseCostsPage()
        {
            InitializeComponent();
            PermissionService.GuardPageOnLoad(this, AppPermission.ManageSettings);
            _context = DbContextManager.GetSharedContext();
            LoadAll();
            SetPriceFormEnabled(false);
            CityNameTextBox.IsReadOnly = true;
            ActivityNameTextBox.IsReadOnly = true;
            Unloaded += (_, _) => DbContextManager.DisposeSharedContext();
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
            SavePriceButton.IsEnabled = enabled;
        }

        private void AddPrice_Click(object sender, RoutedEventArgs e)
        {
            LoadAll();
            _addingPrice = true;
            _editingPriceId = 0;
            PriceCityComboBox.SelectedItem = (PriceCityComboBox.ItemsSource as IEnumerable<LicenseCity>)?
                .FirstOrDefault(c => LicensePricingService.SameName(c.Name, LicensePricingService.DefaultCityName));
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
            UnitPriceTextBox.Text = item.UnitPrice.ToString("N2");
            EffectiveFromDatePicker.SelectedDate = item.EffectiveFrom;
            PriceActiveCheckBox.IsChecked = item.IsActive;
            SetPriceFormEnabled(true);
        }

        private void SavePrice_Click(object sender, RoutedEventArgs e)
        {
            if (PriceCityComboBox.SelectedItem is not LicenseCity city
                || PriceActivityComboBox.SelectedItem is not LicenseActivity activity
                || string.IsNullOrWhiteSpace(ItemNameComboBox.Text)
                || !decimal.TryParse(UnitPriceTextBox.Text, out decimal price) || price < 0
                || EffectiveFromDatePicker.SelectedDate == null)
            {
                MessageBox.Show("اختر المدينة والنشاط، واكتب البند وسعرًا صحيحًا غير سالب وتاريخ السريان.",
                    "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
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
                return;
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
                    if (row == null) return;
                    row.ItemName = candidate.ItemName;
                    row.UnitPrice = candidate.UnitPrice;
                    row.LicenseCityId = candidate.LicenseCityId;
                    row.LicenseActivityId = candidate.LicenseActivityId;
                    row.EffectiveFrom = candidate.EffectiveFrom;
                    row.IsActive = candidate.IsActive;
                    row.LastUpdated = DateTime.Now;
                }
                _context.SaveChanges();
                LoadAll();
                SetPriceFormEnabled(false);
                MessageBox.Show("تم حفظ السعر.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الحفظ: {ex.InnerException?.Message ?? ex.Message}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void TogglePrice_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPrice == null)
            {
                MessageBox.Show("اختر صف سعر أولًا.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var row = _context.LicenseCostItems.Find(SelectedPrice.Item.Id);
            if (row == null) return;
            row.IsActive = !row.IsActive;
            row.LastUpdated = DateTime.Now;
            _context.SaveChanges();
            LoadAll();
        }

        private void CancelPrice_Click(object sender, RoutedEventArgs e) => SetPriceFormEnabled(false);

        private void CopyCityPrices_Click(object sender, RoutedEventArgs e)
        {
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
            var planned = LicensePricingService.PlanCopyCityPrices(all, source.Id, target.Id, DateTime.Today);
            if (planned.Count == 0)
            {
                MessageBox.Show("لا توجد أسعار جديدة للنسخ: إما المصدر بلا أسعار سارية، أو الهدف عنده نفس التركيبات.",
                    "نسخ الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _context.LicenseCostItems.AddRange(planned);
            _context.SaveChanges();
            LoadAll();
            MessageBox.Show($"تم نسخ {planned.Count} سعرًا من «{source.Name}» إلى «{target.Name}».",
                "نسخ الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void AddCity_Click(object sender, RoutedEventArgs e)
        {
            _addingCity = true; _editingCityId = 0;
            CityNameTextBox.Text = string.Empty; CityNameTextBox.IsReadOnly = false;
            CityNameTextBox.Focus();
        }
        private void EditCity_Click(object sender, RoutedEventArgs e)
        {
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
            string name = CityNameTextBox.Text.Trim();
            if (name.Length == 0) return;
            if (_context.LicenseCities.AsNoTracking().Any(c => c.Id != _editingCityId
                    && LicensePricingService.SameName(c.Name, name)))
            {
                MessageBox.Show("مدينة بهذا الاسم موجودة بالفعل.", "مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_addingCity)
                _context.LicenseCities.Add(new LicenseCity { Name = name, IsActive = true, LastUpdated = DateTime.Now });
            else
            {
                var city = _context.LicenseCities.Find(_editingCityId);
                if (city == null) return;
                city.Name = name; city.LastUpdated = DateTime.Now;
            }
            _context.SaveChanges();
            CityNameTextBox.IsReadOnly = true;
            LoadAll();
        }
        private void ToggleCity_Click(object sender, RoutedEventArgs e)
        {
            if (CitiesDataGrid.SelectedItem is not LicenseCity selected) return;
            var city = _context.LicenseCities.Find(selected.Id);
            if (city == null) return;
            city.IsActive = !city.IsActive; city.LastUpdated = DateTime.Now;
            _context.SaveChanges(); LoadAll();
        }
        private void CancelCity_Click(object sender, RoutedEventArgs e)
        {
            CityNameTextBox.Text = string.Empty; CityNameTextBox.IsReadOnly = true;
        }

        private void AddActivity_Click(object sender, RoutedEventArgs e)
        {
            _addingActivity = true; _editingActivityId = 0;
            ActivityNameTextBox.Text = string.Empty; ActivityNameTextBox.IsReadOnly = false;
            ActivityNameTextBox.Focus();
        }
        private void EditActivity_Click(object sender, RoutedEventArgs e)
        {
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
            string name = ActivityNameTextBox.Text.Trim();
            if (name.Length == 0) return;
            if (_context.LicenseActivities.AsNoTracking().Any(a => a.Id != _editingActivityId
                    && LicensePricingService.SameName(a.Name, name)))
            {
                MessageBox.Show("نشاط بهذا الاسم موجود بالفعل.", "مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_addingActivity)
                _context.LicenseActivities.Add(new LicenseActivity { Name = name, IsActive = true, LastUpdated = DateTime.Now });
            else
            {
                var activity = _context.LicenseActivities.Find(_editingActivityId);
                if (activity == null) return;
                activity.Name = name; activity.LastUpdated = DateTime.Now;
            }
            _context.SaveChanges();
            ActivityNameTextBox.IsReadOnly = true;
            LoadAll();
        }
        private void ToggleActivity_Click(object sender, RoutedEventArgs e)
        {
            if (ActivitiesDataGrid.SelectedItem is not LicenseActivity selected) return;
            var activity = _context.LicenseActivities.Find(selected.Id);
            if (activity == null) return;
            activity.IsActive = !activity.IsActive; activity.LastUpdated = DateTime.Now;
            _context.SaveChanges(); LoadAll();
        }
        private void CancelActivity_Click(object sender, RoutedEventArgs e)
        {
            ActivityNameTextBox.Text = string.Empty; ActivityNameTextBox.IsReadOnly = true;
        }

        private void UnitPriceTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c)
                || (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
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

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var homePage = Application.Current.Windows.OfType<HomePage>().FirstOrDefault();
            homePage?.ShowDashboard();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
                Application.Current.Shutdown();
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
