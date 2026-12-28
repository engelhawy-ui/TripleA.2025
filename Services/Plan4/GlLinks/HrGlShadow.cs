using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Hr;

namespace SimpleAccountingAppNew.Services.Plan4.GlLinks
{
    /// <summary>مستحق رواتب يُسدَّد نقدًا: صافي أو استقطاعات أو تكاليف توظيف.</summary>
    public enum HrPayableKind
    {
        NetSalary,     // صافي مستحق للموظف (2103)
        Deductions,    // استقطاعات مستحقة لجهتها (2107)
        EmployerCosts  // تكاليف توظيف مستحقة لجهتها (2108)
    }

    /// <summary>
    /// أرصدة HR الظلية لموظف واحد من قيود GL المرحّلة:
    /// المستحقات موجبة دائنة (ما زال مستحقًا)، والعهدة
    /// موجبة مدينة (ما زال في عهدته). سالب أي مستحق يعني
    /// سدادًا تجاوز الاستحقاق ويُعرض كما هو لا يُخفى.
    /// </summary>
    public sealed record HrGlEmployeeBalances(
        string EmployeeId,
        decimal NetSalaryPayable,
        decimal DeductionsPayable,
        decimal EmployerCostsPayable,
        decimal CustodyDebit)
    {
        public decimal TotalPayable =>
            NetSalaryPayable + DeductionsPayable + EmployerCostsPayable;
    }

