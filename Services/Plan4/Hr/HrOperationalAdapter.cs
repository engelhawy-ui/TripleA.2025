// HrOperationalAdapter.cs
// [خطة 4 — موجة 4 HR] محوّل قراءة فقط من بيانات التشغيل
// القائمة (Employee وصفوف رواتب OfficeExpense) إلى أنواع
// HR خطة 4. لا يكتب في المصدر ولا في قاعدة ولا ملف، ولا
// يعدّل أي كائن يمرّ إليه، ولا يخترع معدلًا أو نسبة أو
// بندًا: الراتب الأساسي والصافي يُنقلان كما سُجّلا حرفيًا،
// والفرق بينهما رقم وصفي فقط لا يتحول إلى استقطاع أو بدل
// مفترض، فأي بند راتب في خطة 4 يدخله المكتب صراحة لاحقًا.
// البيانات الحساسة (بطاقة/بنك/تأمين/هاتف/بريد/عنوان/صورة)
// لا تعبر هذا المحوّل أصلًا.
using System.Globalization;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Hr
{
    /// <summary>
    /// لقطة موظف قائم لقراءة HR خطة 4: الهوية والحالة
    /// والتواريخ والراتبان المسجلان فقط، بلا أي بيان حساس.
    /// </summary>
    public sealed record HrEmployeeSnapshot(
        string EmployeeId,
        int SourceEmployeeId,
        string Name,
        string? JobTitle,
        EmployeeStatus Status,
        string StatusLabel,
        bool IsCurrent,
        DateOnly HireDate,
        DateOnly? ContractEndDate,
        DateOnly? EndDate,
        decimal RecordedBaseSalary,
        decimal RecordedNetSalary)
    {
        /// <summary>
        /// الأساسي المسجل ناقص الصافي المسجل، وصفًا حسابيًا
        /// فقط: لا يعني استقطاعًا ولا بدلًا ولا نسبة، ولا
        /// يُستخدم لبناء أي بند راتب.
        /// </summary>
        public decimal RecordedBaseMinusNet =>
            RecordedBaseSalary - RecordedNetSalary;

        /// <summary>هل سُجّل أي راتب (أساسي أو صافي) موجب؟</summary>
        public bool HasRecordedSalary =>
            RecordedBaseSalary > 0m || RecordedNetSalary > 0m;
    }

    /// <summary>
    /// دفعة راتب مسجلة فعلًا كمصروف مكتب بفئة رواتب، منقولة
    /// كما هي. المطابقة لموظف بالمستلم = اسم الموظف تمامًا
    /// (نفس قاعدة مسودة الرواتب القائمة)؛ غير المطابق يبقى
    /// ظاهرًا بلا موظف ولا يُسند تخمينًا.
    /// </summary>
    public sealed record HrSalaryPaymentSnapshot(
        int SourceExpenseId,
        string? EmployeeId,
        string? ReceiverName,
        DateOnly Date,
        decimal Amount,
        string Description,
        string Category,
        string PaymentMethod)
    {
        public bool IsMatchedToEmployee => EmployeeId is not null;
    }

    /// <summary>
    /// لقطة HR تشغيلية كاملة للقراءة: موظفون، ودفعات رواتب
    /// مسجلة، وإجماليات من الأرقام المسجلة وحدها، وملاحظات
    /// بيانات تُعرض ولا تُخفى ولا تُصحَّح صامتًا.
    /// </summary>
    public sealed record HrOperationalSnapshot(
        IReadOnlyList<HrEmployeeSnapshot> Employees,
        IReadOnlyList<HrSalaryPaymentSnapshot> SalaryPayments,
        IReadOnlyList<string> Issues)
    {
        public int CurrentEmployeeCount =>
            Employees.Count(e => e.IsCurrent);

        /// <summary>مجموع الأساسي المسجل للموظفين الحاليين.</summary>
        public decimal TotalRecordedBaseSalaryCurrent =>
            Employees.Where(e => e.IsCurrent)
                .Sum(e => e.RecordedBaseSalary);

        /// <summary>مجموع الصافي المسجل للموظفين الحاليين.</summary>
        public decimal TotalRecordedNetSalaryCurrent =>
            Employees.Where(e => e.IsCurrent)
                .Sum(e => e.RecordedNetSalary);

        /// <summary>مجموع دفعات الرواتب المسجلة المطابقة لموظف.</summary>
        public decimal TotalSalaryPaidMatched =>
            SalaryPayments.Where(p => p.IsMatchedToEmployee)
                .Sum(p => p.Amount);

        /// <summary>مجموع دفعات رواتب مسجلة بلا موظف مطابق.</summary>
        public decimal TotalSalaryPaidUnmatched =>
            SalaryPayments.Where(p => !p.IsMatchedToEmployee)
                .Sum(p => p.Amount);
    }

    /// <summary>
    /// محوّل HR التشغيلي للقراءة فقط. كل دالة نقية على
    /// مدخلاتها: لا تعديل للمصدر، ولا قاعدة، ولا ساعة نظام،
    /// ولا معدل أو نسبة أو بند مخترع في أي مسار.
    /// </summary>
    public static class HrOperationalAdapter
    {
        /// <summary>معرف HR النصي لموظف قائم (رقمه كما هو).</summary>
        public static string EmployeeIdOf(Employee employee)
        {
            ArgumentNullException.ThrowIfNull(employee);
            return employee.Id.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>لقطة موظف واحد كما سُجّل، بلا بيانات حساسة.</summary>
        public static HrEmployeeSnapshot FromEmployee(Employee employee)
        {
            ArgumentNullException.ThrowIfNull(employee);
            return new HrEmployeeSnapshot(
                EmployeeIdOf(employee),
                employee.Id,
                (employee.Name ?? string.Empty).Trim(),
                string.IsNullOrWhiteSpace(employee.JobTitle)
                    ? null
                    : employee.JobTitle.Trim(),
                employee.Status,
                StatusLabel(employee.Status),
                employee.IsCurrentEmployee,
                DateOnly.FromDateTime(employee.HireDate),
                employee.ContractEndDate is { } contractEnd
                    ? DateOnly.FromDateTime(contractEnd)
                    : null,
                employee.EndDate is { } end
                    ? DateOnly.FromDateTime(end)
                    : null,
                employee.BaseSalary,
                employee.NetSalary);
        }

        /// <summary>
        /// لقطات كل الموظفين: الحاليون أولًا ثم بالاسم ثم
        /// الرقم، ترتيبًا حتميًا للعرض لا يغيّر المصدر.
        /// </summary>
        public static IReadOnlyList<HrEmployeeSnapshot> FromEmployees(
            IEnumerable<Employee> employees)
        {
            ArgumentNullException.ThrowIfNull(employees);
            return employees
                .Select(FromEmployee)
                .OrderByDescending(e => e.IsCurrent)
                .ThenBy(e => e.Name, StringComparer.Ordinal)
                .ThenBy(e => e.SourceEmployeeId)
                .ToArray();
        }

        /// <summary>
        /// مدخل راتب خطة 4 من موظف قائم لفترة يسميها المكتب:
        /// الأساسي المسجل فقط وبنود فارغة. الصافي المسجل لا
        /// يتحول هنا إلى استقطاع أو بدل ولا تُشتق منه نسبة؛
        /// يبقى في اللقطة مرجعًا، وأي بند يُضاف صراحة بعد ذلك.
        /// </summary>
        public static PayrollInput ToPayrollInput(
            HrEmployeeSnapshot employee, string periodLabel)
        {
            ArgumentNullException.ThrowIfNull(employee);
            if (string.IsNullOrWhiteSpace(periodLabel))
                throw new ArgumentException(
                    "فترة الراتب مطلوبة ويسميها المكتب.",
                    nameof(periodLabel));
            return new PayrollInput(
                employee.EmployeeId,
                employee.Name,
                periodLabel.Trim(),
                employee.RecordedBaseSalary,
                Array.Empty<PayrollLine>());
        }

        /// <summary>
        /// مدخلات رواتب فترة للموظفين الحاليين فقط (نشط أو
        /// إجازة — نفس تعريف البرنامج القائم)، بلا بنود مخترعة.
        /// </summary>
        public static IReadOnlyList<PayrollInput> ToPayrollInputs(
            IEnumerable<Employee> employees, string periodLabel) =>
            FromEmployees(employees)
                .Where(e => e.IsCurrent)
                .Select(e => ToPayrollInput(e, periodLabel))
                .ToArray();

        /// <summary>
        /// دفعات الرواتب المسجلة من مصروفات المكتب: صفوف فئة
        /// الرواتب وحدها (بتعريف MonthlyDraftService القائم،
        /// لا تعريف موازٍ)، مرتبة بالتاريخ ثم الرقم. المستلم
        /// المطابق لاسم موظف واحد تمامًا يُسند إليه؛ الاسم
        /// المكرر بين موظفين يجعل الدفعة غير مسندة (غموض
        /// يُعرض في ملاحظات Build) لا تُخمن لصاحبها.
        /// </summary>
        public static IReadOnlyList<HrSalaryPaymentSnapshot>
            SalaryPayments(
                IEnumerable<Employee> employees,
                IEnumerable<OfficeExpense> expenses)
        {
            ArgumentNullException.ThrowIfNull(employees);
            ArgumentNullException.ThrowIfNull(expenses);
            var byName = UniqueEmployeesByName(employees);
            return expenses
                .Where(e => MonthlyDraftService.IsSalaryCategory(
                    e.Category))
                .OrderBy(e => e.Date)
                .ThenBy(e => e.ID)
                .Select(e =>
                {
                    var receiver = string.IsNullOrWhiteSpace(e.Receiver)
                        ? null
                        : e.Receiver.Trim();
                    return new HrSalaryPaymentSnapshot(
                        e.ID,
                        receiver is not null
                            && byName.TryGetValue(receiver, out var match)
                            ? EmployeeIdOf(match)
                            : null,
                        receiver,
                        DateOnly.FromDateTime(e.Date),
                        e.Amount,
                        e.Description ?? string.Empty,
                        e.Category ?? string.Empty,
                        e.PaymentMethod ?? string.Empty);
                })
                .ToArray();
        }

        /// <summary>
        /// مجموع ما دُفع فعلًا لموظف في فترة شاملة الطرفين من
        /// دفعات مسجلة مطابقة له وحده، بلا أي تقدير لفترة
        /// بلا دفعات.
        /// </summary>
        public static decimal TotalPaidTo(
            string employeeId,
            IEnumerable<HrSalaryPaymentSnapshot> payments,
            DateOnly from,
            DateOnly to)
        {
            ArgumentNullException.ThrowIfNull(payments);
            return payments
                .Where(p => p.EmployeeId == employeeId
                    && p.Date >= from && p.Date <= to)
                .Sum(p => p.Amount);
        }

        /// <summary>
        /// لقطة كاملة: موظفون ودفعات رواتب مسجلة وملاحظات
        /// بيانات صريحة. لا تصحيح صامت ولا إخفاء: الراتب
        /// السالب أو الصفري لموظف حالي، والصافي الأكبر من
        /// الأساسي (بلا استنتاج بدل)، والاسم الفارغ أو المكرر،
        /// والدفعة غير المسندة أو غير الموجبة — كلها تُرصد.
        /// </summary>
        public static HrOperationalSnapshot Build(
            IEnumerable<Employee> employees,
            IEnumerable<OfficeExpense> expenses)
        {
            ArgumentNullException.ThrowIfNull(employees);
            ArgumentNullException.ThrowIfNull(expenses);
            var employeeList = employees.ToList();
            var snapshots = FromEmployees(employeeList);
            var payments = SalaryPayments(employeeList, expenses);
            var issues = new List<string>();

            foreach (var group in snapshots
                         .GroupBy(e => e.SourceEmployeeId)
                         .Where(g => g.Count() > 1))
                issues.Add($"رقم موظف مكرر في المصدر ({group.Key}).");
            foreach (var group in snapshots
                         .Where(e => e.Name.Length > 0)
                         .GroupBy(e => e.Name, StringComparer.Ordinal)
                         .Where(g => g.Count() > 1))
            {
                issues.Add(
                    $"اسم موظف مكرر «{group.Key}» — دفعات الرواتب "
                    + "باسمه لا تُسند حتى يُميَّز أصحابها.");
            }
            foreach (var employee in snapshots)
            {
                if (employee.Name.Length == 0)
                    issues.Add(
                        $"موظف بلا اسم ({employee.EmployeeId}).");
                if (employee.RecordedBaseSalary < 0m
                    || employee.RecordedNetSalary < 0m)
                {
                    issues.Add(
                        $"راتب مسجل سالب ({employee.EmployeeId} "
                        + $"{employee.Name}) — يُعرض كما هو.");
                }
                else if (employee.IsCurrent
                    && !employee.HasRecordedSalary)
                {
                    issues.Add(
                        $"موظف حالي بلا راتب مسجل ({employee.EmployeeId} "
                        + $"{employee.Name}).");
                }
                if (employee.RecordedNetSalary
                    > employee.RecordedBaseSalary
                    && employee.RecordedBaseSalary > 0m)
                {
                    issues.Add(
                        $"الصافي المسجل أكبر من الأساسي "
                        + $"({employee.EmployeeId} {employee.Name}) "
                        + "— لم يُستنتج أي بدل.");
                }
            }
            foreach (var payment in payments)
            {
                if (!payment.IsMatchedToEmployee)
                {
                    issues.Add(
                        $"دفعة راتب مسجلة بلا موظف مطابق "
                        + $"(مصروف {payment.SourceExpenseId}، "
                        + $"المستلم «{payment.ReceiverName ?? "—"}»).");
                }
                if (payment.Amount <= 0m)
                {
                    issues.Add(
                        $"دفعة راتب مسجلة بمبلغ غير موجب "
                        + $"(مصروف {payment.SourceExpenseId}).");
                }
            }
            return new HrOperationalSnapshot(
                snapshots, payments, issues.ToArray());
        }

        /// <summary>
        /// تسمية حالة الموظف؛ القيمة غير المعروفة تُعرض كما
        /// هي ولا تُلبس «نشط» تخمينًا.
        /// </summary>
        public static string StatusLabel(EmployeeStatus status) =>
            status switch
            {
                EmployeeStatus.Active => "نشط",
                EmployeeStatus.OnLeave => "إجازة",
                EmployeeStatus.Resigned => "مستقيل",
                EmployeeStatus.Terminated => "منتهي خدمته",
                EmployeeStatus.Retired => "متقاعد",
                _ => $"غير معروف ({(int)status})"
            };

        private static Dictionary<string, Employee>
            UniqueEmployeesByName(IEnumerable<Employee> employees)
        {
            var byName = new Dictionary<string, Employee>(
                StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            foreach (var employee in employees)
            {
                var name = (employee.Name ?? string.Empty).Trim();
                if (name.Length == 0)
                    continue;
                if (byName.ContainsKey(name))
                    ambiguous.Add(name);
                else
                    byName[name] = employee;
            }
            foreach (var name in ambiguous)
                byName.Remove(name);
            return byName;
        }
    }
}
