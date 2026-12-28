// Plan4 (مسار 5/20): معاملة ترخيص جارية من قالب — حالة الخطوات
// والرسوم، انتقالات محروسة بالاعتماديات، تتبع SLA، ومنع الإغلاق
// ما دامت خطوة إلزامية مفتوحة (أو رسم مانع للإغلاق مستحقًا).
// كل الانتقالات ترجع نتيجة صريحة بدل رمي استثناءات في قواعد العمل.

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    /// <summary>نتيجة أي انتقال في المعاملة.</summary>
    public sealed record LicenseWorkflowResult(
        bool Success,
        string? ErrorCode,
        string MessageAr,
        IReadOnlyList<string> BlockingStepCodes)
    {
        public static LicenseWorkflowResult Ok(string messageAr) =>
            new(true, null, messageAr, Array.Empty<string>());

        public static LicenseWorkflowResult Fail(
            string errorCode,
            string messageAr,
            IReadOnlyList<string>? blockingStepCodes = null) =>
            new(false, errorCode, messageAr, blockingStepCodes ?? Array.Empty<string>());
    }

    /// <summary>حالة خطوة داخل معاملة جارية.</summary>
    public sealed class LicenseStepState
    {
        internal LicenseStepState(LicenseStepTemplate template) => Template = template;

        public LicenseStepTemplate Template { get; }
        public string Code => Template.Code;
        public LicenseStepStatus Status { get; internal set; } = LicenseStepStatus.NotStarted;

        /// <summary>لحظة اكتمال الاعتماديات وبدء عدّاد SLA.</summary>
        public DateTimeOffset? ActivatedAt { get; internal set; }
        public DateTimeOffset? StartedAt { get; internal set; }
        public DateTimeOffset? CompletedAt { get; internal set; }
        public string? BlockReasonAr { get; internal set; }
        public string? SkipReasonAr { get; internal set; }

        public DateTimeOffset? DueAt => ActivatedAt?.Add(Template.Sla);

        public bool IsOpen =>
            Status is LicenseStepStatus.NotStarted
                or LicenseStepStatus.InProgress
                or LicenseStepStatus.Blocked;

        /// <summary>تُرضي اعتماديات من بعدها: مكتملة، أو اختيارية متخطاة.</summary>
        public bool SatisfiesDependents =>
            Status == LicenseStepStatus.Completed
            || (Status == LicenseStepStatus.Skipped && !Template.IsMandatory);

        public bool IsOverdue(DateTimeOffset now) =>
            IsOpen && DueAt is { } due && now > due;

        public TimeSpan? RemainingSla(DateTimeOffset now) =>
            IsOpen && DueAt is { } due ? due - now : null;
    }

    /// <summary>حالة رسم مرتبط داخل معاملة جارية.</summary>
    public sealed class LicenseFeeState
    {
        internal LicenseFeeState(LicenseFeePlacement placement)
        {
            StepCode = placement.StepCode;
            Template = placement.Fee;
        }

        public string StepCode { get; }
        public LicenseLinkedFeeTemplate Template { get; }
        public string Code => Template.Code;
        public LicenseFeeStatus Status { get; internal set; } = LicenseFeeStatus.Pending;
        public decimal PaidAmount { get; internal set; }
        public DateTimeOffset? SettledAt { get; internal set; }

        public decimal Outstanding =>
            Status == LicenseFeeStatus.Waived
                ? 0m
                : Math.Max(0m, Template.Amount - PaidAmount);

        public bool IsSettled =>
            Status is LicenseFeeStatus.Paid or LicenseFeeStatus.Waived
            || Outstanding == 0m;
    }

    /// <summary>جاهزية الإغلاق: ما يمنع، وما يبقى مفتوحًا دون منع.</summary>
    public sealed record LicenseCloseReadiness(
        bool CanClose,
        IReadOnlyList<string> BlockingMandatoryStepCodes,
        IReadOnlyList<string> OpenOptionalStepCodes,
        IReadOnlyList<string> OutstandingBlockingFeeCodes,
        IReadOnlyList<string> OverdueStepCodes);

    public sealed record LicenseFeeSummary(
        decimal Total,
        decimal Paid,
        decimal Outstanding,
        decimal DueOutstanding);

    /// <summary>
    /// معاملة ترخيص واحدة من قالب. القالب لقطة ثابتة وقت الإنشاء:
    /// تعديل القالب لاحقًا لا يغيّر معاملات جارية.
    /// </summary>
    public sealed class LicenseCaseInstance
    {
        private readonly Dictionary<string, LicenseStepState> _steps;
        private readonly Dictionary<string, LicenseFeeState> _fees;

        public LicenseCaseInstance(
            LicenseCaseTemplate template,
            string caseReference,
            DateTimeOffset startedAt,
            int? clientId = null,
            int? professionalLicenseContractId = null,
            int? licenseCityId = null,
            int? licenseActivityId = null)
        {
            Template = template ?? throw new ArgumentNullException(nameof(template));
            CaseReference = LicenseLinkedFeeTemplate.RequireText(caseReference, nameof(caseReference));
            StartedAt = startedAt;
            Status = LicenseCaseStatus.Open;
            // موجة 2 خطة 4 (41): عميل/عقد/مدينة/نشاط المعاملة
            // محفوظة معها، فالربط المالي يتحقق منهما والتسعير
            // المحقون يُعاد بناؤه عند الاسترجاع بلا تخمين.
            ClientId = clientId is > 0 ? clientId : null;
            ProfessionalLicenseContractId =
                professionalLicenseContractId is > 0
                    ? professionalLicenseContractId : null;
            LicenseCityId = licenseCityId is > 0
                ? licenseCityId : null;
            LicenseActivityId = licenseActivityId is > 0
                ? licenseActivityId : null;

            _steps = template.Steps.ToDictionary(
                s => s.Code,
                s => new LicenseStepState(s),
                StringComparer.OrdinalIgnoreCase);
            _fees = template.AllFees.ToDictionary(
                p => p.Fee.Code,
                p => new LicenseFeeState(p),
                StringComparer.OrdinalIgnoreCase);

            RefreshActivations(startedAt);
        }

        public LicenseCaseTemplate Template { get; }
        public string CaseReference { get; }
        public DateTimeOffset StartedAt { get; }
        /// <summary>عميل المعاملة إن اختير؛ null = معاملة بلا عميل مصرّح.</summary>
        public int? ClientId { get; }
        /// <summary>عقد الترخيص المهني المرتبط إن اختير.</summary>
        public int? ProfessionalLicenseContractId { get; }
        /// <summary>مدينة تسعير الترخيص (مدينة × نشاط) وقت الفتح.</summary>
        public int? LicenseCityId { get; }
        /// <summary>نشاط تسعير الترخيص وقت الفتح.</summary>
        public int? LicenseActivityId { get; }
        public LicenseCaseStatus Status { get; private set; }
        public DateTimeOffset? ClosedAt { get; private set; }
        public DateTimeOffset? CancelledAt { get; private set; }
        public string? CancelReasonAr { get; private set; }

        public IReadOnlyList<LicenseStepState> Steps =>
            Template.Steps.Select(s => _steps[s.Code]).ToList().AsReadOnly();

        public IReadOnlyList<LicenseFeeState> Fees =>
            _fees.Values
                .OrderBy(f => f.StepCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Code, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();

        public LicenseStepState? FindStep(string? code) =>
            Template.TryGetStep(code, out var step) ? _steps[step!.Code] : null;

        public LicenseFeeState? FindFee(string? code) =>
            Template.TryGetFee(code, out var placement) ? _fees[placement!.Fee.Code] : null;

        /// <summary>خطوات جاهزة للبدء الآن: مفعّلة واعتمادياتها راضية.</summary>
        public IReadOnlyList<LicenseStepState> NextAvailableSteps() =>
            Steps
                .Where(s => s.Status == LicenseStepStatus.NotStarted
                    && s.ActivatedAt is not null
                    && DependenciesSatisfied(s.Template))
                .ToList()
                .AsReadOnly();

        public IReadOnlyList<LicenseStepState> OverdueSteps(DateTimeOffset now) =>
            Steps.Where(s => s.IsOverdue(now)).ToList().AsReadOnly();

        /// <summary>نسبة إنجاز الخطوات الإلزامية (0–100).</summary>
        public decimal MandatoryProgressPercent
        {
            get
            {
                var mandatory = Steps.Where(s => s.Template.IsMandatory).ToList();
                if (mandatory.Count == 0) return 100m;
                var done = mandatory.Count(s => s.Status == LicenseStepStatus.Completed);
                return Math.Round(done * 100m / mandatory.Count, 2);
            }
        }

        public LicenseFeeSummary FeeSummary()
        {
            var fees = Fees;
            return new LicenseFeeSummary(
                Total: fees.Sum(f => f.Template.Amount),
                Paid: fees.Sum(f => f.PaidAmount),
                Outstanding: fees.Sum(f => f.Outstanding),
                DueOutstanding: fees
                    .Where(f => f.Status is LicenseFeeStatus.Due or LicenseFeeStatus.PartiallyPaid)
                    .Sum(f => f.Outstanding));
        }

        public LicenseWorkflowResult StartStep(string code, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var state = FindStep(code);
            if (state is null) return UnknownStep(code);
            if (state.Status == LicenseStepStatus.InProgress)
                return LicenseWorkflowResult.Ok($"الخطوة «{state.Template.TitleAr}» جارية بالفعل.");
            if (state.Status != LicenseStepStatus.NotStarted)
                return LicenseWorkflowResult.Fail(
                    "step-not-startable",
                    $"لا يمكن بدء خطوة حالتها {state.Status}: {state.Template.TitleAr}");

            var unmet = UnmetDependencies(state.Template);
            if (unmet.Count > 0)
                return LicenseWorkflowResult.Fail(
                    "dependencies-unmet",
                    $"الخطوة «{state.Template.TitleAr}» تنتظر اكتمال: {string.Join("، ", unmet)}",
                    unmet);

            state.Status = LicenseStepStatus.InProgress;
            state.StartedAt ??= now;
            state.ActivatedAt ??= now;
            MakeFeesDue(state.Code, LicenseFeeDueTrigger.OnStepStart);
            return LicenseWorkflowResult.Ok($"بدأت الخطوة «{state.Template.TitleAr}».");
        }

        public LicenseWorkflowResult CompleteStep(string code, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var state = FindStep(code);
            if (state is null) return UnknownStep(code);
            if (state.Status == LicenseStepStatus.Completed)
                return LicenseWorkflowResult.Ok($"الخطوة «{state.Template.TitleAr}» مكتملة بالفعل.");
            if (state.Status != LicenseStepStatus.InProgress)
                return LicenseWorkflowResult.Fail(
                    "step-not-in-progress",
                    $"لا تُكمل خطوة قبل بدئها: {state.Template.TitleAr}");

            var unmet = UnmetDependencies(state.Template);
            if (unmet.Count > 0)
                return LicenseWorkflowResult.Fail(
                    "dependencies-unmet",
                    $"الخطوة «{state.Template.TitleAr}» تنتظر اكتمال: {string.Join("، ", unmet)}",
                    unmet);

            state.Status = LicenseStepStatus.Completed;
            state.CompletedAt = now;
            state.BlockReasonAr = null;
            MakeFeesDue(state.Code, LicenseFeeDueTrigger.OnStepCompletion);
            RefreshActivations(now);
            return LicenseWorkflowResult.Ok($"اكتملت الخطوة «{state.Template.TitleAr}».");
        }

        public LicenseWorkflowResult SkipStep(string code, string reasonAr, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var state = FindStep(code);
            if (state is null) return UnknownStep(code);
            if (state.Template.IsMandatory)
                return LicenseWorkflowResult.Fail(
                    "mandatory-step",
                    $"الخطوة «{state.Template.TitleAr}» إلزامية ولا تُتخطى.",
                    new[] { state.Code });
            if (!state.IsOpen)
                return LicenseWorkflowResult.Fail(
                    "step-not-open",
                    $"لا تُتخطى خطوة حالتها {state.Status}: {state.Template.TitleAr}");
            if (string.IsNullOrWhiteSpace(reasonAr))
                return LicenseWorkflowResult.Fail(
                    "skip-reason-required", "تخطي خطوة اختيارية يحتاج سببًا مكتوبًا.");

            state.Status = LicenseStepStatus.Skipped;
            state.SkipReasonAr = reasonAr.Trim();
            state.BlockReasonAr = null;
            RefreshActivations(now);
            return LicenseWorkflowResult.Ok($"تُخطيت الخطوة الاختيارية «{state.Template.TitleAr}».");
        }

        public LicenseWorkflowResult BlockStep(string code, string reasonAr)
        {
            if (GuardOpen() is { } guard) return guard;
            var state = FindStep(code);
            if (state is null) return UnknownStep(code);
            if (!state.IsOpen)
                return LicenseWorkflowResult.Fail(
                    "step-not-open",
                    $"لا تُعلَّق خطوة حالتها {state.Status}: {state.Template.TitleAr}");
            if (string.IsNullOrWhiteSpace(reasonAr))
                return LicenseWorkflowResult.Fail(
                    "block-reason-required", "تعليق خطوة يحتاج سببًا مكتوبًا.");

            state.Status = LicenseStepStatus.Blocked;
            state.BlockReasonAr = reasonAr.Trim();
            return LicenseWorkflowResult.Ok($"عُلّقت الخطوة «{state.Template.TitleAr}».");
        }

        public LicenseWorkflowResult UnblockStep(string code, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var state = FindStep(code);
            if (state is null) return UnknownStep(code);
            if (state.Status != LicenseStepStatus.Blocked)
                return LicenseWorkflowResult.Fail(
                    "step-not-blocked", $"الخطوة ليست معلّقة: {state.Template.TitleAr}");

            var unmet = UnmetDependencies(state.Template);
            if (unmet.Count > 0)
                return LicenseWorkflowResult.Fail(
                    "dependencies-unmet",
                    $"الخطوة «{state.Template.TitleAr}» ما زالت تنتظر: {string.Join("، ", unmet)}",
                    unmet);

            state.BlockReasonAr = null;
            state.Status = LicenseStepStatus.NotStarted;
            return StartStep(state.Code, now);
        }

        public LicenseWorkflowResult RecordFeePayment(
            string feeCode, decimal amount, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var fee = FindFee(feeCode);
            if (fee is null)
                return LicenseWorkflowResult.Fail(
                    "unknown-fee", $"لا يوجد رسم بهذا الكود في المعاملة: {feeCode}");
            if (amount <= 0m)
                return LicenseWorkflowResult.Fail(
                    "payment-not-positive", "مبلغ السداد يجب أن يكون موجبًا.");
            if (fee.Status == LicenseFeeStatus.Waived)
                return LicenseWorkflowResult.Fail(
                    "fee-waived", $"الرسم «{fee.Template.TitleAr}» معفى ولا يُسدد.");
            if (fee.IsSettled)
                return LicenseWorkflowResult.Fail(
                    "fee-settled", $"الرسم «{fee.Template.TitleAr}» مسدد بالكامل بالفعل.");
            if (amount > fee.Outstanding)
                return LicenseWorkflowResult.Fail(
                    "payment-exceeds-outstanding",
                    $"السداد أكبر من المستحق على «{fee.Template.TitleAr}» ({fee.Outstanding}).");

            fee.PaidAmount += amount;
            if (fee.Outstanding == 0m)
            {
                fee.Status = LicenseFeeStatus.Paid;
                fee.SettledAt = now;
            }
            else
            {
                fee.Status = LicenseFeeStatus.PartiallyPaid;
            }
            return LicenseWorkflowResult.Ok(
                $"سُجل سداد {amount} على «{fee.Template.TitleAr}» وبقي {fee.Outstanding}.");
        }

        public LicenseWorkflowResult WaiveFee(string feeCode, DateTimeOffset now)
        {
            if (GuardOpen() is { } guard) return guard;
            var fee = FindFee(feeCode);
            if (fee is null)
                return LicenseWorkflowResult.Fail(
                    "unknown-fee", $"لا يوجد رسم بهذا الكود في المعاملة: {feeCode}");
            if (!fee.Template.IsWaivable)
                return LicenseWorkflowResult.Fail(
                    "fee-not-waivable", $"الرسم «{fee.Template.TitleAr}» غير قابل للإعفاء.");
            if (fee.PaidAmount > 0m)
                return LicenseWorkflowResult.Fail(
                    "fee-partially-paid", $"الرسم «{fee.Template.TitleAr}» سُدد منه جزء ولا يُعفى كله.");

            fee.Status = LicenseFeeStatus.Waived;
            fee.SettledAt = now;
            return LicenseWorkflowResult.Ok($"أُعفي الرسم «{fee.Template.TitleAr}».");
        }

        /// <summary>
        /// فحص الإغلاق دون تنفيذه. القاعدة الصلبة: أي خطوة إلزامية
        /// غير مكتملة تمنع الإغلاق، وكذلك رسم مانع للإغلاق ما زال
        /// مستحقًا. الخطوات الاختيارية المفتوحة تُعرض ولا تمنع.
        /// </summary>
        public LicenseCloseReadiness AssessClose(DateTimeOffset now)
        {
            var blockingMandatory = Steps
                .Where(s => s.Template.IsMandatory
                    && s.Status != LicenseStepStatus.Completed)
                .Select(s => s.Code)
                .ToList()
                .AsReadOnly();
            var openOptional = Steps
                .Where(s => !s.Template.IsMandatory && s.IsOpen)
                .Select(s => s.Code)
                .ToList()
                .AsReadOnly();
            var blockingFees = Fees
                .Where(f => f.Template.BlocksClosure && f.Outstanding > 0m)
                .Select(f => f.Code)
                .ToList()
                .AsReadOnly();
            var overdue = OverdueSteps(now).Select(s => s.Code).ToList().AsReadOnly();

            return new LicenseCloseReadiness(
                CanClose: Status == LicenseCaseStatus.Open
                    && blockingMandatory.Count == 0
                    && blockingFees.Count == 0,
                BlockingMandatoryStepCodes: blockingMandatory,
                OpenOptionalStepCodes: openOptional,
                OutstandingBlockingFeeCodes: blockingFees,
                OverdueStepCodes: overdue);
        }

        public LicenseWorkflowResult TryClose(DateTimeOffset now)
        {
            if (Status == LicenseCaseStatus.Closed)
                return LicenseWorkflowResult.Ok("المعاملة مغلقة بالفعل.");
            if (Status == LicenseCaseStatus.Cancelled)
                return LicenseWorkflowResult.Fail("case-cancelled", "معاملة ملغاة لا تُغلق.");

            var readiness = AssessClose(now);
            if (readiness.BlockingMandatoryStepCodes.Count > 0)
                return LicenseWorkflowResult.Fail(
                    "mandatory-steps-open",
                    "لا تُغلق المعاملة وخطوات إلزامية مفتوحة: "
                        + string.Join("، ", readiness.BlockingMandatoryStepCodes),
                    readiness.BlockingMandatoryStepCodes);
            if (readiness.OutstandingBlockingFeeCodes.Count > 0)
                return LicenseWorkflowResult.Fail(
                    "blocking-fees-outstanding",
                    "لا تُغلق المعاملة ورسوم مانعة للإغلاق مستحقة: "
                        + string.Join("، ", readiness.OutstandingBlockingFeeCodes));

            Status = LicenseCaseStatus.Closed;
            ClosedAt = now;
            var note = readiness.OpenOptionalStepCodes.Count > 0
                ? $" أُغلقت مع بقاء خطوات اختيارية مفتوحة: {string.Join("، ", readiness.OpenOptionalStepCodes)}."
                : string.Empty;
            return LicenseWorkflowResult.Ok("أُغلقت المعاملة." + note);
        }

        public LicenseWorkflowResult Cancel(string reasonAr, DateTimeOffset now)
        {
            if (Status == LicenseCaseStatus.Closed)
                return LicenseWorkflowResult.Fail("case-closed", "معاملة مغلقة لا تُلغى.");
            if (Status == LicenseCaseStatus.Cancelled)
                return LicenseWorkflowResult.Ok("المعاملة ملغاة بالفعل.");
            if (string.IsNullOrWhiteSpace(reasonAr))
                return LicenseWorkflowResult.Fail(
                    "cancel-reason-required", "إلغاء معاملة يحتاج سببًا مكتوبًا.");

            Status = LicenseCaseStatus.Cancelled;
            CancelledAt = now;
            CancelReasonAr = reasonAr.Trim();
            foreach (var step in Steps.Where(s => s.IsOpen))
                step.Status = LicenseStepStatus.Cancelled;
            return LicenseWorkflowResult.Ok("أُلغيت المعاملة.");
        }

        // ---------- لقطة الحفظ والاسترجاع (مهمة 27) ----------
        // القالب نفسه لا يُحفظ: يُسترجع بكوده من القوالب
        // الجاهزة، والمبالغ المحقونة وقت الفتح محفوظة مع
        // اللقطة (موجة 2) فلا تتغير معاملة جارية بتغيّر
        // التسعير لاحقًا؛ لقطة قديمة بلا مبالغ تبقى صفرًا
        // كما كانت حتى يُحقن لها صراحة.

        /// <summary>حالة خطوة واحدة في لقطة محفوظة.</summary>
        public sealed record StepSnapshot(
            string Code,
            LicenseStepStatus Status,
            DateTimeOffset? ActivatedAt,
            DateTimeOffset? StartedAt,
            DateTimeOffset? CompletedAt,
            string? BlockReasonAr,
            string? SkipReasonAr);

        /// <summary>حالة رسم واحد في لقطة محفوظة.</summary>
        public sealed record FeeSnapshot(
            string Code,
            LicenseFeeStatus Status,
            decimal PaidAmount,
            DateTimeOffset? SettledAt);

        /// <summary>
        /// لقطة معاملة كاملة قابلة للحفظ الدائم. الحقول
        /// الأخيرة اختيارية بافتراضي null فتُقرأ اللقطات
        /// القديمة كما هي (عميل/عقد/تسعير غير مصرّح).
        /// FeeAmounts هي المبالغ المحقونة وقت الفتح بكود
        /// الرسم؛ حفظها يمنع تغيّر مبلغ معاملة جارية صامتًا
        /// عند تغيّر التسعير لاحقًا.
        /// </summary>
        public sealed record CaseSnapshot(
            string TemplateCode,
            string CaseReference,
            DateTimeOffset StartedAt,
            LicenseCaseStatus Status,
            DateTimeOffset? ClosedAt,
            DateTimeOffset? CancelledAt,
            string? CancelReasonAr,
            IReadOnlyList<StepSnapshot> Steps,
            IReadOnlyList<FeeSnapshot> Fees,
            int? ClientId = null,
            int? ProfessionalLicenseContractId = null,
            int? LicenseCityId = null,
            int? LicenseActivityId = null,
            IReadOnlyDictionary<string, decimal>? FeeAmounts = null);

        /// <summary>التقاط حالة المعاملة الحالية للحفظ.</summary>
        public CaseSnapshot CaptureSnapshot() => new(
            Template.Code,
            CaseReference,
            StartedAt,
            Status,
            ClosedAt,
            CancelledAt,
            CancelReasonAr,
            Steps.Select(s => new StepSnapshot(
                s.Code, s.Status, s.ActivatedAt, s.StartedAt,
                s.CompletedAt, s.BlockReasonAr, s.SkipReasonAr))
                .ToList(),
            Fees.Select(f => new FeeSnapshot(
                f.Code, f.Status, f.PaidAmount, f.SettledAt))
                .ToList(),
            ClientId,
            ProfessionalLicenseContractId,
            LicenseCityId,
            LicenseActivityId,
            Fees.Where(f => f.Template.Amount != 0m)
                .ToDictionary(
                    f => f.Code, f => f.Template.Amount,
                    StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// استرجاع معاملة من لقطتها. قالب غير معروف أو
        /// خطوة/رسم لا يعرفه القالب الحالي أو حالة غير
        /// معرّفة ترفض الاسترجاع كله بسبب ظاهر، ولا تُبنى
        /// معاملة نصف مسترجعة.
        /// </summary>
        public static bool TryRestore(
            CaseSnapshot? snapshot,
            out LicenseCaseInstance? instance,
            out string? error,
            IReadOnlyDictionary<string, decimal>? feeAmounts = null)
        {
            instance = null;
            error = null;
            if (snapshot is null)
            {
                error = "لا لقطة معاملة للاسترجاع.";
                return false;
            }
            // المبالغ المحفوظة مع المعاملة أولى من أي حقن
            // جديد وقت الاسترجاع: مبلغ معاملة جارية لا يتغير
            // بتغيّر التسعير بعد فتحها.
            var template = LicenseCaseTemplates.GetByCode(
                snapshot.TemplateCode,
                snapshot.FeeAmounts is { Count: > 0 }
                    ? snapshot.FeeAmounts
                    : feeAmounts);
            if (template is null)
            {
                error = "قالب المعاملة المحفوظة غير معروف: "
                    + snapshot.TemplateCode;
                return false;
            }
            if (!Enum.IsDefined(snapshot.Status))
            {
                error = "حالة المعاملة المحفوظة غير معروفة.";
                return false;
            }
            LicenseCaseInstance restored;
            try
            {
                restored = new LicenseCaseInstance(
                    template, snapshot.CaseReference,
                    snapshot.StartedAt,
                    snapshot.ClientId,
                    snapshot.ProfessionalLicenseContractId,
                    snapshot.LicenseCityId,
                    snapshot.LicenseActivityId);
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
            foreach (var step in snapshot.Steps
                         ?? Array.Empty<StepSnapshot>())
            {
                var state = restored.FindStep(step.Code);
                if (state is null
                    || !Enum.IsDefined(step.Status))
                {
                    error = "خطوة محفوظة لا يعرفها القالب: "
                        + step.Code;
                    return false;
                }
                state.Status = step.Status;
                state.ActivatedAt = step.ActivatedAt;
                state.StartedAt = step.StartedAt;
                state.CompletedAt = step.CompletedAt;
                state.BlockReasonAr = step.BlockReasonAr;
                state.SkipReasonAr = step.SkipReasonAr;
            }
            foreach (var fee in snapshot.Fees
                         ?? Array.Empty<FeeSnapshot>())
            {
                var state = restored.FindFee(fee.Code);
                if (state is null
                    || !Enum.IsDefined(fee.Status)
                    || fee.PaidAmount < 0m)
                {
                    error = "رسم محفوظ لا يعرفه القالب أو "
                        + "مدفوعه سالب: " + fee.Code;
                    return false;
                }
                state.Status = fee.Status;
                state.PaidAmount = fee.PaidAmount;
                state.SettledAt = fee.SettledAt;
            }
            restored.Status = snapshot.Status;
            restored.ClosedAt = snapshot.ClosedAt;
            restored.CancelledAt = snapshot.CancelledAt;
            restored.CancelReasonAr = snapshot.CancelReasonAr;
            instance = restored;
            return true;
        }

        private LicenseWorkflowResult? GuardOpen() => Status switch
        {
            LicenseCaseStatus.Open => null,
            LicenseCaseStatus.Closed => LicenseWorkflowResult.Fail(
                "case-closed", "المعاملة مغلقة ولا تقبل انتقالات."),
            _ => LicenseWorkflowResult.Fail(
                "case-cancelled", "المعاملة ملغاة ولا تقبل انتقالات."),
        };

        private static LicenseWorkflowResult UnknownStep(string code) =>
            LicenseWorkflowResult.Fail(
                "unknown-step", $"لا توجد خطوة بهذا الكود في المعاملة: {code}");

        private bool DependenciesSatisfied(LicenseStepTemplate step) =>
            step.DependsOnCodes.All(c => _steps[c].SatisfiesDependents);

        private IReadOnlyList<string> UnmetDependencies(LicenseStepTemplate step) =>
            step.DependsOnCodes
                .Where(c => !_steps[c].SatisfiesDependents)
                .ToList()
                .AsReadOnly();

        private void RefreshActivations(DateTimeOffset now)
        {
            foreach (var state in Steps)
            {
                if (state.ActivatedAt is null
                    && state.Status == LicenseStepStatus.NotStarted
                    && DependenciesSatisfied(state.Template))
                {
                    state.ActivatedAt = now;
                }
            }
        }

        private void MakeFeesDue(string stepCode, LicenseFeeDueTrigger trigger)
        {
            foreach (var fee in Fees.Where(f =>
                string.Equals(f.StepCode, stepCode, StringComparison.OrdinalIgnoreCase)
                && f.Template.DueTrigger == trigger
                && f.Status == LicenseFeeStatus.Pending))
            {
                fee.Status = LicenseFeeStatus.Due;
            }
        }
    }
}
