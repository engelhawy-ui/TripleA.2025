// MonthlyDraftService.cs
// [بند 16] مسودات شهرية قابلة للمعاينة والاختيار والتعديل قبل أي
// إدخال: (أ) تكرار مصروفات الشهر الماضي، (ب) رواتب الموظفين
// الحاليين بصافيهم. لا شيء يُدخل إلا بتأكيد صريح في نافذة المعاينة،
// والإدخال نفسه بالنموذج المحاسبي الأصلي وحده: OfficeExpense +
// مرآة خزينة TransactionType.OfficeExpense مرتبطة برقم المصروف
// (RelatedAccountId) إلى «مصروفات مكتب» — نفس مسار حفظ صفحة
// مصروفات المكتب، فلا مسار موازٍ.
//
// مسار الراتب الأصلي في البرنامج هو أصلًا مصروف مكتب بفئة
// «رواتب الموظفين» ومستلمه اسم الموظف (لا جدول رواتب مستقل)؛
// مسودة الرواتب تبني على ذلك بأقل إدخال: الوصف «راتب {الاسم} —
// {الشهر/السنة}»، المبلغ = NetSalary، طريقة الدفع كاش قابلة
// للتعديل في المعاينة. «دُفع هذا الشهر» = وجود مصروف بفئة
// الرواتب ومستلمه اسم الموظف في الشهر المستهدف (أي وصف/مبلغ،
// حتى يلتقط الإدخال اليدوي السابق)، فيُحظر تكراره.
//
// تكرار المصروفات يستبعد فئة الرواتب (لها مسودتها) حتى لا تُدخل
// مرتين من البابين. المصروف المكرر المكتشف في الشهر المستهدف
// (نفس الوصف والفئة والنوع والمستلم والمبلغ) محظور الاختيار،
// وتعديل أيٍّ منها في المعاينة يعيد فحصه. التاريخ الافتراضي:
// نفس يوم الشهر الماضي مقصوصًا عند اليوم (لا مصروف مستقبلي
// يخصم من الخزينة قبل وقته)، وقابل للتعديل.
//
// الصلاحيات: الإدخال بصلاحية Create (تُفحص في الواجهة قبل فتح
// المعاينة، وتعيد الخدمة فحصها قبل الكتابة)؛ مسودة الرواتب
// فوقها ManageEmployees في صفحة الموظفين لأن الصافي لا يظهر
// لغير المدير أصلًا. رصيد الحساب غير الكافي تحذير صريح في
// التأكيد (كما في الحفظ الفردي) لا منع صامت ولا تجاوز صامت.
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    public enum MonthlyDraftKind
    {
        ExpenseRepeat,
        Salary
    }

    /// <summary>صف مسودة واحد في المعاينة — قابل للاختيار والتعديل.</summary>
    public sealed class MonthlyDraftRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _description = string.Empty;
        private decimal _amount;
        private DateTime _date;
        private string _category = string.Empty;
        private string? _receiver;
        private string _paymentMethod = "كاش";
        private string _statusText = string.Empty;
        private bool _isBlocked;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public bool IsSelected
        {
            get => _isSelected;
            set => Set(ref _isSelected, value);
        }

        public string Description
        {
            get => _description;
            set => Set(ref _description, value);
        }

        public decimal Amount
        {
            get => _amount;
            set => Set(ref _amount, value);
        }

        public DateTime Date
        {
            get => _date;
            set => Set(ref _date, value);
        }

        public string Category
        {
            get => _category;
            set => Set(ref _category, value);
        }

        public string ExpenseType { get; set; } = "مكتب";

        public string? Receiver
        {
            get => _receiver;
            set => Set(ref _receiver, value);
        }

        public string PaymentMethod
        {
            get => _paymentMethod;
            set => Set(ref _paymentMethod, value);
        }

        /// <summary>حالة الصف للمستخدم: مكرر/دُفع/صافي صفر/جاهز.</summary>
        public string StatusText
        {
            get => _statusText;
            set => Set(ref _statusText, value);
        }

        /// <summary>محظور الإدخال (مكرر مكتشف أو راتب دُفع أو نقص لازم).</summary>
        public bool IsBlocked
        {
            get => _isBlocked;
            set
            {
                Set(ref _isBlocked, value);
                PropertyChanged?.Invoke(this,
                    new PropertyChangedEventArgs(nameof(CanSelect)));
            }
        }

        public bool CanSelect => !IsBlocked;

        /// <summary>مصروف الشهر الماضي المصدر (للتكرار فقط).</summary>
        public int? SourceExpenseId { get; set; }

        /// <summary>الموظف صاحب الراتب (لمسودة الرواتب فقط).</summary>
        public int? EmployeeId { get; set; }

        /// <summary>حالة الموظف وقت المسودة (نشط/إجازة) للعرض.</summary>
        public string? EmployeeStatusText { get; set; }

        /// <summary>حساب عهدة المصدر «عهدة {الاسم}» إن كان الصرف من عهدة.</summary>
        public string? CustodyFromAccount { get; set; }

        /// <summary>صاحب العهدة من مرآة المصدر إن وُجد.</summary>
        public int? CustodyEmployeeId { get; set; }

        public string? Notes { get; set; }

        /// <summary>الحساب الذي ستخصم منه المرآة فعليًا.</summary>
        public string ResolvedFromAccount =>
            PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod
                ? CustodyFromAccount ?? string.Empty
                : PaymentMethod;
    }

    /// <summary>مرآة مصروف مصدر: حسابها وصاحب عهدتها إن وُجدا.</summary>
    public sealed record ExpenseMirrorInfo(string? FromAccount, int? EmployeeId);

    public static class MonthlyDraftService
    {
        public const string SalaryCategory = "رواتب الموظفين";

        /// <summary>
        /// هل فئة المصروف فئة رواتب؟ الفئة الرسمية «رواتب
        /// الموظفين» وأي صيغة قديمة/يدوية تحمل «راتب/رواتب/مرتب»
        /// بعد التطبيع العربي — صف راتب واحد مكشوف للموظف يكفي
        /// لكشف راتب زميله، فالمطابقة واسعة عمدًا.
        /// </summary>
        public static bool IsSalaryCategory(string? category)
        {
            string normalized = ArabicTextNormalizer.NormalizeForSearch(category);
            return normalized.Contains("راتب")
                || normalized.Contains("رواتب")
                || normalized.Contains("مرتب");
        }

        /// <summary>
        /// من يرى صفوف الرواتب في مصروفات المكتب والبحث الشامل؟
        /// المدير والمحاسب (يدخلها ويصرفها) فقط؛ الموظف والعارض
        /// وغياب الجلسة لا يرونها أصلًا — لا في الشبكة ولا
        /// الإجمالي ولا الاقتراحات ولا التصدير ولا البحث.
        /// </summary>
        public static bool CanSeeSalaryExpenses(Models.UserRole? role) =>
            role is Models.UserRole.Admin or Models.UserRole.Manager
                or Models.UserRole.Accountant;

        public static readonly string[] PaymentMethods =
            { "كاش", "حساب بنكي", "محفظة", "فيزا", OfficeExpenseCustodyEdit.CustodyPaymentMethod };

        // ---------- بناء المسودات (نقي) ----------

        /// <summary>
        /// مسودة تكرار مصروفات الشهر الماضي إلى الشهر المستهدف
        /// (الشهر الحالي عادةً): كل مصروفات الشهر الماضي عدا فئة
        /// الرواتب، بتاريخ نفس اليوم مقصوصًا عند <paramref name="today"/>،
        /// والمكرر المكتشف في الشهر المستهدف محظور غير مختار.
        /// </summary>
        public static List<MonthlyDraftRow> BuildExpenseRepeatDraft(
            IEnumerable<OfficeExpense> lastMonthExpenses,
            IReadOnlyList<OfficeExpense> existingInTargetMonth,
            IReadOnlyDictionary<int, ExpenseMirrorInfo> mirrorsByExpenseId,
            DateTime today)
        {
            var rows = new List<MonthlyDraftRow>();
            foreach (var source in lastMonthExpenses
                         .Where(e => e.Category != SalaryCategory)
                         .OrderBy(e => e.Date).ThenBy(e => e.ID))
            {
                mirrorsByExpenseId.TryGetValue(source.ID, out var mirror);
                int day = Math.Min(
                    Math.Min(source.Date.Day,
                        DateTime.DaysInMonth(today.Year, today.Month)),
                    today.Day);
                rows.Add(new MonthlyDraftRow
                {
                    SourceExpenseId = source.ID,
                    Description = source.Description,
                    Amount = source.Amount,
                    Date = new DateTime(today.Year, today.Month, day),
                    Category = source.Category,
                    ExpenseType = source.ExpenseType,
                    Receiver = source.Receiver,
                    PaymentMethod = source.PaymentMethod,
                    Notes = source.Notes,
                    CustodyFromAccount =
                        source.PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod
                            ? mirror?.FromAccount
                            : null,
                    CustodyEmployeeId =
                        source.PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod
                            ? mirror?.EmployeeId
                            : null,
                    IsSelected = true
                });
            }
            RefreshDuplicateFlags(rows, existingInTargetMonth, MonthlyDraftKind.ExpenseRepeat);
            return rows;
        }

        /// <summary>
        /// مسودة رواتب الشهر الحالي للموظفين الحاليين (نشط أو في
        /// إجازة — الإجازة لا تنهي الراتب، والمستقيل/المنتهي خارج)
        /// بصافي كلٍّ منهم. من دُفع راتبه هذا الشهر محظور معلَّم،
        /// ومن صافيه صفر محظور حتى يُصحَّح في بياناته أو يُعدَّل هنا.
        /// </summary>
        public static List<MonthlyDraftRow> BuildSalaryDraft(
            IEnumerable<Employee> employees,
            IReadOnlyList<OfficeExpense> existingInTargetMonth,
            DateTime today)
        {
            var rows = employees
                .Where(e => e.IsCurrentEmployee)
                .OrderBy(e => e.Name)
                .Select(e => new MonthlyDraftRow
                {
                    EmployeeId = e.Id,
                    EmployeeStatusText = e.StatusDisplay,
                    Description = $"راتب {e.Name} — {today.Month}/{today.Year}",
                    Amount = e.NetSalary,
                    Date = today.Date,
                    Category = SalaryCategory,
                    ExpenseType = "مكتب",
                    Receiver = e.Name,
                    PaymentMethod = "كاش",
                    IsSelected = true
                })
                .ToList();
            RefreshDuplicateFlags(rows, existingInTargetMonth, MonthlyDraftKind.Salary);
            return rows;
        }

        // ---------- منع التكرار ----------

        private static string Normalize(string? value) =>
            (value ?? string.Empty).Trim();

        /// <summary>مفتاح تكرار المصروف: وصف+فئة+نوع+مستلم+مبلغ.</summary>
        private static string ExpenseKey(
            string description, string category, string expenseType,
            string? receiver, decimal amount) =>
            string.Join("|",
                Normalize(description), Normalize(category),
                Normalize(expenseType), Normalize(receiver),
                amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// هل راتب هذا الموظف مدفوع في مصروفات الشهر المستهدف؟
        /// فئة الرواتب ومستلم باسم الموظف — أي وصف أو مبلغ، حتى
        /// يلتقط راتبًا أُدخل يدويًا قبل المسودة.
        /// </summary>
        public static bool IsSalaryPaid(
            string employeeName, IEnumerable<OfficeExpense> existingInTargetMonth) =>
            existingInTargetMonth.Any(e =>
                e.Category == SalaryCategory &&
                Normalize(e.Receiver) == Normalize(employeeName));

        /// <summary>
        /// إعادة تقييم حظر/حالة كل صف بعد البناء أو تعديل المستخدم
        /// في المعاينة. المحظور يُلغى اختياره دائمًا.
        /// </summary>
        public static void RefreshDuplicateFlags(
            IReadOnlyList<MonthlyDraftRow> rows,
            IReadOnlyList<OfficeExpense> existingInTargetMonth,
            MonthlyDraftKind kind)
        {
            var existingKeys = new HashSet<string>(existingInTargetMonth.Select(e =>
                ExpenseKey(e.Description, e.Category, e.ExpenseType, e.Receiver, e.Amount)));

            foreach (var row in rows)
            {
                string? blockReason = null;
                if (kind == MonthlyDraftKind.Salary &&
                    IsSalaryPaid(row.Receiver ?? string.Empty, existingInTargetMonth))
                {
                    blockReason = "دُفع هذا الشهر — محظور التكرار";
                }
                else if (existingKeys.Contains(ExpenseKey(
                             row.Description, row.Category, row.ExpenseType,
                             row.Receiver, row.Amount)))
                {
                    blockReason = kind == MonthlyDraftKind.Salary
                        ? "دُفع هذا الشهر — محظور التكرار"
                        : "مكرر مكتشف هذا الشهر — محظور";
                }
                else if (row.Amount <= 0)
                {
                    blockReason = kind == MonthlyDraftKind.Salary
                        ? "الراتب الصافي صفر — عدّل المبلغ أو بيانات الموظف"
                        : "المبلغ صفر أو سالب — عدّله";
                }
                else if (string.IsNullOrWhiteSpace(row.Description))
                {
                    blockReason = "الوصف فارغ — اكتبه";
                }
                else if (row.PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod &&
                         string.IsNullOrWhiteSpace(row.CustodyFromAccount))
                {
                    blockReason = "صرف من عهدة بلا صاحب عهدة معروف — غيّر طريقة الدفع";
                }

                row.IsBlocked = blockReason != null;
                row.StatusText = blockReason ?? "جاهز للإدخال";
                if (row.IsBlocked)
                    row.IsSelected = false;
            }
        }

        /// <summary>أخطاء تمنع التأكيد (لا صف مختار، أو مختار محظور).</summary>
        public static List<string> ValidateSelection(
            IReadOnlyList<MonthlyDraftRow> rows)
        {
            var errors = new List<string>();
            var selected = rows.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0)
                errors.Add("لم يُختر أي صف للإدخال.");
            foreach (var row in selected.Where(r => r.IsBlocked))
                errors.Add($"«{row.Description}»: {row.StatusText}");
            // تكرار داخل المسودة نفسها (صفان متماثلان مختاران، أو
            // راتبان لنفس الموظف) لا يمرّ ولو لم يوجد في القاعدة بعد
            foreach (var group in selected.GroupBy(r => ExpenseKey(
                         r.Description, r.Category, r.ExpenseType,
                         r.Receiver, r.Amount)))
            {
                if (group.Count() > 1)
                    errors.Add(
                        $"صفان متماثلان مختاران في المسودة: «{group.First().Description}» — ألغِ اختيار أحدهما أو عدّله.");
            }
            return errors;
        }

        // ---------- تحذير الرصيد (كما الحفظ الفردي: تحذير لا منع) ----------

        /// <summary>
        /// حسابات مختارة رصيدها الحالي أقل من مجموع ما سيُخصم منها،
        /// بصيغة عرض للتأكيد الصريح. الرصيد من حركات الخزينة
        /// (إلى − من) كما فحص صفحة المصروفات.
        /// </summary>
        public static List<string> ComputeBalanceWarnings(
            AppDbContext context, IReadOnlyList<MonthlyDraftRow> rows)
        {
            var warnings = new List<string>();
            foreach (var group in rows.Where(r => r.IsSelected)
                         .GroupBy(r => r.ResolvedFromAccount))
            {
                if (string.IsNullOrWhiteSpace(group.Key)) continue;
                decimal balance = context.TreasuryTransactions
                    .Where(t => t.ToAccount == group.Key).Sum(t => t.Amount)
                    - context.TreasuryTransactions
                        .Where(t => t.FromAccount == group.Key).Sum(t => t.Amount);
                decimal needed = group.Sum(r => r.Amount);
                if (balance < needed)
                    warnings.Add(
                        $"رصيد حساب «{group.Key}» {balance:N2} ج.م والمطلوب منه {needed:N2} ج.م");
            }
            return warnings;
        }

        // ---------- الإدخال بالنموذج الأصلي ----------

        /// <summary>
        /// إدخال الصفوف المختارة مصروفاتٍ بمراياها في معاملة واحدة:
        /// الكل أو لا شيء. يعيد فحص الصلاحية والتكرار على بيانات
        /// القاعدة لحظة الإدخال (قد يكون راتب دُفع بعد فتح
        /// المعاينة)، وحساب خزينة غير موجود يوقف الكل برسالة واضحة
        /// كما في الحفظ الفردي. يرجع عدد المُدخل وإجماليه.
        /// </summary>
        public static (int Count, decimal Total) ApplyDraft(
            AppDbContext context,
            IReadOnlyList<MonthlyDraftRow> rows,
            MonthlyDraftKind kind,
            int? currentUserEmployeeId,
            int? createdByUserId,
            string? createdByUsername)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Create))
                throw new PermissionDeniedException(
                    AppPermission.Create,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Create));
            // خطة 4 مهمة 39: إدخال المسودة سجلات مديول
            // الحسابات بسياسة صلاحية السجل قبل أي إدخال.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.OfficeExpenses,
                "monthly-draft", kind.ToString(),
                RecordAction.Create);

            var selected = rows.Where(r => r.IsSelected).ToList();
            var errors = ValidateSelection(rows);
            if (errors.Count > 0)
                throw new InvalidOperationException(string.Join("\n", errors));

            // إعادة فحص التكرار على القاعدة الآن، في شهور الصفوف نفسها
            var months = selected
                .Select(r => new DateTime(r.Date.Year, r.Date.Month, 1))
                .Distinct().ToList();
            foreach (var month in months)
            {
                var next = month.AddMonths(1);
                var existing = context.OfficeExpenses.AsNoTracking()
                    .Where(e => e.Date >= month && e.Date < next)
                    .ToList();
                var monthRows = selected
                    .Where(r => r.Date.Year == month.Year && r.Date.Month == month.Month)
                    .ToList();
                RefreshDuplicateFlags(monthRows, existing, kind);
                var blocked = monthRows.Where(r => r.IsBlocked).ToList();
                if (blocked.Count > 0)
                    throw new InvalidOperationException(
                        "توقّف الإدخال — صفوف أصبحت مكررة/محظورة بعد فتح المعاينة:\n" +
                        string.Join("\n", blocked.Select(r =>
                            $"«{r.Description}»: {r.StatusText}")));
            }

            // حسابات الخزينة غير العهدة يجب أن توجد كما في الحفظ الفردي
            foreach (var account in selected
                         .Where(r => r.PaymentMethod !=
                                     OfficeExpenseCustodyEdit.CustodyPaymentMethod)
                         .Select(r => r.PaymentMethod).Distinct())
            {
                if (!context.TreasuryAccounts.Any(t => t.AccountName == account))
                    throw new InvalidOperationException(
                        $"لم يتم العثور على حساب خزينة باسم: {account}\n" +
                        "أنشئه في صفحة الخزينة أو غيّر طريقة الدفع في المعاينة.");
            }

            using var dbTransaction = context.Database.BeginTransaction();
            try
            {
                foreach (var row in selected)
                {
                    var expense = new OfficeExpense
                    {
                        Description = row.Description.Trim(),
                        Amount = row.Amount,
                        Date = row.Date.Date,
                        ExpenseType = row.ExpenseType,
                        Category = row.Category,
                        Notes = row.Notes,
                        Receiver = string.IsNullOrWhiteSpace(row.Receiver)
                            ? null : row.Receiver.Trim(),
                        PaymentMethod = row.PaymentMethod
                    };
                    context.OfficeExpenses.Add(expense);
                    context.SaveChanges(); // رقم المصروف لربط المرآة

                    context.TreasuryTransactions.Add(new TreasuryTransaction
                    {
                        Amount = expense.Amount,
                        Date = expense.Date,
                        Type = TransactionType.OfficeExpense,
                        FromAccount = row.ResolvedFromAccount,
                        ToAccount = "مصروفات مكتب",
                        Description = $"مصروف مكتب: {expense.Description}",
                        RelatedAccountId = expense.ID,
                        EmployeeId =
                            row.PaymentMethod == OfficeExpenseCustodyEdit.CustodyPaymentMethod
                                ? row.CustodyEmployeeId
                                : currentUserEmployeeId,
                        CreatedByUserId = createdByUserId,
                        CreatedByUsername = createdByUsername
                    });
                    context.SaveChanges();
                }
                dbTransaction.Commit();
            }
            catch
            {
                dbTransaction.Rollback();
                throw;
            }

            return (selected.Count, selected.Sum(r => r.Amount));
        }
    }
}
