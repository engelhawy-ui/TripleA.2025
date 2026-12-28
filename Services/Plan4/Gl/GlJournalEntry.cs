
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// مصدر القيد. اليدوي لا يمس حسابًا رقابيًا أبدًا؛ وقيد الدفتر
    /// المساعد يمس رقابيّ دفتره وحده؛ والعكس قيد نظامي مرتبط
    /// بأصله فيجوز له مس الرقابي لأنه يلغي حركة دفتر مساعد بعينها.
    /// حد الثقة: من يستدعي مصنع الدفتر المساعد يجب أن يكون خدمة
    /// ذلك الدفتر نفسها، وفحص الصلاحية عند الربط الإنتاجي لاحقًا.
    /// </summary>
    public enum GlEntrySource
    {
        Manual,     // قيد يدوي
        Subledger,  // مولّد من دفتر مساعد
        Reversal    // قيد عكسي مرتبط بأصله
    }

    /// <summary>حالة القيد: مسودة لا تدخل الدفتر، والمرحّل نهائي.</summary>
    public enum GlEntryStatus
    {
        Draft,    // مسودة
        Posted,   // مرحّل
        Reversed  // مرحّل ثم عُكس بقيد مرتبط
    }

    /// <summary>
    /// قيم الأبعاد التحليلية على سطر القيد. المرجع نص حر في هذه
    /// المرحلة (كود عميل/قطعة/عقد...) بلا ربط بجداول قائمة؛
    /// الفراغ والمسافات يُعدّان غيابًا.
    /// </summary>
    public sealed record GlDimensions(
        string? ProjectRef = null,
        string? ClientRef = null,
        string? SupplierRef = null,
        string? EmployeeRef = null,
        string? CostCenterRef = null,
        string? ContractRef = null,
        string? PartnerRef = null,
        string? AssociationRef = null,
        string? FundRef = null)
    {
        public static readonly GlDimensions Empty = new();

        public string? ValueOf(GlDimensionRequirement dimension) => dimension switch
        {
            GlDimensionRequirement.Project => ProjectRef,
            GlDimensionRequirement.Client => ClientRef,
            GlDimensionRequirement.Supplier => SupplierRef,
            GlDimensionRequirement.Employee => EmployeeRef,
            GlDimensionRequirement.CostCenter => CostCenterRef,
            GlDimensionRequirement.Contract => ContractRef,
            GlDimensionRequirement.Partner => PartnerRef,
            GlDimensionRequirement.Association => AssociationRef,
            GlDimensionRequirement.Fund => FundRef,
            _ => null
        };

        /// <summary>الأبعاد الإلزامية الناقصة من هذا السطر.</summary>
        public IReadOnlyList<GlDimensionRequirement> Missing(
            GlDimensionRequirement required)
        {
            var missing = new List<GlDimensionRequirement>();
            foreach (var dimension in new[]
                     {
                         GlDimensionRequirement.Project,
                         GlDimensionRequirement.Client,
                         GlDimensionRequirement.Supplier,
                         GlDimensionRequirement.Employee,
                         GlDimensionRequirement.CostCenter,
                         GlDimensionRequirement.Contract,
                         GlDimensionRequirement.Partner,
                         GlDimensionRequirement.Association,
                         GlDimensionRequirement.Fund
                     })
            {
                if (required.HasFlag(dimension) &&
                    string.IsNullOrWhiteSpace(ValueOf(dimension)))
                    missing.Add(dimension);
            }
            return missing;
        }

        public static string ArabicName(GlDimensionRequirement dimension) =>
            dimension switch
            {
                GlDimensionRequirement.Project => "المشروع/القطعة",
                GlDimensionRequirement.Client => "العميل",
                GlDimensionRequirement.Supplier => "المورد/المقاول",
                GlDimensionRequirement.Employee => "الموظف",
                GlDimensionRequirement.CostCenter => "مركز التكلفة",
                GlDimensionRequirement.Contract => "العقد",
                GlDimensionRequirement.Partner => "الشريك",
                GlDimensionRequirement.Association => "اتحاد الملاك",
                GlDimensionRequirement.Fund => "صندوق الاتحاد",
                _ => dimension.ToString()
            };
    }

    /// <summary>
    /// سطر قيد واحد: جانب واحد فقط (مدين أو دائن)، مبلغ موجب
    /// بمنزلتين عشريتين كحد أقصى بلا تقريب صامت.
    /// </summary>
    public sealed record GlJournalLine(
        string AccountCode,
        decimal Debit,
        decimal Credit,
        GlDimensions? Dimensions = null,
        string? Memo = null)
    {
        public GlDimensions EffectiveDimensions => Dimensions ?? GlDimensions.Empty;

        public static GlJournalLine DebitLine(
            string accountCode, decimal amount,
            GlDimensions? dimensions = null, string? memo = null) =>
            new(accountCode, amount, 0m, dimensions, memo);

        public static GlJournalLine CreditLine(
            string accountCode, decimal amount,
            GlDimensions? dimensions = null, string? memo = null) =>
            new(accountCode, 0m, amount, dimensions, memo);

        /// <summary>السطر المقابل في القيد العكسي بنفس الأبعاد.</summary>
        internal GlJournalLine Mirrored() =>
            new(AccountCode, Credit, Debit, Dimensions, Memo);
    }

    /// <summary>
    /// قيد يومية متعدد الأسطر. الإنشاء عبر المصانع فقط حتى لا
    /// يستطيع قيد يدوي ادعاء مصدر دفتر مساعد:
    /// <see cref="CreateManual"/> و<see cref="CreateFromSubledger"/>،
    /// والعكس يولّده <see cref="GlLedger"/> وحده مرتبطًا بأصله.
    /// الترحيل ينتج نسخة مرحّلة؛ الأصل المسودة لا يتغير.
    /// </summary>
    public sealed record GlJournalEntry
    {
        public string Id { get; }
        public DateOnly Date { get; }
        public string Description { get; }
        public IReadOnlyList<GlJournalLine> Lines { get; }
        public GlEntrySource Source { get; }
        public GlSubledgerModule SourceModule { get; }
        public string? SourceDocumentRef { get; }
        public GlEntryStatus Status { get; }

        /// <summary>في القيد العكسي: رقم القيد الأصلي الذي يعكسه.</summary>
        public string? ReversalOfEntryId { get; }

        /// <summary>في الأصل المعكوس: رقم القيد العكسي الذي ألغاه.</summary>
        public string? ReversedByEntryId { get; }

        public string? ReversalReason { get; }

        private GlJournalEntry(
            string id, DateOnly date, string description,
            IReadOnlyList<GlJournalLine> lines, GlEntrySource source,
            GlSubledgerModule sourceModule, string? sourceDocumentRef,
            GlEntryStatus status, string? reversalOfEntryId,
            string? reversedByEntryId, string? reversalReason)
        {
            Id = id;
            Date = date;
            Description = description;
            Lines = lines;
            Source = source;
            SourceModule = sourceModule;
            SourceDocumentRef = sourceDocumentRef;
            Status = status;
            ReversalOfEntryId = reversalOfEntryId;
            ReversedByEntryId = reversedByEntryId;
            ReversalReason = reversalReason;
        }

        public static GlJournalEntry CreateManual(
            string id, DateOnly date, string description,
            IEnumerable<GlJournalLine> lines) =>
            new(id, date, description, Copy(lines), GlEntrySource.Manual,
                GlSubledgerModule.None, null, GlEntryStatus.Draft,
                null, null, null);

        public static GlJournalEntry CreateFromSubledger(
            string id, DateOnly date, string description,
            GlSubledgerModule module, string sourceDocumentRef,
            IEnumerable<GlJournalLine> lines) =>
            new(id, date, description, Copy(lines), GlEntrySource.Subledger,
                module, sourceDocumentRef, GlEntryStatus.Draft,
                null, null, null);

        internal static GlJournalEntry CreateReversal(
            GlJournalEntry original, string reversalId, DateOnly date,
            string reason) =>
            new(reversalId, date,
                $"عكس القيد {original.Id}: {reason}",
                original.Lines.Select(l => l.Mirrored()).ToList(),
                GlEntrySource.Reversal, original.SourceModule,
                original.SourceDocumentRef, GlEntryStatus.Posted,
                original.Id, null, reason);

        internal GlJournalEntry AsPosted() => CopyWith(GlEntryStatus.Posted, null);

        internal GlJournalEntry AsReversedBy(string reversalId) =>
            CopyWith(GlEntryStatus.Reversed, reversalId);

        private GlJournalEntry CopyWith(GlEntryStatus status, string? reversedBy) =>
            new(Id, Date, Description, Lines, Source, SourceModule,
                SourceDocumentRef, status, ReversalOfEntryId,
                reversedBy ?? ReversedByEntryId, ReversalReason);

        private static IReadOnlyList<GlJournalLine> Copy(
            IEnumerable<GlJournalLine> lines) =>
            (lines ?? Enumerable.Empty<GlJournalLine>()).ToList();

        public decimal TotalDebit => Lines.Sum(l => l.Debit);
        public decimal TotalCredit => Lines.Sum(l => l.Credit);
        public bool IsBalanced => TotalDebit == TotalCredit && TotalDebit > 0m;
        public bool IsReversal => Source == GlEntrySource.Reversal;

        /// <summary>
        /// التحقق الكامل قبل الترحيل؛ كل الأخطاء تُجمع دفعة واحدة
        /// برسائل عربية صريحة، ولا تسوية صامتة لأي فرق.
        /// </summary>
        public IReadOnlyList<string> Validate(GlChartOfAccounts chart) =>
            Validate(chart, allowInactiveAccounts: false);

        /// <summary>
        /// تحقق استعادة المحفوظ: حساب أُوقف بعد ترحيل تاريخي
        /// لا يبطل التاريخ، فالإيقاف يمنع الجديد وحده. بقية
        /// القواعد (توازن/أبعاد/رقابي/منزلتان) كما هي.
        /// </summary>
        internal IReadOnlyList<string> ValidateSaved(
            GlChartOfAccounts chart) =>
            Validate(chart, allowInactiveAccounts: true);

        private IReadOnlyList<string> Validate(
            GlChartOfAccounts chart, bool allowInactiveAccounts)
        {
            var errors = new List<string>();
            if (chart is null)
            {
                errors.Add("شجرة الحسابات غير موجودة.");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(Id))
                errors.Add("القيد بلا رقم.");
            if (string.IsNullOrWhiteSpace(Description))
                errors.Add($"القيد {Id} بلا وصف.");
            if (Lines.Count < 2)
                errors.Add($"القيد {Id} يحتاج سطرين على الأقل (قيد مزدوج).");

            if (Source == GlEntrySource.Subledger)
            {
                if (SourceModule == GlSubledgerModule.None)
                    errors.Add($"القيد {Id} من دفتر مساعد غير مصرّح.");
                if (string.IsNullOrWhiteSpace(SourceDocumentRef))
                    errors.Add($"القيد {Id} من دفتر مساعد بلا مرجع مستند مصدر.");
            }

            var touchesOwnControl = false;
            foreach (var line in Lines)
            {
                ValidateAmount(line.Debit, "المدين", line, errors);
                ValidateAmount(line.Credit, "الدائن", line, errors);
                if (line.Debit > 0m && line.Credit > 0m)
                    errors.Add(
                        $"سطر الحساب {line.AccountCode} في القيد {Id} مدين ودائن معًا؛ جانب واحد فقط.");
                if (line.Debit == 0m && line.Credit == 0m)
                    errors.Add(
                        $"سطر الحساب {line.AccountCode} في القيد {Id} بمبلغ صفري.");

                var account = chart.Find(line.AccountCode);
                if (account is null)
                {
                    errors.Add($"الحساب {line.AccountCode} غير موجود في الشجرة.");
                    continue;
                }
                if (!account.IsPostable)
                    errors.Add(
                        $"الحساب {account.Code} ({account.NameAr}) تجميعي لا يقبل الترحيل.");
                if (!account.IsActive && !allowInactiveAccounts)
                    errors.Add(
                        $"الحساب {account.Code} ({account.NameAr}) موقوف لا يقبل الترحيل.");

                foreach (var missing in line.EffectiveDimensions
                             .Missing(account.RequiredDimensions))
                    errors.Add(
                        $"سطر الحساب {account.Code} ({account.NameAr}) في القيد {Id} ينقصه البُعد الإلزامي: {GlDimensions.ArabicName(missing)}.");

                if (account.IsControl)
                {
                    switch (Source)
                    {
                        case GlEntrySource.Manual:
                            errors.Add(
                                $"الحساب {account.Code} ({account.NameAr}) رقابي؛ القيد اليدوي ممنوع عليه وحركته من دفتره المساعد فقط.");
                            break;
                        case GlEntrySource.Subledger
                            when account.ControlModule != SourceModule:
                            errors.Add(
                                $"الحساب {account.Code} ({account.NameAr}) رقابي لدفتر آخر غير مصدر القيد {Id}.");
                            break;
                        case GlEntrySource.Subledger:
                            touchesOwnControl = true;
                            break;
                        // العكس المرتبط يجوز له مس الرقابي: يلغي حركة
                        // دفتر مساعد بعينها ولا ينشئ حركة جديدة.
                    }
                }
            }

            if (Source == GlEntrySource.Subledger &&
                SourceModule != GlSubledgerModule.None &&
                Lines.Count >= 2 && !touchesOwnControl &&
                !errors.Any(e => e.Contains("رقابي لدفتر آخر")))
                errors.Add(
                    $"القيد {Id} مصرّح من دفتر مساعد ولا يمس أي حساب رقابي تابع له.");

            if (Lines.Count >= 2 && TotalDebit != TotalCredit)
                errors.Add(
                    $"القيد {Id} غير متوازن: المدين {TotalDebit:0.00} لا يساوي الدائن {TotalCredit:0.00}.");

            return errors;
        }

        private void ValidateAmount(
            decimal amount, string side, GlJournalLine line,
            List<string> errors)
        {
            if (amount < 0m)
                errors.Add(
                    $"سطر الحساب {line.AccountCode} في القيد {Id} {side} فيه سالب؛ الإشارة بالجانب لا بالمبلغ.");
            if (decimal.Round(amount, 2) != amount)
                errors.Add(
                    $"سطر الحساب {line.AccountCode} في القيد {Id} {side} فيه أكثر من منزلتين عشريتين؛ لا تقريب صامت.");
        }
    }
}
