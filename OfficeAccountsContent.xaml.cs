using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
                _dbContext = new AppDbContext();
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

            // ألوان متناسقة للرسم البياني
            var oxyColors = new[]
            {
                OxyColor.FromRgb(135, 206, 250),  // Light Blue
                OxyColor.FromRgb(255, 99, 71),    // Light Red
                OxyColor.FromRgb(129, 199, 132),  // Light Green
                OxyColor.FromRgb(255, 209, 102),  // Light Orange
                OxyColor.FromRgb(199, 125, 255),  // Light Purple
                OxyColor.FromRgb(72, 209, 204),   // Light Teal
                OxyColor.FromRgb(255, 241, 118),  // Light Yellow
                OxyColor.FromRgb(149, 165, 166)   // Light Gray
            };

            var pieModel = new PlotModel { Title = "توزيع المصروفات" };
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



        // فتح مصروف بعينه من البحث الشامل: فلاتر بلا تضييق على سنة
        // المصروف نفسه (حتى لا يحجبه فلتر السنة الحالية)، ثم تحديد
        // الصف وتعبئة النموذج كما يفعل زر «تعديل» في الشبكة.
        private void SelectExpenseById(int expenseId)
        {
            var expense = _dbContext.OfficeExpenses.AsNoTracking()
                .FirstOrDefault(e => e.ID == expenseId);
            if (expense == null) return;
            // فتح بعينه لا يتجاوز الحجب: شخصي لغير المالك وراتب
            // لغير المدير/المحاسب لا يُعرضان ولا يُعبَّآن في النموذج
            if (!CanSeePersonal && expense.ExpenseType == "شخصي") return;
            if (!CanSeeSalaries
                && MonthlyDraftService.IsSalaryCategory(expense.Category)) return;

            string year = expense.Date.Year.ToString();
            if (YearComboBox.ItemsSource is List<string> years && !years.Contains(year))
            {
                years.Add(year);
                years.Sort();
                YearComboBox.ItemsSource = null;
                YearComboBox.ItemsSource = years;
            }
            MonthComboBox.SelectedIndex = 0;
            // فلتر على نوع المصروف نفسه لا «الكل»: فتحه لا يخلط
            // الشخصي بالمكتب، وغير محدد النوع وحده يحتاج «الكل»
            // ليظهر (مصنّفًا «غير محدد النوع» في الشبكة)
            ExpenseTypeFilterComboBox.SelectedValue =
                expense.ExpenseType is "مكتب" or "شخصي"
                    ? expense.ExpenseType : "الكل";
            CategoryFilterComboBox.SelectedValue = "الكل";
            SearchTextBox.Clear();
            YearComboBox.SelectedValue = year;
            ApplyFilter();

            var row = _officeExpenses.FirstOrDefault(e => e.ID == expenseId);
            if (row == null) return;
            OfficeExpensesDataGrid.SelectedItem = row;
            // تمرير عند الجاهزية فقط؛ اشتراك Loaded متراكم
            // كان يعيد التمرير عند كل إظهار لاحق
            AccountsShellHosting.ScrollIntoViewWhenLoaded(
                OfficeExpensesDataGrid, row);
            _currentEditingExpense = row;
            _isAddingOrEditing = true;
            FormTitleTextBlock.Text = "تعديل مصروف";
            FillFormFromExpense(row);
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
        }

        private void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            // تعبئة نموذج التعديل نفسها بصلاحية Edit، لا
            // الحفظ وحده بعد أن يرى المستخدم بيانات المصروف
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            if (sender is Button btn && btn.CommandParameter is OfficeExpense expense)
            {
                _currentEditingExpense = expense;
                _isAddingOrEditing = true;
                FormTitleTextBlock.Text = "تعديل مصروف";
                FillFormFromExpense(expense);
                EnableInputFields(true);
                SaveButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
            }
        }

        // مرآة مصروف المكتب في الخزينة: النوع OfficeExpense (12) وRelatedAccountId
        // هو رقم المصروف — هذه هي الاتفاقية المستخدمة فعليًا في قاعدة البيانات.
        // (الكود القديم كان ينشئ مرآة Withdrawal بلا ربط ويبحث عنها بالوصف والمبلغ.)
        private TreasuryTransaction? FindExpenseMirror(OfficeExpense expense)
        {
            return _dbContext.TreasuryTransactions.FirstOrDefault(t =>
                       t.Type == TransactionType.OfficeExpense && t.RelatedAccountId == expense.ID)
                   // توافق مع مرايا قديمة أنشأتها هذه الصفحة قبل الإصلاح
                   ?? _dbContext.TreasuryTransactions.FirstOrDefault(t =>
                       (t.Type == TransactionType.Withdrawal || t.Type == TransactionType.Expense) &&
                       t.RelatedAccountId == null &&
                       t.Description == $"مصروف مكتب: {expense.Description}" &&
                       t.Amount == expense.Amount && t.Date == expense.Date);
        }

        private void SaveExpenseButton_Click(object sender, RoutedEventArgs e)
            => SaveExpenseCore(saveAndAddAnother: false);

        private void SaveAndAddAnotherButton_Click(object sender, RoutedEventArgs e)
            => SaveExpenseCore(saveAndAddAnother: true);

        // مسار حفظ مصروف المكتب الأصلي الوحيد: الحفظ العادي
        // و«حفظ وإضافة أخرى» و«تكرار» كلها تمر هنا بمرآة الخزينة
        // وفحص الرصيد والعهدة والصلاحيات نفسها.
        private bool SaveExpenseCore(
            bool saveAndAddAnother, bool isDuplicate = false)
        {
            if (!PermissionService.RequireOrWarn(
                    _currentEditingExpense == null
                        ? AppPermission.Create : AppPermission.Edit, Window.GetWindow(this)))
                return false;
            if (!ValidateInputs()) return false;

            // قراءة القيم والتحقق منها قبل لمس الكائن المتتبَّع، حتى لا يبقى
            // معدّلًا في الذاكرة إذا توقف الحفظ (رصيد غير كافٍ مثلًا).
            string description = DescriptionTextBox.Text.Trim();
            // نفس قارئ مبلغ معاملة العميل: فاصلة عشرية أو نقطة
            // وأرقام عربية، بلا اعتماد على ثقافة الجهاز — فلا
            // تتحول «100,50» إلى 10050 على جهاز en-US.
            decimal? parsedAmount = MoneyTextParser.TryParse(AmountTextBox.Text);
            if (!parsedAmount.HasValue || parsedAmount.Value <= 0)
            {
                MessageBox.Show("المبلغ غير صحيح", "تنبيه");
                return false;
            }
            decimal amount = parsedAmount.Value;
            DateTime date = DatePicker.SelectedDate ?? DateTime.Today;
            string expenseType = ExpenseTypeComboBox.SelectedItem?.ToString() ?? "مكتب";
            if (expenseType == "شخصي" && !CanSeePersonal)
            {
                MessageBox.Show(
                    "المصروفات الشخصية للمدير والمحاسب فقط، ودورك الحالي لا يملك عرض السجلات المالية.",
                    "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string category = CategoryComboBox.SelectedItem?.ToString() ?? "أخرى";
            string? receiver = category == "رواتب الموظفين"
                ? (ReceiverEmployeeComboBox.SelectedItem as Employee)?.Name
                : ReceiverOtherTextBox.Text?.Trim();
            string? paymentMethod = TreasuryAccountComboBox.SelectedItem?.ToString();
            if (string.IsNullOrWhiteSpace(paymentMethod))
            {
                MessageBox.Show("الرجاء اختيار طريقة الدفع.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            // مرآة ما قبل التعديل تُقرأ قبل لمس المصروف المتتبَّع:
            // هي مصدر صاحب العهدة الحالي، وبها يُحسم ألا يتبدّل إلا
            // باختيار صريح لموظف مختلف في قائمة صاحب العهدة.
            var oldMirror = _currentEditingExpense != null ? FindExpenseMirror(_currentEditingExpense) : null;

            int? custodyEmployeeId = null;
            string fromAccount;
            if (paymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod)
            {
                var selectedCustodyEmployee = EmployeeAdvanceComboBox.SelectedItem as Employee;
                var custody = OfficeExpenseCustodyEdit.ResolveForSave(
                    selectedCustodyEmployee?.Id,
                    selectedCustodyEmployee?.Name,
                    oldMirror?.FromAccount,
                    oldMirror?.EmployeeId);
                if (custody == null)
                {
                    MessageBox.Show("الرجاء اختيار صاحب العهدة للصرف من عهدته.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                fromAccount = custody.FromAccount;
                custodyEmployeeId = custody.EmployeeId;
            }
            else
            {
                fromAccount = paymentMethod; // كاش / حساب بنكي / محفظة / فيزا
                if (!_dbContext.TreasuryAccounts.Any(t => t.AccountName == fromAccount))
                {
                    var allAccounts = _dbContext.TreasuryAccounts.Select(t => t.AccountName).ToList();
                    MessageBox.Show($"لم يتم العثور على حساب خزينة باسم: {fromAccount}\n\nالأسماء الموجودة في قاعدة البيانات:\n{string.Join("\n", allAccounts)}\n\nالرجاء التأكد من إنشاء حساب الخزينة في صفحة الخزينة.",
                        "حساب غير موجود", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
            }

            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ ويُسأل قبل فحص الرصيد وقبل لمس المصروف
            // المتتبَّع فلا أثر عند الرفض.
            if (date.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return false;

            // فحص الرصيد مع إضافة مبلغ المرآة القديمة عند التعديل من الحساب نفسه
            decimal balance = _dbContext.TreasuryTransactions
                .Where(t => t.ToAccount == fromAccount).Sum(t => t.Amount)
                - _dbContext.TreasuryTransactions
                .Where(t => t.FromAccount == fromAccount).Sum(t => t.Amount);
            if (oldMirror != null && oldMirror.FromAccount == fromAccount)
                balance += oldMirror.Amount;

            if (balance < amount)
            {
                var proceed = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"رصيد حساب «{fromAccount}» غير كافٍ.\nالرصيد الحالي: {balance:N2} ج.م\nالمبلغ المطلوب: {amount:N2} ج.م\n\nهل تريد تسجيل المصروف رغم ذلك؟", "رصيد غير كافٍ");
                if (!proceed) return false;
            }

            var expense = _currentEditingExpense ?? new OfficeExpense();
            expense.Description = description;
            expense.Amount = amount;
            expense.Date = date;
            expense.ExpenseType = expenseType;
            expense.Category = category;
            expense.Notes = NotesTextBox.Text;
            expense.Receiver = receiver;
            expense.PaymentMethod = paymentMethod;

            using var dbTransaction = _dbContext.Database.BeginTransaction();
            try
            {
                if (_currentEditingExpense == null)
                    _dbContext.OfficeExpenses.Add(expense);
                else
                    _dbContext.Entry(expense).State = EntityState.Modified;

                if (oldMirror != null)
                    _dbContext.TreasuryTransactions.Remove(oldMirror);

                _dbContext.SaveChanges(); // للحصول على رقم المصروف لربط المرآة

                _dbContext.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Amount = expense.Amount,
                    Date = expense.Date,
                    Type = TransactionType.OfficeExpense,
                    FromAccount = fromAccount,
                    ToAccount = "مصروفات مكتب",
                    Description = $"مصروف مكتب: {expense.Description}",
                    RelatedAccountId = expense.ID,
                    // مرآة العهدة تحمل صاحبها المحسوم أعلاه (قد يكون
                    // رقمًا فارغًا لمرآة قديمة بقيت كما هي) — لا يُنسب
                    // للمستخدم الحالي؛ غير العهدة يبقى كما كان.
                    EmployeeId = paymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod
                        ? custodyEmployeeId
                        : CurrentUser.LoggedInUser?.EmployeeId,
                    CreatedByUserId = CurrentUser.LoggedInUser?.Id,
                    CreatedByUsername = CurrentUser.LoggedInUser?.Username
                });
                _dbContext.SaveChanges();
                dbTransaction.Commit();
            }
            catch (Exception ex)
            {
                dbTransaction.Rollback();
                ArabicError.Show(Window.GetWindow(this), "حفظ مصروف المكتب", ex.InnerException ?? ex);
                return false;
            }

            bool wasNewExpense = oldMirror == null
                && expense.ID > 0 && _currentEditingExpense == null;
            SharedServices.TreasuryEvents.RaiseTransactionUpdated();
            _currentEditingExpense = null;
            // إظهار المصروف المحفوظ حتى لو كان بتاريخ خارج سنة التصفية الحالية
            if ((YearComboBox.ItemsSource as List<string>)?.Contains(expense.Date.Year.ToString()) == true)
                YearComboBox.SelectedValue = expense.Date.Year.ToString();
            ApplyFilter();
            // إبقاء نوع المصروف والفئة وطريقة الدفع وصاحب العهدة
            // والتاريخ للمصروف التالي، ومسح الوصف والمبلغ والمستلم
            // والملاحظات فقط حتى لا يتكرر المصروف بالقصور.
            ClearInputFields(keepEntryContext: true);
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            SaveAndAddAnotherButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            FormTitleTextBlock.Text = "إضافة مصروف جديد";
            RefreshEntrySuggestions();
            int savedExpenseId = expense.ID;
            bool offerReceipt = FasterEntryLogic.ShouldOfferReceiptPrint(
                PermissionService.CurrentRole, wasNewExpense,
                receiptEligible: true);
            ToastNotificationWindow.ShowSuccess(
                isDuplicate ? "تم تكرار المصروف" : "تم الحفظ",
                (isDuplicate
                    ? $"كُرّر المصروف بتاريخ اليوم: {expense.Description} — {expense.Amount:N2} ج.م"
                    : $"حُفظ المصروف: {expense.Description} — {expense.Amount:N2} ج.م")
                + (saveAndAddAnother
                    ? " — جاهز لإضافة أخرى بنفس النوع والفئة وطريقة الدفع والتاريخ."
                    : string.Empty),
                offerReceipt ? "طباعة إيصال" : null,
                offerReceipt
                    ? () => PrintReceiptForExpense(savedExpenseId)
                    : null);
            DescriptionTextBox.Focus();
            return true;
        }

        // «تكرار» مصروف مكتب: ملء نموذج الإضافة من مسودة بتاريخ
        // اليوم (صاحب العهدة من مرآة الأصل اختيارًا في النموذج)
        // ثم الحفظ بمسار الحفظ الأصلي نفسه فتُنشأ مرآة جديدة
        // ويفحص الرصيد من جديد. إن نقص اختيار يبقى النموذج
        // ممتلئًا لتصحيحه بدل حفظ ناقص.
        private void DuplicateExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            if (sender is not Button btn
                || btn.CommandParameter is not OfficeExpense source)
                return;
            var check = FasterEntryLogic.CheckOfficeExpenseDuplicate(source);
            if (!check.Allowed)
            {
                MessageBox.Show(check.Reason, "تكرار مصروف",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var sourceMirror = FindExpenseMirror(source);
            var draft = FasterEntryLogic.BuildOfficeExpenseDuplicate(
                source, DateTime.Today);
            _currentEditingExpense = null;
            _isAddingOrEditing = true;
            FormTitleTextBlock.Text = "إضافة مصروف جديد";
            FillFormFromExpense(draft, sourceMirror, useMirrorOverride: true);
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            SaveAndAddAnotherButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            SaveExpenseCore(saveAndAddAnother: false, isDuplicate: true);
        }


        /// <summary>
        /// [بند 16] «تكرار مصروفات الشهر الماضي»: معاينة قابلة
        /// للاختيار والتعديل قبل أي إدخال (عدا فئة الرواتب، لها
        /// مسودتها في صفحة الموظفين)، والمكرر المكتشف في الشهر
        /// الحالي محظور. التأكيد الصريح في نافذة المعاينة،
        /// والإدخال بالنموذج الأصلي (مصروف + مرآة خزينة) عبر
        /// MonthlyDraftService مع إعادة فحص التكرار لحظة الإدخال.
        /// </summary>
        private void RepeatLastMonthButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            try
            {
                var today = DateTime.Today;
                var thisMonth = new DateTime(today.Year, today.Month, 1);
                var lastMonth = thisMonth.AddMonths(-1);

                var lastMonthExpenses = _dbContext.OfficeExpenses.AsNoTracking()
                    .Where(x => x.Date >= lastMonth && x.Date < thisMonth)
                    .OrderBy(x => x.Date).ThenBy(x => x.ID)
                    .ToList();
                var existingThisMonth = _dbContext.OfficeExpenses.AsNoTracking()
                    .Where(x => x.Date >= thisMonth && x.Date < thisMonth.AddMonths(1))
                    .ToList();

                // مرايا مصادر العهدة لمعرفة صاحب كل عهدة
                var sourceIds = lastMonthExpenses.Select(x => x.ID).ToList();
                var mirrors = _dbContext.TreasuryTransactions.AsNoTracking()
                    .Where(t => t.Type == TransactionType.OfficeExpense &&
                                t.RelatedAccountId != null &&
                                sourceIds.Contains(t.RelatedAccountId.Value))
                    .ToList()
                    .GroupBy(t => t.RelatedAccountId!.Value)
                    .ToDictionary(g => g.Key, g =>
                    {
                        var m = g.First();
                        return new ExpenseMirrorInfo(m.FromAccount, m.EmployeeId);
                    });

                var rows = MonthlyDraftService.BuildExpenseRepeatDraft(
                    lastMonthExpenses, existingThisMonth, mirrors, today);
                if (rows.Count == 0)
                {
                    MessageBox.Show(
                        "لا توجد مصروفات في الشهر الماضي لتكرارها (الرواتب مستبعدة — لها مسودة رواتب في صفحة الموظفين).",
                        "تكرار مصروفات الشهر الماضي",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var preview = new MonthlyDraftPreviewWindow(
                    "تكرار مصروفات الشهر الماضي — معاينة",
                    $"مصروفات {lastMonth.Month}/{lastMonth.Year} ستُدخل في {today.Month}/{today.Year} " +
                    "بنفس الوصف والفئة والمستلم وطريقة الدفع، وبتاريخ نفس اليوم مقصوصًا عند اليوم. " +
                    "عدّل أي صف أو ألغِ اختياره قبل التأكيد.",
                    rows, existingThisMonth, MonthlyDraftKind.ExpenseRepeat,
                    r => MonthlyDraftService.ComputeBalanceWarnings(_dbContext, r))
                {
                    Owner = Window.GetWindow(this)
                };
                if (preview.ShowDialog() != true)
                    return;

                var (count, total) = MonthlyDraftService.ApplyDraft(
                    _dbContext, rows, MonthlyDraftKind.ExpenseRepeat,
                    CurrentUser.LoggedInUser?.EmployeeId,
                    CurrentUser.LoggedInUser?.Id,
                    CurrentUser.LoggedInUser?.Username);
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                if ((YearComboBox.ItemsSource as List<string>)?.Contains(today.Year.ToString()) == true)
                    YearComboBox.SelectedValue = today.Year.ToString();
                ApplyFilter();
                RefreshEntrySuggestions();
                ToastNotificationWindow.ShowSuccess(
                    "تم تكرار مصروفات الشهر الماضي",
                    $"أُدخل {count} مصروف بإجمالي {total:N2} ج.م في {today.Month}/{today.Year} بمرايا خزينة.");
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تكرار مصروفات الشهر الماضي", ex.InnerException ?? ex, "تكرار مصروفات الشهر الماضي");
            }
        }

        // إيصال صرف لمصروف محفوظ، بإعادة استعلام لحظة الضغط من
        // زر التوست. قراءة وطباعة فقط، بلا تغيير في الحسابات؛
        // المستلم الناقص يُصرَّح «غير مسجل» ولا يُخترع.
        private void PrintReceiptForExpense(int expenseId)
        {
            try
            {
                var expense = _dbContext.OfficeExpenses.AsNoTracking()
                    .FirstOrDefault(e => e.ID == expenseId);
                if (expense == null)
                {
                    MessageBox.Show("المصروف لم يعد موجودًا. حدّث الشاشة وحاول مجددًا.",
                        "إيصال صرف مصروف", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var mirror = _dbContext.TreasuryTransactions.AsNoTracking()
                    .FirstOrDefault(t => t.Type == TransactionType.OfficeExpense
                                         && t.RelatedAccountId == expense.ID);
                var settings = SettingsManager.CurrentSettings;
                var receiptData = new ReceiptData(
                    ReceiptKind.OfficeExpense,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    $"EXP-{expense.ID}",
                    expense.Date,
                    string.IsNullOrWhiteSpace(expense.Receiver)
                        ? "غير مسجل" : expense.Receiver.Trim(),
                    null,
                    expense.Amount,
                    expense.PaymentMethod,
                    mirror?.FromAccount ?? expense.PaymentMethod,
                    expense.Description,
                    $"فئة: {expense.Category} — نوع: {expense.ExpenseType}",
                    null,
                    null,
                    DateTime.Now,
                    OfficeActivity: "مكتب استشارات هندسية",
                    OfficeAddress: CleanSetting(settings?.CompanyAddress),
                    OfficePhone: CleanSetting(settings?.CompanyPhone),
                    OfficeEmail: CleanSetting(settings?.CompanyEmail),
                    Notes: expense.Notes);
                ReceiptPrintHelper.ShowPrintWindow(receiptData, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء إيصال صرف المصروف", ex.InnerException ?? ex, "إيصال صرف مصروف");
            }
        }

        private static string? CleanSetting(string? value)
            => string.IsNullOrWhiteSpace(value) || value == "Default Address"
                ? null : value.Trim();

        private void CancelButton_Click(object? sender, RoutedEventArgs? e)
        {
            // العودة لوضع الإضافة (لا يوجد زر «إضافة» منفصل، فتعطيل الحقول
            // كان يترك المستخدم في طريق مسدود حتى يعيد فتح الصفحة)
            _isAddingOrEditing = true;
            _currentEditingExpense = null;
            ClearInputFields();
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            SaveAndAddAnotherButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            FormTitleTextBlock.Text = "إضافة مصروف جديد";
        }

        private void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;
            if (sender is Button btn && btn.CommandParameter is OfficeExpense exp)
            {
                if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"متأكد من حذف\n{exp.Description} ؟\nسيتم حذف حركة الخزينة المرتبطة به أيضًا.", "تأكيد", yesText: "نعم، احذف"))
                    return;

                using var dbTransaction = _dbContext.Database.BeginTransaction();
                try
                {
                    var mirror = FindExpenseMirror(exp);
                    if (mirror != null)
                        _dbContext.TreasuryTransactions.Remove(mirror);
                    _dbContext.OfficeExpenses.Remove(exp);
                    _dbContext.SaveChanges();
                    dbTransaction.Commit();
                }
                catch (Exception ex)
                {
                    dbTransaction.Rollback();
                    ArabicError.Show(Window.GetWindow(this), "حذف مصروف المكتب", ex.InnerException ?? ex);
                    return;
                }

                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                if (_currentEditingExpense?.ID == exp.ID)
                {
                    _currentEditingExpense = null;
                    ClearInputFields();
                }
                ApplyFilter();
            }
        }

        // ---------- التصدير والطباعة عبر نواة التصدير الموحدة ----------
        // لقطة واحدة لحظة الضغط: تُقرأ فلاتر الشاشة كلها (السنة/الشهر/النوع/
        // الفئة/نص البحث) مرة واحدة، ثم يعيد الباني تطبيقها كلها على البيانات
        // — البحث لم يعد يُتجاهل كما في مسارَي Excel/PDF المنفصلين السابقين.
        private ReportDocument BuildExportDocumentSnapshot()
        {
            var snapshot = CaptureFilterSnapshot();
            // نفس دفع الفلاتر إلى SQL كالشاشة: الفترة والنوع
            // والفئة واستبعاد الرواتب، والباني يعيد تطبيق الكل
            var query = _dbContext.OfficeExpenses
                .AsNoTracking()
                .Where(o => o.Date >= snapshot.PeriodStart && o.Date < snapshot.PeriodEnd);
            if (snapshot.ExpenseTypeFilter != OfficeExpensesReportBuilder.AllFilter)
                query = query.Where(o => o.ExpenseType == snapshot.ExpenseTypeFilter);
            if (snapshot.CategoryFilter != OfficeExpensesReportBuilder.AllFilter)
                query = query.Where(o => o.Category == snapshot.CategoryFilter);
            if (snapshot.ExcludeSalaryRows)
                query = query.Where(
                    o => o.Category != MonthlyDraftService.SalaryCategory);
            var expenses = query.ToList();
            var custodyOwners = LoadCustodyOwners(expenses);
            return OfficeExpensesReportBuilder.BuildDocument(expenses, custodyOwners, snapshot);
        }

        // صاحب العهدة من حركة الخزينة المرآة: FromAccount = «عهدة {الاسم}»
        // والربط بـ RelatedAccountId = رقم المصروف (اتفاقية الحفظ الحالية)،
        // مع توافق المرايا القديمة غير المرتبطة (مطابقة وصف/مبلغ/تاريخ).
        private Dictionary<int, string> LoadCustodyOwners(List<OfficeExpense> expenses)
        {
            var owners = new Dictionary<int, string>();
            if (expenses.Count == 0)
                return owners;

            var ids = expenses.Select(e => e.ID).ToList();
            var mirrors = _dbContext.TreasuryTransactions
                .AsNoTracking()
                .Where(t => t.Type == TransactionType.OfficeExpense
                            && t.RelatedAccountId != null
                            && ids.Contains(t.RelatedAccountId.Value))
                .Select(t => new { t.RelatedAccountId, t.FromAccount })
                .ToList();
            foreach (var mirror in mirrors)
            {
                var owner = OfficeExpensesReportBuilder.CustodyOwnerFromAccount(mirror.FromAccount);
                if (owner != null && mirror.RelatedAccountId.HasValue)
                    owners[mirror.RelatedAccountId.Value] = owner;
            }

            var legacy = _dbContext.TreasuryTransactions
                .AsNoTracking()
                .Where(t => (t.Type == TransactionType.Withdrawal || t.Type == TransactionType.Expense)
                            && t.RelatedAccountId == null
                            && t.FromAccount != null
                            && t.FromAccount.StartsWith("عهدة "))
                .Select(t => new { t.FromAccount, t.Description, t.Amount, t.Date })
                .ToList();
            foreach (var expense in expenses.Where(e => !owners.ContainsKey(e.ID)))
            {
                var match = legacy.FirstOrDefault(t =>
                    t.Description == $"مصروف مكتب: {expense.Description}"
                    && t.Amount == expense.Amount && t.Date == expense.Date);
                var owner = OfficeExpensesReportBuilder.CustodyOwnerFromAccount(match?.FromAccount);
                if (owner != null)
                    owners[expense.ID] = owner;
            }
            return owners;
        }

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var document = BuildExportDocumentSnapshot();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير مصروفات المكتب", ex.InnerException ?? ex);
            }
        }

        // الطباعة من نفس المستند: نافذة معاينة/طباعة موحدة
        // (معاينة BuildGeneric، طباعة مباشرة على طابعة مختارة،
        // وحفظ PDF/HTML/Excel من النافذة) — لا PDF مؤقت للطابعة
        // الافتراضية. سياق التدقيق Print من المستند نفسه كما كان.
        private void Print_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var document = BuildExportDocumentSnapshot();
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة مصروفات المكتب", ex.InnerException ?? ex, "خطأ في الطباعة");
            }
        }

        private void ApplyFilter_Click(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
        }

        private void ClearFilter_Click(object sender, RoutedEventArgs e)
        {
            MonthComboBox.SelectedIndex = 0;
            YearComboBox.SelectedValue = DateTime.Now.Year.ToString();
            ExpenseTypeFilterComboBox.SelectedValue =
                DefaultExpenseTypeFilter;
            CategoryFilterComboBox.SelectedValue = "الكل";
            SearchTextBox.Clear();
            ApplyFilter();
        }

        private void MonthComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void YearComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void ExpenseTypeFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void CategoryFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        // لقطة فلاتر الشاشة كما هي لحظة القراءة — مصدر واحد للشاشة والتصدير.
        private OfficeExpensesFilterSnapshot CaptureFilterSnapshot()
        {
            int monthIndex = MonthComboBox?.SelectedIndex ?? 0;
            if (monthIndex < 0 || monthIndex > 12) monthIndex = 0;
            return new OfficeExpensesFilterSnapshot
            {
                Year = int.TryParse(YearComboBox?.SelectedItem as string, out int year)
                    ? year : DateTime.Now.Year,
                MonthIndex = monthIndex,
                MonthName = MonthComboBox?.SelectedItem?.ToString() ?? "الكل",
                // لقطة واحدة للشاشة والتصدير والطباعة: فرض «مكتب»
                // هنا يحجب الشخصي عن غير المالك في الثلاثة معًا
                ExpenseTypeFilter = EffectiveExpenseTypeFilter(
                    PermissionService.CurrentRole,
                    ExpenseTypeFilterComboBox?.SelectedItem?.ToString()),
                CategoryFilter = CategoryFilterComboBox?.SelectedItem?.ToString() ?? "الكل",
                Search = SearchTextBox?.Text?.Trim() ?? string.Empty,
                ExcludeSalaryRows = !CanSeeSalaries,
                IssuedAt = DateTime.Now,
                OfficeName = CompanyInfoService.CompanyName,
                UserName = CurrentUser.LoggedInUser?.Username
            };
        }

        // نقطة التحديث الوحيدة للشبكة وخانة الإجمالي معًا: لقطة فلاتر
        // واحدة تُنتج الصفوف المعروضة، ومنها نفسها يُحسب الإجمالي —
        // وكل معالجات الفلاتر (سنة/شهر/نوع/فئة/بحث/مسح/تحديث) تمر هنا،
        // فتتحدث الخانة فورًا مع أي تغيير. التصدير/الطباعة يلتقطان
        // اللقطة نفسها (CaptureFilterSnapshot) ويطبقان ApplyFilters
        // نفسها ثم ComputeFilterTotal نفسها في ملخص المستند.
        private void ApplyFilter()
        {
            var snapshot = CaptureFilterSnapshot();
            _officeExpenses.Clear();
            foreach (var item in GetFilteredExpenses(snapshot))
                _officeExpenses.Add(item);
            UpdateStatistics(snapshot);
        }

        private List<OfficeExpense> GetFilteredExpenses(OfficeExpensesFilterSnapshot snapshot)
        {
            if (_dbContext == null)
                return new List<OfficeExpense>();
            // الفترة والنوع والفئة واستبعاد الرواتب تُدفع إلى SQL
            // فلا تصل للذاكرة إلا صفوف مرشحة؛ الباني يعيد تطبيق
            // كل الفلاتر (ومعها البحث) بنفس منطق التصدير حتى لا
            // تتباعد الشاشة عنه.
            // بلا AsNoTracking: صفوف الشبكة تُعدَّل وتُحذف من
            // السياق نفسه، وهوية الكيان المتتبَّع تحمي الحفظ
            var query = _dbContext.OfficeExpenses
                .Where(o => o.Date >= snapshot.PeriodStart && o.Date < snapshot.PeriodEnd);
            if (snapshot.ExpenseTypeFilter != OfficeExpensesReportBuilder.AllFilter)
                query = query.Where(o => o.ExpenseType == snapshot.ExpenseTypeFilter);
            if (snapshot.CategoryFilter != OfficeExpensesReportBuilder.AllFilter)
                query = query.Where(o => o.Category == snapshot.CategoryFilter);
            if (snapshot.ExcludeSalaryRows)
                query = query.Where(
                    o => o.Category != MonthlyDraftService.SalaryCategory);
            return OfficeExpensesReportBuilder.ApplyFilters(query.ToList(), snapshot);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
            MessageBox.Show("تم تحديث البيانات بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private bool ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(DescriptionTextBox.Text?.Trim()))
            {
                MessageBox.Show("الوصف مطلوب", "تنبيه");
                return false;
            }
            decimal? amt = MoneyTextParser.TryParse(AmountTextBox.Text);
            if (!amt.HasValue || amt.Value <= 0)
            {
                MessageBox.Show("المبلغ غير صحيح", "تنبيه");
                return false;
            }
            if (!DatePicker.SelectedDate.HasValue)
            {
                MessageBox.Show("اختر التاريخ", "تنبيه");
                return false;
            }
            if (ExpenseTypeComboBox.SelectedItem == null)
            {
                MessageBox.Show(
                    _currentEditingExpense != null
                    && _currentEditingExpense.ExpenseType is not ("مكتب" or "شخصي")
                        ? "نوع هذا المصروف غير محدد حاليًا — اختر «مكتب» أو «شخصي» صراحة قبل الحفظ حتى لا يُصنَّف نيابة عنك"
                        : "اختر نوع المصروف",
                    "تنبيه");
                return false;
            }
            if (CategoryComboBox.SelectedItem == null)
            {
                MessageBox.Show("اختر الفئة", "تنبيه");
                return false;
            }
            return true;
        }

        // تعبئة النموذج من مصروف (تعديل) أو مسودة تكرار؛ عند
        // التكرار تُمرَّر مرآة الأصل صراحة لاشتقاق صاحب العهدة،
        // لأن مسودة بلا رقم قد تطابق مرآة قديمة بالوصف والمبلغ
        // وتاريخ اليوم خطأً لو بُحث عنها كأنها مصروف محفوظ.
        private void FillFormFromExpense(
            OfficeExpense exp,
            TreasuryTransaction? mirrorOverride = null,
            bool useMirrorOverride = false)
        {
            DescriptionTextBox.Text = exp.Description;
            AmountTextBox.Text = exp.Amount.ToString("N2");
            DatePicker.SelectedDate = exp.Date;
            // قيم قديمة خارج القوائم (نوع فارغ، فئة/طريقة دفع غير مدرجة) يجب ألا
            // تتحول صامتًا لقيمة أخرى عند الحفظ
            // غير محدد النوع يبقى بلا اختيار ظاهرًا: تحويله
            // صامتًا إلى «مكتب» كان يعيد تصنيفه عند أي حفظ،
            // والتحقق يطلب اختيارًا صريحًا قبل الحفظ
            ExpenseTypeComboBox.SelectedItem =
                (ExpenseTypeComboBox.ItemsSource as List<string>)?.Contains(exp.ExpenseType ?? "") == true
                    ? exp.ExpenseType : null;
            UpdateCategoriesBasedOnExpenseType();
            if (CategoryComboBox.ItemsSource is List<string> categories &&
                !string.IsNullOrEmpty(exp.Category) && !categories.Contains(exp.Category))
            {
                categories.Add(exp.Category);
                CategoryComboBox.ItemsSource = null;
                CategoryComboBox.ItemsSource = categories;
            }
            CategoryComboBox.SelectedItem = exp.Category;
            if (TreasuryAccountComboBox.ItemsSource is List<string> methods &&
                !string.IsNullOrEmpty(exp.PaymentMethod) && !methods.Contains(exp.PaymentMethod))
            {
                methods.Add(exp.PaymentMethod);
                TreasuryAccountComboBox.ItemsSource = null;
                TreasuryAccountComboBox.ItemsSource = methods;
            }
            TreasuryAccountComboBox.SelectedItem = exp.PaymentMethod;
            if (exp.PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod)
            {
                EmployeeAdvanceLabel.Visibility = Visibility.Visible;
                EmployeeAdvanceComboBox.Visibility = Visibility.Visible;
                // صاحب العهدة الحالي من مرآة الخزينة — لا من المستلم:
                // قد يدفع صاحب العهدة لمورد أو موظف آخر، ومطابقة
                // المستلم كانت تعيد تعيين العهدة له عند أي حفظ.
                var mirror = useMirrorOverride
                    ? mirrorOverride : FindExpenseMirror(exp);
                Employee? currentOwner = null;
                if (mirror?.EmployeeId != null)
                {
                    currentOwner = _dbContext.Employees
                        .FirstOrDefault(em => em.Id == mirror.EmployeeId.Value);
                }
                else if (OfficeExpenseCustodyEdit.OwnerNameFromAccount(mirror?.FromAccount) is string ownerName)
                {
                    // مرآة قديمة بلا رقم موظف: مطابقة الاسم في الذاكرة
                    // حتى تُقارن بعد قصّ المسافات كما كُتب الحساب.
                    currentOwner = _dbContext.Employees.ToList()
                        .FirstOrDefault(em => em.Name.Trim() == ownerName);
                }
                RefreshCustodyEmployeeOptions(currentOwner);
                var initialOwnerId = OfficeExpenseCustodyEdit.ResolveInitialEmployeeId(
                    _custodyEmployees.Select(em => (em.Id, em.Name)),
                    mirror?.FromAccount,
                    mirror?.EmployeeId);
                EmployeeAdvanceComboBox.SelectedItem = initialOwnerId == null
                    ? null
                    : _custodyEmployees.FirstOrDefault(em => em.Id == initialOwnerId.Value);
            }
            else
            {
                RefreshCustodyEmployeeOptions();
            }
            NotesTextBox.Text = exp.Notes ?? "";
            if (exp.Category == "رواتب الموظفين")
            {
                ReceiverEmployeeComboBox.SelectedItem = Employees.FirstOrDefault(em => em.Name == exp.Receiver);
            }
            else
            {
                ReceiverOtherTextBox.Text = exp.Receiver ?? "";
            }
        }

        // مسح حقول الإدخال؛ بعد الحفظ يُبقى سياق الإدخال المتكرر
        // (النوع والفئة وطريقة الدفع وصاحب العهدة والتاريخ) ويُمسح
        // الوصف والمبلغ والمستلم والملاحظات فقط. المسح الكامل
        // للإلغاء والتهيئة كما كان.
        private void ClearInputFields(bool keepEntryContext = false)
        {
            DescriptionTextBox.Clear();
            AmountTextBox.Clear();
            NotesTextBox.Clear();
            ReceiverOtherTextBox.Clear();
            ReceiverEmployeeComboBox.SelectedIndex = -1;
            if (keepEntryContext)
                return;
            DatePicker.SelectedDate = DateTime.Today;
            ExpenseTypeComboBox.SelectedValue = "مكتب";
            UpdateCategoriesBasedOnExpenseType();
            CategoryComboBox.SelectedIndex = 0;
            TreasuryAccountComboBox.SelectedIndex = -1;
            // عودة لوضع الإضافة: لا صاحب عهدة مختارًا ولا صاحب حالي
            // غير نشط باقيًا في القائمة لعهدة جديدة
            EmployeeAdvanceComboBox.SelectedItem = null;
            EmployeeAdvanceLabel.Visibility = Visibility.Collapsed;
            EmployeeAdvanceComboBox.Visibility = Visibility.Collapsed;
            RefreshCustodyEmployeeOptions();
        }

        private void EnableInputFields(bool enable)
        {
            DescriptionTextBox.IsEnabled = enable;
            AmountTextBox.IsEnabled = enable;
            DatePicker.IsEnabled = enable;
            ExpenseTypeComboBox.IsEnabled = enable;
            CategoryComboBox.IsEnabled = enable;
            TreasuryAccountComboBox.IsEnabled = enable;
            EmployeeAdvanceComboBox.IsEnabled = enable;
            NotesTextBox.IsEnabled = enable;
            ReceiverOtherTextBox.IsEnabled = enable;
            ReceiverEmployeeComboBox.IsEnabled = enable;
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var box = sender as TextBox;
            e.Handled = box == null || !IsAmountTextInputAllowed(
                box.Text, e.Text, box.SelectionStart, box.SelectionLength);
        }

        /// <summary>
        /// فلتر خانة مبلغ المصروف بنفس قارئ الحفظ
        /// (MoneyTextParser): أرقام عربية/غربية وفاصلة أو نقطة
        /// عشرية بلا اعتماد على ثقافة الجهاز. يُفحص النص
        /// المقترح بعد استبدال التحديد لا الإلحاق الأعمى،
        /// وتُمنع علامة عشرية ثانية تعيد تفسير الأولى
        /// («100,50» ثم نقطة تصبح 10050 عند القراءة).
        /// فواصل آلاف قائمة من تعبئة التعديل (N2) تبقى قابلة
        /// للكتابة حولها ما لم تُضف علامة عشرية جديدة.
        /// </summary>
        internal static bool IsAmountTextInputAllowed(
            string? current, string? input,
            int selectionStart, int selectionLength)
        {
            current ??= string.Empty;
            if (string.IsNullOrEmpty(input))
                return false;
            int start = Math.Clamp(selectionStart, 0, current.Length);
            int length = Math.Clamp(
                selectionLength, 0, current.Length - start);
            string proposed = current.Remove(start, length)
                .Insert(start, input);

            bool addsDecimalPoint = input.Any(
                c => c == '.' || c == '٫');
            bool addsComma = input.Contains(',');
            int decimalPoints = proposed.Count(
                c => c == '.' || c == '٫');
            int commas = proposed.Count(c => c == ',');
            if (decimalPoints > 1)
                return false;
            // نقطة/علامة عربية مع فاصلة قائمة: القراءة عندئذ
            // تعامل الفاصلة آلافًا فيتضخم المبلغ صامتًا.
            if ((addsDecimalPoint && commas > 0)
                || (addsComma && decimalPoints > 0))
                return false;
            // فواصل متعددة لا تُقبل إلا تجميع آلاف سليمًا
            // (1,234,567): فاصلة ثانية بعد فاصلة عشرية
            // («100,5,») تحوّلها القراءة إلى آلاف فيتضخم
            // المبلغ، والتجميع السليم وحده معناه آلاف فعلًا.
            if (addsComma && commas > 1)
            {
                string[] groups = proposed.Split(',');
                bool grouping = groups[0].Length is >= 1 and <= 3
                    && groups.All(g => g.All(char.IsDigit))
                    && groups.Skip(1).Take(groups.Length - 2)
                        .All(g => g.Length == 3)
                    && groups[^1].Length <= 3;
                if (!grouping)
                    return false;
            }
            return MoneyTextParser.TryParse(proposed).HasValue;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الرئيسية من Shell بدل فتح
            // HomePage موازية؛ بلا مشترك يبقى الكلاسيكي
            if (RequestRoute("home"))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private void OfficeExpensesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isAddingOrEditing && OfficeExpensesDataGrid.SelectedItem is OfficeExpense exp)
            {
                FillFormFromExpense(exp);
            }
        }
    }
    /// <summary>
    /// لقطة فلاتر شاشة مصروفات المكتب لحظة الضغط على تصدير/طباعة.
    /// الشهر 0 = السنة كلها، و«الكل» في النوع/الفئة تعني بلا تصفية —
    /// لكنها تُوسم صراحة في الترويسة واسم الملف حتى لا تُقرأ كمكتب فقط.
    /// </summary>
    public sealed class OfficeExpensesFilterSnapshot
    {
        public int Year { get; set; } = DateTime.Now.Year;
        public int MonthIndex { get; set; }
        public string MonthName { get; set; } = "الكل";
        public string ExpenseTypeFilter { get; set; } = OfficeAccountsContent.DefaultExpenseTypeFilter;
        public string CategoryFilter { get; set; } = "الكل";
        public string Search { get; set; } = string.Empty;
        /// <summary>
        /// استبعاد صفوف الرواتب من الشاشة والتصدير معًا (دور
        /// الموظف/العارض) — تُفرض في لقطة الفلاتر لا في الواجهة.
        /// </summary>
        public bool ExcludeSalaryRows { get; set; }
        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? OfficeName { get; set; }
        public string? UserName { get; set; }

        public DateTime PeriodStart => MonthIndex == 0
            ? new DateTime(Year, 1, 1)
            : new DateTime(Year, MonthIndex, 1);

        // نهاية حصرية حتى لا يضيع آخر يوم إذا كان به وقت
        public DateTime PeriodEnd => MonthIndex == 0
            ? PeriodStart.AddYears(1)
            : PeriodStart.AddMonths(1);

        public string PeriodText => MonthIndex == 0 ? $"سنة {Year}" : $"{MonthName} {Year}";
    }

    /// <summary>
    /// نتيجة حساب «إجمالي المصروفات حسب الفلتر» لصفوف معروضة بعينها.
    /// التقسيم مكتب/شخصي/غير محدد تقسيم شامل متنافٍ (كل صف في بند
    /// واحد بالضبط)، فمجموع البنود يساوي الإجمالي دائمًا بلا ازدواج؛
    /// وعند غياب غير المحدد يكون مكتب + شخصي = الإجمالي.
    /// </summary>
    internal sealed class OfficeExpensesFilterTotal
    {
        public decimal Total { get; init; }
        public int Count { get; init; }
        public decimal OfficeTotal { get; init; }
        public int OfficeCount { get; init; }
        public decimal PersonalTotal { get; init; }
        public int PersonalCount { get; init; }
        public decimal UnknownTotal { get; init; }
        public int UnknownCount { get; init; }
        public string PeriodText { get; init; } = string.Empty;
        /// <summary>فلتر النوع «الكل» — عندها فقط يُعرض تفصيل مكتب/شخصي.</summary>
        public bool IsAllTypes { get; init; }
    }

    /// <summary>
    /// بناء مستند كشف المصروفات (مكتب/شخصي) لنواة التصدير الموحدة:
    /// منطق نقي بلا قاعدة بيانات ولا واجهة — يعيد تطبيق كل فلاتر اللقطة
    /// بما فيها نص البحث، ويفصل الشخصي عن المكتب في كل صف وملخص،
    /// فيخرج نفس المحتوى في Excel/HTML/PDF/CSV والطباعة.
    /// </summary>
    internal static class OfficeExpensesReportBuilder
    {
        public const string OfficeType = "مكتب";
        public const string PersonalType = "شخصي";
        public const string UnknownType = "غير محدد";
        public const string AllFilter = "الكل";

        /// <summary>كل فلاتر الشاشة: فترة/نوع/فئة/بحث (وصف، فئة، مستلم).</summary>
        public static List<OfficeExpense> ApplyFilters(
            IEnumerable<OfficeExpense> source, OfficeExpensesFilterSnapshot snapshot)
        {
            var query = source.Where(o => o.Date >= snapshot.PeriodStart && o.Date < snapshot.PeriodEnd);
            if (snapshot.ExcludeSalaryRows)
                query = query.Where(o => !MonthlyDraftService.IsSalaryCategory(o.Category));
            if (snapshot.ExpenseTypeFilter != AllFilter)
                query = query.Where(o => o.ExpenseType == snapshot.ExpenseTypeFilter);
            if (snapshot.CategoryFilter != AllFilter)
                query = query.Where(o => o.Category == snapshot.CategoryFilter);
            if (!string.IsNullOrEmpty(snapshot.Search))
            {
                // مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين)
                string search = snapshot.Search;
                query = query.Where(o => GlobalSearchService.MatchesListQuery(
                    new[] { o.Description, o.Category, o.Receiver }, search));
            }
            return query.OrderByDescending(o => o.Date).ThenByDescending(o => o.ID).ToList();
        }

        /// <summary>
        /// حساب إجمالي الفلتر من الصفوف المعروضة نفسها — لا يعيد تطبيق
        /// أي فلتر ولا يقرأ قاعدة بيانات، فلا سبيل لانحرافه عن الجدول.
        /// الشاشة تمرر صفوف شبكتها، وBuildDocument يمرر صفوف مستنده
        /// (الناتجة من ApplyFilters واللقطة نفسيهما)، فيتطابق إجمالي
        /// الخانة مع ملخص التصدير لنفس الفلتر بحكم وحدة الدالة.
        /// </summary>
        public static OfficeExpensesFilterTotal ComputeFilterTotal(
            IEnumerable<OfficeExpense> displayedRows, OfficeExpensesFilterSnapshot snapshot)
        {
            decimal total = 0, office = 0, personal = 0, unknown = 0;
            int count = 0, officeCount = 0, personalCount = 0, unknownCount = 0;
            foreach (var row in displayedRows)
            {
                total += row.Amount;
                count++;
                switch (NormalizeType(row.ExpenseType))
                {
                    case OfficeType:
                        office += row.Amount;
                        officeCount++;
                        break;
                    case PersonalType:
                        personal += row.Amount;
                        personalCount++;
                        break;
                    default:
                        unknown += row.Amount;
                        unknownCount++;
                        break;
                }
            }
            return new OfficeExpensesFilterTotal
            {
                Total = total,
                Count = count,
                OfficeTotal = office,
                OfficeCount = officeCount,
                PersonalTotal = personal,
                PersonalCount = personalCount,
                UnknownTotal = unknown,
                UnknownCount = unknownCount,
                PeriodText = snapshot.PeriodText,
                IsAllTypes = snapshot.ExpenseTypeFilter == AllFilter
            };
        }

        /// <summary>نوع مطبَّع للتجميع: أي قيمة خارج مكتب/شخصي لا تُبتلع في أحدهما.</summary>
        public static string NormalizeType(string? expenseType)
        {
            var type = expenseType?.Trim();
            return type == OfficeType || type == PersonalType ? type : UnknownType;
        }

        private static string DisplayType(OfficeExpense expense)
        {
            var normalized = NormalizeType(expense.ExpenseType);
            var raw = expense.ExpenseType?.Trim();
            return normalized == UnknownType && !string.IsNullOrEmpty(raw)
                ? $"{UnknownType} ({raw})"
                : normalized;
        }

        /// <summary>صاحب العهدة من حساب مرآة الخزينة «عهدة {الاسم}»؛ غيره = لا عهدة.</summary>
        public static string? CustodyOwnerFromAccount(string? fromAccount)
        {
            const string prefix = "عهدة ";
            var account = fromAccount?.Trim();
            if (account == null || !account.StartsWith(prefix, StringComparison.Ordinal))
                return null;
            var owner = account[prefix.Length..].Trim();
            return owner.Length > 0 ? owner : null;
        }

        public static ReportDocument BuildDocument(
            IEnumerable<OfficeExpense> expenses,
            IReadOnlyDictionary<int, string> custodyOwnerByExpenseId,
            OfficeExpensesFilterSnapshot snapshot)
        {
            var rows = ApplyFilters(expenses, snapshot);
            // نفس دالة حساب خانة الشاشة على نفس الصفوف: ملخص التصدير
            // وإجمالي الفلتر المعروض رقم واحد بحكم وحدة المصدر.
            var totals = ComputeFilterTotal(rows, snapshot);

            string typeLabel = snapshot.ExpenseTypeFilter switch
            {
                OfficeType => "مكتب فقط",
                PersonalType => "شخصي فقط",
                _ => "الكل (مكتب + شخصي)"
            };
            string title = snapshot.ExpenseTypeFilter switch
            {
                OfficeType => "كشف مصروفات المكتب",
                PersonalType => "كشف المصروفات الشخصية",
                _ => "كشف المصروفات (مكتب + شخصي)"
            };
            string searchLabel = string.IsNullOrEmpty(snapshot.Search)
                ? "بدون بحث" : $"بحث {Truncate(snapshot.Search, 30)}";

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName ?? string.Empty,
                    ReportType = title,
                    Title = title,
                    // الفلاتر والبحث وعدد الصفوف في اسم الملف أيضًا (النواة تعقّمه)
                    EntityName = $"النوع {typeLabel} الفئة {snapshot.CategoryFilter} {searchLabel} الصفوف {rows.Count}",
                    PeriodText = snapshot.PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"نوع المصروف: {typeLabel}",
                        $"الفئة: {snapshot.CategoryFilter}",
                        $"السنة: {snapshot.Year}",
                        $"الشهر: {(snapshot.MonthIndex == 0 ? "الكل (السنة كاملة)" : snapshot.MonthName)}",
                        string.IsNullOrEmpty(snapshot.Search)
                            ? "نص البحث: لا يوجد"
                            : $"نص البحث: «{snapshot.Search}» (يُبحث في الوصف والفئة والمستلم)",
                        $"عدد الصفوف: {rows.Count}"
                    },
                    IssuedAt = snapshot.IssuedAt,
                    UserName = snapshot.UserName
                }
            };

            // ملخص مفصول صراحة حتى عند «الكل» أو عند تصفية نوع واحد (يظهر صفرًا)
            var summary = new SummarySection { Title = "ملخص المصروفات" };
            summary.Metrics.Add(new SummaryMetric("عدد الصفوف",
                ReportValue.FromNumber(totals.Count)));
            summary.Metrics.Add(new SummaryMetric($"إجمالي مصروفات المكتب ({totals.OfficeCount} صف)",
                ReportValue.FromMoney(totals.OfficeTotal), SummaryEmphasis.Expense));
            summary.Metrics.Add(new SummaryMetric($"إجمالي المصروفات الشخصية ({totals.PersonalCount} صف)",
                ReportValue.FromMoney(totals.PersonalTotal), SummaryEmphasis.Expense));
            if (totals.UnknownCount > 0)
                summary.Metrics.Add(new SummaryMetric($"إجمالي غير محدد النوع ({totals.UnknownCount} صف)",
                    ReportValue.FromMoney(totals.UnknownTotal), SummaryEmphasis.Expense));
            summary.Metrics.Add(new SummaryMetric("الإجمالي الكلي",
                ReportValue.FromMoney(totals.Total), SummaryEmphasis.Total));
            document.Sections.Add(summary);

            document.Sections.Add(BuildDetailsSection(rows, custodyOwnerByExpenseId));
            document.Sections.Add(BuildCategorySection(rows));

            int custodyWithoutOwner = rows.Count(o =>
                o.PaymentMethod?.Trim() == "من العهدة" && !custodyOwnerByExpenseId.ContainsKey(o.ID));
            var notes = new List<string>
            {
                "الشخصي والمكتب مفصولان في عمود النوع وفي الملخص وملخص الفئات؛ " +
                "الإجمالي الكلي مجموعهما (وأي غير محدد النوع إن وُجد).",
                "صاحب العهدة مأخوذ من حركة الخزينة المرآة للمصروف (حساب «عهدة {الاسم}»)؛ " +
                "فراغه يعني أن الدفع لم يكن من عهدة."
            };
            if (custodyWithoutOwner > 0)
                notes.Add($"تنبيه: {custodyWithoutOwner} صف مدفوع «من العهدة» بلا حركة مرآة " +
                          "معروفة، فصاحب عهدته غير ظاهر في هذا الكشف.");
            document.Sections.Add(new TextSection { Title = "ملاحظات", Paragraphs = notes });

            return document;
        }

        private static TableSection BuildDetailsSection(
            List<OfficeExpense> rows, IReadOnlyDictionary<int, string> custodyOwners)
        {
            var table = new TableSection
            {
                Title = "تفاصيل المصروفات",
                SheetName = "تفاصيل المصروفات",
                EmptyText = "لا توجد مصروفات مطابقة للفلاتر والبحث في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 13, ReportAlignment.Center),
                    new("category", "الفئة", ReportValueKind.Text, 22),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("receiver", "المستلم", ReportValueKind.Text, 20),
                    new("amount", "المبلغ", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true),
                    new("payment", "طريقة الدفع", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("custody", "صاحب العهدة", ReportValueKind.Text, 20),
                    new("notes", "ملاحظات", ReportValueKind.Text, 28)
                }
            };

            for (int i = 0; i < rows.Count; i++)
            {
                var expense = rows[i];
                custodyOwners.TryGetValue(expense.ID, out var custodyOwner);
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromDate(expense.Date),
                    ReportValue.FromText(DisplayType(expense)),
                    ReportValue.FromText(string.IsNullOrWhiteSpace(expense.Category) ? UnknownType : expense.Category),
                    ReportValue.FromText(expense.Description),
                    ReportValue.FromText(expense.Receiver),
                    ReportValue.FromMoney(expense.Amount),
                    ReportValue.FromText(expense.PaymentMethod),
                    ReportValue.FromText(custodyOwner),
                    ReportValue.FromText(expense.Notes)));
            }

            if (rows.Count > 0)
            {
                // خلية المبلغ فارغة: Excel يبني SUM حية وباقي الصيغ تعرض المجموع
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي الكلي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildCategorySection(List<OfficeExpense> rows)
        {
            var table = new TableSection
            {
                Title = "ملخص المصروفات حسب النوع والفئة",
                SheetName = "ملخص الفئات",
                EmptyText = "لا توجد مصروفات مطابقة للفلاتر والبحث في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("category", "الفئة", ReportValueKind.Text, 34),
                    new("count", "عدد السجلات", ReportValueKind.Number, 15, ReportAlignment.Center),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };

            // التجميع بالنوع والفئة معًا: فئة «أخرى» المكتب لا تختلط بشخصي
            var groups = rows
                .GroupBy(o => new
                {
                    Type = NormalizeType(o.ExpenseType),
                    Category = string.IsNullOrWhiteSpace(o.Category) ? UnknownType : o.Category.Trim()
                })
                .Select(g => new
                {
                    g.Key.Type,
                    g.Key.Category,
                    Count = g.Count(),
                    Total = g.Sum(o => o.Amount)
                })
                .OrderBy(g => TypeRank(g.Type))
                .ThenByDescending(g => g.Total)
                .ToList();

            foreach (var typeGroup in groups.GroupBy(g => g.Type))
            {
                foreach (var group in typeGroup)
                {
                    table.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(group.Type),
                        ReportValue.FromText(group.Category),
                        ReportValue.FromNumber(group.Count),
                        ReportValue.FromMoney(group.Total)));
                }
                // قيمة صريحة: مجموع هذا النوع فقط، لا كل صفوف الجدول
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.FromText(typeGroup.Key),
                    ReportValue.FromText($"إجمالي {typeGroup.Key}"),
                    ReportValue.FromNumber(typeGroup.Sum(g => g.Count)),
                    ReportValue.FromMoney(typeGroup.Sum(g => g.Total))));
            }

            if (rows.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي الكلي"),
                    ReportValue.FromNumber(rows.Count),
                    ReportValue.Empty));
            }
            return table;
        }

        private static int TypeRank(string type) => type switch
        {
            OfficeType => 0,
            PersonalType => 1,
            _ => 2
        };

        private static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : text[..maxLength];
    }
}
