// إيصال الصرف والحذف والتصدير والطباعة والمرشحات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class OfficeAccountsContent
    {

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
                    AppDialogs.Show("المصروف لم يعد موجودًا. حدّث الشاشة وحاول مجددًا.",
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
            AppDialogs.Show("تم تحديث البيانات بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private bool ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(DescriptionTextBox.Text?.Trim()))
            {
                AppDialogs.Show("الوصف مطلوب", "تنبيه");
                return false;
            }
            decimal? amt = MoneyTextParser.TryParse(AmountTextBox.Text);
            if (!amt.HasValue || amt.Value <= 0)
            {
                AppDialogs.Show("المبلغ غير صحيح", "تنبيه");
                return false;
            }
            if (!DatePicker.SelectedDate.HasValue)
            {
                AppDialogs.Show("اختر التاريخ", "تنبيه");
                return false;
            }
            if (ExpenseTypeComboBox.SelectedItem == null)
            {
                AppDialogs.Show(
                    _currentEditingExpense != null
                    && _currentEditingExpense.ExpenseType is not ("مكتب" or "شخصي")
                        ? "نوع هذا المصروف غير محدد حاليًا — اختر «مكتب» أو «شخصي» صراحة قبل الحفظ حتى لا يُصنَّف نيابة عنك"
                        : "اختر نوع المصروف",
                    "تنبيه");
                return false;
            }
            if (CategoryComboBox.SelectedItem == null)
            {
                AppDialogs.Show("اختر الفئة", "تنبيه");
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
    }
}
