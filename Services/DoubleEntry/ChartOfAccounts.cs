
namespace SimpleAccountingAppNew.Services.DoubleEntry
{
    /// <summary>
    /// أساس القيد المزدوج — وحدة نقية معزولة.
    /// لا قاعدة بيانات، لا ترحيلات، لا ربط بواجهة أو بأرقام قائمة.
    /// الربط الإنتاجي متوقف على قرارات موثقة في DOUBLE-ENTRY-FOUNDATION.md.
    /// </summary>

    /// <summary>التصنيفات الخمسة الرئيسية في دليل الحسابات.</summary>
    public enum AccountType
    {
        Asset,      // أصول — طبيعتها مدين
        Liability,  // التزامات — طبيعتها دائن
        Equity,     // حقوق ملكية — طبيعتها دائن
        Revenue,    // إيرادات — طبيعتها دائن
        Expense     // مصروفات — طبيعتها مدين
    }

    /// <summary>جانب القيد / الرصيد الطبيعي.</summary>
    public enum BalanceSide
    {
        Debit,   // مدين
        Credit   // دائن
    }

    /// <summary>
    /// حساب واحد في الشجرة. الكود هرمي رقمي (مثال: 1 ثم 11 ثم 1101)،
    /// والأب يُشتق من <see cref="ParentCode"/> صراحة لا من قصّ الكود،
    /// حتى لا ينكسر التسلسل لو تغيّرت أطوال الأكواد لاحقًا.
    /// الحساب التجميعي (غير قابل للترحيل) يجمع أبناءه في التقارير فقط.
    /// </summary>
    public sealed record Account(
        string Code,
        string NameAr,
        AccountType Type,
        string? ParentCode = null,
        bool IsPostable = true,
        bool IsContra = false,
        bool IsActive = true)
    {
        /// <summary>
        /// الرصيد الطبيعي: الأصول والمصروفات مدين، والباقي دائن.
        /// الحساب المقابل (مجمع إهلاك، مسحوبات شركاء) يعكس طبيعة نوعه.
        /// </summary>
        public BalanceSide NormalSide
        {
            get
            {
                var natural = Type is AccountType.Asset or AccountType.Expense
                    ? BalanceSide.Debit
                    : BalanceSide.Credit;
                if (!IsContra) return natural;
                return natural == BalanceSide.Debit
                    ? BalanceSide.Credit
                    : BalanceSide.Debit;
            }
        }
    }

    /// <summary>
    /// شجرة حسابات غير قابلة للتعديل بعد الإنشاء؛ أي تعديل ينتج شجرة جديدة.
    /// الإنشاء يتحقق من: أكواد فريدة، أب موجود، نوع الابن = نوع الأب،
    /// لا دورات، وحساب قابل للترحيل بلا أبناء (الترحيل على ورقة فقط).
    /// </summary>
    public sealed class ChartOfAccounts
    {
        private readonly Dictionary<string, Account> _byCode;

        public IReadOnlyList<Account> Accounts { get; }

        private ChartOfAccounts(List<Account> accounts)
        {
            Accounts = accounts;
            _byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
        }

        public Account? Find(string code) =>
            code is not null && _byCode.TryGetValue(code, out var a) ? a : null;

        public bool Contains(string code) => Find(code) is not null;

        /// <summary>الأبناء المباشرون مرتبين بالكود.</summary>
        public IReadOnlyList<Account> ChildrenOf(string code) => Accounts
            .Where(a => a.ParentCode == code)
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .ToList();

        /// <summary>الحساب نفسه وكل أحفاده (لتجميع دفتر/ميزان حساب تجميعي).</summary>
        public IReadOnlyList<Account> SelfAndDescendants(string code)
        {
            var result = new List<Account>();
            var stack = new Stack<string>();
            if (Contains(code)) stack.Push(code);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                result.Add(_byCode[current]);
                foreach (var child in ChildrenOf(current))
                    stack.Push(child.Code);
            }
            return result.OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
        }

        /// <summary>عمق الحساب في الشجرة (الجذر = 1).</summary>
        public int LevelOf(string code)
        {
            var level = 0;
            var current = Find(code);
            while (current is not null)
            {
                level++;
                current = current.ParentCode is null ? null : Find(current.ParentCode);
            }
            return level;
        }

        /// <summary>
        /// إنشاء شجرة مع التحقق الكامل. عند أي خطأ تُرجع كل الأخطاء
        /// بالعربية ولا تُنشأ شجرة ناقصة بصمت.
        /// </summary>
        public static bool TryCreate(
            IEnumerable<Account> accounts,
            out ChartOfAccounts? chart,
            out IReadOnlyList<string> errors)
        {
            var list = (accounts ?? Enumerable.Empty<Account>()).ToList();
            var errs = new List<string>();

            if (list.Count == 0)
                errs.Add("شجرة الحسابات فارغة.");

            foreach (var a in list)
            {
                if (string.IsNullOrWhiteSpace(a.Code))
                    errs.Add("يوجد حساب بلا كود.");
                if (string.IsNullOrWhiteSpace(a.NameAr))
                    errs.Add($"الحساب {a.Code} بلا اسم.");
            }

            foreach (var dup in list
                         .Where(a => !string.IsNullOrWhiteSpace(a.Code))
                         .GroupBy(a => a.Code, StringComparer.Ordinal)
                         .Where(g => g.Count() > 1))
                errs.Add($"كود الحساب مكرر: {dup.Key}.");

            var byCode = new Dictionary<string, Account>(StringComparer.Ordinal);
            foreach (var a in list)
                if (!string.IsNullOrWhiteSpace(a.Code) && !byCode.ContainsKey(a.Code))
                    byCode[a.Code] = a;

            foreach (var a in list)
            {
                if (a.ParentCode is null) continue;
                if (a.ParentCode == a.Code)
                {
                    errs.Add($"الحساب {a.Code} أبٌ لنفسه.");
                    continue;
                }
                if (!byCode.TryGetValue(a.ParentCode, out var parent))
                {
                    errs.Add($"الحساب {a.Code}: الحساب الأب {a.ParentCode} غير موجود.");
                    continue;
                }
                if (parent.Type != a.Type)
                    errs.Add($"الحساب {a.Code} ({a.Type}) تحت أب من نوع مختلف {parent.Code} ({parent.Type}).");
                if (parent.IsPostable)
                    errs.Add($"الحساب الأب {parent.Code} قابل للترحيل وله أبناء؛ الأب يجب أن يكون تجميعيًا.");
            }

            // كشف الدورات: الصعود من كل حساب يجب أن ينتهي عند جذر.
            foreach (var a in list)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var current = a;
                while (current.ParentCode is not null &&
                       byCode.TryGetValue(current.ParentCode, out var parent))
                {
                    if (!seen.Add(current.Code))
                    {
                        errs.Add($"دورة في شجرة الحسابات عند {a.Code}.");
                        break;
                    }
                    current = parent;
                }
            }

