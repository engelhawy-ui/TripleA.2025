namespace SimpleAccountingAppNew.Services.Plan4.Policies
{
    /// <summary>مجال قرار السياسة داخل حزمة خطة ٤.</summary>
    public enum GlobalPolicyArea
    {
        Accounting = 0,
        Tax = 1,
        OwnersUnion = 2
    }

    /// <summary>
    /// قرار سياسة واحد بافتراض عالمي قابل للتعديل. كل قرار يحمل
    /// مصدره (اسم + رابط) حتى لا يتحول الافتراض إلى رأي بلا سند،
    /// وقائمة اختيارات مسموحة حتى يكون التعديل اختيارًا معلنًا لا
    /// نصًا حرًا. لا يحمل أي قرار هنا نسبة ضريبية مصرية أو قيمة
    /// غرامة أو حد اعتماد: تلك مدخلات بشرية مطلوبة صراحة في
    /// <see cref="RequiredPolicyInput"/> ولا تُخترع.
    /// </summary>
    public sealed record GlobalPolicyDecision(
        string Key,
        GlobalPolicyArea Area,
        string ArabicTitle,
        string DefaultChoice,
        IReadOnlyList<string> AllowedChoices,
        string SourceName,
        string SourceUrl,
        string RationaleArabic,
        bool IsConfigurable = true);

    /// <summary>
    /// مدخل بشري لا تستطيع البرامج العالمية حسمه عن المكتب:
    /// نسبة/انطباق ضريبي مصري، ختم ETA، حد مبلغ، قيم غرامة
    /// اتحاد، أرصدة افتتاحية موقعة... غيابه يبقي البوابة مغلقة
    /// ولا يُستبدل برقم افتراضي أبدًا.
    /// </summary>
    public sealed record RequiredPolicyInput(
        string Key,
        GlobalPolicyArea Area,
        string ArabicTitle,
        string OwnerArabic,
        string BlocksArabic);

    /// <summary>
    /// نسخة مؤرخة السريان من حزمة السياسات. النسخة لا تُعدَّل
    /// بعد إنشائها؛ أي تغيير يصنع نسخة لاحقة بسريان جديد، فتبقى
    /// فترة سابقة قابلة لإعادة الإنتاج بسياساتها كما كانت —
    /// نفس أسلوب الأكواد الضريبية المؤرخة في QuickBooks/Xero
    /// ونسخ خطط رسوم الاتحاد.
    /// </summary>
    public sealed record GlobalPolicyPackVersion(
        int Version,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo,
        IReadOnlyList<GlobalPolicyDecision> Decisions,
        IReadOnlyList<RequiredPolicyInput> RequiredInputs,
        string ChangeReasonArabic,
        string? ChangedBy = null)
    {
        public bool IsEffectiveOn(DateOnly date) =>
            date >= EffectiveFrom
            && (!EffectiveTo.HasValue || date <= EffectiveTo.Value);

        public GlobalPolicyDecision? Find(string key) =>
            Decisions.FirstOrDefault(d =>
                string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

        public string? ChoiceOf(string key) => Find(key)?.DefaultChoice;
    }

    /// <summary>نتيجة فحص بوابات الحزمة قبل أي تفعيل رسمي.</summary>
    public sealed record GlobalPolicyGateReport(
        IReadOnlyList<RequiredPolicyInput> MissingInputs,
        IReadOnlyList<string> ValidationErrors)
    {
        /// <summary>
        /// التفعيل الرسمي ممنوع ما دام مدخل بشري مطلوب ناقصًا أو
        /// الحزمة غير صالحة بنيويًا. الافتراضات العالمية تفتح
        /// التشغيل الظلي/التجريبي، لا التوقيع عن المحاسب.
        /// </summary>
        public bool CanActivateOfficially =>
            MissingInputs.Count == 0 && ValidationErrors.Count == 0;
    }

    /// <summary>
    /// كتالوج نسخ حزمة السياسات: تحقق بنيوي (مفاتيح فريدة،
    /// اختيار داخل المسموح، مصدر برابط، نسخ غير متداخلة)،
    /// حلّ النسخة السارية في تاريخ، وصناعة نسخة لاحقة بتعديلات
    /// معلنة دون لمس التاريخ. منطق نقي: لا قاعدة ولا واجهة.
    /// </summary>
    public sealed class GlobalPolicyCatalog
    {
        private readonly List<GlobalPolicyPackVersion> _versions;

        public GlobalPolicyCatalog(IEnumerable<GlobalPolicyPackVersion> versions)
        {
            if (versions == null)
                throw new ArgumentNullException(nameof(versions));
            _versions = versions
                .OrderBy(v => v.EffectiveFrom)
                .ThenBy(v => v.Version)
                .ToList();
            Errors = Validate(_versions);
        }

        public IReadOnlyList<GlobalPolicyPackVersion> Versions => _versions;
        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Errors.Count == 0;

        /// <summary>النسخة السارية في التاريخ، أو null صراحة بلا رجوع لأقرب نسخة.</summary>
        public GlobalPolicyPackVersion? Resolve(DateOnly date) =>
            IsValid
                ? _versions.FirstOrDefault(v => v.IsEffectiveOn(date))
                : null;

        /// <summary>
        /// نسخة لاحقة بسريان جديد وتعديلات اختيار معلنة. النسخة
        /// السابقة تُغلق في اليوم السابق للسريان الجديد داخل
        /// الكتالوج الجديد، والكتالوج الحالي لا يتغير.
        /// </summary>
        public GlobalPolicyCatalog CreateSuccessor(
            DateOnly effectiveFrom,
            IReadOnlyDictionary<string, string> choiceOverrides,
            string changeReasonArabic,
            string? changedBy = null)
        {
            if (!IsValid)
                throw new InvalidOperationException(
                    "كتالوج السياسات غير صالح: " + string.Join(" ", Errors));
            if (_versions.Count == 0)
                throw new InvalidOperationException("لا توجد نسخة سياسات أساسية.");
            if (string.IsNullOrWhiteSpace(changeReasonArabic))
                throw new ArgumentException(
                    "سبب تغيير السياسة مطلوب ومعلن.", nameof(changeReasonArabic));

            var latest = _versions[^1];
            if (effectiveFrom <= latest.EffectiveFrom)
                throw new ArgumentException(
                    "سريان النسخة الجديدة يجب أن يكون بعد سريان آخر نسخة.",
                    nameof(effectiveFrom));

            var overrides = choiceOverrides
                ?? throw new ArgumentNullException(nameof(choiceOverrides));
            var decisions = latest.Decisions.Select(d =>
            {
                var pair = overrides.FirstOrDefault(o =>
                    string.Equals(o.Key, d.Key, StringComparison.OrdinalIgnoreCase));
                if (pair.Key == null) return d;
                if (!d.IsConfigurable)
                    throw new ArgumentException(
                        $"القرار {d.Key} غير قابل للتعديل من الإعدادات.");
                if (!d.AllowedChoices.Contains(pair.Value))
                    throw new ArgumentException(
                        $"اختيار غير مسموح للقرار {d.Key}: {pair.Value}");
                return d with { DefaultChoice = pair.Value };
            }).ToList();

            var unknown = overrides.Keys.Where(k =>
                latest.Find(k) == null).ToList();
            if (unknown.Count > 0)
                throw new ArgumentException(
                    "مفاتيح سياسة غير معروفة: " + string.Join(", ", unknown));

            var closed = _versions
                .Select(v => v == latest
                    ? v with { EffectiveTo = effectiveFrom.AddDays(-1) }
                    : v)
                .ToList();
            closed.Add(new GlobalPolicyPackVersion(
                latest.Version + 1,
                effectiveFrom,
                null,
                decisions,
                latest.RequiredInputs,
                changeReasonArabic.Trim(),
                string.IsNullOrWhiteSpace(changedBy) ? null : changedBy.Trim()));
            return new GlobalPolicyCatalog(closed);
        }

        /// <summary>
        /// فحص البوابات: المدخلات البشرية التي لم تُدخل بعد
        /// (بمفاتيحها) تبقى مانعة للتفعيل الرسمي مهما اكتملت
        /// الافتراضات العالمية.
        /// </summary>
        public GlobalPolicyGateReport CheckGates(
            DateOnly date,
            IEnumerable<string>? suppliedInputKeys)
        {
            var supplied = new HashSet<string>(
                suppliedInputKeys ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var version = Resolve(date);
            if (version == null)
                return new GlobalPolicyGateReport(
                    Array.Empty<RequiredPolicyInput>(),
                    Errors.Count > 0
                        ? Errors
                        : new[] { "لا توجد نسخة سياسات سارية في هذا التاريخ." });
            var missing = version.RequiredInputs
                .Where(i => !supplied.Contains(i.Key))
                .ToList();
            return new GlobalPolicyGateReport(missing, Errors);
        }

        private static IReadOnlyList<string> Validate(
            List<GlobalPolicyPackVersion> versions)
        {
            var errors = new List<string>();
            if (versions.Count == 0)
            {
                errors.Add("حزمة السياسات بلا نسخ.");
                return errors;
            }

            foreach (var v in versions)
            {
                if (v.Version <= 0)
                    errors.Add($"رقم نسخة غير صالح: {v.Version}.");
                if (v.EffectiveTo.HasValue && v.EffectiveTo.Value < v.EffectiveFrom)
                    errors.Add($"نسخة {v.Version}: نهاية السريان قبل بدايته.");
                if (string.IsNullOrWhiteSpace(v.ChangeReasonArabic))
                    errors.Add($"نسخة {v.Version}: سبب التغيير مطلوب.");
                if (v.Decisions.Count == 0)
                    errors.Add($"نسخة {v.Version}: بلا قرارات.");

                var dupKeys = v.Decisions
                    .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key);
                foreach (var k in dupKeys)
                    errors.Add($"نسخة {v.Version}: مفتاح قرار مكرر {k}.");

                foreach (var d in v.Decisions)
                {
                    if (string.IsNullOrWhiteSpace(d.Key)
                        || string.IsNullOrWhiteSpace(d.ArabicTitle))
                        errors.Add($"نسخة {v.Version}: قرار بلا مفتاح أو عنوان.");
                    if (!d.AllowedChoices.Contains(d.DefaultChoice))
                        errors.Add(
                            $"القرار {d.Key}: الاختيار الافتراضي خارج المسموح.");
                    if (string.IsNullOrWhiteSpace(d.SourceName)
                        || !Uri.TryCreate(d.SourceUrl, UriKind.Absolute, out var uri)
                        || uri.Scheme != Uri.UriSchemeHttps)
                        errors.Add(
                            $"القرار {d.Key}: كل افتراض عالمي يحتاج مصدرًا برابط https.");
                    if (string.IsNullOrWhiteSpace(d.RationaleArabic))
                        errors.Add($"القرار {d.Key}: مبرر الافتراض مطلوب.");
                }

                var dupInputs = v.RequiredInputs
                    .GroupBy(i => i.Key, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key);
                foreach (var k in dupInputs)
                    errors.Add($"نسخة {v.Version}: مدخل مطلوب مكرر {k}.");
            }

            for (var i = 1; i < versions.Count; i++)
            {
                var prev = versions[i - 1];
                var cur = versions[i];
                if (cur.Version <= prev.Version)
                    errors.Add("أرقام نسخ السياسات يجب أن تتزايد مع السريان.");
                if (!prev.EffectiveTo.HasValue
                    || prev.EffectiveTo.Value >= cur.EffectiveFrom)
                    errors.Add(
                        $"نسختا السياسات {prev.Version} و{cur.Version} متداخلتان في السريان.");
            }
            return errors;
        }
    }
}
