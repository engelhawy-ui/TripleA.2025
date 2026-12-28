using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.GlLinks
{
    /// <summary>
    /// خطة 4 — مهام 73/74/75: ربط HR والشركاء وTimesheet
    /// بدفتر GL قيودًا ظلية مسودة فقط. لا تفعيل رسمي، لا
    /// ترحيل فعلي، لا قاعدة بيانات، لا بيانات حقيقية: المدخلات
    /// قيم خطة 4 النقية (قسائم، دفتر شركاء، توزيعات، ساعات)
    /// والمخرجات مسودات <see cref="GlJournalEntry"/> متوازنة
    /// تمر بتحقق GL الكامل قبل تسليمها، فمن أراد حفظها أو
    /// ترحيلها ظليًا فعل ذلك بمساره القائم وقراره.
    ///
    /// أكواد الحسابات هي أكواد الدليل المقترح
    /// (<see cref="GlChartOfAccounts.DefaultProposedChart"/>)
    /// مصرّحة هنا ثوابت؛ أي شجرة بديلة بلا هذه الحسابات أو
    /// برقابي/أبعاد مختلفة تُرفض برسالة صريحة ولا يُخمَّن
    /// لها توجيه. المبالغ بالقرش تمامًا بلا تقريب صامت،
    /// والسطر الصفري لا يُكتب أصلًا.
    /// </summary>
    public static class GlLinkAccounts
    {
        public const string Cash = "1101";            // الخزينة
        public const string Bank = "1102";            // البنك
        public const string EmployeeCustody = "1104"; // عهد الموظفين (رقابي)
        public const string Wallet = "1108";          // محفظة إلكترونية
        public const string NetSalaryPayable = "2103";    // أجور مستحقة (رقابي)
        public const string DeductionsPayable = "2107";   // استقطاعات رواتب مستحقة (رقابي)
        public const string EmployerCostPayable = "2108"; // مستحقات تكاليف توظيف (رقابي)
        public const string PartnerCapital = "3104";  // رأس مال الشركاء (رقابي)
        public const string PartnerCurrent = "3105";  // الحسابات الجارية للشركاء (رقابي)
        public const string PartnerAppropriations = "3106"; // توزيعات واعتمادات الشركاء
        public const string SalariesExpense = "5101"; // رواتب وأجور
        public const string ProjectLaborCost = "5108"; // تكلفة عمالة مشروعات
        public const string PartnerWorkCompensation = "5109"; // مقابل عمل الشركاء
        public const string PartnerCapitalReturn = "5110";    // عائد رأس مال الشركاء
    }

    /// <summary>تحقق وبناء مشترك لقيود الربط الظلي الثلاثة.</summary>
    internal static class GlLinkCommon
    {
        public static string CashAccount(ShadowCashChannel channel) =>
            channel switch
            {
                ShadowCashChannel.Bank => GlLinkAccounts.Bank,
                ShadowCashChannel.Wallet => GlLinkAccounts.Wallet,
                _ => GlLinkAccounts.Cash
            };

        public static string RequireText(string? value, string label)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    $"{label} مطلوب لبناء القيد الظلي؛ لا قيمة افتراضية صامتة.");
            return value.Trim();
        }

        public static void RequirePenny(decimal amount, string label)
        {
            if (decimal.Round(amount, 2) != amount)
                throw new ArgumentException(
                    $"{label} فيه أكثر من منزلتين عشريتين ({amount})؛ "
                    + "لا تقريب صامت في الربط الظلي.");
        }

        public static void RequirePositivePenny(decimal amount, string label)
        {
            RequirePenny(amount, label);
            if (amount <= 0m)
                throw new ArgumentException(
                    $"{label} يجب أن يكون موجبًا بالقرش ({amount:0.00})؛ "
                    + "الإشارة بالجانب والنوع لا بالمبلغ.");
        }

        public static void RequireNonNegativePenny(decimal amount, string label)
        {
            RequirePenny(amount, label);
            if (amount < 0m)
                throw new ArgumentException(
                    $"{label} لا يكون سالبًا ({amount:0.00}).");
        }

        /// <summary>
        /// الحساب المطلوب موجود وقابل للترحيل ومفعّل، وإن كان
        /// رقابيًا متوقعًا فبدفتره، وإن كان غير رقابي متوقعًا
        /// فليس رقابيًا. أي اختلاف يُرفض صراحة.
        /// </summary>
        public static GlAccount RequireAccount(
            GlChartOfAccounts chart, string code,
            GlSubledgerModule? expectedControl)
        {
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));
            var account = chart.Find(code)
                ?? throw new ArgumentException(
                    $"الحساب {code} غير موجود في الشجرة؛ ربط خطة 4 "
                    + "الظلي يحتاج حسابات الدليل المقترح بأكوادها.");
            if (!account.IsPostable)
                throw new ArgumentException(
                    $"الحساب {code} ({account.NameAr}) تجميعي لا يقبل الترحيل.");
            if (!account.IsActive)
                throw new ArgumentException(
                    $"الحساب {code} ({account.NameAr}) موقوف لا يقبل الترحيل.");
            if (expectedControl is { } module)
            {
                if (!account.IsControl || account.ControlModule != module)
                    throw new ArgumentException(
                        $"الحساب {code} ({account.NameAr}) يجب أن يكون "
                        + $"الرقابي لدفتر {module} في شجرة الربط الظلي.");
            }
            else if (account.IsControl)
            {
                throw new ArgumentException(
                    $"الحساب {code} ({account.NameAr}) رقابي؛ حركته من "
                    + "دفتره المساعد وحده ولا يدخل قيد ربط آخر.");
            }
            return account;
        }

        /// <summary>
        /// إنهاء قيد دفتر مساعد: تحقق GL الكامل حكم أخير،
        /// وأي خطأ يوقف البناء برسائله العربية كلها.
        /// </summary>
        public static GlJournalEntry FinishSubledger(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string description, GlSubledgerModule module,
            string sourceDocumentRef, List<GlJournalLine> lines)
        {
            var entry = GlJournalEntry.CreateFromSubledger(
                RequireText(entryId, "رقم القيد"), date,
                RequireText(description, "وصف القيد"), module,
                RequireText(sourceDocumentRef, "مرجع المستند المصدر"),
                lines);
            return Finish(chart, entry);
        }

        public static GlJournalEntry Finish(
            GlChartOfAccounts chart, GlJournalEntry entry)
        {
            var errors = entry.Validate(chart);
            if (errors.Count > 0)
                throw new ArgumentException(
                    "القيد الظلي مرفوض: " + string.Join("؛ ", errors));
            if (!entry.IsBalanced)
                throw new ArgumentException(
                    $"القيد الظلي {entry.Id} غير متوازن؛ رُفض ولم يُسوَّ.");
            return entry;
        }

        /// <summary>
        /// القيود الداخلة في أرصدة الربط: المرحّلة والمعكوسة
        /// (المعكوس وعكسه يصفران معًا متى قُدّما معًا)،
        /// والمسودات خارجة حتى لا تُحسب نية لم تُرحَّل ظليًا.
        /// </summary>
        public static IEnumerable<GlJournalEntry> Counted(
            IEnumerable<GlJournalEntry>? entries) =>
            (entries ?? Enumerable.Empty<GlJournalEntry>())
                .Where(e => e.Status != GlEntryStatus.Draft);
    }
}
