// Plan4 (مسار 5/20): قوالب معاملات التراخيص — تعريف القالب فقط.
// منطق نقي BCL بلا واجهة ولا قاعدة بيانات ولا بيانات حقيقية:
// خطوات، اعتماديات بينها، SLA داخلي لكل خطوة، ورسوم مرتبطة
// بالخطوة. مبالغ الرسوم لا تُخترع هنا: تأتي من التسعير القائم
// (مدينة × نشاط) وتُحقن عند بناء القالب، والافتراضي صفر.

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    public enum LicenseStepStatus
    {
        NotStarted,
        InProgress,
        Blocked,
        Completed,
        Skipped,
        Cancelled,
    }

    public enum LicenseCaseStatus
    {
        Open,
        Closed,
        Cancelled,
    }

    public enum LicenseFeeKind
    {
        /// <summary>رسم رسمي لجهة (جهاز/مجمعة/دمغات...).</summary>
        Official,
        /// <summary>أتعاب المكتب.</summary>
        Office,
        /// <summary>مبلغ لطرف ثالث (تقرير تربة، مساحة...).</summary>
        ThirdParty,
    }

    public enum LicenseFeeDueTrigger
    {
        OnStepStart,
        OnStepCompletion,
    }

    public enum LicenseFeeStatus
    {
        Pending,
        Due,
        PartiallyPaid,
        Paid,
        Waived,
    }

    /// <summary>رسم مرتبط بخطوة داخل القالب.</summary>
    public sealed class LicenseLinkedFeeTemplate
    {
        public LicenseLinkedFeeTemplate(
            string code,
            string titleAr,
            decimal amount,
            LicenseFeeKind kind,
            LicenseFeeDueTrigger dueTrigger = LicenseFeeDueTrigger.OnStepStart,
            bool blocksClosure = false,
            bool isWaivable = true)
        {
            Code = RequireText(code, nameof(code));
            TitleAr = RequireText(titleAr, nameof(titleAr));
            if (amount < 0m)
                throw new ArgumentOutOfRangeException(nameof(amount), "مبلغ الرسم لا يكون سالبًا.");
            Amount = amount;
            Kind = kind;
            DueTrigger = dueTrigger;
            BlocksClosure = blocksClosure;
            IsWaivable = isWaivable;
        }

        public string Code { get; }
        public string TitleAr { get; }
        public decimal Amount { get; }
        public LicenseFeeKind Kind { get; }
        public LicenseFeeDueTrigger DueTrigger { get; }

        /// <summary>إن بقي منه مستحق، يمنع إغلاق المعاملة.</summary>
        public bool BlocksClosure { get; }

        /// <summary>الرسوم الرسمية عادة غير قابلة للإعفاء من المكتب.</summary>
        public bool IsWaivable { get; }

        internal static string RequireText(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("القيمة مطلوبة.", paramName);
            return value.Trim();
        }
    }

    /// <summary>خطوة واحدة في قالب معاملة ترخيص.</summary>
    public sealed class LicenseStepTemplate
    {
        public LicenseStepTemplate(
            string code,
            string titleAr,
            int order,
            bool isMandatory,
            int slaDays,
            IEnumerable<string>? dependsOnCodes = null,
            IEnumerable<LicenseLinkedFeeTemplate>? linkedFees = null,
            string? responsibleRoleAr = null)
        {
            Code = LicenseLinkedFeeTemplate.RequireText(code, nameof(code));
            TitleAr = LicenseLinkedFeeTemplate.RequireText(titleAr, nameof(titleAr));
            if (order <= 0)
                throw new ArgumentOutOfRangeException(nameof(order), "ترتيب الخطوة يجب أن يكون موجبًا.");
            if (slaDays <= 0)
                throw new ArgumentOutOfRangeException(nameof(slaDays), "SLA الخطوة يجب أن يكون يومًا واحدًا على الأقل.");
            Order = order;
            IsMandatory = isMandatory;
            SlaDays = slaDays;
            ResponsibleRoleAr = string.IsNullOrWhiteSpace(responsibleRoleAr)
                ? null
                : responsibleRoleAr.Trim();

            DependsOnCodes = (dependsOnCodes ?? Enumerable.Empty<string>())
                .Select(c => LicenseLinkedFeeTemplate.RequireText(c, nameof(dependsOnCodes)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
            if (DependsOnCodes.Any(c => string.Equals(c, Code, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("الخطوة لا تعتمد على نفسها.", nameof(dependsOnCodes));

            LinkedFees = (linkedFees ?? Enumerable.Empty<LicenseLinkedFeeTemplate>())
                .ToList()
                .AsReadOnly();
            if (LinkedFees.Any(f => f is null))
                throw new ArgumentException("رسم مرتبط فارغ.", nameof(linkedFees));
        }

        public string Code { get; }
        public string TitleAr { get; }
        public int Order { get; }

        /// <summary>الخطوة الإلزامية لا تُتخطى، وبقاؤها مفتوحة يمنع الإغلاق.</summary>
        public bool IsMandatory { get; }

        /// <summary>
        /// مهلة داخلية للمكتب بالأيام التقويمية من لحظة تفعيل الخطوة
        /// (اكتمال اعتمادياتها)، وليست موعدًا رسميًا من الجهة.
        /// </summary>
        public int SlaDays { get; }

        public TimeSpan Sla => TimeSpan.FromDays(SlaDays);
        public IReadOnlyList<string> DependsOnCodes { get; }
        public IReadOnlyList<LicenseLinkedFeeTemplate> LinkedFees { get; }
        public string? ResponsibleRoleAr { get; }
    }

    /// <summary>موضع رسم داخل القالب: خطوته والرسم نفسه.</summary>
    public sealed record LicenseFeePlacement(string StepCode, LicenseLinkedFeeTemplate Fee);

    /// <summary>
    /// قالب معاملة ترخيص كامل. يُتحقق عند البناء من: وجود خطوات،
    /// فرادة أكواد الخطوات والرسوم، وجود كل اعتماد، وخلو الاعتماديات
    /// من الدورات — فلا يصل قالب مكسور إلى أي معاملة.
    /// </summary>
    public sealed class LicenseCaseTemplate
    {
        private readonly Dictionary<string, LicenseStepTemplate> _stepsByCode;
        private readonly Dictionary<string, LicenseFeePlacement> _feesByCode;

        public LicenseCaseTemplate(
            string code,
            string titleAr,
            int version,
            IEnumerable<LicenseStepTemplate> steps)
        {
            Code = LicenseLinkedFeeTemplate.RequireText(code, nameof(code));
            TitleAr = LicenseLinkedFeeTemplate.RequireText(titleAr, nameof(titleAr));
            if (version <= 0)
                throw new ArgumentOutOfRangeException(nameof(version), "إصدار القالب يجب أن يكون موجبًا.");
            Version = version;
            if (steps is null) throw new ArgumentNullException(nameof(steps));

            var list = steps.ToList();
            if (list.Count == 0)
                throw new ArgumentException("القالب يحتاج خطوة واحدة على الأقل.", nameof(steps));
            if (list.Any(s => s is null))
                throw new ArgumentException("خطوة فارغة في القالب.", nameof(steps));

            _stepsByCode = new Dictionary<string, LicenseStepTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in list)
            {
                if (_stepsByCode.ContainsKey(step.Code))
                    throw new ArgumentException($"كود خطوة مكرر في القالب: {step.Code}", nameof(steps));
                _stepsByCode.Add(step.Code, step);
            }

            foreach (var step in list)
            {
                foreach (var dependency in step.DependsOnCodes)
                {
                    if (!_stepsByCode.ContainsKey(dependency))
                        throw new ArgumentException(
                            $"الخطوة {step.Code} تعتمد على خطوة غير موجودة: {dependency}",
                            nameof(steps));
                }
            }
            EnsureAcyclic(list);

            _feesByCode = new Dictionary<string, LicenseFeePlacement>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in list)
            {
                foreach (var fee in step.LinkedFees)
                {
                    if (_feesByCode.ContainsKey(fee.Code))
                        throw new ArgumentException($"كود رسم مكرر في القالب: {fee.Code}", nameof(steps));
                    _feesByCode.Add(fee.Code, new LicenseFeePlacement(step.Code, fee));
                }
            }

            Steps = list
                .OrderBy(s => s.Order)
                .ThenBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }

        public string Code { get; }
        public string TitleAr { get; }
        public int Version { get; }
        public IReadOnlyList<LicenseStepTemplate> Steps { get; }

        public IReadOnlyList<LicenseStepTemplate> MandatorySteps =>
            Steps.Where(s => s.IsMandatory).ToList().AsReadOnly();

        public IReadOnlyList<LicenseFeePlacement> AllFees =>
            _feesByCode.Values
                .OrderBy(p => p.StepCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Fee.Code, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();

        public decimal TotalLinkedFees => _feesByCode.Values.Sum(p => p.Fee.Amount);

        public decimal TotalLinkedFeesOfKind(LicenseFeeKind kind) =>
            _feesByCode.Values.Where(p => p.Fee.Kind == kind).Sum(p => p.Fee.Amount);

        /// <summary>
        /// أطول مسار اعتماديات بمجموع SLA خطواته: حد أدنى واقعي لمدة
        /// المعاملة كلها لو سارت كل خطوة في مهلتها بالضبط.
        /// </summary>
        public int CriticalPathSlaDays
        {
            get
            {
                var memo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                int Longest(LicenseStepTemplate step)
                {
                    if (memo.TryGetValue(step.Code, out var cached)) return cached;
                    var before = step.DependsOnCodes.Count == 0
                        ? 0
                        : step.DependsOnCodes.Max(c => Longest(_stepsByCode[c]));
                    var total = before + step.SlaDays;
                    memo[step.Code] = total;
                    return total;
                }
                // النهاية خطوة إلزامية: هي ما يحدد زمن الإغلاق، وإن
                // مرّ المسار بخطوة اختيارية تعتمد عليها إلزامية حُسبت.
                var endpoints = Steps.Where(s => s.IsMandatory).ToList();
                return (endpoints.Count > 0 ? endpoints : Steps.ToList()).Max(Longest);
            }
        }

        public LicenseStepTemplate GetStep(string code) =>
            TryGetStep(code, out var step)
                ? step!
                : throw new KeyNotFoundException($"لا توجد خطوة بهذا الكود في القالب: {code}");

        public bool TryGetStep(string? code, out LicenseStepTemplate? step)
        {
            step = null;
            if (string.IsNullOrWhiteSpace(code)) return false;
            if (!_stepsByCode.TryGetValue(code.Trim(), out var found)) return false;
            step = found;
            return true;
        }

        public bool TryGetFee(string? code, out LicenseFeePlacement? placement)
        {
            placement = null;
            if (string.IsNullOrWhiteSpace(code)) return false;
            if (!_feesByCode.TryGetValue(code.Trim(), out var found)) return false;
            placement = found;
            return true;
        }

        /// <summary>الخطوات التي تعتمد مباشرة على خطوة معينة.</summary>
        public IReadOnlyList<LicenseStepTemplate> DependentsOf(string code) =>
            Steps
                .Where(s => s.DependsOnCodes.Any(
                    c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)))
                .ToList()
                .AsReadOnly();

        private void EnsureAcyclic(List<LicenseStepTemplate> steps)
        {
            // 0 = لم تُزر، 1 = داخل المسار الحالي، 2 = انتهت.
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in steps) Visit(step);

            void Visit(LicenseStepTemplate step)
            {
                if (state.TryGetValue(step.Code, out var mark))
                {
                    if (mark == 1)
                        throw new ArgumentException(
                            $"دورة في اعتماديات القالب عند الخطوة: {step.Code}", nameof(steps));
                    return;
                }
                state[step.Code] = 1;
                foreach (var dependency in step.DependsOnCodes)
                    Visit(_stepsByCode[dependency]);
                state[step.Code] = 2;
            }
        }
    }
}
