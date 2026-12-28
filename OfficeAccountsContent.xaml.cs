using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace SimpleAccountingAppNew
{
    public partial class OfficeAccountsContent : UserControl
    {
        private readonly AppDbContext _dbContext;
        private readonly ObservableCollection<OfficeExpense> _officeExpenses = new();
        public ObservableCollection<Employee> Employees { get; set; } = new();
        // قائمة صاحب العهدة مستقلة عن قائمة المستلم: النشطون عادةً،
        // ويُضاف إليها صاحب العهدة الحالي عند التعديل ولو لم يعد نشطًا،
        // حتى تظهر قيمته الحالية ولا يُجبر المستخدم على بديل لمجرد الحفظ.
        private readonly ObservableCollection<Employee> _custodyEmployees = new();
        private OfficeExpense? _currentEditingExpense;
        private bool _isAddingOrEditing;
        // اقتراحات الوصف والمستلم من المصروفات السابقة (بند 9)
        private IReadOnlyList<string> _descriptionSuggestions = Array.Empty<string>();
        private IReadOnlyList<string> _receiverSuggestions = Array.Empty<string>();

        /// <summary>
        /// المصروفات الشخصية سجلات مالية خاصة: يراها ويدخلها فقط من
        /// يملك ViewFinancialRecords (مدير/محاسب)، كحجبها نفسه في
        /// البحث الشامل. الموظف يدخل مصروفات المكتب التشغيلية
        /// (Create) دون أن يرى الشخصية في الشبكة أو الإجمالي أو
        /// الاقتراحات أو التصدير/الطباعة — كلها تمر بلقطة الفلاتر
        /// التي تُفرض فيها «مكتب» لغير المالك.
        /// </summary>
        internal static bool CanSeePersonalExpenses(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ViewFinancialRecords);

        /// <summary>
        /// فلتر النوع الفعلي: الافتراضي «مكتب» فقط للجميع حتى
        /// لا تختلط المصروفات الشخصية بمصروفات المكتب عند فتح
        /// الصفحة أو مسح الفلاتر؛ «الكل» اختيار صريح من مالك
        /// السجلات المالية وحده، وغير المالك «مكتب» قسرًا.
        /// </summary>
        internal static string EffectiveExpenseTypeFilter(
            UserRole? role, string? selected) =>
            CanSeePersonalExpenses(role) ? selected ?? "مكتب" : "مكتب";

        /// <summary>فلتر النوع الافتراضي عند الفتح ومسح الفلاتر.</summary>
        internal const string DefaultExpenseTypeFilter = "مكتب";

        private bool CanSeePersonal =>
            CanSeePersonalExpenses(PermissionService.CurrentRole);

        /// <summary>
        /// صفوف الرواتب (فئة «رواتب الموظفين» وصيغها) للمدير
        /// والمحاسب فقط؛ الموظف لا يراها في الشبكة ولا الإجمالي
        /// ولا الاقتراحات ولا التصدير ولا فتح مصروف بعينه، ولا
        /// يختار فئتها إدخالًا أو فلترة — كلها تمر بلقطة الفلاتر
        /// واستعلامات الصفحة المفروض فيها الاستبعاد.
        /// </summary>
        internal static bool CanSeeSalaryExpenses(UserRole? role) =>
            MonthlyDraftService.CanSeeSalaryExpenses(role);

        private bool CanSeeSalaries =>
            CanSeeSalaryExpenses(PermissionService.CurrentRole);

        /// <param name="preselectedExpenseId">
        /// مصروف يُفتح عند بدء الصفحة (من البحث الشامل — بند 11):
        /// تُضبط الفلاتر على سنته وبلا تضييق آخر، ويُحدَّد صفه
        /// وتُعبَّأ بياناته في النموذج كما بزر «تعديل» تمامًا.
        /// </param>
        public OfficeAccountsContent(int? preselectedExpenseId = null)
        {
            try
            {
                InitializeComponent();
                _dbContext = AppDbContextFactory.Default.CreateDbContext();
                OfficeExpensesDataGrid.ItemsSource = _officeExpenses;

                // غير مالك السجلات المالية (الموظف) لا يرى خيار
                // «شخصي» أصلًا إدخالًا ولا فلترة
                ExpenseTypeComboBox.ItemsSource = CanSeePersonal
                    ? new List<string> { "مكتب", "شخصي" }
                    : new List<string> { "مكتب" };
                ExpenseTypeComboBox.SelectedValue = "مكتب";

                ExpenseTypeFilterComboBox.ItemsSource = CanSeePersonal
                    ? new List<string> { "الكل", "مكتب", "شخصي" }
                    : new List<string> { "مكتب" };
                // الافتراضي مكتب فقط: الشخصي لا يظهر مختلطًا
                // بالمكتب إلا باختيار «الكل»/«شخصي» صراحة
                ExpenseTypeFilterComboBox.SelectedValue =
                    DefaultExpenseTypeFilter;

                UpdateCategoriesBasedOnExpenseType();


                MonthComboBox.ItemsSource = new List<string>
                {
                    "الكل", "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
                    "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
                };
                MonthComboBox.SelectedIndex = 0;

                // سنوات مفتوحة من 2010 إلى السنة الحالية + 3 سنوات مستقبلية
                int currentYear = DateTime.Now.Year;
                YearComboBox.ItemsSource = Enumerable.Range(2010, currentYear - 2010 + 4).Select(y => y.ToString()).ToList();
                YearComboBox.SelectedValue = currentYear.ToString();

                // فلتر فئة مستقل: اتحاد فئات المكتب والشخصي، والافتراضي «الكل»
                // فئة الرواتب لا تظهر أصلًا لمن لا يرى صفوفها
                var categoryFilterOptions = new List<string>
                {
                    "الكل",
                    "رواتب الموظفين", "إيجار", "فواتير (كهرباء، مياه، إنترنت)",
                    "لوازم مكتبية", "صيانة", "نفقات تسويق", "ضرائب ورسوم",
                    "أكل", "نقل", "ملابس", "فواتير", "فواتير منزلية", "صحة",
                    "تعليم", "ترفيه", "أخرى"
                };
                if (!CanSeeSalaries)
                    categoryFilterOptions.Remove(MonthlyDraftService.SalaryCategory);
                CategoryFilterComboBox.ItemsSource = categoryFilterOptions;
                CategoryFilterComboBox.SelectedValue = "الكل";

                try
                {
                    LoadCompanyLogo();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "تحميل شعار الشركة", ex.InnerException ?? ex);
                }

                try
                {
                    LoadEmployees();
                    ReceiverEmployeeComboBox.ItemsSource = Employees;
                    ReceiverEmployeeComboBox.DisplayMemberPath = "Name";
                    RefreshCustodyEmployeeOptions();
                    EmployeeAdvanceComboBox.ItemsSource = _custodyEmployees;
                    EmployeeAdvanceComboBox.DisplayMemberPath = "Name";
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "تحميل الموظفين", ex.InnerException ?? ex);
                }

                // قائمة ثابتة لطرق الدفع (4 حسابات رئيسية فقط)
                TreasuryAccountComboBox.ItemsSource = new List<string> { "كاش", "حساب بنكي", "محفظة", "فيزا", "من العهدة" };

                ExpenseTypeComboBox.SelectionChanged += ExpenseTypeComboBox_SelectionChanged;

                TextBoxAutoComplete.Attach(DescriptionTextBox,
                    () => _descriptionSuggestions);
                TextBoxAutoComplete.Attach(ReceiverOtherTextBox,
                    () => _receiverSuggestions);
                try
                {
                    // لا تحميل كامل ابتدائي: ApplyFilter التالية
                    // تستبدل الشبكة بصفوف الفترة المفلترة وحدها
                    RefreshEntrySuggestions();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "تحميل المصروفات", ex.InnerException ?? ex);
                }

                try
                {
                    CategoryComboBox_SelectionChanged(null, null);
                    // لا إحصائيات هنا: خانة الإجمالي تُحسب فقط داخل
                    // ApplyFilter من الصفوف المفلترة المعروضة فعلًا.
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "تحديث إحصائيات المصروفات", ex.InnerException ?? ex);
                }

                // توحيد الشبكة والإحصائيات والتصدير على نفس التصفية (السنة الحالية)
                ApplyFilter();

                // دائماً في وضع إضافة جديد
                _currentEditingExpense = null;
                _isAddingOrEditing = true;
                ClearInputFields();
                EnableInputFields(true);
                SaveButton.IsEnabled = true;
                SaveAndAddAnotherButton.IsEnabled = true;
                CancelButton.IsEnabled = true;

                // تكرار الشهر الماضي إدخال جديد: بصلاحية الإضافة فقط
                RepeatLastMonthButton.Visibility =
                    PermissionService.CanCurrentUser(AppPermission.Create)
                        ? Visibility.Visible : Visibility.Collapsed;

                ApplyPermissionGates();

                if (preselectedExpenseId.HasValue)
                    SelectExpenseById(preselectedExpenseId.Value);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "OfficeAccountsContent.Initialize");
                ArabicError.Show(Window.GetWindow(this), "تهيئة صفحة مصروفات المكتب", ex.InnerException ?? ex, "خطأ في التهيئة");
            }
        }

        private void ExpenseTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCategoriesBasedOnExpenseType();
        }

        private void UpdateCategoriesBasedOnExpenseType()
        {
            string expenseType = ExpenseTypeComboBox.SelectedItem?.ToString() ?? "مكتب";

            if (expenseType == "مكتب")
            {
                var categories = new List<string>
                {
                    "رواتب الموظفين", "إيجار", "فواتير (كهرباء، مياه، إنترنت)",
                    "لوازم مكتبية", "صيانة", "نفقات تسويق", "ضرائب ورسوم", "أخرى"
                };
                if (!CanSeeSalaries)
                    categories.Remove(MonthlyDraftService.SalaryCategory);
                CategoryComboBox.ItemsSource = categories;
            }
            else if (expenseType == "شخصي")
            {
                CategoryComboBox.ItemsSource = new List<string>
                {
                    "أكل", "نقل", "ملابس", "فواتير", "فواتير منزلية", "صحة", "تعليم", "ترفيه", "أخرى"
                };
            }
        }

        // اقتراحات الوصف والمستلم من أحدث 2000 مصروف كقيم فقط،
        // مرتبة بالتكرار ثم الأحدث؛ فشلها لا يعطل الصفحة.
        private void RefreshEntrySuggestions()
        {
            try
            {
                var previousQuery = _dbContext.OfficeExpenses.AsNoTracking();
                if (!CanSeePersonal)
                    previousQuery = previousQuery.Where(e => e.ExpenseType != "شخصي");
                if (!CanSeeSalaries)
                    previousQuery = previousQuery.Where(
                        e => e.Category != MonthlyDraftService.SalaryCategory);
                var previous = previousQuery
                    .OrderByDescending(e => e.Date).ThenByDescending(e => e.ID)
                    .Take(2000)
                    .Select(e => new { e.Description, e.Receiver, e.Date })
                    .ToList();
                _descriptionSuggestions = FasterEntryLogic.RankSuggestions(
                    previous.Select(e => new FasterEntryLogic.SuggestionSource(
                        e.Description, e.Date)));
                _receiverSuggestions = FasterEntryLogic.RankSuggestions(
                    previous.Select(e => new FasterEntryLogic.SuggestionSource(
                        e.Receiver, e.Date)));
            }
            catch
            {
                _descriptionSuggestions = Array.Empty<string>();
                _receiverSuggestions = Array.Empty<string>();
            }
        }

        private void LoadCompanyLogo()
        {
            if (SettingsManager.CurrentSettings is not null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath))
            {
                string logoPath = SettingsManager.CurrentSettings.LogoPath;
                if (File.Exists(logoPath))
                {
                    try
                    {
                        BitmapImage bitmap = new();
                        using (FileStream stream = File.OpenRead(logoPath))
                        {
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream;
                            bitmap.EndInit();
                        }
                        // CompanyLogoImage.Source = bitmap; // Commented out as CompanyLogoImage doesn't exist
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "تحميل صورة الشعار", ex.InnerException ?? ex, "خطأ في الصورة");
                    }
                }
            }
        }

        private void LoadEmployees()
        {
            Employees.Clear();
            var emps = _dbContext.Employees.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave).OrderBy(e => e.Name).ToList(); // النشطون فقط للمستلم/السلفة
            foreach (var emp in emps) Employees.Add(emp);
        }

        // خيارات قائمة صاحب العهدة: النشطون/في إجازة، مضافًا إليهم
        // صاحب العهدة الحالي للمصروف المعدَّل إن لم يكن بينهم (مستقيل
        // مثلًا) — ظهوره اختيارٌ قائم لا اختيار جديد لعهدة جديدة،
        // وتُصفّى القائمة بلا إضافته عند العودة لوضع الإضافة.
        private void RefreshCustodyEmployeeOptions(Employee? currentOwner = null)
        {
            _custodyEmployees.Clear();
            foreach (var emp in Employees) _custodyEmployees.Add(emp);
            if (currentOwner != null && _custodyEmployees.All(e => e.Id != currentOwner.Id))
                _custodyEmployees.Add(currentOwner);
        }

        // خانة «إجمالي المصروفات حسب الفلتر» والإحصائيات المرافقة:
        // مصدر الحساب الوحيد هو _officeExpenses — نفس مجموعة الصفوف
        // المعروضة في الشبكة — مع لقطة الفلاتر التي أنتجتها، فلا
        // تُعاد اشتقاق أي تصفية هنا ولا يمكن أن تنحرف الخانة عن الجدول.
        private void UpdateStatistics(OfficeExpensesFilterSnapshot snapshot)
        {
            var totals = OfficeExpensesReportBuilder.ComputeFilterTotal(_officeExpenses, snapshot);
            var max = _officeExpenses.Any() ? _officeExpenses.Max(e => e.Amount) : 0;

            FilterTotalText.Text = $"{totals.Total:N2} ج.م";

            string typeLabel = snapshot.ExpenseTypeFilter switch
            {
                OfficeExpensesReportBuilder.OfficeType => "مكتب فقط",
                OfficeExpensesReportBuilder.PersonalType => "شخصي فقط",
                _ => "الكل (مكتب + شخصي)"
            };
            string meta = $"عدد الحركات: {totals.Count} • الفترة: {totals.PeriodText}" +
                          $" • النوع: {typeLabel} • الفئة: {snapshot.CategoryFilter}";
            if (!string.IsNullOrEmpty(snapshot.Search))
                meta += $" • بحث: «{snapshot.Search}»";
            FilterTotalMetaText.Text = meta;

            // التفصيل عند «الكل» فقط: مكتب + شخصي = الإجمالي، وأي
            // صفوف غير محددة النوع تظهر ببندها حتى لا ينكسر الجمع.
            if (totals.IsAllTypes)
            {
                string breakdown =
                    $"مكتب: {totals.OfficeTotal:N2} ج.م ({totals.OfficeCount} حركة)" +
                    $" + شخصي: {totals.PersonalTotal:N2} ج.م ({totals.PersonalCount} حركة)";
                if (totals.UnknownCount > 0)
                    breakdown += $" + غير محدد النوع: {totals.UnknownTotal:N2} ج.م ({totals.UnknownCount} حركة)";
                breakdown += $" = {totals.Total:N2} ج.م";
                FilterTotalBreakdownText.Text = breakdown;
                FilterTotalBreakdownText.Visibility = Visibility.Visible;
            }
            else
            {
                FilterTotalBreakdownText.Text = string.Empty;
                FilterTotalBreakdownText.Visibility = Visibility.Collapsed;
            }

            MaxExpenseText.Text = $"{max:N2} ج.م";

            UpdateCategorySummary(totals.Total);
            UpdatePieChart();
        }

        private void UpdateCategorySummary(decimal total)
        {
            var categorySummary = _officeExpenses
                .GroupBy(e => e.Category ?? "غير محدد")
                .Select(g => new
                {
                    Category = g.Key,
                    Total = g.Sum(x => x.Amount),
                    Percentage = total > 0 ? (g.Sum(x => x.Amount) / total) * 100 : 0
                })
                .OrderByDescending(g => g.Total)
                .ToList();

            CategorySummaryItemsControl.ItemsSource = categorySummary;
        }

        private void UpdatePieChart()
        {
            var categorySummary = _officeExpenses
                .GroupBy(e => e.Category ?? "غير محدد")
                .Select(g => new { Category = g.Key, Total = g.Sum(x => x.Amount) })
                .OrderByDescending(g => g.Total)
                .ToList();

            // ألوان فئوية من هوية البرنامج (كحلي/أزرق وحالاته)،
            // ونص الرسم من رمز الثيم فيُقرأ في الفاتح والداكن.
            var oxyColors = new[]
            {
                OxyColor.FromRgb(0x0B, 0x5E, 0xD7),
                OxyColor.FromRgb(0x1E, 0x84, 0x49),
                OxyColor.FromRgb(0xC0, 0x39, 0x2B),
                OxyColor.FromRgb(0xB7, 0x79, 0x1F),
                OxyColor.FromRgb(0x7D, 0x3C, 0x98),
                OxyColor.FromRgb(0x11, 0x7A, 0x65),
                OxyColor.FromRgb(0x0A, 0x25, 0x40),
                OxyColor.FromRgb(0x52, 0x68, 0x7F)
            };

            var textColor = ThemeService.Brush("UiTextBrush").Color;
            var pieModel = new PlotModel
            {
                Title = "توزيع المصروفات",
                TextColor = OxyColor.FromRgb(textColor.R, textColor.G, textColor.B),
                TitleColor = OxyColor.FromRgb(textColor.R, textColor.G, textColor.B),
                Background = OxyColors.Transparent
            };
            var pieSeries = new PieSeries
            {
                StrokeThickness = 2,
                InsideLabelFormat = "{0}"
            };

            for (int i = 0; i < categorySummary.Count; i++)
            {
                pieSeries.Slices.Add(new PieSlice(categorySummary[i].Category, (double)categorySummary[i].Total)
                {
                    Fill = oxyColors[i % oxyColors.Length]
                });
            }

            pieModel.Series.Add(pieSeries);
            ExpensePieChart.Model = pieModel;
        }

        private void CategoryComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs? e)
        {
            if (CategoryComboBox.SelectedItem?.ToString() == "رواتب الموظفين")
            {
                ReceiverEmployeeComboBox.Visibility = Visibility.Visible;
                ReceiverOtherTextBox.Visibility = Visibility.Collapsed;
                ReceiverOtherTextBox.Clear();
            }
            else
            {
                ReceiverEmployeeComboBox.Visibility = Visibility.Collapsed;
                ReceiverOtherTextBox.Visibility = Visibility.Visible;
                ReceiverEmployeeComboBox.SelectedItem = null;
            }
        }

        private void TreasuryAccountComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs? e)
        {
            // عند اختيار "من العهدة"، إظهار قائمة الموظفين
            if (TreasuryAccountComboBox.SelectedItem?.ToString() == "من العهدة")
            {
                EmployeeAdvanceLabel.Visibility = Visibility.Visible;
                EmployeeAdvanceComboBox.Visibility = Visibility.Visible;
            }
            else
            {
                EmployeeAdvanceLabel.Visibility = Visibility.Collapsed;
                EmployeeAdvanceComboBox.Visibility = Visibility.Collapsed;
                EmployeeAdvanceComboBox.SelectedItem = null;
            }
        }
    }
}