    /// <summary>
    /// خطة 4 — مهمة 73: HR مربوط بـ GL قيودًا ظلية.
    /// استحقاق مسيّر الرواتب من قسائم <see cref="PayrollLogic"/>
    /// كما حُسبت ببنود مدخلة صريحة: مدين رواتب وأجور
    /// (5101 بمركز تكلفة وبُعد موظف للتتبع) بالإجمالي
    /// وتكاليف التوظيف، ودائن رقابيات الرواتب بموظفها:
    /// صافي 2103 واستقطاعات 2107 وتكاليف توظيف 2108.
    /// السداد والعهدة وتسويتها قيود دفتر مساعد منفصلة
    /// بتاريخها الفعلي، فلا يختلط الاستحقاق بالنقد.
    ///
    /// تنبيه ازدواج معلّق بقرار: مصروف الرواتب النقدي
    /// القائم يرحّله المحول التشغيلي ظليًا مصروفًا مدفوعًا؛
    /// تفعيل استحقاق القسائم معه معًا بلا إيقاف أحدهما
    /// يضاعف مصروف الرواتب. هذا الربط يبني القيود للمقارنة
    /// الظلية فقط، واختيار أساس الاعتراف (استحقاق أم نقدي)
    /// قرار تفعيل لاحق لا يُتخذ هنا صامتًا.
    /// </summary>
    public static class HrGlShadow
    {
        /// <summary>
        /// قيد استحقاق مسيّر فترة كامل. حسابات القسيمة
        /// تُتحقق قبل البناء: الإجمالي = الأساسي + الاستحقاقات،
        /// والصافي = الإجمالي − الاستقطاعات، وتكلفة التوظيف
        /// = الإجمالي + تكاليف المكتب، والصافي السالب مرفوض
        /// (بنود مدخلة يراجعها المكتب) وموظف مكرر في المسيّر
        /// مرفوض. الأسطر الصفرية لا تُكتب.
        /// </summary>
        public static GlJournalEntry PayrollAccrualEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string periodLabel, string costCenterRef,
            IReadOnlyList<Payslip> payslips)
        {
            var period = GlLinkCommon.RequireText(periodLabel, "فترة الرواتب");
            var costCenter = GlLinkCommon.RequireText(
                costCenterRef, "مركز تكلفة الرواتب");
            if (payslips is null || payslips.Count == 0)
                throw new ArgumentException(
                    "مسيّر الرواتب فارغ؛ لا قيد استحقاق بلا قسائم.");

            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.SalariesExpense, null);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.NetSalaryPayable,
                GlSubledgerModule.Payroll);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.DeductionsPayable,
                GlSubledgerModule.Payroll);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.EmployerCostPayable,
                GlSubledgerModule.Payroll);

            foreach (var group in payslips
                         .GroupBy(p => p.EmployeeId?.Trim() ?? string.Empty)
                         .Where(g => g.Count() > 1))
                throw new ArgumentException(
                    $"قسيمة مكررة للموظف {group.Key} في مسيّر {period}؛ "
                    + "الاستحقاق الظلي لا يضاعف موظفًا.");

            var lines = new List<GlJournalLine>();
            foreach (var slip in payslips)
            {
                var employeeId = GlLinkCommon.RequireText(
                    slip.EmployeeId, "معرف الموظف في القسيمة");
                if (!string.Equals(
                        slip.PeriodLabel?.Trim(), period,
                        StringComparison.Ordinal))
                    throw new ArgumentException(
                        $"قسيمة الموظف {employeeId} فترتها "
                        + $"«{slip.PeriodLabel}» لا فترة المسيّر «{period}».");

                GlLinkCommon.RequireNonNegativePenny(
                    slip.BaseSalary, $"الأساسي ({employeeId})");
                GlLinkCommon.RequireNonNegativePenny(
                    slip.TotalEarnings, $"الاستحقاقات ({employeeId})");
                GlLinkCommon.RequireNonNegativePenny(
                    slip.GrossPay, $"الإجمالي ({employeeId})");
                GlLinkCommon.RequireNonNegativePenny(
                    slip.TotalDeductions, $"الاستقطاعات ({employeeId})");
                GlLinkCommon.RequireNonNegativePenny(
                    slip.TotalEmployerCosts, $"تكاليف التوظيف ({employeeId})");
                GlLinkCommon.RequirePenny(slip.NetPay, $"الصافي ({employeeId})");
                GlLinkCommon.RequirePenny(
                    slip.TotalEmploymentCost, $"تكلفة التوظيف الكلية ({employeeId})");

                if (slip.GrossPay != slip.BaseSalary + slip.TotalEarnings)
                    throw new ArgumentException(
                        $"إجمالي قسيمة {employeeId} لا يساوي الأساسي زائد "
                        + "الاستحقاقات؛ القيد الظلي لا يصلح قسيمة مختلة.");
                if (slip.NetPay != slip.GrossPay - slip.TotalDeductions)
                    throw new ArgumentException(
                        $"صافي قسيمة {employeeId} لا يساوي الإجمالي ناقص "
                        + "الاستقطاعات؛ القيد الظلي لا يصلح قسيمة مختلة.");
                if (slip.TotalEmploymentCost
                    != slip.GrossPay + slip.TotalEmployerCosts)
                    throw new ArgumentException(
                        $"تكلفة توظيف قسيمة {employeeId} لا تساوي الإجمالي "
                        + "زائد تكاليف المكتب؛ القيد الظلي لا يصلح قسيمة مختلة.");
                if (slip.NetPay < 0m || slip.HasNegativeNet)
                    throw new ArgumentException(
                        $"صافي قسيمة {employeeId} سالب؛ الاستقطاعات المدخلة "
                        + "تتجاوز الإجمالي ويراجعها المكتب قبل أي استحقاق.");

                var expenseDims = new GlDimensions(
                    EmployeeRef: employeeId, CostCenterRef: costCenter);
                var payableDims = new GlDimensions(EmployeeRef: employeeId);

                if (slip.GrossPay > 0m)
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.SalariesExpense, slip.GrossPay,
                        expenseDims, $"رواتب {period} — {employeeId}"));
                if (slip.TotalEmployerCosts > 0m)
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.SalariesExpense,
                        slip.TotalEmployerCosts, expenseDims,
                        $"تكاليف توظيف {period} — {employeeId}"));
                if (slip.NetPay > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.NetSalaryPayable, slip.NetPay,
                        payableDims, $"صافي مستحق {period} — {employeeId}"));
                if (slip.TotalDeductions > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.DeductionsPayable,
                        slip.TotalDeductions, payableDims,
                        $"استقطاعات مستحقة {period} — {employeeId}"));
                if (slip.TotalEmployerCosts > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.EmployerCostPayable,
                        slip.TotalEmployerCosts, payableDims,
                        $"تكاليف توظيف مستحقة {period} — {employeeId}"));
            }

            if (lines.Count < 2)
                throw new ArgumentException(
                    $"مسيّر {period} كله أصفار؛ لا قيد استحقاق صفري.");

            return GlLinkCommon.FinishSubledger(
                chart, entryId, date,
                $"ظلي: استحقاق رواتب {period}",
                GlSubledgerModule.Payroll,
                $"PAYROLL:{period}", lines);
        }

        /// <summary>
        /// سداد مستحق رواتب واحد (صافي للموظف أو استقطاعات
        /// أو تكاليف توظيف لجهتها) من قناة نقد مصرّحة:
        /// مدين الرقابي بموظفه ودائن الخزينة/البنك/المحفظة.
        /// تجاوز السداد للرصيد المستحق لا يمنعه البناء (قد
        /// يكون استحقاقه خارج القيود الممررة) ويظهر سالبًا
        /// في <see cref="EmployeeBalances"/>.
        /// </summary>
        public static GlJournalEntry PayablePaymentEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef, HrPayableKind kind,
            string employeeId, decimal amount,
            ShadowCashChannel channel)
        {
            var employee = GlLinkCommon.RequireText(employeeId, "معرف الموظف");
            GlLinkCommon.RequirePositivePenny(amount, "مبلغ سداد المستحق");
            var payableCode = kind switch
            {
                HrPayableKind.Deductions => GlLinkAccounts.DeductionsPayable,
                HrPayableKind.EmployerCosts => GlLinkAccounts.EmployerCostPayable,
                _ => GlLinkAccounts.NetSalaryPayable
            };
            GlLinkCommon.RequireAccount(
                chart, payableCode, GlSubledgerModule.Payroll);
            var cash = GlLinkCommon.CashAccount(channel);
            GlLinkCommon.RequireAccount(chart, cash, null);

            var label = kind switch
            {
                HrPayableKind.Deductions => "سداد استقطاعات رواتب",
                HrPayableKind.EmployerCosts => "سداد تكاليف توظيف",
                _ => "صرف صافي راتب"
            };
            var dims = new GlDimensions(EmployeeRef: employee);
            return GlLinkCommon.FinishSubledger(
                chart, entryId, date, $"ظلي: {label} — {employee}",
                GlSubledgerModule.Payroll, sourceDocumentRef,
                new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(payableCode, amount, dims, label),
                    GlJournalLine.CreditLine(cash, amount, dims, label)
                });
        }

        /// <summary>
        /// صرف عهدة لموظف: مدين عهد الموظفين الرقابي (1104)
        /// بموظفه ودائن قناة النقد. العهدة أصل على الموظف
        /// لا مصروف، ولا تمس مستحقات الرواتب.
        /// </summary>
        public static GlJournalEntry CustodyAdvanceEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef, string employeeId,
            decimal amount, ShadowCashChannel channel)
        {
            var employee = GlLinkCommon.RequireText(employeeId, "معرف الموظف");
            GlLinkCommon.RequirePositivePenny(amount, "مبلغ العهدة");
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.EmployeeCustody,
                GlSubledgerModule.EmployeeCustody);
            var cash = GlLinkCommon.CashAccount(channel);
            GlLinkCommon.RequireAccount(chart, cash, null);
            var dims = new GlDimensions(EmployeeRef: employee);
            return GlLinkCommon.FinishSubledger(
                chart, entryId, date, $"ظلي: صرف عهدة — {employee}",
                GlSubledgerModule.EmployeeCustody, sourceDocumentRef,
                new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(
                        GlLinkAccounts.EmployeeCustody, amount, dims,
                        "عهدة مصروفة"),
                    GlJournalLine.CreditLine(cash, amount, dims, "عهدة مصروفة")
                });
        }

        /// <summary>
        /// رد عهدة نقدًا (كليًا أو جزئيًا): مدين قناة النقد
        /// ودائن رقابي العهد بموظفه.
        /// </summary>
        public static GlJournalEntry CustodyReturnEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef, string employeeId,
            decimal amount, ShadowCashChannel channel)
        {
            var employee = GlLinkCommon.RequireText(employeeId, "معرف الموظف");
            GlLinkCommon.RequirePositivePenny(amount, "مبلغ رد العهدة");
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.EmployeeCustody,
                GlSubledgerModule.EmployeeCustody);
            var cash = GlLinkCommon.CashAccount(channel);
            GlLinkCommon.RequireAccount(chart, cash, null);
            var dims = new GlDimensions(EmployeeRef: employee);
            return GlLinkCommon.FinishSubledger(
                chart, entryId, date, $"ظلي: رد عهدة — {employee}",
                GlSubledgerModule.EmployeeCustody, sourceDocumentRef,
                new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(cash, amount, dims, "رد عهدة"),
                    GlJournalLine.CreditLine(
                        GlLinkAccounts.EmployeeCustody, amount, dims,
                        "رد عهدة")
                });
        }

        /// <summary>
        /// تسوية عهدة بمصروف/تكلفة صُرفت منها: مدين حساب
        /// مقابل مصرّح صراحة (غير رقابي؛ رقابي آخر يحتاج
        /// قيد دفتره) بأبعاده الممررة زائد بُعد الموظف،
        /// ودائن رقابي العهد. لا حساب مقابل افتراضي.
        /// </summary>
        public static GlJournalEntry CustodySettlementEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef, string employeeId,
            decimal amount, string counterAccountCode,
            GlDimensions? counterDimensions = null)
        {
            var employee = GlLinkCommon.RequireText(employeeId, "معرف الموظف");
            GlLinkCommon.RequirePositivePenny(amount, "مبلغ تسوية العهدة");
            var counter = GlLinkCommon.RequireText(
                counterAccountCode, "الحساب المقابل لتسوية العهدة");
            GlLinkCommon.RequireAccount(chart, counter, null);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.EmployeeCustody,
                GlSubledgerModule.EmployeeCustody);

            var source = counterDimensions ?? GlDimensions.Empty;
            var counterDims = new GlDimensions(
                ProjectRef: source.ProjectRef,
                ClientRef: source.ClientRef,
                SupplierRef: source.SupplierRef,
                EmployeeRef: employee,
                CostCenterRef: source.CostCenterRef,
                ContractRef: source.ContractRef,
                PartnerRef: source.PartnerRef);
            return GlLinkCommon.FinishSubledger(
                chart, entryId, date, $"ظلي: تسوية عهدة — {employee}",
                GlSubledgerModule.EmployeeCustody, sourceDocumentRef,
                new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(
                        counter, amount, counterDims, "مصروف من عهدة"),
                    GlJournalLine.CreditLine(
                        GlLinkAccounts.EmployeeCustody, amount,
                        new GlDimensions(EmployeeRef: employee),
                        "تسوية عهدة")
                });
        }

        /// <summary>
        /// أرصدة كل موظف ظهر في قيود GL المرحّلة على حسابات
        /// HR الرقابية الأربعة، مرتبة بمعرف الموظف. سطر
        /// رقابي بلا بُعد موظف (لا يبنيه هذا الربط) يُجمع
        /// تحت «(بلا موظف)» معلنًا لا يُسند تخمينًا.
        /// </summary>
        public static IReadOnlyList<HrGlEmployeeBalances> EmployeeBalances(
            IEnumerable<GlJournalEntry>? entries)
        {
            var byEmployee = new Dictionary<string, decimal[]>(
                StringComparer.Ordinal);
            foreach (var entry in GlLinkCommon.Counted(entries))
            foreach (var line in entry.Lines)
            {
                var index = line.AccountCode switch
                {
                    GlLinkAccounts.NetSalaryPayable => 0,
                    GlLinkAccounts.DeductionsPayable => 1,
                    GlLinkAccounts.EmployerCostPayable => 2,
                    GlLinkAccounts.EmployeeCustody => 3,
                    _ => -1
                };
                if (index < 0) continue;
                var employee =
                    string.IsNullOrWhiteSpace(
                        line.EffectiveDimensions.EmployeeRef)
                        ? "(بلا موظف)"
                        : line.EffectiveDimensions.EmployeeRef!.Trim();
                if (!byEmployee.TryGetValue(employee, out var sums))
                    byEmployee[employee] = sums = new decimal[4];
                // المستحقات دائنة الطبيعة والعهدة مدينة.
                sums[index] += index == 3
                    ? line.Debit - line.Credit
                    : line.Credit - line.Debit;
            }
            return byEmployee
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new HrGlEmployeeBalances(
                    kv.Key, kv.Value[0], kv.Value[1],
                    kv.Value[2], kv.Value[3]))
                .ToList();
        }
    }
}