            errors = errs;
            chart = errs.Count == 0 ? new ChartOfAccounts(list) : null;
            return errs.Count == 0;
        }

        /// <summary>
        /// دليل حسابات افتراضي مقترح لمكتب استشارات هندسية مصري.
        /// مقترح فقط — اعتماده وتعديله قرار الباشمهندس/سند قبل أي ربط
        /// (انظر DOUBLE-ENTRY-FOUNDATION.md). لا يُزرع في أي قاعدة بيانات.
        /// </summary>
        public static ChartOfAccounts DefaultEgyptianOfficeChart()
        {
            Account Group(string code, string name, AccountType type, string? parent = null) =>
                new(code, name, type, parent, IsPostable: false);
            Account Leaf(string code, string name, AccountType type, string parent,
                         bool contra = false) =>
                new(code, name, type, parent, IsPostable: true, IsContra: contra);

            var accounts = new[]
            {
                Group("1", "الأصول", AccountType.Asset),
                Group("11", "أصول متداولة", AccountType.Asset, "1"),
                Leaf("1101", "الخزينة", AccountType.Asset, "11"),
                Leaf("1102", "البنك", AccountType.Asset, "11"),
                Leaf("1103", "العملاء (مدينون)", AccountType.Asset, "11"),
                Leaf("1104", "عهد الموظفين", AccountType.Asset, "11"),
                Leaf("1105", "مصروفات مدفوعة مقدمًا", AccountType.Asset, "11"),
                Leaf("1106", "مخزون مواد", AccountType.Asset, "11"),
                Leaf("1107", "ضريبة قيمة مضافة — مدخلات قابلة للخصم", AccountType.Asset, "11"),
                Group("12", "أصول ثابتة", AccountType.Asset, "1"),
                Leaf("1201", "أثاث ومعدات وأجهزة", AccountType.Asset, "12"),
                Leaf("1202", "مجمع الإهلاك", AccountType.Asset, "12", contra: true),

                Group("2", "الالتزامات", AccountType.Liability),
                Group("21", "التزامات متداولة", AccountType.Liability, "2"),
                Leaf("2101", "الموردون (دائنون)", AccountType.Liability, "21"),
                Leaf("2102", "دفعات مقدمة من العملاء", AccountType.Liability, "21"),
                Leaf("2103", "مصلحة الضرائب — مستحقات", AccountType.Liability, "21"),
                Leaf("2104", "التأمينات الاجتماعية — مستحقات", AccountType.Liability, "21"),
                Leaf("2105", "أجور ومرتبات مستحقة", AccountType.Liability, "21"),
                Leaf("2106", "ضريبة قيمة مضافة — مستحقة", AccountType.Liability, "21"),
                Leaf("2107", "خصم من المنبع — مستحق التوريد", AccountType.Liability, "21"),

                Group("3", "حقوق الملكية", AccountType.Equity),
                Leaf("3101", "رأس المال", AccountType.Equity, "3"),
                Leaf("3102", "أرباح مرحّلة", AccountType.Equity, "3"),
                Leaf("3103", "مسحوبات الشركاء", AccountType.Equity, "3", contra: true),

                Group("4", "الإيرادات", AccountType.Revenue),
                Leaf("4101", "إيرادات أتعاب تراخيص", AccountType.Revenue, "4"),
                Leaf("4102", "إيرادات إشراف على التنفيذ", AccountType.Revenue, "4"),
                Leaf("4103", "إيرادات تصميمات ودراسات", AccountType.Revenue, "4"),
                Leaf("4104", "إيرادات أخرى", AccountType.Revenue, "4"),

                Group("5", "المصروفات", AccountType.Expense),
                Leaf("5101", "رواتب وأجور", AccountType.Expense, "5"),
                Leaf("5102", "إيجار المكتب", AccountType.Expense, "5"),
                Leaf("5103", "مرافق واتصالات", AccountType.Expense, "5"),
                Leaf("5104", "مواد ومستهلكات مواقع", AccountType.Expense, "5"),
                Leaf("5105", "رسوم حكومية ودمغات", AccountType.Expense, "5"),
                Leaf("5106", "مصروف الإهلاك", AccountType.Expense, "5"),
                Leaf("5107", "مصروفات أخرى", AccountType.Expense, "5"),
            };

            if (!TryCreate(accounts, out var chart, out var errors) || chart is null)
                throw new InvalidOperationException(
                    "الدليل الافتراضي غير صالح: " + string.Join("؛ ", errors));
            return chart;
        }
    }
}
