using ClosedXML.Excel;
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SimpleAccountingAppNew.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SimpleAccountingAppNew
{
    public partial class OfficeAccountsForm : Window
    {
        private readonly AppDbContext _dbContext;
        private readonly ObservableCollection<OfficeExpense> _officeExpenses = new();
        public ObservableCollection<Employee> Employees { get; set; } = new();
        private OfficeExpense? _currentEditingExpense;
        private bool _isAddingOrEditing;

        public OfficeAccountsForm()
        {
            try
            {
                InitializeComponent();
                _dbContext = new AppDbContext();
                OfficeExpensesDataGrid.ItemsSource = _officeExpenses;

                ExpenseTypeComboBox.ItemsSource = new List<string> { "مكتب", "شخصي" };
                ExpenseTypeComboBox.SelectedValue = "مكتب";

                ExpenseTypeFilterComboBox.ItemsSource = new List<string> { "الكل", "مكتب", "شخصي" };
                ExpenseTypeFilterComboBox.SelectedValue = "الكل";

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

                try
                {
                    LoadCompanyLogo();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في تحميل شعار الشركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                try
                {
                    LoadEmployees();
                    ReceiverEmployeeComboBox.ItemsSource = Employees;
                    ReceiverEmployeeComboBox.DisplayMemberPath = "Name";
                    EmployeeAdvanceComboBox.ItemsSource = Employees;
                    EmployeeAdvanceComboBox.DisplayMemberPath = "Name";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في تحميل الموظفين: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                // قائمة ثابتة لطرق الدفع (4 حسابات رئيسية فقط)
                TreasuryAccountComboBox.ItemsSource = new List<string> { "كاش", "حساب بنكي", "محفظة", "فيزا", "من العهدة" };

                ExpenseTypeComboBox.SelectionChanged += ExpenseTypeComboBox_SelectionChanged;

                try
                {
                    LoadOfficeExpenses();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في تحميل المصروفات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                try
                {
                    CategoryComboBox_SelectionChanged(null, null);
                    UpdateCurrentTotal();
                    UpdateStatistics();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في تحديث الإحصائيات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                // توحيد الشبكة والإحصائيات والتصدير على نفس التصفية (السنة الحالية)
                ApplyFilter();

                // دائماً في وضع إضافة جديد
                _currentEditingExpense = null;
                _isAddingOrEditing = true;
                ClearInputFields();
                EnableInputFields(true);
                SaveButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تهيئة صفحة مصروفات المكتب:\n\n{ex.Message}\n\n{ex.StackTrace}", "خطأ في التهيئة", MessageBoxButton.OK, MessageBoxImage.Error);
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
                CategoryComboBox.ItemsSource = new List<string>
                {
                    "رواتب الموظفين", "إيجار", "فواتير (كهرباء، مياه، إنترنت)",
                    "لوازم مكتبية", "صيانة", "نفقات تسويق", "ضرائب ورسوم", "أخرى"
                };
            }
            else if (expenseType == "شخصي")
            {
                CategoryComboBox.ItemsSource = new List<string>
                {
                    "أكل", "نقل", "ملابس", "فواتير", "فواتير منزلية", "صحة", "تعليم", "ترفيه", "أخرى"
                };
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
                        MessageBox.Show($"حدث خطأ أثناء تحميل صورة الشعار: {ex.Message}", "خطأ في الصورة", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void LoadOfficeExpenses()
        {
            _officeExpenses.Clear();
            var expenses = _dbContext.OfficeExpenses
                .OrderByDescending(e => e.Date)
                .ToList();
            foreach (var exp in expenses)
                _officeExpenses.Add(exp);
            UpdateCurrentTotal();
            UpdateStatistics();
        }

        private void UpdateCurrentTotal()
        {
            var total = _officeExpenses.Sum(e => e.Amount);
            TotalExpensesText.Text = $"{total:N2} ج.م";
        }

        private void UpdateStatistics()
        {
            var total = _officeExpenses.Sum(e => e.Amount);
            var count = _officeExpenses.Count;
            var max = _officeExpenses.Any() ? _officeExpenses.Max(e => e.Amount) : 0;

            TotalExpensesText.Text = $"{total:N2} ج.م";
            CountExpensesText.Text = count.ToString();
            MaxExpenseText.Text = $"{max:N2} ج.م";

            UpdateCategorySummary(total);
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



        private void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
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
        {
            if (!ValidateInputs()) return;

            // قراءة القيم والتحقق منها قبل لمس الكائن المتتبَّع، حتى لا يبقى
            // معدّلًا في الذاكرة إذا توقف الحفظ (رصيد غير كافٍ مثلًا).
            string description = DescriptionTextBox.Text.Trim();
            decimal amount = decimal.Parse(AmountTextBox.Text);
            DateTime date = DatePicker.SelectedDate ?? DateTime.Today;
            string expenseType = ExpenseTypeComboBox.SelectedItem?.ToString() ?? "مكتب";
            string category = CategoryComboBox.SelectedItem?.ToString() ?? "أخرى";
            string? receiver = category == "رواتب الموظفين"
                ? (ReceiverEmployeeComboBox.SelectedItem as Employee)?.Name
                : ReceiverOtherTextBox.Text?.Trim();
            string? paymentMethod = TreasuryAccountComboBox.SelectedItem?.ToString();
            if (string.IsNullOrWhiteSpace(paymentMethod))
            {
                MessageBox.Show("الرجاء اختيار طريقة الدفع.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Employee? custodyEmployee = null;
            string fromAccount;
            if (paymentMethod == "من العهدة")
            {
                custodyEmployee = EmployeeAdvanceComboBox.SelectedItem as Employee;
                if (custodyEmployee == null)
                {
                    MessageBox.Show("الرجاء اختيار الموظف للصرف من عهدته.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                fromAccount = $"عهدة {custodyEmployee.Name.Trim()}";
            }
            else
            {
                fromAccount = paymentMethod; // كاش / حساب بنكي / محفظة / فيزا
                if (!_dbContext.TreasuryAccounts.Any(t => t.AccountName == fromAccount))
                {
                    var allAccounts = _dbContext.TreasuryAccounts.Select(t => t.AccountName).ToList();
                    MessageBox.Show($"لم يتم العثور على حساب خزينة باسم: {fromAccount}\n\nالأسماء الموجودة في قاعدة البيانات:\n{string.Join("\n", allAccounts)}\n\nالرجاء التأكد من إنشاء حساب الخزينة في صفحة الخزينة.",
                        "حساب غير موجود", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            // فحص الرصيد مع إضافة مبلغ المرآة القديمة عند التعديل من الحساب نفسه
            var oldMirror = _currentEditingExpense != null ? FindExpenseMirror(_currentEditingExpense) : null;
            decimal balance = _dbContext.TreasuryTransactions
                .Where(t => t.ToAccount == fromAccount).Sum(t => t.Amount)
                - _dbContext.TreasuryTransactions
                .Where(t => t.FromAccount == fromAccount).Sum(t => t.Amount);
            if (oldMirror != null && oldMirror.FromAccount == fromAccount)
                balance += oldMirror.Amount;

            if (balance < amount)
            {
                var proceed = MessageBox.Show(
                    $"رصيد حساب «{fromAccount}» غير كافٍ.\nالرصيد الحالي: {balance:N2} ج.م\nالمبلغ المطلوب: {amount:N2} ج.م\n\nهل تريد تسجيل المصروف رغم ذلك؟",
                    "رصيد غير كافٍ", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (proceed != MessageBoxResult.Yes) return;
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
                    EmployeeId = custodyEmployee?.Id ?? CurrentUser.LoggedInUser?.EmployeeId,
                    CreatedByUserId = CurrentUser.LoggedInUser?.Id,
                    CreatedByUsername = CurrentUser.LoggedInUser?.Username
                });
                _dbContext.SaveChanges();
                dbTransaction.Commit();
            }
            catch (Exception ex)
            {
                dbTransaction.Rollback();
                MessageBox.Show($"حدث خطأ أثناء الحفظ:\n{ex.InnerException?.Message ?? ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            SharedServices.TreasuryEvents.RaiseTransactionUpdated();
            _currentEditingExpense = null;
            // إظهار المصروف المحفوظ حتى لو كان بتاريخ خارج سنة التصفية الحالية
            if ((YearComboBox.ItemsSource as List<string>)?.Contains(expense.Date.Year.ToString()) == true)
                YearComboBox.SelectedValue = expense.Date.Year.ToString();
            ApplyFilter();
            ClearInputFields();
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            FormTitleTextBlock.Text = "إضافة مصروف جديد";
            MessageBox.Show("تم الحفظ بنجاح", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CancelButton_Click(object? sender, RoutedEventArgs? e)
        {
            // العودة لوضع الإضافة (لا يوجد زر «إضافة» منفصل، فتعطيل الحقول
            // كان يترك المستخدم في طريق مسدود حتى يعيد فتح الصفحة)
            _isAddingOrEditing = true;
            _currentEditingExpense = null;
            ClearInputFields();
            EnableInputFields(true);
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            FormTitleTextBlock.Text = "إضافة مصروف جديد";
        }

        private void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.CommandParameter is OfficeExpense exp)
            {
                if (MessageBox.Show($"متأكد من حذف\n{exp.Description} ؟\nسيتم حذف حركة الخزينة المرتبطة به أيضًا.", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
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
                    MessageBox.Show($"حدث خطأ أثناء الحذف:\n{ex.InnerException?.Message ?? ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void ExportToExcel_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveDialog = new SaveFileDialog
                {
                    Filter = "Excel Files (*.xlsx)|*.xlsx|All Files (*.*)|*.*",
                    FileName = $"تقرير_مصروفات_المكتب_{DateTime.Now:yyyy-MM-dd}.xlsx",
                    Title = "حفظ تقرير مصروفات المكتب",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    OverwritePrompt = true
                };

                if (saveDialog.ShowDialog() != true)
                    return;

                string filePath = saveDialog.FileName;

                using var workbook = new XLWorkbook();
                var ws = workbook.Worksheets.Add("تقرير المصروفات");

                // عنوان رئيسي
                ws.Cell(1, 1).Value = "تقرير مصروفات المكتب";
                ws.Cell(1, 1).Style.Font.FontSize = 18;
                ws.Cell(1, 1).Style.Font.Bold = true;
                ws.Range("A1:I1").Merge();
                ws.Range("A1:I1").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Range("A1:I1").Style.Fill.BackgroundColor = XLColor.FromHtml("#D6EAF8");

                // جدول التفاصيل
                string[] headers = { "م", "نوع المصروف", "الوصف", "الفئة", "المستلم", "المبلغ (ج.م)", "التاريخ", "طريقة الدفع", "ملاحظات" };
                for (int col = 1; col <= headers.Length; col++)
                {
                    ws.Cell(3, col).Value = headers[col - 1];
                    ws.Cell(3, col).Style.Font.Bold = true;
                    ws.Cell(3, col).Style.Fill.BackgroundColor = XLColor.FromHtml("#E5E7EB");
                    ws.Cell(3, col).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    ws.Cell(3, col).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                }

                int row = 4;
                int index = 1;
                var filteredExpenses = GetFilteredExpenses();
                foreach (var exp in filteredExpenses)
                {
                    ws.Cell(row, 1).Value = index++;
                    ws.Cell(row, 2).Value = exp.ExpenseType ?? "غير محدد";
                    ws.Cell(row, 3).Value = exp.Description;
                    ws.Cell(row, 4).Value = exp.Category;
                    ws.Cell(row, 5).Value = exp.Receiver;
                    ws.Cell(row, 6).Value = exp.Amount;
                    ws.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
                    ws.Cell(row, 7).Value = exp.Date.ToString("dd/MM/yyyy");
                    ws.Cell(row, 8).Value = exp.PaymentMethod;
                    ws.Cell(row, 9).Value = exp.Notes;

                    ws.Range(row, 1, row, 9).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    if (row % 2 == 0)
                        ws.Range(row, 1, row, 9).Style.Fill.BackgroundColor = XLColor.FromHtml("#F9FAFB");

                    row++;
                }

                // ملخص حسب الفئة
                int summaryStart = row + 3;
                ws.Cell(summaryStart, 1).Value = "ملخص المصروفات حسب الفئة";
                ws.Cell(summaryStart, 1).Style.Font.FontSize = 14;
                ws.Cell(summaryStart, 1).Style.Font.Bold = true;
                ws.Range($"A{summaryStart}:D{summaryStart}").Merge();
                ws.Range($"A{summaryStart}:D{summaryStart}").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Range($"A{summaryStart}:D{summaryStart}").Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF3C7");

                ws.Cell(summaryStart + 1, 1).Value = "الفئة";
                ws.Cell(summaryStart + 1, 2).Value = "الإجمالي (ج.م)";
                ws.Cell(summaryStart + 1, 3).Value = "عدد السجلات";
                ws.Range($"A{summaryStart + 1}:C{summaryStart + 1}").Style.Font.Bold = true;
                ws.Range($"A{summaryStart + 1}:C{summaryStart + 1}").Style.Fill.BackgroundColor = XLColor.FromHtml("#D1FAE5");

                var categorySummary = filteredExpenses
                    .GroupBy(e => e.Category ?? "غير محدد")
                    .Select(g => new { Category = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
                    .OrderByDescending(g => g.Total);

                int sRow = summaryStart + 2;
                foreach (var item in categorySummary)
                {
                    ws.Cell(sRow, 1).Value = item.Category;
                    ws.Cell(sRow, 2).Value = item.Total;
                    ws.Cell(sRow, 2).Style.NumberFormat.Format = "#,##0.00";
                    ws.Cell(sRow, 3).Value = item.Count;
                    ws.Range($"A{sRow}:C{sRow}").Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    sRow++;
                }

                // الإجمالي الكلي
                ws.Cell(sRow + 1, 1).Value = "الإجمالي الكلي للمصروفات";
                ws.Cell(sRow + 1, 2).FormulaA1 = $"SUM(B{summaryStart + 2}:B{sRow})";
                ws.Cell(sRow + 1, 2).Style.Font.Bold = true;
                ws.Cell(sRow + 1, 2).Style.NumberFormat.Format = "#,##0.00 ج.م";
                ws.Range($"A{sRow + 1}:C{sRow + 1}").Style.Fill.BackgroundColor = XLColor.FromHtml("#FFEEBA");

                ws.Columns().AdjustToContents();
                ws.Columns("E").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

                workbook.SaveAs(filePath);

                MessageBox.Show($"تم حفظ التقرير بنجاح في:\n{filePath}", "تم التصدير", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportToPdf_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveDialog = new SaveFileDialog
                {
                    Filter = "PDF Files (*.pdf)|*.pdf|All Files (*.*)|*.*",
                    FileName = $"تقرير_مصروفات_المكتب_{DateTime.Now:yyyy-MM-dd}.pdf",
                    Title = "حفظ تقرير مصروفات المكتب",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    OverwritePrompt = true
                };

                if (saveDialog.ShowDialog() != true)
                    return;

                QuestPDF.Settings.License = LicenseType.Community;

                var document = QuestPDF.Fluent.Document.Create(container =>
                {
                    container.Page(page =>
                    {
                        page.Margin(30);
                        page.Header().Element(Element =>
                        {
                            Element.Row(row =>
                            {
                                row.RelativeItem().Column(col =>
                                {
                                    col.Item().Text("الحاوي للاستشارات الهندسية HCO").FontSize(20f).Bold().FontColor("#2C3E50");
                                    col.Item().Text("تقرير مصروفات المكتب").FontSize(14f).FontColor("#7F8C8D");
                                });
                                row.RelativeItem().AlignRight().Text(DateTime.Now.ToString("dd/MM/yyyy HH:mm")).FontSize(12f).FontColor("#7F8C8D");
                            });
                        });

                        page.Content().Element(container =>
                        {
                            container.Column(column =>
                            {
                                var filteredExpenses = GetFilteredExpenses();
                                column.Item().Element(c => ComposeExpensesSummary(c, filteredExpenses));
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeExpensesTable(c, filteredExpenses));
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeCategorySummary(c, filteredExpenses));
                            });
                        });

                        page.Footer().Element(Element =>
                        {
                            Element.AlignCenter()
                                .Text($"تم إنشاء التقرير بواسطة نظام الحاوي للاستشارات الهندسية - {DateTime.Now:yyyy}")
                                .FontSize(10f)
                                .FontColor("#7F8C8D");
                        });
                    });
                });

                document.GeneratePdf(saveDialog.FileName);
                MessageBox.Show("تم تصدير التقرير بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private byte[] GeneratePieChart(List<OfficeExpense> expenses)
        {
            // OxyPlot chart export can be added later if needed
            // The category summary table will provide the same information
            return null;
        }

        private void ComposeExpensesSummary(IContainer container, List<OfficeExpense> expenses)
        {
            var total = expenses.Sum(e => e.Amount);
            container.Border(1f).BorderColor("#E5E7EB").Padding(15).Column(column =>
            {
                column.Item().AlignCenter().Text("ملخص المصروفات").FontSize(16f).Bold().FontColor("#2C3E50");
                column.Item().Height(10);
                column.Item().AlignCenter().Row(row =>
                {
                    row.RelativeItem().Text($"إجمالي المصروفات: {total:N2} ج.م").FontSize(18f).Bold().FontColor("#27AE60");
                    row.RelativeItem().Text($"عدد المصروفات: {expenses.Count}").FontSize(14f).FontColor("#7F8C8D");
                });
            });
        }

        private void ComposeExpensesTable(IContainer container, List<OfficeExpense> expenses)
        {
            container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(30f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(2f);
                    columns.RelativeColumn(1.5f);
                    columns.RelativeColumn(1.5f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(2f);
                });

                table.Header(header =>
                {
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("م").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("نوع المصروف").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("الوصف").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("الفئة").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("المستلم").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("المبلغ").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("التاريخ").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("طريقة الدفع").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("ملاحظات").FontColor("#ECF0F1").FontSize(10f).Bold());
                });

                int index = 1;
                foreach (var exp in expenses)
                {
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(index++.ToString()).FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(exp.ExpenseType ?? "غير محدد").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignLeft().Text(exp.Description ?? "").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(exp.Category ?? "").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(exp.Receiver ?? "").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignRight().Text($"{exp.Amount:N2}").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(exp.Date.ToString("dd/MM/yyyy")).FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(exp.PaymentMethod ?? "").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignLeft().Text(exp.Notes ?? "").FontColor("#2C3E50").FontSize(10f));
                }
            });
        }

        private void ComposeCategorySummary(IContainer container, List<OfficeExpense> expenses)
        {
            var categorySummary = expenses
                .GroupBy(e => e.Category ?? "غير محدد")
                .Select(g => new { Category = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
                .OrderByDescending(g => g.Total);

            container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(1f);
                });

                table.Header(header =>
                {
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("الفئة").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("الإجمالي (ج.م)").FontColor("#ECF0F1").FontSize(10f).Bold());
                    header.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Background("#34495E").Padding(5).AlignCenter().Text("عدد السجلات").FontColor("#ECF0F1").FontSize(10f).Bold());
                });

                foreach (var item in categorySummary)
                {
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignLeft().Text(item.Category).FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignRight().Text($"{item.Total:N2}").FontColor("#2C3E50").FontSize(10f));
                    table.Cell().Element(c => c.Border(1f).BorderColor("#E5E7EB").Padding(5).AlignCenter().Text(item.Count.ToString()).FontColor("#2C3E50").FontSize(10f));
                }
            });
        }

        private void ApplyFilter_Click(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
        }

        private void ClearFilter_Click(object sender, RoutedEventArgs e)
        {
            MonthComboBox.SelectedIndex = 0;
            YearComboBox.SelectedValue = DateTime.Now.Year.ToString();
            ExpenseTypeFilterComboBox.SelectedValue = "الكل";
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

        private void ApplyFilter()
        {
            _officeExpenses.Clear();
            var filtered = GetFilteredExpenses();
            string search = SearchTextBox?.Text?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(search))
            {
                filtered = filtered.Where(o =>
                    (o.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (o.Category?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (o.Receiver?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                    .ToList();
            }
            foreach (var item in filtered)
                _officeExpenses.Add(item);
            UpdateCurrentTotal();
            UpdateStatistics();
        }

        private List<OfficeExpense> GetFilteredExpenses()
        {
            if (MonthComboBox.SelectedIndex < 0 || YearComboBox.SelectedIndex < 0) 
                return new List<OfficeExpense>();
            
            int monthIndex = MonthComboBox.SelectedIndex;
            if (!int.TryParse(YearComboBox.SelectedItem as string, out int year)) 
                return new List<OfficeExpense>();
            
            DateTime? start = null;
            DateTime? end = null;
            if (monthIndex == 0)
            {
                start = new DateTime(year, 1, 1);
                end = start.Value.AddYears(1);
            }
            else
            {
                start = new DateTime(year, monthIndex, 1);
                end = start.Value.AddMonths(1);
            }

            // نهاية الفترة حصرية حتى لا يضيع آخر يوم إذا كان به وقت
            var query = _dbContext.OfficeExpenses
                .Where(o => o.Date >= start && o.Date < end);

            // تصفية حسب نوع المصروف
            string expenseTypeFilter = ExpenseTypeFilterComboBox.SelectedItem?.ToString() ?? "الكل";
            if (expenseTypeFilter != "الكل")
            {
                query = query.Where(o => o.ExpenseType == expenseTypeFilter);
            }

            return query
                .OrderByDescending(o => o.Date)
                .ToList();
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
            if (!decimal.TryParse(AmountTextBox.Text, out decimal amt) || amt <= 0)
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
                MessageBox.Show("اختر نوع المصروف", "تنبيه");
                return false;
            }
            if (CategoryComboBox.SelectedItem == null)
            {
                MessageBox.Show("اختر الفئة", "تنبيه");
                return false;
            }
            return true;
        }

        private void FillFormFromExpense(OfficeExpense exp)
        {
            DescriptionTextBox.Text = exp.Description;
            AmountTextBox.Text = exp.Amount.ToString("N2");
            DatePicker.SelectedDate = exp.Date;
            // قيم قديمة خارج القوائم (نوع فارغ، فئة/طريقة دفع غير مدرجة) يجب ألا
            // تتحول صامتًا لقيمة أخرى عند الحفظ
            ExpenseTypeComboBox.SelectedItem =
                (ExpenseTypeComboBox.ItemsSource as List<string>)?.Contains(exp.ExpenseType ?? "") == true
                    ? exp.ExpenseType : "مكتب";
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
            if (exp.PaymentMethod == "من العهدة")
            {
                EmployeeAdvanceLabel.Visibility = Visibility.Visible;
                EmployeeAdvanceComboBox.Visibility = Visibility.Visible;
                EmployeeAdvanceComboBox.SelectedItem =
                    Employees.FirstOrDefault(em => em.Name == exp.Receiver);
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

        private void ClearInputFields()
        {
            DescriptionTextBox.Clear();
            AmountTextBox.Clear();
            DatePicker.SelectedDate = DateTime.Today;
            ExpenseTypeComboBox.SelectedValue = "مكتب";
            UpdateCategoriesBasedOnExpenseType();
            CategoryComboBox.SelectedIndex = 0;
            TreasuryAccountComboBox.SelectedIndex = -1;
            NotesTextBox.Clear();
            ReceiverOtherTextBox.Clear();
            ReceiverEmployeeComboBox.SelectedIndex = -1;
        }

        private void EnableInputFields(bool enable)
        {
            DescriptionTextBox.IsEnabled = enable;
            AmountTextBox.IsEnabled = enable;
            DatePicker.IsEnabled = enable;
            ExpenseTypeComboBox.IsEnabled = enable;
            CategoryComboBox.IsEnabled = enable;
            TreasuryAccountComboBox.IsEnabled = enable;
            NotesTextBox.IsEnabled = enable;
            ReceiverOtherTextBox.IsEnabled = enable;
            ReceiverEmployeeComboBox.IsEnabled = enable;
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !decimal.TryParse((sender as TextBox)?.Text + e.Text, out _);
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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
}