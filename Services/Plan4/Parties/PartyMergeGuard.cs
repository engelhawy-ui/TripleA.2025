
namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>سبب منع دمج طرفين.</summary>
    public enum PartyMergeBlocker
    {
        /// <summary>الطرفان سجل واحد أصلًا.</summary>
        SameParty,
        /// <summary>الناجي نفسه مدموج في طرف آخر.</summary>
        SurvivorAlreadyMerged,
        /// <summary>الممتص مدموج من قبل — لا يُدمج مرتين.</summary>
        AbsorbedAlreadyMerged,
        /// <summary>الناجي غير نشط؛ الدمج يكون في طرف حي.</summary>
        SurvivorInactive,
        /// <summary>
        /// للطرفين حركات مالية: الدمج يعيد توجيه تاريخ مالي كامل،
        /// فلا يتم إلا بخطة دمج معتمدة صريحة.
        /// </summary>
        BothHaveFinancialMovements,
        /// <summary>رقمان قوميان مختلفان: شخصان مختلفان أو خطأ إدخال يجب حسمه في الخطة.</summary>
        ConflictingNationalId,
        /// <summary>رقمان ضريبيان مختلفان: منشأتان مختلفتان أو خطأ إدخال يجب حسمه في الخطة.</summary>
        ConflictingTaxNumber,
        /// <summary>الخطة المقدمة ناقصة أو لا تخص هذين الطرفين.</summary>
        InvalidPlan
    }

    /// <summary>
    /// خطة دمج معتمدة: من وافق ومتى ولماذا، وخطوات التنفيذ، وإقرار
    /// صريح بإعادة توجيه الحركات المالية، وحسم أي تعارض في الرقم
    /// القومي/الضريبي بتسمية القيمة الباقية. بلا خطة مكتملة لا دمج
    /// لطرفين لهما حركات مالية — هذا هو الحارس الأساسي في المسار.
    /// </summary>
    public sealed record PartyMergePlan(
        string SurvivorId,
        string AbsorbedId,
        string Reason,
        string ApprovedBy,
        DateTimeOffset ApprovedAt,
        IReadOnlyList<string> Steps,
        bool AcknowledgesFinancialRepointing)
    {
        /// <summary>الرقم القومي الباقي عند تعارض الرقمين.</summary>
        public string? SurvivingNationalId { get; init; }

        /// <summary>الرقم الضريبي الباقي عند تعارض الرقمين.</summary>
        public string? SurvivingTaxNumber { get; init; }
    }

    /// <summary>حكم حارس الدمج على محاولة بعينها.</summary>
    public sealed record PartyMergeAssessment(
        bool Allowed,
        bool RequiresPlan,
        IReadOnlyList<PartyMergeBlocker> Blockers,
        IReadOnlyList<string> Warnings);

    /// <summary>نتيجة تنفيذ دمج نقي: الناجي المحدّث وشاهد الممتص.</summary>
    public sealed record PartyMergeResult(
        bool Success,
        UnifiedParty? Survivor,
        UnifiedParty? Tombstone,
        PartyMergeAssessment Assessment);

    /// <summary>
    /// حارس دمج الأطراف. القواعد:
    /// 1) لا دمج لطرف في نفسه، ولا في ناجٍ مدموج أو غير نشط، ولا
    ///    إعادة دمج ممتص سابق.
    /// 2) طرفان لهما حركات مالية معًا: ممنوع دون خطة معتمدة مكتملة
    ///    تقرّ بإعادة توجيه الحركات — الدمج هنا عملية مالية لا تجميلية.
    /// 3) تعارض الرقم القومي أو الضريبي مانع حتى تُسمّي الخطة القيمة
    ///    الباقية (وهي إحدى القيمتين القائمتين، لا قيمة ثالثة مخترعة).
    /// 4) طرف بلا حركات يُمتص في صاحب الحركات بتنبيهات فقط.
    /// التنفيذ نقي: يعيد الناجي والشاهد، والحفظ وإعادة توجيه المراجع
    /// مسؤولية المستدعي وفق خطوات الخطة.
    /// </summary>
    public static class PartyMergeGuard
    {
        public static PartyMergeAssessment Evaluate(
            UnifiedParty survivor,
            UnifiedParty absorbed,
            PartyFinancialFootprint survivorFootprint,
            PartyFinancialFootprint absorbedFootprint,
            PartyMergePlan? plan = null)
        {
            if (survivor == null)
                throw new ArgumentNullException(nameof(survivor));
            if (absorbed == null)
                throw new ArgumentNullException(nameof(absorbed));
            if (survivorFootprint == null)
                throw new ArgumentNullException(nameof(survivorFootprint));
            if (absorbedFootprint == null)
                throw new ArgumentNullException(nameof(absorbedFootprint));

            var blockers = new List<PartyMergeBlocker>();
            var warnings = new List<string>();

            if (string.Equals(survivor.Id, absorbed.Id,
                    StringComparison.Ordinal))
                blockers.Add(PartyMergeBlocker.SameParty);
            if (survivor.IsMerged)
                blockers.Add(PartyMergeBlocker.SurvivorAlreadyMerged);
            if (absorbed.IsMerged)
                blockers.Add(PartyMergeBlocker.AbsorbedAlreadyMerged);
            if (!survivor.IsActive && !survivor.IsMerged)
                blockers.Add(PartyMergeBlocker.SurvivorInactive);

            var bothHaveMovements =
                survivorFootprint.HasFinancialMovements
                && absorbedFootprint.HasFinancialMovements;
            var requiresPlan = bothHaveMovements;

            var planUsable = plan != null
                && IsPlanComplete(plan, survivor, absorbed);
            if (plan != null && !planUsable)
                blockers.Add(PartyMergeBlocker.InvalidPlan);

            if (bothHaveMovements
                && !(planUsable && plan!.AcknowledgesFinancialRepointing))
                blockers.Add(PartyMergeBlocker.BothHaveFinancialMovements);

            if (HasConflict(survivor.NationalId, absorbed.NationalId,
                    PartyIdentifiers.NormalizeNationalId)
                && !ResolvesConflict(planUsable ? plan!.SurvivingNationalId : null,
                    survivor.NationalId, absorbed.NationalId,
                    PartyIdentifiers.NormalizeNationalId))
                blockers.Add(PartyMergeBlocker.ConflictingNationalId);

            if (HasConflict(survivor.TaxNumber, absorbed.TaxNumber,
                    PartyIdentifiers.NormalizeTaxNumber)
                && !ResolvesConflict(planUsable ? plan!.SurvivingTaxNumber : null,
                    survivor.TaxNumber, absorbed.TaxNumber,
                    PartyIdentifiers.NormalizeTaxNumber))
                blockers.Add(PartyMergeBlocker.ConflictingTaxNumber);

            if (absorbedFootprint.HasAnyReferences && !bothHaveMovements)
                warnings.Add(
                    "للطرف الممتص مرجعية (حركات أو عقود) ستُعاد توجيهها إلى الناجي.");
            if (absorbedFootprint.OpenBalance != 0m)
                warnings.Add(
                    "للطرف الممتص رصيد مفتوح سينتقل إلى الناجي — تحقق من الرصيد قبل الدمج وبعده.");
            var addedRoles = absorbed.Roles & ~survivor.Roles;
            if (addedRoles != PartyRole.None)
                warnings.Add("سيكتسب الناجي أدوارًا جديدة: "
                    + string.Join("، ", PartyRoles.Labels(addedRoles)));
            if (!string.Equals(survivor.DisplayName.Trim(),
                    absorbed.DisplayName.Trim(), StringComparison.Ordinal))
                warnings.Add("اسما الطرفين مختلفان — سيبقى اسم الناجي: "
                    + survivor.DisplayName);
            if (survivor.NationalId == null && absorbed.NationalId != null)
                warnings.Add("سيتبنى الناجي الرقم القومي من الطرف الممتص.");
            if (survivor.TaxNumber == null && absorbed.TaxNumber != null)
                warnings.Add("سيتبنى الناجي الرقم الضريبي من الطرف الممتص.");

            return new PartyMergeAssessment(
                blockers.Count == 0, requiresPlan, blockers, warnings);
        }

        /// <summary>
        /// خطوات الدمج الإلزامية التي تُبنى عليها الخطة: نسخة احتياطية،
        /// إعادة توجيه المراجع، توحيد الأدوار والبيانات، شاهد للممتص،
        /// قيد تدقيق، ومطابقة أرصدة قبل/بعد.
        /// </summary>
        public static IReadOnlyList<string> BuildRequiredSteps(
            UnifiedParty survivor,
            UnifiedParty absorbed,
            PartyFinancialFootprint survivorFootprint,
            PartyFinancialFootprint absorbedFootprint)
        {
            var steps = new List<string>
            {
                "نسخة احتياطية من قاعدة البيانات قبل الدمج.",
                "تسجيل أرصدة الطرفين قبل الدمج للمطابقة بعده."
            };
            if (absorbedFootprint.TransactionCount > 0)
                steps.Add("إعادة توجيه حركات الطرف الممتص المالية ("
                    + absorbedFootprint.TransactionCount
                    + ") إلى الناجي دون تغيير مبالغها أو تواريخها.");
            if (absorbedFootprint.ContractCount > 0)
                steps.Add("إعادة توجيه عقود الطرف الممتص ("
                    + absorbedFootprint.ContractCount + ") إلى الناجي.");
            steps.Add("توحيد الأدوار وأرقام الهاتف والمعرّفات في الناجي ("
                + survivor.DisplayName + ") دون فقد من الممتص ("
                + absorbed.DisplayName + ").");
            steps.Add("تحويل الممتص إلى شاهد غير نشط يشير إلى الناجي — لا حذف.");
            steps.Add("قيد تدقيق بالدمج: الطرفان والسبب والمعتمِد والتاريخ.");
            steps.Add("مطابقة رصيد الناجي بعد الدمج مع مجموع رصيدي الطرفين قبله.");
            return steps;
        }

        /// <summary>
        /// تنفيذ الدمج نقيًا إن أجازه الحارس: الناجي باتحاد الأدوار
        /// والهواتف وتبنّي المعرّفات الناقصة، والممتص شاهدًا غير نشط.
        /// عند المنع لا يُنتج أي طرف معدَّل.
        /// </summary>
        public static PartyMergeResult ApplyMerge(
            UnifiedParty survivor,
            UnifiedParty absorbed,
            PartyFinancialFootprint survivorFootprint,
            PartyFinancialFootprint absorbedFootprint,
            PartyMergePlan? plan = null)
        {
            var assessment = Evaluate(survivor, absorbed,
                survivorFootprint, absorbedFootprint, plan);
            if (!assessment.Allowed)
                return new PartyMergeResult(false, null, null, assessment);

            var mergedSurvivor = survivor with
            {
                Roles = PartyRoles.Union(survivor.Roles, absorbed.Roles),
                Phones = UnionPhones(survivor.Phones, absorbed.Phones),
                LegalName = survivor.LegalName ?? absorbed.LegalName,
                NationalId = plan?.SurvivingNationalId
                    ?? survivor.NationalId ?? absorbed.NationalId,
                TaxNumber = plan?.SurvivingTaxNumber
                    ?? survivor.TaxNumber ?? absorbed.TaxNumber,
                Email = survivor.Email ?? absorbed.Email
            };
            var tombstone = absorbed with
            {
                IsActive = false,
                MergedIntoId = survivor.Id
            };
            return new PartyMergeResult(
                true, mergedSurvivor, tombstone, assessment);
        }

        private static bool IsPlanComplete(
            PartyMergePlan plan, UnifiedParty survivor, UnifiedParty absorbed)
        {
            if (!string.Equals(plan.SurvivorId, survivor.Id,
                    StringComparison.Ordinal)
                || !string.Equals(plan.AbsorbedId, absorbed.Id,
                    StringComparison.Ordinal))
                return false;
            if (string.IsNullOrWhiteSpace(plan.Reason)
                || string.IsNullOrWhiteSpace(plan.ApprovedBy))
                return false;
            if (plan.Steps == null || plan.Steps.Count == 0)
                return false;
            foreach (var step in plan.Steps)
            {
                if (string.IsNullOrWhiteSpace(step))
                    return false;
            }
            return true;
        }

        private static bool HasConflict(
            string? first, string? second,
            Func<string?, string?> normalize)
        {
            var a = normalize(first);
            var b = normalize(second);
            return a != null && b != null
                && !string.Equals(a, b, StringComparison.Ordinal);
        }

        private static bool ResolvesConflict(
            string? surviving, string? first, string? second,
            Func<string?, string?> normalize)
        {
            var chosen = normalize(surviving);
            if (chosen == null)
                return false;
            return string.Equals(chosen, normalize(first),
                       StringComparison.Ordinal)
                   || string.Equals(chosen, normalize(second),
                       StringComparison.Ordinal);
        }

        private static IReadOnlyList<string> UnionPhones(
            IReadOnlyList<string> first, IReadOnlyList<string> second)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var phone in first)
            {
                var key = PartyIdentifiers.NormalizePhone(phone) ?? phone;
                if (seen.Add(key))
                    result.Add(phone);
            }
            foreach (var phone in second)
            {
                var key = PartyIdentifiers.NormalizePhone(phone) ?? phone;
                if (seen.Add(key))
                    result.Add(phone);
            }
            return result;
        }
    }
}
