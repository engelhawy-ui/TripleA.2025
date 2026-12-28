// تحديد المصروف وحفظه وتكراره وتكرار الشهر الماضي.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class OfficeAccountsContent
    {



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
                AppDialogs.Show("المبلغ غير صحيح", "تنبيه");
                return false;
            }
            decimal amount = parsedAmount.Value;
            DateTime date = DatePicker.SelectedDate ?? DateTime.Today;
            string expenseType = ExpenseTypeComboBox.SelectedItem?.ToString() ?? "مكتب";
            if (expenseType == "شخصي" && !CanSeePersonal)
            {
                AppDialogs.Show(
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
                AppDialogs.Show("الرجاء اختيار طريقة الدفع.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    AppDialogs.Show("الرجاء اختيار صاحب العهدة للصرف من عهدته.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    AppDialogs.Show($"لم يتم العثور على حساب خزينة باسم: {fromAccount}\n\nالأسماء الموجودة في قاعدة البيانات:\n{string.Join("\n", allAccounts)}\n\nالرجاء التأكد من إنشاء حساب الخزينة في صفحة الخزينة.",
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
                AppDialogs.Show(check.Reason ?? string.Empty, "تكرار مصروف",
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
                    AppDialogs.Show(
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
    }
}
