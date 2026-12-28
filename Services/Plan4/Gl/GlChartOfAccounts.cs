
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مسار 9/20: أساس دفتر الأستاذ العام (GL).
    /// وحدة نقية معزولة: لا قاعدة بيانات، لا ترحيلات، لا واجهة، لا ربط
    /// بأي رقم قائم أو بيانات حية، ولا تفعيل رسمي. التفعيل والربط
    /// الإنتاجي قراران لاحقان منفصلان.
    /// كل المبالغ <see cref="decimal"/> (BCL فقط) بلا أي مكتبة خارجية.
    /// </summary>

    /// <summary>التصنيفات الخمسة الرئيسية في شجرة الحسابات.</summary>
    public enum GlAccountType
    {
        Asset,      // أصول — طبيعتها مدين
        Liability,  // التزامات — طبيعتها دائن
        Equity,     // حقوق ملكية — طبيعتها دائن
        Revenue,    // إيرادات — طبيعتها دائن
        Expense     // مصروفات — طبيعتها مدين
    }

    /// <summary>جانب الرصيد الطبيعي للحساب.</summary>
    public enum GlBalanceSide
    {
        Debit,   // مدين
        Credit   // دائن
    }

    /// <summary>
    /// الدفتر المساعد المالك لحساب رقابي (Control Account).
    /// الحساب الرقابي لا يقبل أي قيد يدوي؛ حركته تأتي حصرًا من
    /// دفتره المساعد حتى يطابق رصيده دائمًا تفاصيل ذلك الدفتر.
    /// </summary>
    public enum GlSubledgerModule
    {
        None = 0,
        Customers,        // دفتر العملاء
        Suppliers,        // دفتر الموردين والمقاولين
        EmployeeCustody,  // عهد الموظفين
        Inventory,        // المخزون
        FixedAssets,      // الأصول الثابتة ومجمع الإهلاك
        Payroll,          // الرواتب والأجور المستحقة
        Partners,         // رأس مال الشركاء وحساباتهم الجارية
        OwnersUnion       // صناديق اتحاد الملاك (مهمة 60)
    }

    /// <summary>
    /// الأبعاد التحليلية التي يمكن إلزام سطر القيد بها بحسب الحساب.
    /// البُعد الإلزامي الناقص يرفض القيد كله؛ لا قيمة افتراضية صامتة.
    /// </summary>
    [Flags]
    public enum GlDimensionRequirement
    {
        None = 0,
        Project = 1,     // مشروع / قطعة
        Client = 2,      // عميل
        Supplier = 4,    // مورد / مقاول
        Employee = 8,    // موظف
        CostCenter = 16, // مركز تكلفة
        Contract = 32,   // عقد
        Partner = 64,    // شريك
        Association = 128, // اتحاد ملاك (مهمة 60)
        Fund = 256       // صندوق اتحاد: تشغيل/احتياطي/وديعة
    }

    /// <summary>
    /// حساب واحد في الشجرة. الأب صريح في <see cref="ParentCode"/>
    /// لا مشتق من قصّ الكود. الحساب التجميعي
    /// (<see cref="IsPostable"/> = false) للتجميع في التقارير فقط
    /// ولا يقبل أي سطر قيد. الحساب الرقابي
    /// (<see cref="IsControl"/>) ورقة قابلة للترحيل لكن من دفتره
    /// المساعد وحده، ويجب أن يصرّح بذلك الدفتر في
    /// <see cref="ControlModule"/>.
    /// </summary>
    public sealed record GlAccount(
        string Code,
        string NameAr,
        GlAccountType Type,
        string? ParentCode = null,
        bool IsPostable = true,
        bool IsContra = false,
        bool IsActive = true,
        bool IsControl = false,
        GlSubledgerModule ControlModule = GlSubledgerModule.None,
        GlDimensionRequirement RequiredDimensions = GlDimensionRequirement.None)
    {
        /// <summary>
        /// الرصيد الطبيعي: الأصول والمصروفات مدين والباقي دائن،
        /// والحساب المقابل (مجمع إهلاك، مسحوبات) يعكس طبيعة نوعه.
        /// </summary>
        public GlBalanceSide NormalSide
        {
            get
            {
                var natural = Type is GlAccountType.Asset or GlAccountType.Expense
                    ? GlBalanceSide.Debit
                    : GlBalanceSide.Credit;
                if (!IsContra) return natural;
                return natural == GlBalanceSide.Debit
                    ? GlBalanceSide.Credit
                    : GlBalanceSide.Debit;
            }
        }
    }

    /// <summary>
    /// شجرة حسابات غير قابلة للتعديل بعد الإنشاء؛ أي تعديل ينتج
    /// شجرة جديدة عبر <see cref="TryCreate"/>. التحقق عند الإنشاء:
    /// أكواد فريدة غير فارغة، أسماء غير فارغة، أب موجود من نفس
    /// النوع، لا دورات، القابل للترحيل ورقة بلا أبناء، الرقابي
    /// ورقة قابلة للترحيل بدفتر مساعد مصرّح، وغير الرقابي بلا دفتر،
    /// والأبعاد الإلزامية على الأوراق فقط (التجميعي لا يُرحَّل عليه
    /// فلا معنى لإلزامه ببُعد).
    /// </summary>
    public sealed class GlChartOfAccounts
    {
        private readonly Dictionary<string, GlAccount> _byCode;
        private readonly Dictionary<string, List<GlAccount>> _children;

        public IReadOnlyList<GlAccount> Accounts { get; }

        private GlChartOfAccounts(List<GlAccount> accounts)
        {
            Accounts = accounts;
            _byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
            _children = new Dictionary<string, List<GlAccount>>(StringComparer.Ordinal);
            foreach (var account in accounts)
            {
                if (account.ParentCode is null) continue;
                if (!_children.TryGetValue(account.ParentCode, out var list))
                    _children[account.ParentCode] = list = new List<GlAccount>();
                list.Add(account);
            }
        }

        public static bool TryCreate(
            IEnumerable<GlAccount> accounts,
            out GlChartOfAccounts? chart,
            out IReadOnlyList<string> errors)
        {
            chart = null;
            var list = (accounts ?? Enumerable.Empty<GlAccount>()).ToList();
            var problems = new List<string>();

            if (list.Count == 0)
                problems.Add("شجرة الحسابات فارغة.");

            foreach (var account in list)
            {
                if (string.IsNullOrWhiteSpace(account.Code))
                    problems.Add("يوجد حساب بلا كود.");
                if (string.IsNullOrWhiteSpace(account.NameAr))
                    problems.Add($"الحساب {account.Code} بلا اسم.");
                if (account.Code is not null && account.Code != account.Code.Trim())
                    problems.Add($"كود الحساب «{account.Code}» يحمل مسافات طرفية.");
            }

            foreach (var duplicate in list
                         .Where(a => !string.IsNullOrWhiteSpace(a.Code))
                         .GroupBy(a => a.Code, StringComparer.Ordinal)
                         .Where(g => g.Count() > 1))
                problems.Add($"كود الحساب {duplicate.Key} مكرر في الشجرة.");

            var byCode = new Dictionary<string, GlAccount>(StringComparer.Ordinal);
            foreach (var account in list)
                if (!string.IsNullOrWhiteSpace(account.Code) &&
                    !byCode.ContainsKey(account.Code))
                    byCode[account.Code] = account;

            var parentsWithChildren = new HashSet<string>(
                list.Where(a => a.ParentCode is not null)
                    .Select(a => a.ParentCode!), StringComparer.Ordinal);

            foreach (var account in list)
            {
                if (account.ParentCode is not null)
                {
                    if (!byCode.TryGetValue(account.ParentCode, out var parent))
                        problems.Add(
                            $"الحساب {account.Code} أبوه {account.ParentCode} غير موجود في الشجرة.");
                    else if (parent.Type != account.Type)
                        problems.Add(
                            $"الحساب {account.Code} نوعه مختلف عن نوع أبيه {account.ParentCode}.");
                }

                if (account.IsPostable && parentsWithChildren.Contains(account.Code))
                    problems.Add(
                        $"الحساب {account.Code} قابل للترحيل وله أبناء؛ الترحيل على الورقة فقط.");

                if (account.IsControl)
                {
                    if (!account.IsPostable)
                        problems.Add(
                            $"الحساب الرقابي {account.Code} يجب أن يكون ورقة قابلة للترحيل من دفتره المساعد.");
                    if (account.ControlModule == GlSubledgerModule.None)
                        problems.Add(
                            $"الحساب الرقابي {account.Code} بلا دفتر مساعد مصرّح.");
                }
                else if (account.ControlModule != GlSubledgerModule.None)
                {
                    problems.Add(
                        $"الحساب {account.Code} مصرّح بدفتر مساعد وهو غير رقابي.");
                }

                if (!account.IsPostable &&
                    account.RequiredDimensions != GlDimensionRequirement.None)
                    problems.Add(
                        $"الحساب التجميعي {account.Code} لا تُفرض عليه أبعاد إلزامية؛ الأبعاد على الأوراق.");
            }

            // كشف الدورات بتتبع سلسلة الآباء لكل حساب.
            foreach (var account in list)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var current = account;
                while (current.ParentCode is not null &&
                       byCode.TryGetValue(current.ParentCode, out var parent))
                {
                    if (!seen.Add(parent.Code))
                    {
                        problems.Add($"دورة في شجرة الحسابات عند الحساب {account.Code}.");
                        break;
                    }
                    current = parent;
                }
            }

            errors = problems;
            if (problems.Count > 0) return false;
            chart = new GlChartOfAccounts(list);
            return true;
        }

        public GlAccount? Find(string? code) =>
            code is not null && _byCode.TryGetValue(code, out var account)
                ? account
                : null;

        public IReadOnlyList<GlAccount> ChildrenOf(string code) =>
            _children.TryGetValue(code, out var list)
                ? list
                : Array.Empty<GlAccount>();

        /// <summary>كل الأحفاد (الأبناء وأبناؤهم) بترتيب الشجرة.</summary>
        public IReadOnlyList<GlAccount> DescendantsOf(string code)
        {
            var result = new List<GlAccount>();
            var stack = new Stack<GlAccount>(ChildrenOf(code).Reverse());
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                result.Add(current);
                foreach (var child in ChildrenOf(current.Code).Reverse())
                    stack.Push(child);
            }
            return result;
        }

        /// <summary>
        /// دليل مقترح لمكتب هندسي مصري — مقترح فقط، غير مفعّل،
        /// واعتماده قرار منفصل. الحسابات الرقابية: العملاء، عهد
        /// الموظفين، مخزون المواد، الموردون، مجمع الإهلاك، الأجور
        /// واستقطاعاتها وتكاليف توظيفها المستحقة، ورأس مال
        /// الشركاء وحساباتهم الجارية؛ ولكل منها أبعادها الإلزامية.
        /// </summary>
        public static GlChartOfAccounts DefaultProposedChart()
        {
            GlAccount Group(string code, string name, GlAccountType type,
                string? parent = null) =>
                new(code, name, type, parent, IsPostable: false);

            GlAccount Leaf(string code, string name, GlAccountType type,
                string parent,
                GlDimensionRequirement dims = GlDimensionRequirement.None,
                bool contra = false) =>
                new(code, name, type, parent, IsContra: contra,
                    RequiredDimensions: dims);

            GlAccount Control(string code, string name, GlAccountType type,
                string parent, GlSubledgerModule module,
                GlDimensionRequirement dims, bool contra = false) =>
                new(code, name, type, parent, IsContra: contra,
                    IsControl: true, ControlModule: module,
                    RequiredDimensions: dims);

            var accounts = new List<GlAccount>
            {
                Group("1", "الأصول", GlAccountType.Asset),
                Group("11", "أصول متداولة", GlAccountType.Asset, "1"),
                Leaf("1101", "الخزينة", GlAccountType.Asset, "11"),
                Leaf("1102", "البنك", GlAccountType.Asset, "11"),
                Control("1103", "العملاء (رقابي)", GlAccountType.Asset, "11",
                    GlSubledgerModule.Customers,
                    GlDimensionRequirement.Client | GlDimensionRequirement.Project),
                Control("1104", "عهد الموظفين (رقابي)", GlAccountType.Asset, "11",
                    GlSubledgerModule.EmployeeCustody,
                    GlDimensionRequirement.Employee),
                Leaf("1105", "مصروفات مدفوعة مقدمًا", GlAccountType.Asset, "11",
                    GlDimensionRequirement.CostCenter),
                Control("1106", "مخزون مواد المواقع (رقابي)", GlAccountType.Asset, "11",
                    GlSubledgerModule.Inventory,
                    GlDimensionRequirement.Project),
                Leaf("1107", "دفعات مقدمة لموردين ومقاولين", GlAccountType.Asset, "11",
                    GlDimensionRequirement.Supplier | GlDimensionRequirement.Project),
                Leaf("1108", "محفظة إلكترونية", GlAccountType.Asset, "11"),
                // مهمة 53: قيمة مضافة مدخلات قابلة للخصم أصل
                // ضريبي مستقل عن المصروف، يقابله مخرجات 2109
                // وخصم منبع 2110؛ الربط الفعلي بأكواد مؤرخة
                // في ForeignCurrencyTaxPosting لا افتراض هنا.
                Leaf("1112", "قيمة مضافة مدخلات قابلة للخصم",
                    GlAccountType.Asset, "11"),
                // مهمة 60: أموال صناديق الاتحاد أمانة عند المكتب
                // لا مال مكتب؛ رقابية بدفتر الاتحاد وحده وبُعدا
                // اتحاد×صندوق إلزاميان على كل سطر يمسها.
                Control("1110", "مطالبات وحدات اتحاد ملاك (رقابي)",
                    GlAccountType.Asset, "11",
                    GlSubledgerModule.OwnersUnion,
                    GlDimensionRequirement.Association |
                    GlDimensionRequirement.Fund),
                Control("1111", "نقدية صناديق اتحاد ملاك محتفظ بها (رقابي)",
                    GlAccountType.Asset, "11",
                    GlSubledgerModule.OwnersUnion,
                    GlDimensionRequirement.Association |
                    GlDimensionRequirement.Fund),
                Group("12", "أصول ثابتة", GlAccountType.Asset, "1"),
                Leaf("1201", "أثاث ومعدات", GlAccountType.Asset, "12"),
                Control("1202", "مجمع الإهلاك (رقابي)", GlAccountType.Asset, "12",
                    GlSubledgerModule.FixedAssets,
                    GlDimensionRequirement.CostCenter, contra: true),

                Group("2", "الالتزامات", GlAccountType.Liability),
                Group("21", "التزامات متداولة", GlAccountType.Liability, "2"),
                Control("2101", "الموردون والمقاولون (رقابي)", GlAccountType.Liability, "21",
                    GlSubledgerModule.Suppliers,
                    GlDimensionRequirement.Supplier | GlDimensionRequirement.Project),
                Leaf("2102", "دفعات مقدمة من العملاء", GlAccountType.Liability, "21",
                    GlDimensionRequirement.Client | GlDimensionRequirement.Project),
                Control("2103", "أجور مستحقة (رقابي)", GlAccountType.Liability, "21",
                    GlSubledgerModule.Payroll,
                    GlDimensionRequirement.Employee),
                Leaf("2104", "ضرائب ودمغات مستحقة", GlAccountType.Liability, "21"),
                // مهمة 47: المبلغ التمريري أمانة للغير لا إيراد
                // مكتب؛ التزام ببُعدي عميل ومشروع حتى يطابق كل
                // تمريري صاحبه وقطعته، وصرفه لا يمس إيرادًا.
                Leaf("2106", "أمانات ومبالغ تمريرية مستحقة",
                    GlAccountType.Liability, "21",
                    GlDimensionRequirement.Client |
                    GlDimensionRequirement.Project),
                Leaf("2109", "قيمة مضافة مخرجات مستحقة",
                    GlAccountType.Liability, "21"),
                Leaf("2110", "خصم منبع مستحق التوريد",
                    GlAccountType.Liability, "21"),
                Control("2105", "التزام صناديق اتحاد ملاك تجاه الملاك (رقابي)",
                    GlAccountType.Liability, "21",
                    GlSubledgerModule.OwnersUnion,
                    GlDimensionRequirement.Association |
                    GlDimensionRequirement.Fund),
                // مهام 73-75: مستحقات الرواتب بموظفها حتى يطابق
                // الرقابي قسائم كل موظف (صافي/استقطاعات/تكاليف
                // توظيف)، وحقوق الشركاء برقابيَّين منفصلين
                // (رأس مال وجارٍ) ببُعد شريك إلزامي فلا تختلط
                // أرصدة الشركاء ولا تُخلط المسحوبات برأس المال.
                Control("2107", "استقطاعات رواتب مستحقة (رقابي)", GlAccountType.Liability, "21",
                    GlSubledgerModule.Payroll,
                    GlDimensionRequirement.Employee),
                Control("2108", "مستحقات تكاليف توظيف (رقابي)", GlAccountType.Liability, "21",
                    GlSubledgerModule.Payroll,
                    GlDimensionRequirement.Employee),

                Group("3", "حقوق الملكية", GlAccountType.Equity),
                Leaf("3101", "رأس المال", GlAccountType.Equity, "3"),
                Leaf("3102", "أرباح مرحّلة", GlAccountType.Equity, "3"),
                Leaf("3103", "مسحوبات الشركاء", GlAccountType.Equity, "3",
                    contra: true),
                Control("3104", "رأس مال الشركاء (رقابي)", GlAccountType.Equity, "3",
                    GlSubledgerModule.Partners,
                    GlDimensionRequirement.Partner),
                Control("3105", "الحسابات الجارية للشركاء (رقابي)", GlAccountType.Equity, "3",
                    GlSubledgerModule.Partners,
                    GlDimensionRequirement.Partner),
                Leaf("3106", "توزيعات واعتمادات الشركاء", GlAccountType.Equity, "3",
                    GlDimensionRequirement.Partner, contra: true),
                // مهمة 51: حساب وسيط القطع الافتتاحي وحده؛
                // رصيده بعد قيد الافتتاح يجب أن يكون صفرًا
                // تمامًا وإلا القطع غير مكتمل (OpeningCutover).
                Leaf("3107", "حساب القطع الافتتاحي (وسيط)",
                    GlAccountType.Equity, "3"),

                Group("4", "الإيرادات", GlAccountType.Revenue),
                Leaf("4101", "أتعاب تراخيص", GlAccountType.Revenue, "4",
                    GlDimensionRequirement.Client | GlDimensionRequirement.Project),
                Leaf("4102", "أتعاب إشراف", GlAccountType.Revenue, "4",
                    GlDimensionRequirement.Client | GlDimensionRequirement.Project),
                Leaf("4103", "أتعاب تصميمات", GlAccountType.Revenue, "4",
                    GlDimensionRequirement.Client | GlDimensionRequirement.Project),
                Leaf("4104", "إيرادات أخرى", GlAccountType.Revenue, "4"),
                // العبور الوحيد من صندوق الاتحاد إلى إيراد
                // المكتب: أتعاب إدارة الاتحاد (جسر مهمة 60).
                Leaf("4105", "أتعاب إدارة اتحاد ملاك",
                    GlAccountType.Revenue, "4",
                    GlDimensionRequirement.Association |
                    GlDimensionRequirement.Fund),
                // مهمة 53: فرق عملة محقق/إعادة تقييم ربحًا
                // وخسارة في حسابين منفصلين لا تصفية صامتة.
                Leaf("4106", "أرباح فروق عملة",
                    GlAccountType.Revenue, "4"),

                Group("5", "المصروفات", GlAccountType.Expense),
                Leaf("5101", "رواتب وأجور", GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
                Leaf("5102", "إيجار المكتب", GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
                Leaf("5103", "مرافق وخدمات", GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
                Leaf("5104", "مواد وخدمات مواقع", GlAccountType.Expense, "5",
                    GlDimensionRequirement.Project),
                Leaf("5105", "رسوم حكومية ودمغات", GlAccountType.Expense, "5",
                    GlDimensionRequirement.Project),
                Leaf("5106", "إهلاك", GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
                Leaf("5107", "مصروفات أخرى", GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
                // مهمة 75: إعادة تصنيف تكلفة عمالة المشروع من
                // 5101 بساعات Timesheet، لا مصروف جديد؛ وبُعدا
                // مشروع وموظف إلزاميان لتتبع التكلفة لصاحبها.
                Leaf("5108", "تكلفة عمالة مشروعات", GlAccountType.Expense, "5",
                    GlDimensionRequirement.Project |
                    GlDimensionRequirement.Employee),
                // مهمة 74: مقابل عمل الشريك وعائد رأس ماله إن
                // اختار المكتب صراحة معالجتهما مصروفًا تشغيليًا
                // لا اعتمادًا من الربح (3106)؛ الاختيار للمستدعي
                // ولا افتراض صامت في أي قيد.
                Leaf("5109", "مقابل عمل الشركاء", GlAccountType.Expense, "5",
                    GlDimensionRequirement.Partner),
                Leaf("5110", "عائد رأس مال الشركاء", GlAccountType.Expense, "5",
                    GlDimensionRequirement.Partner),
                Leaf("5111", "خسائر فروق عملة",
                    GlAccountType.Expense, "5",
                    GlDimensionRequirement.CostCenter),
            };

            if (!TryCreate(accounts, out var chart, out var errors))
                throw new InvalidOperationException(
                    "الدليل المقترح غير صالح: " + string.Join("؛ ", errors));
            return chart!;
        }
    }
}
