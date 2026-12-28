// HrPartnersContent.xaml.cs
// [خطة 4] صفحة الموارد البشرية وجدول الساعات والشركاء: عربية
// RTL مربوطة بمنطق Services/Plan4/Hr (رواتب/إجازات/ساعات) و
// Services/Plan4/Partners (كشوف/توزيع مرجح زمنيًا/مسحوبات)
// النقي نفسه. الافتراضي حقيقي: الموظفون ومصروفات الرواتب
// والشركاء وأسهمهم وقيود جاريهم من الجداول القائمة،
// وسياسات/طلبات الإجازة وسجلات الساعات وطاقات المهندسين
// من كيانات Plan4 قراءة وحفظًا دائمًا، ومسير الرواتب
// المحسوب يُحفظ مسودة فقط بزر صريح. لا قيد محاسبي هنا.
// لا بيانات تجريبية ولا معدلات
// مخترعة: الخانات الرقمية تبدأ فارغة، وكل نسبة أو سعر ساعة
// أو مقسّم أو طاقة أو عطلة أسبوعية أو حد مسحوبات يدخله
// المستخدم صراحة أو لا يدخل الحساب أصلًا. الربط الحقيقي
// يمرر قوائمه إلى LoadData للمعاينة، وبيانات التشغيل
// القائمة تمر قراءة فقط عبر HrOperationalAdapter؛ الصافي
// المسجل لا يتحول إلى بند أو نسبة مفترضة. تعديلات قسم
// الشركاء داخل الصفحة معاينة فقط ولا تُكتب في جداول
// الشركاء القائمة (لها شاشتها وصلاحيتها). مهمتا 27
// و30: تعديلات الشركاء محبوسة خلف «وضع معاينة
// الشركاء» الصريح الموسوم، مطفأ افتراضيًا، فلا تعديل
// ذاكري فوق بيانات حقيقية محمّلة بلا قصد معلن،
// ومسودة مسير الرواتب (مدخلاته وبنوده المعلقة)
// محفوظة دائمًا في AppMetaEntries عبر
// Plan4MetaJsonStore وتُسترجع عند فتح الصفحة حتى
// تُحفظ مسيرًا بزرها الصريح أو تُفرَّغ. CompanyId=1
// نطاق المكتب الوحيد الحالي.
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Views.Plan4
{
    // صفوف عرض فقط؛ الأرقام كلها من منطق خطة 4 لا من هنا.
    public sealed record HpPayrollLineRow(
        string Label, string Kind, string Details, decimal Amount);
    public sealed record HpPayslipRow(
        string EmployeeId, string EmployeeName, string PeriodLabel,
        decimal BaseSalary, decimal TotalEarnings, decimal GrossPay,
        decimal TotalDeductions, decimal NetPay,
        decimal TotalEmployerCosts, decimal TotalEmploymentCost,
        string Warning);
    public sealed record HpLeavePolicyRow(
        string EmployeeId, string Type, decimal OpeningBalanceDays,
        decimal EntitlementDays, decimal CarriedOverDays,
        decimal? CarryOverCapDays, string AllowNegative);
    public sealed record HpLeaveRequestRow(
        string Id, string EmployeeId, string Type, string From,
        string To, string Status, string HalfDays);
    public sealed record HpLeaveBalanceRow(
        string EmployeeId, string Type,
        decimal CarriedOverAppliedDays,
        decimal CarriedOverForfeitedDays, decimal TakenApprovedDays,
        decimal PendingDays, decimal AvailableDays,
        decimal AvailableAfterPendingDays);
    public sealed record HpLeaveCheckRow(
        string Id, string EmployeeId, decimal RequestedWorkingDays,
        decimal AvailableDays, string CanApprove, string Errors);
    public sealed record HpCapacityRow(
        string EmployeeId, string EmployeeName,
        decimal CapacityHours, decimal EmploymentCost);
    public sealed record HpTimesheetEntryRow(
        string Id, string EmployeeId, string Date, string ProjectId,
        string Category, decimal Hours, decimal? BillingRate,
        decimal BillableValue);
    public sealed record HpUtilizationRow(
        string EmployeeName, decimal CapacityHours,
        decimal LoggedHours, decimal BillableHours,
        decimal ProjectNonBillableHours, decimal InternalHours,
        decimal TrainingHours, decimal LeaveHours, decimal IdleHours,
        decimal UtilizationPercent, decimal LoggedPercent,
        decimal? HourlyCostOnCapacity, decimal? CostPerBillableHour,
        decimal BillableValue, decimal? MarginOnBillableValue);
    public sealed record HpAllocationRow(
        string EmployeeName, string ProjectId, decimal Hours,
        decimal AllocatedCost);
    public sealed record HpPartnerRow(
        int PartnerId, string Name, decimal OpeningCapital,
        decimal OpeningCurrent);
    public sealed record HpMovementRow(
        string Id, int PartnerId, string Date, string Kind,
        decimal SignedAmount, string Description);
    public sealed record HpCurrentEntryRow(
        string Id, int PartnerId, string Date, string Kind,
        decimal SignedAmount, string Description);
    public sealed record HpShareRow(
        int PartnerId, decimal Shares, string From, string ToExclusive);
    public sealed record HpStatementRow(
        string Name, decimal OpeningCapital,
        decimal CapitalContributed, decimal CapitalReturned,
        decimal ClosingCapital, decimal OpeningCurrent,
        decimal ProfitCredited, decimal LossDebited,
        decimal WorkCompensationCredited,
        decimal InterestOnCapitalCredited, decimal CashDrawings,
        decimal GoodsDrawn, decimal AdjustmentsNet,
        decimal ClosingCurrent, decimal TotalEquity,
        decimal AvailableForDrawings, string Warning);
    public sealed record HpStatementLineRow(
        string Name, string Date, string Account, string Kind,
        decimal SignedAmount, decimal CapitalBalanceAfter,
        decimal CurrentBalanceAfter, string Description);
    public sealed record HpDistributionRow(
        string Name, decimal Weight, decimal WeightPercent,
        decimal AverageBasisAmount, decimal ExactAmount,
        decimal AllocatedAmount);
    public sealed record HpAppropriationRow(
        string Name, decimal WorkCompensation,
        decimal InterestOnCapital, decimal ResidualProfitShare,
        decimal TotalCreditedToCurrent);
    public sealed record HpInterestRow(
        string Name, decimal CapitalDays, decimal AverageCapital,
        decimal ExactInterest, decimal InterestAmount);

    public partial class HrPartnersContent
    {
        private enum PayrollLineMode
        {
            Fixed, Percent, Overtime, OvertimeMultiplier,
            UnpaidLeave, UnpaidLeaveFromMonthly
        }

        private readonly List<PayrollLine> _payrollLines = new();
        private readonly List<PayrollInput> _payrollInputs = new();
        private readonly List<LeavePolicy> _leavePolicies = new();
        private readonly List<LeaveRequest> _leaveRequests = new();
        private readonly List<EngineerCapacity> _capacities = new();
        private readonly List<HrTimesheetEntry> _timesheetEntries = new();
        private readonly List<Plan4Partner> _partners = new();
        private readonly List<Plan4OpeningBalances> _openings = new();
        private readonly List<Plan4CapitalMovement> _movements = new();
        private readonly List<Plan4CurrentEntry> _currentEntries = new();
        private readonly List<Plan4ShareSlice> _shareSlices = new();
        private readonly Dictionary<int, decimal> _workCompensation = new();

        private readonly ObservableCollection<HpPayrollLineRow>
            _payrollLineRows = new();
        private readonly ObservableCollection<HpPayslipRow>
            _payslipRows = new();
        private readonly ObservableCollection<HpLeavePolicyRow>
            _leavePolicyRows = new();
        private readonly ObservableCollection<HpLeaveRequestRow>
            _leaveRequestRows = new();
        private readonly ObservableCollection<HpLeaveBalanceRow>
            _leaveBalanceRows = new();
        private readonly ObservableCollection<HpLeaveCheckRow>
            _leaveCheckRows = new();
        private readonly ObservableCollection<HpCapacityRow>
            _capacityRows = new();
        private readonly ObservableCollection<HpTimesheetEntryRow>
            _entryRows = new();
        private readonly ObservableCollection<HpUtilizationRow>
            _utilizationRows = new();
        private readonly ObservableCollection<HpAllocationRow>
            _allocationRows = new();
        private readonly ObservableCollection<HpPartnerRow>
            _partnerRows = new();
        private readonly ObservableCollection<HpMovementRow>
            _movementRows = new();
        private readonly ObservableCollection<HpCurrentEntryRow>
            _currentEntryRows = new();
        private readonly ObservableCollection<HpShareRow>
            _shareRows = new();
        private readonly ObservableCollection<HpStatementRow>
            _statementRows = new();
        private readonly ObservableCollection<HpStatementLineRow>
            _statementLineRows = new();
        private readonly ObservableCollection<HpDistributionRow>
            _distributionRows = new();
        private readonly ObservableCollection<HpAppropriationRow>
            _appropriationRows = new();
        private readonly ObservableCollection<HpInterestRow>
            _interestRows = new();

        private int _movementSeq;
        private int _currentEntrySeq;
        private decimal? _lastAccrual;
        private IReadOnlyList<Payslip> _lastPayslips =
            Array.Empty<Payslip>();
        private bool _loadingReal;
        private readonly Dictionary<string, string>
            _capacityPeriodByEmployee = new();

        /// <summary>نطاق المكتب الوحيد الحالي في كيانات Plan4.</summary>
        public const long Plan4CompanyId = 1;

        /// <summary>مصنع سياق قابل للحقن؛ الافتراضي المصنع الموحد.</summary>
        public Func<AppDbContext>? ContextFactory { get; set; }

        private AppDbContext CreateContext() =>
            ContextFactory?.Invoke()
            ?? AppDbContextFactory.Default.CreateDbContext();
        private Plan4DistributionResult? _lastDistribution;
        private Plan4AppropriationResult? _lastAppropriation;
        private bool _lastWasAppropriation;

        public HrPartnersContent()
        {
            InitializeComponent();
            FillCombos();
            DateTime today = DateTime.Today;
            DateTime monthStart = new(today.Year, today.Month, 1);
            AccrualAsOfPicker.SelectedDate = today;
            LeaveFromPicker.SelectedDate = today;
            LeaveToPicker.SelectedDate = today;
            TimesheetDatePicker.SelectedDate = today;
            TimesheetFromPicker.SelectedDate = monthStart;
            TimesheetToPicker.SelectedDate = today;
            MovementDatePicker.SelectedDate = today;
            CurrentDatePicker.SelectedDate = today;
            ShareFromPicker.SelectedDate = today;
            PartnerPeriodFromPicker.SelectedDate = monthStart;
            PartnerPeriodToPicker.SelectedDate = today;
            GeneratedEntryDatePicker.SelectedDate = today;
            DrawingsDatePicker.SelectedDate = today;
            DrawingsAsOfPicker.SelectedDate = today;

            PayrollLinesGrid.ItemsSource = _payrollLineRows;
            PayslipsGrid.ItemsSource = _payslipRows;
            LeavePoliciesGrid.ItemsSource = _leavePolicyRows;
            LeaveRequestsGrid.ItemsSource = _leaveRequestRows;
            LeaveBalancesGrid.ItemsSource = _leaveBalanceRows;
            LeaveChecksGrid.ItemsSource = _leaveCheckRows;
            CapacitiesGrid.ItemsSource = _capacityRows;
            EntriesGrid.ItemsSource = _entryRows;
            UtilizationGrid.ItemsSource = _utilizationRows;
            AllocationsGrid.ItemsSource = _allocationRows;
            PartnersGrid.ItemsSource = _partnerRows;
            MovementsGrid.ItemsSource = _movementRows;
            CurrentEntriesGrid.ItemsSource = _currentEntryRows;
            SharesGrid.ItemsSource = _shareRows;
            StatementsGrid.ItemsSource = _statementRows;
            StatementLinesGrid.ItemsSource = _statementLineRows;
            DistributionGrid.ItemsSource = _distributionRows;
            AppropriationGrid.ItemsSource = _appropriationRows;
            InterestGrid.ItemsSource = _interestRows;
            UpdatePayrollLineModeLabels();
            Loaded += async (_, _) =>
                await LoadFromDatabaseAsync();
        }

        /// <summary>
        /// نقطة الربط الحقيقي: قوائم جاهزة من منطق خطة 4 فقط.
        /// لا جلب ولا حفظ هنا؛ أي قائمة غير ممررة تبقى كما هي،
        /// والحساب يظل بزر المستخدم حتى يراجع مدخلاته.
        /// </summary>
        public void LoadData(
            IReadOnlyList<PayrollInput>? payrollInputs = null,
            IReadOnlyList<LeavePolicy>? leavePolicies = null,
            IReadOnlyList<LeaveRequest>? leaveRequests = null,
            IReadOnlyList<EngineerCapacity>? capacities = null,
            IReadOnlyList<HrTimesheetEntry>? timesheetEntries = null,
            IReadOnlyList<Plan4Partner>? partners = null,
            IReadOnlyList<Plan4OpeningBalances>? openings = null,
            IReadOnlyList<Plan4CapitalMovement>? movements = null,
            IReadOnlyList<Plan4CurrentEntry>? currentEntries = null,
            IReadOnlyList<Plan4ShareSlice>? shareSlices = null)
        {
            Replace(_payrollInputs, payrollInputs);
            Replace(_leavePolicies, leavePolicies);
            Replace(_leaveRequests, leaveRequests);
            Replace(_capacities, capacities);
            Replace(_timesheetEntries, timesheetEntries);
            Replace(_partners, partners);
            Replace(_openings, openings);
            Replace(_movements, movements);
            Replace(_currentEntries, currentEntries);
            Replace(_shareSlices, shareSlices);
            _lastDistribution = null;
            _lastAppropriation = null;
            RefreshLeaveGrids();
            RefreshTimesheetGrids();
            RefreshPartnerGrids();
            SetStatus("تم تحميل بيانات ممررة إلى الصفحة للمعاينة. "
                + "راجعها ثم اضغط زر الحساب في كل تبويب؛ "
                + "الممرر وحده لا يُحفظ.");
        }

        /// <summary>
        /// آخر لقطة تشغيلية قُرئت عبر HrOperationalAdapter،
        /// للعرض والمراجعة فقط؛ لا تُكتب في أي مصدر.
        /// </summary>
        public HrOperationalSnapshot? OperationalSnapshot
        {
            get; private set;
        }

        /// <summary>
        /// ربط قراءة فقط ببيانات التشغيل القائمة: الموظفون
        /// ومصروفات المكتب كما هي عند المنادي (هو من يجلبها؛
        /// الصفحة لا تفتح قاعدة ولا تعدّل أي كائن يمر إليها)
        /// يحوّلها HrOperationalAdapter.Build إلى لقطة بلا
        /// بيانات حساسة، تُعرض إجمالياتها وملاحظات بياناتها
        /// كما هي بلا تصحيح صامت. إن سمّى المنادي فترة راتب
        /// استُبدل مسير الرواتب بمدخلات الموظفين الحاليين
        /// بالأساسي المسجل فقط وبنود فارغة (الصافي المسجل
        /// مرجع في اللقطة، لا استقطاع ولا بدل مستنتج)، ويبقى
        /// الحساب بزر المستخدم؛ وبلا تسمية فترة لا يُخترع
        /// اسم فترة ولا يُمس المسير الحالي.
        /// </summary>
        public void LoadOperationalData(
            IEnumerable<Employee> employees,
            IEnumerable<OfficeExpense> expenses,
            string? payrollPeriodLabel = null)
        {
            ArgumentNullException.ThrowIfNull(employees);
            ArgumentNullException.ThrowIfNull(expenses);
            // نسخ القائمتين أولًا: تعداد واحد للمصدر، ولا
            // تعديل عليه، والمحوّل نفسه نقي على مدخلاته.
            var employeeList = employees.ToList();
            var expenseList = expenses.ToList();
            ApplyOperationalSnapshot(
                HrOperationalAdapter.Build(employeeList, expenseList),
                payrollPeriodLabel);
        }

        /// <summary>
        /// نفس الربط القرائي لمن بنى اللقطة أصلًا عند المنادي
        /// بـHrOperationalAdapter.Build؛ العرض والمسير هنا فقط.
        /// </summary>
        public void LoadOperationalSnapshot(
            HrOperationalSnapshot snapshot,
            string? payrollPeriodLabel = null)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ApplyOperationalSnapshot(snapshot, payrollPeriodLabel);
        }

        private void ApplyOperationalSnapshot(
            HrOperationalSnapshot snapshot,
            string? payrollPeriodLabel)
        {
            OperationalSnapshot = snapshot;
            string period = (payrollPeriodLabel ?? string.Empty)
                .Trim();
            string runNote;
            if (period.Length > 0)
            {
                // الحاليون فقط وبالأساسي المسجل وبنود فارغة،
                // بنفس قاعدة HrOperationalAdapter.ToPayrollInputs.
                Replace(_payrollInputs, snapshot.Employees
                    .Where(e => e.IsCurrent)
                    .Select(e => HrOperationalAdapter
                        .ToPayrollInput(e, period))
                    .ToList());
                _payslipRows.Clear();
                PayrollPeriodBox.Text = period;
                runNote = $"استُبدل مسير الرواتب بـ"
                    + $"{_payrollInputs.Count} موظف حالي لفترة "
                    + $"«{period}» بالأساسي المسجل فقط وبنود "
                    + "فارغة؛ أضف البنود صراحة ثم اضغط "
                    + "«حساب الرواتب».";
            }
            else
            {
                runNote = "لم تُسمَّ فترة راتب، فلم يُمس مسير "
                    + "الرواتب الحالي ولم يُخترع اسم فترة.";
            }
            var lines = new List<string>
            {
                $"بيانات تشغيل قائمة (قراءة فقط): "
                    + $"{snapshot.Employees.Count} موظف، منهم "
                    + $"{snapshot.CurrentEmployeeCount} حالي؛ "
                    + "مجموع الأساسي المسجل للحاليين "
                    + $"{Money(snapshot.TotalRecordedBaseSalaryCurrent)}، "
                    + "ومجموع الصافي المسجل لهم "
                    + $"{Money(snapshot.TotalRecordedNetSalaryCurrent)} "
                    + "(مرجع مسجل، لا يتحول إلى بند أو نسبة).",
                $"دفعات رواتب مسجلة: {snapshot.SalaryPayments.Count}، "
                    + "مطابقة لموظف "
                    + $"{Money(snapshot.TotalSalaryPaidMatched)}، "
                    + "وبلا موظف مطابق "
                    + $"{Money(snapshot.TotalSalaryPaidUnmatched)} "
                    + "تظهر كما هي ولا تُسند تخمينًا.",
                runNote
            };
            if (snapshot.Issues.Count == 0)
                lines.Add("لا ملاحظات بيانات في اللقطة.");
            else
                lines.AddRange(snapshot.Issues.Select(
                    issue => "ملاحظة بيانات: " + issue));
            PayrollSummaryText.Text = string.Join("\n", lines);
            SetStatus("قُرئت بيانات التشغيل عبر "
                + "HrOperationalAdapter قراءة فقط: لا حفظ ولا "
                + "قيد ولا تعديل في المصدر"
                + (snapshot.Issues.Count > 0
                    ? $"، وفيها {snapshot.Issues.Count} ملاحظة "
                        + "بيانات معروضة في ملخص الرواتب."
                    : "."));
        }

        private static void Replace<T>(
            List<T> target, IReadOnlyList<T>? source)
        {
            if (source == null) return;
            target.Clear();
            target.AddRange(source);
        }

        // ---------- مساعدات إدخال وعرض ----------

        private void SetStatus(string message) =>
            StatusText.Text = message;

        private void SetError(string message) =>
            StatusText.Text = "خطأ: " + message;

        private static string Money(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture);

        private bool TryDecimal(
            TextBox box, string label, out decimal value)
        {
            decimal? parsed = MoneyTextParser.TryParse(box.Text);
            if (parsed == null)
            {
                value = 0m;
                SetError($"أدخل «{label}» رقمًا صريحًا؛ "
                    + "لا قيمة افتراضية له.");
                box.Focus();
                return false;
            }
            value = parsed.Value;
            return true;
        }

        private bool TryOptionalDecimal(
            TextBox box, string label, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(box.Text)) return true;
            if (!TryDecimal(box, label, out decimal parsed))
                return false;
            value = parsed;
            return true;
        }

        private bool TryPartnerId(
            TextBox box, string label, out int partnerId)
        {
            partnerId = 0;
            if (!TryDecimal(box, label, out decimal parsed))
                return false;
            if (parsed != Math.Truncate(parsed)
                || parsed <= 0m || parsed > int.MaxValue)
            {
                SetError($"«{label}» يجب أن يكون عددًا صحيحًا موجبًا.");
                box.Focus();
                return false;
            }
            partnerId = (int)parsed;
            return true;
        }

        private bool TryDate(
            DatePicker picker, string label, out DateOnly date)
        {
            if (picker.SelectedDate == null)
            {
                date = default;
                SetError($"اختر «{label}».");
                picker.Focus();
                return false;
            }
            date = DateOnly.FromDateTime(picker.SelectedDate.Value);
            return true;
        }

        private static string RequiredText(TextBox box) =>
            box.Text.Trim();

        private static T SelectedTag<T>(ComboBox combo) where T : struct
        {
            if (combo.SelectedItem is ComboBoxItem item
                && item.Tag is T value)
                return value;
            return default;
        }

        private static void FillCombo<T>(
            ComboBox combo, IEnumerable<(T Value, string Label)> items)
        {
            combo.Items.Clear();
            foreach (var (value, label) in items)
                combo.Items.Add(new ComboBoxItem
                {
                    Content = label,
                    Tag = value
                });
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void FillCombos()
        {
            FillCombo(PayrollLineKindCombo,
                Enum.GetValues<PayrollLineKind>()
                    .Select(k => (k, PayrollLogic.KindLabel(k))));
            FillCombo(PayrollLineModeCombo, new[]
            {
                (PayrollLineMode.Fixed, "مبلغ ثابت مدخل"),
                (PayrollLineMode.Percent,
                    "نسبة مدخلة من مبلغ أساس مدخل"),
                (PayrollLineMode.Overtime,
                    "إضافي: ساعات × سعر ساعة مدخل"),
                (PayrollLineMode.OvertimeMultiplier,
                    "إضافي: ساعات × سعر أساس × مضاعف مدخل"),
                (PayrollLineMode.UnpaidLeave,
                    "إجازة بدون أجر: أيام × سعر يوم مدخل"),
                (PayrollLineMode.UnpaidLeaveFromMonthly,
                    "بدون أجر من شهري ÷ مقسّم أيام مدخل")
            });
            FillCombo(LeavePolicyTypeCombo,
                Enum.GetValues<LeaveType>()
                    .Select(t => (t, LeaveLogic.TypeLabel(t))));
            FillCombo(LeaveRequestTypeCombo,
                Enum.GetValues<LeaveType>()
                    .Select(t => (t, LeaveLogic.TypeLabel(t))));
            FillCombo(LeaveStatusCombo,
                Enum.GetValues<LeaveStatus>()
                    .Select(s => (s, LeaveLogic.StatusLabel(s))));
            FillCombo(TimesheetCategoryCombo,
                Enum.GetValues<HrTimeCategory>()
                    .Select(c => (c, HrTimesheetLogic.CategoryLabel(c))));
            FillCombo(MovementKindCombo,
                Enum.GetValues<Plan4CapitalMovementKind>()
                    .Select(k => (k, CapitalKindLabel(k))));
            FillCombo(CurrentKindCombo,
                Enum.GetValues<Plan4CurrentEntryKind>()
                    .Select(k => (k, CurrentKindLabel(k))));
            FillCombo(DistributionBasisCombo, new[]
            {
                (Plan4ProfitWeightBasis.CapitalTimeWeighted,
                    "رأس المال الفعلي × أيام بقائه"),
                (Plan4ProfitWeightBasis.ShareTimeWeighted,
                    "الأسهم السارية × أيام سريانها")
            });
        }

        private static string CapitalKindLabel(
            Plan4CapitalMovementKind kind) => kind switch
        {
            Plan4CapitalMovementKind.Contribution => "مساهمة رأس مال",
            _ => "رد رأس مال"
        };

        private static string CurrentKindLabel(
            Plan4CurrentEntryKind kind) => kind switch
        {
            Plan4CurrentEntryKind.ProfitShare => "نصيب ربح",
            Plan4CurrentEntryKind.LossShare => "نصيب خسارة",
            Plan4CurrentEntryKind.WorkCompensation => "مقابل عمل",
            Plan4CurrentEntryKind.InterestOnCapital =>
                "فائدة/عائد على رأس المال",
            Plan4CurrentEntryKind.Drawings => "مسحوبات نقدية",
            Plan4CurrentEntryKind.GoodsDrawn => "مسحوبات عينية",
            _ => "تسوية موقّعة"
        };

        private void RemoveSelected<T>(
            DataGrid grid, List<T> list, Action refresh, string what)
        {
            int index = grid.SelectedIndex;
            if (index < 0 || index >= list.Count)
            {
                SetError($"حدّد {what} في الجدول أولًا.");
                return;
            }
            list.RemoveAt(index);
            refresh();
            SetStatus($"تم حذف {what} من معاينة الصفحة.");
        }

        // ---------- الرواتب ----------

        private void PayrollLineModeCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            UpdatePayrollLineModeLabels();

        private void UpdatePayrollLineModeLabels()
        {
            // الحقول الثلاثة يعاد تسميتها بحسب الطريقة، وكلها
            // فارغة حتى يدخل المستخدم معدلاته بنفسه.
            var mode = SelectedTag<PayrollLineMode>(
                PayrollLineModeCombo);
            (string first, string second, string third) = mode switch
            {
                PayrollLineMode.Percent => (
                    "النسبة المئوية المدخلة", "مبلغ الأساس المدخل", "—"),
                PayrollLineMode.Overtime => (
                    "ساعات الإضافي", "سعر الساعة المدخل", "—"),
                PayrollLineMode.OvertimeMultiplier => (
                    "ساعات الإضافي", "سعر ساعة الأساس المدخل",
                    "المضاعف المدخل"),
                PayrollLineMode.UnpaidLeave => (
                    "أيام بدون أجر", "سعر اليوم المدخل", "—"),
                PayrollLineMode.UnpaidLeaveFromMonthly => (
                    "أيام بدون أجر", "الراتب الشهري المدخل",
                    "مقسّم الأيام المدخل"),
                _ => ("المبلغ الثابت", "—", "—")
            };
            PayrollLineValue1Label.Text = first;
            PayrollLineValue2Label.Text = second;
            PayrollLineValue3Label.Text = third;
            PayrollLineValue2Box.IsEnabled = second != "—";
            PayrollLineValue3Box.IsEnabled = third != "—";
        }

        // ---------- حفظ مسودة مسير الرواتب (27/30) ----------

        /// <summary>شكل مسودة مسير الرواتب المحفوظة دائمًا.</summary>
        public sealed record PayrollDraftSnapshot(
            IReadOnlyList<PayrollInput> Inputs,
            IReadOnlyList<PayrollLine> PendingLines,
            IReadOnlyList<string> PendingLineDetails);

        private const string PayrollDraftSectionName =
            "hr-payroll-draft";

        /// <summary>
        /// حفظ مسودة المسير الحالية دائمًا؛ مسودة فارغة
        /// تمامًا تحذف المحفوظ. الفشل يظهر في الحالة ولا
        /// يُدّعى بقاء المسودة بعد إغلاق الصفحة.
        /// </summary>
        private void PersistPayrollDraft()
        {
            try
            {
                using var db = CreateContext();
                Plan4MetaJsonStore.Save(
                    db, PayrollDraftSectionName,
                    _payrollInputs.Count == 0
                        && _payrollLines.Count == 0
                        ? null
                        : Plan4MetaJsonStore.Serialize(
                            new PayrollDraftSnapshot(
                                _payrollInputs.ToList(),
                                _payrollLines.ToList(),
                                _payrollLineRows
                                    .Select(r => r.Details)
                                    .ToList())));
            }
            catch (Exception ex)
            {
                SetError(
                    "تعذر حفظ مسودة مسير الرواتب دائمًا؛ "
                    + "المسودة في الصفحة الآن فقط ولن تبقى "
                    + "بعد إغلاقها: " + ex.Message);
            }
        }

        /// <summary>
        /// استرجاع مسودة مسير محفوظة فوق المسير المهيأ
        /// من الموظفين الحاليين إن وجدت، مع إعلان ذلك؛
        /// لا مسودة = المسير المهيأ كما هو.
        /// </summary>
        private string? RestorePayrollDraft()
        {
            try
            {
                string? payload;
                using (var db = CreateContext())
                    payload = Plan4MetaJsonStore.Load(
                        db, PayrollDraftSectionName);
                if (payload is null) return null;
                if (!Plan4MetaJsonStore.TryDeserialize(
                        payload,
                        out PayrollDraftSnapshot? draft,
                        out string? error)
                    || draft is null)
                    return "تعذر استرجاع مسودة مسير الرواتب "
                        + "المحفوظة: " + error;
                Replace(_payrollInputs,
                    (draft.Inputs
                        ?? Array.Empty<PayrollInput>())
                    .ToList());
                _payrollLines.Clear();
                _payrollLines.AddRange(draft.PendingLines
                    ?? Array.Empty<PayrollLine>());
                _payrollLineRows.Clear();
                for (int i = 0; i < _payrollLines.Count; i++)
                {
                    var line = _payrollLines[i];
                    string details = draft.PendingLineDetails
                        is { } all && i < all.Count
                        ? all[i]
                        : "بند مسترجع من مسودة محفوظة";
                    _payrollLineRows.Add(new HpPayrollLineRow(
                        line.Label,
                        PayrollLogic.KindLabel(line.Kind),
                        details, line.Amount));
                }
                _payslipRows.Clear();
                _lastPayslips = Array.Empty<Payslip>();
                return $"استُرجعت مسودة مسير رواتب محفوظة: "
                    + $"{_payrollInputs.Count} موظف و"
                    + $"{_payrollLines.Count} بند معلق، "
                    + "بدل المسير المهيأ من الموظفين "
                    + "الحاليين؛ راجعها ثم احسب أو فرّغها.";
            }
            catch (Exception ex)
            {
                return "تعذر تحميل مسودة مسير الرواتب "
                    + "المحفوظة: " + ex.Message;
            }
        }

        private void ProrateBaseSalary_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryDecimal(PayrollBaseSalaryBox,
                    "راتب الفترة الكاملة", out decimal full)
                || !TryDecimal(ProratePayableDaysBox,
                    "الأيام المستحقة", out decimal payable)
                || !TryDecimal(ProratePeriodDaysBox,
                    "أيام الفترة كلها", out decimal periodDays))
                return;
            decimal prorated = PayrollLogic.ProratedBaseSalary(
                full, payable, periodDays);
            PayrollBaseSalaryBox.Text = prorated.ToString(
                "0.00", CultureInfo.InvariantCulture);
            SetStatus($"الأساسي المتناسب = {Money(prorated)} "
                + $"({Money(payable)} من {Money(periodDays)} يوم). "
                + "انتبه: الخانة الآن بالمتناسب، فلا تضغط التناسب "
                + "ثانية على الرقم نفسه.");
        }

        private void AddPayrollLine_Click(
            object sender, RoutedEventArgs e)
        {
            string label = RequiredText(PayrollLineLabelBox);
            if (label.Length == 0)
            {
                SetError("أدخل اسم بند الراتب.");
                PayrollLineLabelBox.Focus();
                return;
            }
            var kind = SelectedTag<PayrollLineKind>(
                PayrollLineKindCombo);
            var mode = SelectedTag<PayrollLineMode>(
                PayrollLineModeCombo);
            if (!TryDecimal(PayrollLineValue1Box,
                    PayrollLineValue1Label.Text, out decimal v1))
                return;
            decimal v2 = 0m, v3 = 0m;
            if (PayrollLineValue2Box.IsEnabled
                && !TryDecimal(PayrollLineValue2Box,
                    PayrollLineValue2Label.Text, out v2))
                return;
            if (PayrollLineValue3Box.IsEnabled
                && !TryDecimal(PayrollLineValue3Box,
                    PayrollLineValue3Label.Text, out v3))
                return;

            PayrollLine line;
            string details;
            switch (mode)
            {
                case PayrollLineMode.Percent:
                    line = PayrollLogic.PercentOf(label, kind, v1, v2);
                    details = $"{Money(v1)}٪ من أساس {Money(v2)}";
                    break;
                case PayrollLineMode.Overtime:
                    line = PayrollLogic.Overtime(label, v1, v2);
                    details = $"{Money(v1)} ساعة × {Money(v2)}";
                    break;
                case PayrollLineMode.OvertimeMultiplier:
                    line = PayrollLogic.OvertimeWithMultiplier(
                        label, v1, v2, v3);
                    details = $"{Money(v1)} ساعة × {Money(v2)} "
                        + $"× مضاعف {Money(v3)}";
                    break;
                case PayrollLineMode.UnpaidLeave:
                    line = PayrollLogic.UnpaidLeave(label, v1, v2);
                    details = $"{Money(v1)} يوم × {Money(v2)}";
                    break;
                case PayrollLineMode.UnpaidLeaveFromMonthly:
                    line = PayrollLogic.UnpaidLeaveFromMonthly(
                        label, v1, v2, v3);
                    details = $"{Money(v2)} ÷ {Money(v3)} "
                        + $"× {Money(v1)} يوم";
                    break;
                default:
                    line = PayrollLogic.Fixed(label, kind, v1);
                    details = $"مبلغ ثابت {Money(v1)}";
                    break;
            }
            _payrollLines.Add(line);
            _payrollLineRows.Add(new HpPayrollLineRow(
                line.Label, PayrollLogic.KindLabel(line.Kind),
                details, line.Amount));
            PersistPayrollDraft();
            string forced = line.Kind != kind
                ? $" نوعه {PayrollLogic.KindLabel(line.Kind)} "
                    + "بحسب طريقة الحساب المختارة."
                : string.Empty;
            SetStatus($"أُضيف بند «{label}» بقيمة "
                + $"{Money(line.Amount)}.{forced}");
        }

        private void RemovePayrollLine_Click(
            object sender, RoutedEventArgs e)
        {
            int index = PayrollLinesGrid.SelectedIndex;
            if (index < 0 || index >= _payrollLines.Count)
            {
                SetError("حدّد بندًا في جدول البنود أولًا.");
                return;
            }
            _payrollLines.RemoveAt(index);
            _payrollLineRows.RemoveAt(index);
            PersistPayrollDraft();
            SetStatus("تم حذف البند المحدد من المسودة المحفوظة.");
        }

        private void AddPayrollInput_Click(
            object sender, RoutedEventArgs e)
        {
            string employeeId = RequiredText(PayrollEmployeeIdBox);
            string employeeName = RequiredText(PayrollEmployeeNameBox);
            string period = RequiredText(PayrollPeriodBox);
            if (employeeId.Length == 0 || employeeName.Length == 0
                || period.Length == 0)
            {
                SetError("معرف الموظف واسمه وفترة الراتب مطلوبة.");
                return;
            }
            if (!TryDecimal(PayrollBaseSalaryBox,
                    "الراتب الأساسي", out decimal baseSalary))
                return;
            var input = new PayrollInput(
                employeeId, employeeName, period, baseSalary,
                _payrollLines.ToList());
            // الصافي السالب تنبيه يُعرض في القسيمة ولا يمنع
            // الإضافة؛ بقية أخطاء التحقق تمنعها.
            var blocking = PayrollLogic.Validate(new[] { input })
                .Where(m => !m.Contains("الصافي سالبًا")).ToList();
            if (blocking.Count > 0)
            {
                SetError(string.Join(" ", blocking));
                return;
            }
            _payrollInputs.Add(input);
            _payrollLines.Clear();
            _payrollLineRows.Clear();
            PayrollEmployeeIdBox.Clear();
            PayrollEmployeeNameBox.Clear();
            PayrollBaseSalaryBox.Clear();
            PersistPayrollDraft();
            SetStatus($"أُضيف {employeeName} إلى مسير {period} "
                + $"بـ{input.Lines.Count} بند. اضغط «حساب الرواتب» "
                + "لعرض القسائم.");
        }

        private void CalculatePayroll_Click(
            object sender, RoutedEventArgs e)
        {
            if (_payrollInputs.Count == 0)
            {
                SetError("لا موظفين في المسير بعد؛ أضف موظفًا أولًا.");
                return;
            }
            var errors = PayrollLogic.Validate(_payrollInputs);
            var payslips = _payrollInputs
                .Select(PayrollLogic.Calculate).ToList();
            _lastPayslips = payslips;
            _payslipRows.Clear();
            foreach (var slip in payslips)
                _payslipRows.Add(new HpPayslipRow(
                    slip.EmployeeId, slip.EmployeeName,
                    slip.PeriodLabel, slip.BaseSalary,
                    slip.TotalEarnings, slip.GrossPay,
                    slip.TotalDeductions, slip.NetPay,
                    slip.TotalEmployerCosts,
                    slip.TotalEmploymentCost,
                    slip.HasNegativeNet
                        ? "صافي سالب — راجع البنود" : string.Empty));
            var summaries = payslips
                .GroupBy(p => p.PeriodLabel)
                .Select(g => PayrollLogic.SummarizeRun(g.Key, g))
                .Select(s =>
                    $"فترة {s.PeriodLabel}: {s.EmployeeCount} موظف، "
                    + $"إجمالي {Money(s.TotalGross)}، استقطاعات "
                    + $"{Money(s.TotalDeductions)}، صافي "
                    + $"{Money(s.TotalNet)}، تكاليف مكتب "
                    + $"{Money(s.TotalEmployerCosts)}، تكلفة توظيف "
                    + $"كلية {Money(s.TotalEmploymentCost)}"
                    + (s.AverageNet is { } avg
                        ? $"، متوسط الصافي {Money(avg)}" : string.Empty)
                    + (s.NegativeNetCount > 0
                        ? $"، صافي سالب عند {s.NegativeNetCount}"
                        : string.Empty)
                    + ".");
            PayrollSummaryText.Text = string.Join("\n", summaries);
            if (errors.Count > 0)
                SetError(string.Join(" ", errors));
            else
                SetStatus($"حُسبت {payslips.Count} قسيمة من البنود "
                    + "المدخلة فقط، بلا أي نسبة مفترضة.");
        }

        private void ClearPayrollInputs_Click(
            object sender, RoutedEventArgs e)
        {
            _payrollInputs.Clear();
            _payrollLines.Clear();
            _payrollLineRows.Clear();
            _lastPayslips = Array.Empty<Payslip>();
            _payslipRows.Clear();
            PayrollSummaryText.Text = string.Empty;
            PersistPayrollDraft();
            SetStatus("فُرّغ مسير الرواتب وحُذفت مسودته المحفوظة.");
        }

        // ---------- الإجازات ----------

        private void AddLeavePolicy_Click(
            object sender, RoutedEventArgs e)
        {
            string employeeId = RequiredText(LeaveEmployeeIdBox);
            if (employeeId.Length == 0)
            {
                SetError("أدخل معرف الموظف في سياسة الإجازة.");
                LeaveEmployeeIdBox.Focus();
                return;
            }
            var type = SelectedTag<LeaveType>(LeavePolicyTypeCombo);
            if (_leavePolicies.Any(p => p.EmployeeId == employeeId
                    && p.Type == type))
            {
                SetError("توجد سياسة لنفس الموظف والنوع؛ احذفها "
                    + "أولًا إن أردت استبدالها.");
                return;
            }
            if (!TryDecimal(LeaveOpeningDaysBox,
                    "الرصيد الافتتاحي", out decimal opening)
                || !TryDecimal(LeaveEntitlementDaysBox,
                    "استحقاق الفترة", out decimal entitlement)
                || !TryOptionalDecimal(LeaveCarriedDaysBox,
                    "المرحّل", out decimal? carried)
                || !TryOptionalDecimal(LeaveCarryCapBox,
                    "سقف الترحيل", out decimal? cap))
                return;
            var policy = new LeavePolicy(
                employeeId, type, opening, entitlement,
                carried ?? 0m, cap,
                LeaveAllowNegativeCheck.IsChecked == true);
            if (entitlement < 0 || (carried ?? 0m) < 0
                || cap is < 0)
            {
                SetError("الاستحقاق والمرحّل وسقفه لا تسلب؛ "
                    + "لم تُحفظ السياسة.");
                return;
            }
            if (!PersistLeavePolicy(policy, out var error))
            {
                SetError("لم تُحفظ سياسة الإجازة دائمًا: "
                    + error);
                return;
            }
            _leavePolicies.Add(policy);
            RefreshLeaveGrids();
            SetStatus($"حُفظت سياسة إجازة {LeaveLogic.TypeLabel(type)} "
                + $"للموظف {employeeId} دائمًا بالأرقام المدخلة "
                + "وسريان من اليوم.");
        }

        private void RemoveLeavePolicy_Click(
            object sender, RoutedEventArgs e)
        {
            int index = LeavePoliciesGrid.SelectedIndex;
            if (index < 0 || index >= _leavePolicies.Count)
            {
                SetError("حدّد سياسة الإجازة في الجدول أولًا.");
                return;
            }
            var policy = _leavePolicies[index];
            if (!DeleteLeavePolicy(policy, out var error))
            {
                SetError("لم تُحذف سياسة الإجازة من القاعدة: "
                    + error);
                return;
            }
            _leavePolicies.RemoveAt(index);
            RefreshLeaveGrids();
            SetStatus("حُذفت سياسة الإجازة من قاعدة البرنامج.");
        }

        private void CalculateAccrual_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryDate(AccrualHireDatePicker,
                    "تاريخ التعيين", out DateOnly hire)
                || !TryDate(AccrualAsOfPicker,
                    "حتى تاريخ", out DateOnly asOf)
                || !TryDecimal(AccrualDaysPerMonthBox,
                    "أيام لكل شهر", out decimal perMonth)
                || !TryOptionalDecimal(AccrualCapBox,
                    "سقف التراكم", out decimal? cap))
                return;
            _lastAccrual = LeaveLogic.AccruedDays(
                hire, asOf, perMonth, cap);
            AccrualResultText.Text =
                $"الاستحقاق المتراكم حتى {asOf:yyyy-MM-dd} = "
                + $"{Money(_lastAccrual.Value)} يوم، بأشهر مكتملة "
                + $"× {Money(perMonth)} يوم/شهر المدخلة"
                + (cap is { } c ? $" وبسقف {Money(c)}" : string.Empty)
                + ".";
            SetStatus("حُسب المتراكم بالمعدل المدخل فقط.");
        }

        private void UseAccrualAsEntitlement_Click(
            object sender, RoutedEventArgs e)
        {
            if (_lastAccrual == null)
            {
                SetError("احسب المتراكم أولًا ثم استخدمه.");
                return;
            }
            LeaveEntitlementDaysBox.Text = _lastAccrual.Value
                .ToString("0.00", CultureInfo.InvariantCulture);
            SetStatus("وُضع المتراكم المحسوب في خانة استحقاق "
                + "الفترة؛ راجعه قبل إضافة السياسة.");
        }

        private void AddLeaveRequest_Click(
            object sender, RoutedEventArgs e)
        {
            string employeeId =
                RequiredText(LeaveRequestEmployeeIdBox);
            if (employeeId.Length == 0)
            {
                SetError("أدخل معرف الموظف في طلب الإجازة.");
                LeaveRequestEmployeeIdBox.Focus();
                return;
            }
            if (!TryDate(LeaveFromPicker, "بداية الإجازة",
                    out DateOnly from)
                || !TryDate(LeaveToPicker, "نهاية الإجازة",
                    out DateOnly to))
                return;
            if (to < from)
            {
                SetError("نهاية الإجازة قبل بدايتها؛ لم يُحفظ "
                    + "الطلب.");
                return;
            }
            string id = RequiredText(LeaveRequestIdBox);
            if (id.Length == 0)
                id = "LVR-" + Guid.NewGuid().ToString("N")[..12];
            if (_leaveRequests.Any(r => r.Id == id))
            {
                SetError($"طلب إجازة برقم «{id}» موجود أصلًا.");
                return;
            }
            var request = new LeaveRequest(
                id, employeeId,
                SelectedTag<LeaveType>(LeaveRequestTypeCombo),
                from, to,
                SelectedTag<LeaveStatus>(LeaveStatusCombo),
                LeaveHalfStartCheck.IsChecked == true,
                LeaveHalfEndCheck.IsChecked == true);
            if (!PersistLeaveRequest(request, out var error))
            {
                SetError("لم يُحفظ طلب الإجازة دائمًا: " + error);
                return;
            }
            _leaveRequests.Add(request);
            RefreshLeaveGrids();
            SetStatus($"حُفظ طلب الإجازة {id} دائمًا في قاعدة "
                + "البرنامج.");
        }

        private void RemoveLeaveRequest_Click(
            object sender, RoutedEventArgs e)
        {
            int index = LeaveRequestsGrid.SelectedIndex;
            if (index < 0 || index >= _leaveRequests.Count)
            {
                SetError("حدّد طلب الإجازة في الجدول أولًا.");
                return;
            }
            var request = _leaveRequests[index];
            if (!DeleteByBusinessId<Plan4HrLeaveRequestEntity>(
                    e2 => e2.CompanyId == Plan4CompanyId
                        && e2.RequestId == request.Id,
                    out var error))
            {
                SetError("لم يُحذف طلب الإجازة من القاعدة: "
                    + error);
                return;
            }
            _leaveRequests.RemoveAt(index);
            RefreshLeaveGrids();
            SetStatus("حُذف طلب الإجازة من قاعدة البرنامج.");
        }

        private IReadOnlySet<DayOfWeek> SelectedWeekendDays()
        {
            var days = new HashSet<DayOfWeek>();
            if (WeekendSaturdayCheck.IsChecked == true)
                days.Add(DayOfWeek.Saturday);
            if (WeekendSundayCheck.IsChecked == true)
                days.Add(DayOfWeek.Sunday);
            if (WeekendMondayCheck.IsChecked == true)
                days.Add(DayOfWeek.Monday);
            if (WeekendTuesdayCheck.IsChecked == true)
                days.Add(DayOfWeek.Tuesday);
            if (WeekendWednesdayCheck.IsChecked == true)
                days.Add(DayOfWeek.Wednesday);
            if (WeekendThursdayCheck.IsChecked == true)
                days.Add(DayOfWeek.Thursday);
            if (WeekendFridayCheck.IsChecked == true)
                days.Add(DayOfWeek.Friday);
            return days;
        }

        private bool TryHolidays(out HashSet<DateOnly> holidays)
        {
            holidays = new HashSet<DateOnly>();
            string text = HolidaysBox.Text.Trim();
            if (text.Length == 0) return true;
            foreach (string part in text.Split(
                new[] { ',', '،', ';', ' ', '\n', '\r', '\t' },
                StringSplitOptions.RemoveEmptyEntries))
            {
                if (!DateOnly.TryParseExact(part.Trim(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateOnly day))
                {
                    SetError($"تاريخ العطلة «{part.Trim()}» ليس "
                        + "بصيغة yyyy-MM-dd.");
                    HolidaysBox.Focus();
                    return false;
                }
                holidays.Add(day);
            }
            return true;
        }

        private void CalculateLeave_Click(
            object sender, RoutedEventArgs e)
        {
            if (_leavePolicies.Count == 0)
            {
                SetError("أضف سياسة إجازة واحدة على الأقل أولًا.");
                return;
            }
            if (!TryHolidays(out HashSet<DateOnly> holidays))
                return;
            var weekend = SelectedWeekendDays();
            var errors = LeaveLogic.Validate(
                _leavePolicies, _leaveRequests);
            _leaveBalanceRows.Clear();
            foreach (var policy in _leavePolicies)
            {
                var balance = LeaveLogic.Balance(
                    policy, _leaveRequests, weekend, holidays);
                _leaveBalanceRows.Add(new HpLeaveBalanceRow(
                    balance.EmployeeId,
                    LeaveLogic.TypeLabel(balance.Type),
                    balance.CarriedOverAppliedDays,
                    balance.CarriedOverForfeitedDays,
                    balance.TakenApprovedDays, balance.PendingDays,
                    balance.AvailableDays,
                    balance.AvailableAfterPendingDays));
            }
            _leaveCheckRows.Clear();
            foreach (var request in _leaveRequests
                         .Where(r => r.Status == LeaveStatus.Pending))
            {
                var policy = _leavePolicies.FirstOrDefault(p =>
                    p.EmployeeId == request.EmployeeId
                    && p.Type == request.Type);
                if (policy == null)
                {
                    _leaveCheckRows.Add(new HpLeaveCheckRow(
                        request.Id, request.EmployeeId,
                        LeaveLogic.WorkingDays(
                            request, weekend, holidays),
                        0m, "لا",
                        "لا سياسة إجازة مطابقة لهذا الموظف والنوع."));
                    continue;
                }
                var check = LeaveLogic.CheckApproval(
                    policy, request, _leaveRequests, weekend, holidays);
                _leaveCheckRows.Add(new HpLeaveCheckRow(
                    request.Id, request.EmployeeId,
                    check.RequestedWorkingDays, check.AvailableDays,
                    check.CanApprove ? "نعم" : "لا",
                    string.Join(" ", check.Errors)));
            }
            if (errors.Count > 0)
                SetError(string.Join(" ", errors));
            else
                SetStatus($"حُسبت أرصدة {_leavePolicies.Count} سياسة "
                    + $"وفُحص {_leaveCheckRows.Count} طلب قيد الاعتماد، "
                    + "بعطلة أسبوعية وعطلات مدخلة فقط.");
        }

        private void RefreshLeaveGrids()
        {
            _leavePolicyRows.Clear();
            foreach (var p in _leavePolicies)
                _leavePolicyRows.Add(new HpLeavePolicyRow(
                    p.EmployeeId, LeaveLogic.TypeLabel(p.Type),
                    p.OpeningBalanceDays, p.EntitlementDays,
                    p.CarriedOverDays, p.CarryOverCapDays,
                    p.AllowNegativeBalance ? "نعم" : "لا"));
            _leaveRequestRows.Clear();
            foreach (var r in _leaveRequests)
                _leaveRequestRows.Add(new HpLeaveRequestRow(
                    r.Id, r.EmployeeId, LeaveLogic.TypeLabel(r.Type),
                    r.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    r.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    LeaveLogic.StatusLabel(r.Status),
                    (r.HalfDayAtStart, r.HalfDayAtEnd) switch
                    {
                        (true, true) => "أول وآخر يوم",
                        (true, false) => "أول يوم",
                        (false, true) => "آخر يوم",
                        _ => "لا"
                    }));
        }

        // ---------- جدول الساعات ----------

        private void AddCapacity_Click(
            object sender, RoutedEventArgs e)
        {
            string employeeId = RequiredText(CapacityEmployeeIdBox);
            string employeeName =
                RequiredText(CapacityEmployeeNameBox);
            if (employeeId.Length == 0 || employeeName.Length == 0)
            {
                SetError("معرف المهندس واسمه مطلوبان في الطاقة.");
                return;
            }
            if (_capacities.Any(c => c.EmployeeId == employeeId))
            {
                SetError("توجد طاقة لنفس المهندس؛ احذفها أولًا "
                    + "إن أردت استبدالها.");
                return;
            }
            if (!TryDecimal(CapacityHoursBox,
                    "الطاقة بالساعات", out decimal hours)
                || !TryDecimal(EmploymentCostBox,
                    "تكلفة التوظيف الكلية", out decimal cost))
                return;
            if (hours <= 0 || cost < 0)
            {
                SetError("الطاقة موجبة والتكلفة لا تسلب؛ لم "
                    + "تُحفظ الطاقة.");
                return;
            }
            var capacity = new EngineerCapacity(
                employeeId, employeeName, hours, cost);
            string periodLabel = DateTime.Today.ToString(
                "yyyy-MM", CultureInfo.InvariantCulture);
            if (!PersistCapacity(capacity, periodLabel,
                    out var error))
            {
                SetError("لم تُحفظ طاقة المهندس دائمًا: "
                    + error);
                return;
            }
            _capacities.Add(capacity);
            _capacityPeriodByEmployee[employeeId] = periodLabel;
            RefreshTimesheetGrids();
            SetStatus($"حُفظت طاقة {employeeName} المدخلة "
                + $"دائمًا لفترة {periodLabel}.");
        }

        private void RemoveCapacity_Click(
            object sender, RoutedEventArgs e)
        {
            int index = CapacitiesGrid.SelectedIndex;
            if (index < 0 || index >= _capacities.Count)
            {
                SetError("حدّد طاقة المهندس في الجدول أولًا.");
                return;
            }
            var capacity = _capacities[index];
            string periodLabel =
                _capacityPeriodByEmployee.TryGetValue(
                    capacity.EmployeeId, out var label)
                    ? label
                    : DateTime.Today.ToString("yyyy-MM",
                        CultureInfo.InvariantCulture);
            if (!DeleteByBusinessId<Plan4HrEngineerCapacityEntity>(
                    e2 => e2.CompanyId == Plan4CompanyId
                        && e2.EmployeeRef == capacity.EmployeeId
                        && e2.PeriodLabel == periodLabel,
                    out var error))
            {
                SetError("لم تُحذف طاقة المهندس من القاعدة: "
                    + error);
                return;
            }
            _capacities.RemoveAt(index);
            _capacityPeriodByEmployee.Remove(capacity.EmployeeId);
            RefreshTimesheetGrids();
            SetStatus("حُذفت طاقة المهندس من قاعدة البرنامج.");
        }

        private void AddTimesheetEntry_Click(
            object sender, RoutedEventArgs e)
        {
            string employeeId =
                RequiredText(TimesheetEmployeeIdBox);
            if (employeeId.Length == 0)
            {
                SetError("أدخل معرف المهندس في سجل الساعات.");
                TimesheetEmployeeIdBox.Focus();
                return;
            }
            if (!TryDate(TimesheetDatePicker, "تاريخ السجل",
                    out DateOnly date)
                || !TryDecimal(TimesheetHoursBox,
                    "الساعات", out decimal hours)
                || !TryOptionalDecimal(TimesheetBillingRateBox,
                    "سعر فوترة الساعة", out decimal? rate))
                return;
            string project = RequiredText(TimesheetProjectIdBox);
            var category =
                SelectedTag<HrTimeCategory>(TimesheetCategoryCombo);
            if (hours <= 0 || hours > 24)
            {
                SetError("ساعات اليوم أكبر من صفر ولا تتجاوز "
                    + "24؛ لم يُحفظ السجل.");
                return;
            }
            if (category == HrTimeCategory.Billable
                && project.Length == 0)
            {
                SetError("الساعات القابلة للفوترة تتطلب "
                    + "مشروعًا؛ لم يُحفظ السجل.");
                return;
            }
            if (rate is < 0
                || (rate != null
                    && category != HrTimeCategory.Billable))
            {
                SetError("سعر الفوترة لا يسلب ولا يكون إلا "
                    + "للقابل للفوترة؛ لم يُحفظ السجل.");
                return;
            }
            string id = "TS-" + Guid.NewGuid()
                .ToString("N")[..12];
            var entry = new HrTimesheetEntry(
                id, employeeId, date,
                project.Length == 0 ? null : project,
                category, hours, rate);
            if (!PersistTimesheetEntry(entry, out var error))
            {
                SetError("لم يُحفظ سجل الساعات دائمًا: "
                    + error);
                return;
            }
            _timesheetEntries.Add(entry);
            RefreshTimesheetGrids();
            SetStatus($"حُفظ سجل الساعات {id} دائمًا"
                + (rate == null
                    ? " بلا سعر فوترة، فلن تُحسب له قيمة فوترة."
                    : $" بسعر فوترة مدخل {Money(rate.Value)}.")
                );
        }

        private void RemoveTimesheetEntry_Click(
            object sender, RoutedEventArgs e)
        {
            int index = EntriesGrid.SelectedIndex;
            if (index < 0 || index >= _timesheetEntries.Count)
            {
                SetError("حدّد سجل الساعات في الجدول أولًا.");
                return;
            }
            var entry = _timesheetEntries[index];
            if (!DeleteByBusinessId<Plan4HrTimesheetEntryEntity>(
                    e2 => e2.CompanyId == Plan4CompanyId
                        && e2.EntryId == entry.Id,
                    out var error))
            {
                SetError("لم يُحذف سجل الساعات من القاعدة: "
                    + error);
                return;
            }
            _timesheetEntries.RemoveAt(index);
            RefreshTimesheetGrids();
            SetStatus("حُذف سجل الساعات من قاعدة البرنامج.");
        }

        private void CalculateTimesheet_Click(
            object sender, RoutedEventArgs e)
        {
            if (_capacities.Count == 0)
            {
                SetError("أضف طاقة مهندس واحدة على الأقل أولًا؛ "
                    + "لا طاقة افتراضية.");
                return;
            }
            if (!TryDate(TimesheetFromPicker, "بداية الفترة",
                    out DateOnly from)
                || !TryDate(TimesheetToPicker, "نهاية الفترة",
                    out DateOnly to))
                return;
            if (to < from)
            {
                SetError("نهاية فترة الساعات قبل بدايتها.");
                return;
            }
            var periodEntries = HrTimesheetLogic.InPeriod(
                _timesheetEntries, from, to);
            var errors = HrTimesheetLogic.Validate(
                _capacities, periodEntries);
            var summaries = HrTimesheetLogic.SummarizeAll(
                _capacities, periodEntries);
            _utilizationRows.Clear();
            foreach (var s in summaries)
                _utilizationRows.Add(new HpUtilizationRow(
                    s.EmployeeName, s.CapacityHours, s.LoggedHours,
                    s.BillableHours, s.ProjectNonBillableHours,
                    s.InternalHours, s.TrainingHours, s.LeaveHours,
                    s.IdleHours, s.UtilizationPercent,
                    s.LoggedPercent, s.HourlyCostOnCapacity,
                    s.CostPerBillableHour, s.BillableValue,
                    s.MarginOnBillableValue));
            _allocationRows.Clear();
            foreach (var capacity in _capacities)
                foreach (var allocation in HrTimesheetLogic
                             .AllocateEmploymentCost(
                                 capacity, periodEntries))
                    _allocationRows.Add(new HpAllocationRow(
                        capacity.EmployeeName, allocation.ProjectId,
                        allocation.Hours, allocation.AllocatedCost));
            TimesheetSummaryText.Text =
                $"الفترة {from:yyyy-MM-dd} إلى {to:yyyy-MM-dd}: "
                + $"{periodEntries.Count} سجل داخلها، مجموع المسجل "
                + $"{Money(summaries.Sum(s => s.LoggedHours))} ساعة، "
                + $"القابل للفوترة "
                + $"{Money(summaries.Sum(s => s.BillableHours))} ساعة، "
                + $"قيمة الفوترة بالأسعار المدخلة "
                + $"{Money(summaries.Sum(s => s.BillableValue))}. "
                + "مجموع حصص توزيع تكلفة كل مهندس يساوي تكلفة "
                + "توظيفه المدخلة تمامًا متى سجّل ساعات.";
            if (errors.Count > 0)
                SetError(string.Join(" ", errors));
            else
                SetStatus("حُسب الاستغلال وتكلفة الساعة والتوزيع "
                    + "من الطاقة والتكلفة والأسعار المدخلة فقط.");
        }

        private void RefreshTimesheetGrids()
        {
            _capacityRows.Clear();
            foreach (var c in _capacities)
                _capacityRows.Add(new HpCapacityRow(
                    c.EmployeeId, c.EmployeeName, c.CapacityHours,
                    c.EmploymentCost));
            _entryRows.Clear();
            foreach (var en in _timesheetEntries)
                _entryRows.Add(new HpTimesheetEntryRow(
                    en.Id, en.EmployeeId,
                    en.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    en.ProjectId ?? HrTimesheetLogic.NoProjectKey,
                    HrTimesheetLogic.CategoryLabel(en.Category),
                    en.Hours, en.BillingRate, en.BillableValue));
        }


        // ---------- الربط الحقيقي: تحميل وحفظ دائم ----------

        private async void ReloadHr_Click(
            object sender, RoutedEventArgs e) =>
            await LoadFromDatabaseAsync();

        /// <summary>
        /// تحميل الحقيقي عند فتح الصفحة: موظفون ومصروفات
        /// مكتب (دفعات رواتب) وشركاء وأسهمهم وقيود جاريهم
        /// من الجداول القائمة، وسياسات/طلبات إجازة وسجلات
        /// ساعات وطاقات من كيانات Plan4 عبر Set&lt;T&gt;.
        /// مسير الرواتب يبدأ بالموظفين الحاليين بأساسيهم
        /// المسجل وبنود فارغة لفترة الشهر الحالي المعلنة.
        /// فشل كيانات Plan4 وحدها لا يخفي الموظفين
        /// والشركاء الحقيقيين؛ يظهر سببه وتبقى أقسامها
        /// فارغة صادقة. إعادة التحميل تستبدل معاينة الصفحة.
        /// </summary>
        public async Task<bool> LoadFromDatabaseAsync(
            CancellationToken cancellationToken = default)
        {
            if (_loadingReal) return false;
            _loadingReal = true;
            var notes = new List<string>();
            try
            {
                List<Employee> employees;
                List<OfficeExpense> expenses;
                List<Partner> partners;
                List<PartnerSharePeriod> sharePeriods;
                List<PartnerCurrentEntry> currentEntries;
                await using (var db = CreateContext())
                {
                    employees = await db.Employees.AsNoTracking()
                        .OrderBy(e => e.Id)
                        .ToListAsync(cancellationToken);
                    expenses = await db.OfficeExpenses
                        .AsNoTracking()
                        .ToListAsync(cancellationToken);
                    partners = await db.Partners.AsNoTracking()
                        .Where(p => p.IsActive)
                        .OrderBy(p => p.Id)
                        .ToListAsync(cancellationToken);
                    sharePeriods = await db.PartnerSharePeriods
                        .AsNoTracking()
                        .OrderBy(p => p.PartnerId)
                        .ThenBy(p => p.EffectiveFrom)
                        .ToListAsync(cancellationToken);
                    currentEntries = await db
                        .PartnerCurrentEntries.AsNoTracking()
                        .OrderBy(e => e.EntryDate)
                        .ThenBy(e => e.Id)
                        .ToListAsync(cancellationToken);
                }

                string period = DateTime.Today.ToString(
                    "yyyy-MM", CultureInfo.InvariantCulture);
                LoadOperationalData(employees, expenses, period);
                PayrollPeriodBox.Text = period;

                Replace(_partners, partners
                    .Select(p => new Plan4Partner(p.Id, p.Name))
                    .ToList());
                // رأس المال الحالي المسجل افتتاحي كشف
                // المعاينة، والجاري يبدأ صفرًا قبل قيوده
                // القائمة كلها (رصيد الجاري القائم = مجموعها).
                Replace(_openings, partners
                    .Select(p => new Plan4OpeningBalances(
                        p.Id, p.CapitalAmount, 0m)).ToList());
                Replace(_movements,
                    Array.Empty<Plan4CapitalMovement>());
                int capitalContributions = 0;
                var mappedEntries = new List<Plan4CurrentEntry>();
                foreach (var entry in currentEntries.Where(e =>
                             partners.Any(p => p.Id == e.PartnerId)))
                {
                    if (entry.Kind
                        == PartnerCurrentEntryKind
                            .CapitalContribution)
                    {
                        // مساهمة رأس المال داخلة أصلًا في
                        // CapitalAmount؛ إدخالها جاريًا أيضًا
                        // يضاعفها.
                        capitalContributions++;
                        continue;
                    }
                    var kind = entry.Kind switch
                    {
                        PartnerCurrentEntryKind.ProfitShare =>
                            Plan4CurrentEntryKind.ProfitShare,
                        PartnerCurrentEntryKind.LossShare =>
                            Plan4CurrentEntryKind.LossShare,
                        PartnerCurrentEntryKind.WorkCompensation =>
                            Plan4CurrentEntryKind.WorkCompensation,
                        PartnerCurrentEntryKind.Withdrawal =>
                            Plan4CurrentEntryKind.Drawings,
                        _ => Plan4CurrentEntryKind.Adjustment
                    };
                    mappedEntries.Add(new Plan4CurrentEntry(
                        "PCE-" + entry.Id.ToString(
                            CultureInfo.InvariantCulture),
                        entry.PartnerId,
                        DateOnly.FromDateTime(entry.EntryDate),
                        kind,
                        kind == Plan4CurrentEntryKind.Adjustment
                            ? entry.Amount
                            : Math.Abs(entry.Amount),
                        entry.Description));
                }
                Replace(_currentEntries, mappedEntries);
                Replace(_shareSlices, sharePeriods
                    .Where(p => partners.Any(
                        partner => partner.Id == p.PartnerId))
                    .Select(p => new Plan4ShareSlice(
                        p.PartnerId, p.Shares,
                        DateOnly.FromDateTime(p.EffectiveFrom),
                        p.EffectiveTo is { } to
                            ? DateOnly.FromDateTime(to) : null))
                    .ToList());
                if (partners.Any(p =>
                        p.WorkCompensationMonthly > 0))
                    notes.Add("مقابل العمل الشهري المسجل "
                        + "للشركاء الشغّالين لا يدخل كشف "
                        + "المعاينة تلقائيًا؛ قيود الجاري "
                        + "القائمة وحدها داخلة حتى لا يتكرر.");
                if (capitalContributions > 0)
                    notes.Add($"{capitalContributions} قيد "
                        + "مساهمة رأس مال قائم داخل في رأس "
                        + "المال المسجل فلم يدخل الجاري ثانية.");

                int leavePolicies = 0, leaveRequests = 0,
                    timesheetEntries = 0, capacities = 0;
                try
                {
                    await using var db = CreateContext();
                    var policyEntities = await db
                        .Set<Plan4HrLeavePolicyEntity>()
                        .AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId)
                        .OrderBy(e => e.EmployeeRef)
                        .ThenBy(e => e.LeaveType)
                        .ThenByDescending(e => e.EffectiveFrom)
                        .ToListAsync(cancellationToken);
                    // أحدث سياسة لكل موظف ونوع هي المعروضة.
                    var policies = policyEntities
                        .GroupBy(e => (e.EmployeeRef, e.LeaveType))
                        .Select(g => g.First())
                        .Select(e => new LeavePolicy(
                            e.EmployeeRef,
                            Enum.IsDefined(typeof(LeaveType),
                                    e.LeaveType)
                                ? (LeaveType)e.LeaveType
                                : LeaveType.Other,
                            e.OpeningBalanceDays,
                            e.EntitlementDays,
                            e.CarriedOverDays,
                            e.CarryOverCapDays,
                            e.AllowNegativeBalance))
                        .ToList();
                    Replace(_leavePolicies, policies);
                    leavePolicies = policies.Count;

                    var requestEntities = await db
                        .Set<Plan4HrLeaveRequestEntity>()
                        .AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId)
                        .OrderBy(e => e.FromDate)
                        .ToListAsync(cancellationToken);
                    Replace(_leaveRequests, requestEntities
                        .Select(e => new LeaveRequest(
                            e.RequestId, e.EmployeeRef,
                            Enum.IsDefined(typeof(LeaveType),
                                    e.LeaveType)
                                ? (LeaveType)e.LeaveType
                                : LeaveType.Other,
                            e.FromDate, e.ToDate,
                            Enum.IsDefined(typeof(LeaveStatus),
                                    e.Status)
                                ? (LeaveStatus)e.Status
                                : LeaveStatus.Pending,
                            e.HalfDayAtStart, e.HalfDayAtEnd))
                        .ToList());
                    leaveRequests = requestEntities.Count;

                    var timesheetEntities = await db
                        .Set<Plan4HrTimesheetEntryEntity>()
                        .AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId)
                        .OrderBy(e => e.EntryDate)
                        .ToListAsync(cancellationToken);
                    Replace(_timesheetEntries, timesheetEntities
                        .Select(e => new HrTimesheetEntry(
                            e.EntryId, e.EmployeeRef, e.EntryDate,
                            e.ProjectRef,
                            Enum.IsDefined(
                                    typeof(HrTimeCategory),
                                    e.Category)
                                ? (HrTimeCategory)e.Category
                                : HrTimeCategory.Internal,
                            e.Hours, e.BillingRate))
                        .ToList());
                    timesheetEntries = timesheetEntities.Count;

                    var capacityEntities = await db
                        .Set<Plan4HrEngineerCapacityEntity>()
                        .AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId)
                        .OrderByDescending(e => e.UpdatedAtUtc)
                        .ToListAsync(cancellationToken);
                    var latestCapacities = capacityEntities
                        .GroupBy(e => e.EmployeeRef)
                        .Select(g => g.First()).ToList();
                    Replace(_capacities, latestCapacities
                        .Select(e => new EngineerCapacity(
                            e.EmployeeRef, e.EmployeeName,
                            e.CapacityHours, e.EmploymentCost))
                        .ToList());
                    _capacityPeriodByEmployee.Clear();
                    foreach (var e in latestCapacities)
                        _capacityPeriodByEmployee[e.EmployeeRef] =
                            e.PeriodLabel;
                    capacities = latestCapacities.Count;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Replace(_leavePolicies,
                        Array.Empty<LeavePolicy>());
                    Replace(_leaveRequests,
                        Array.Empty<LeaveRequest>());
                    Replace(_timesheetEntries,
                        Array.Empty<HrTimesheetEntry>());
                    Replace(_capacities,
                        Array.Empty<EngineerCapacity>());
                    notes.Add("تعذر تحميل كيانات Plan4 للإجازات "
                        + "والساعات (قد تكون غير مرحّلة بعد) "
                        + "فبقيت فارغة صادقة: " + ex.Message);
                }

                RefreshLeaveGrids();
                RefreshTimesheetGrids();
                RefreshPartnerGrids();
                string? draftNote = RestorePayrollDraft();
                if (draftNote is not null)
                    notes.Add(draftNote);
                bool allEmpty = employees.Count == 0
                    && partners.Count == 0
                    && leavePolicies == 0 && leaveRequests == 0
                    && timesheetEntries == 0;
                SetStatus((allEmpty
                        ? "لا موظفين ولا شركاء ولا إجازات ولا "
                          + "ساعات مسجلة بعد — حالة فارغة صادقة. "
                        : $"بيانات حقيقية من قاعدة البرنامج: "
                          + $"{employees.Count} موظف، "
                          + $"{partners.Count} شريك نشط، "
                          + $"{leavePolicies} سياسة إجازة، "
                          + $"{leaveRequests} طلب إجازة، "
                          + $"{timesheetEntries} سجل ساعات، "
                          + $"{capacities} طاقة مهندس. مسير "
                          + $"الرواتب مهيأ لفترة {period} "
                          + "بالأساسي المسجل وبنود فارغة. ")
                    + "تعديلات الشركاء هنا معاينة فقط."
                    + (notes.Count > 0
                        ? " " + string.Join(" ", notes)
                        : string.Empty));
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SetError("تعذر تحميل بيانات HR والشركاء "
                    + "الحقيقية؛ لم تُعرض بيانات بديلة: "
                    + ex.Message);
                return false;
            }
            finally
            {
                _loadingReal = false;
            }
        }

    }
}
