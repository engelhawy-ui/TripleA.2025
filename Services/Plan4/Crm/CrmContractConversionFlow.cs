using SimpleAccountingAppNew.Services.Plan4.Activities;

namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>
    /// خطة 4 — مهمة 71: فرصة CRM حتى عقد بلا إعادة إدخال،
    /// مع أنشطة. التحويل القائم (CrmOfferConverter) ينسخ
    /// بنود العرض المقبول إلى بيانات عقد؛ هذه الطبقة تكمل
    /// السلسلة تشغيليًا: اسم العميل والعملة وربط الفرصة
    /// تُستكمل من الفرصة نفسها إن غابت من العرض (لا يُطلب
    /// من المستخدم إعادة كتابتها ولا تُخترع من خارج
    /// السجلين)، ولا تُغلق الفرصة «مكسبًا» ولا يُوسم العرض
    /// «محوّلًا» إلا إذا اكتملت بيانات العقد فعلًا؛ عند
    /// النقص ترجع المسودة ونواقصها والسجلان كما هما.
    ///
    /// كل انتقال ينتج سطر نشاط نواة (RecordActivityEntry)
    /// بمعرّف حتمي مشتق من الفرصة/العرض/العقد، فإعادة
    /// الحفظ أو إعادة المحاولة لا تكرر النشاط في مخزن
    /// الأنشطة الإلحاقي. الفاعل ووقت الحدوث مدخلان صريحان
    /// من المستدعي. المتابعات المفتوحة لا تُغلق صامتًا
    /// بالتحويل؛ ترجع للمراجعة كما هي.
    /// لا حفظ هنا: المستدعي يكتب السجلين المحدّثين
    /// والأنشطة والعقد في معاملة واحدة.
    /// </summary>
    public sealed record CrmContractConversionFlowResult(
        bool IsComplete,
        bool AlreadyConverted,
        CrmContractDraft? Draft,
        string? ContractTitle,
        CrmOpportunity Opportunity,
        CrmOffer Offer,
        IReadOnlyList<RecordActivityEntry> Activities,
        IReadOnlyList<CrmFollowUp> OpenFollowUpsToReview,
        IReadOnlyList<string> MissingFields,
        IReadOnlyList<string> Reasons);

    /// <summary>نتيجة نقل مرحلة مع نشاطها الجاهز للحفظ معها.</summary>
    public sealed record CrmStageChangeResult(
        bool Success,
        CrmOpportunity Opportunity,
        RecordActivityEntry? Activity,
        string? Error);

    public static class CrmContractConversionFlow
    {
        public static RecordRef OpportunityRef(string opportunityId) =>
            new("CrmOpportunity", opportunityId);

        public static RecordRef OfferRef(string offerId) =>
            new("CrmOffer", offerId);

        public static RecordRef ContractRef(string contractNumber) =>
            new("Contract", contractNumber);

        /// <summary>
        /// نقل مرحلة فرصة مع سطر نشاط حتمي؛ الانتقال الممنوع
        /// (خروج من مغلقة بلا إعادة فتح) يرجع الفرصة كما هي
        /// وبلا نشاط، فلا يُسجَّل حدث لم يحدث.
        /// </summary>
        public static CrmStageChangeResult ChangeStage(
            CrmOpportunity opportunity, CrmStage toStage, bool reopen,
            string actor, DateTime occurredAtUtc, string? reason = null)
        {
            if (opportunity == null)
                throw new ArgumentNullException(nameof(opportunity));
            RequireActor(actor);
            var moved = CrmPipelineLogic.Transition(
                opportunity, toStage, reopen, out string? error);
            if (moved == null)
                return new CrmStageChangeResult(
                    false, opportunity, null, error);
            if (moved.Stage == opportunity.Stage)
                return new CrmStageChangeResult(
                    true, opportunity, null, null);

            var updated = moved with
            {
                LastActivityDate =
                    DateOnly.FromDateTime(occurredAtUtc),
                NextFollowUpDate =
                    CrmPipelineLogic.IsOpen(moved)
                        ? moved.NextFollowUpDate
                        : null
            };
            var activity = new RecordActivityEntry(
                $"crm:{opportunity.Id}:stage:"
                + $"{(int)opportunity.Stage}-{(int)toStage}:"
                + occurredAtUtc.ToUniversalTime()
                    .ToString("yyyyMMddHHmmss"),
                OpportunityRef(opportunity.Id),
                RecordActivityKind.StatusChanged,
                occurredAtUtc, actor,
                "نُقلت الفرصة من «"
                + CrmPipelineLogic.StageLabel(opportunity.Stage)
                + "» إلى «"
                + CrmPipelineLogic.StageLabel(toStage) + "».",
                details: string.IsNullOrWhiteSpace(reason)
                    ? null
                    : reason.Trim(),
                correlationId: opportunity.Id);
            return new CrmStageChangeResult(
                true, updated, activity, null);
        }

        /// <summary>
        /// تحويل عرض مقبول مرتبط بفرصة إلى عقد مكتمل البيانات:
        /// يكمل العميل/العملة/الربط من الفرصة، ويتحقق عبر
        /// المحوّل القائم، وعند الاكتمال فقط يغلق الفرصة
        /// مكسبًا ويوسم العرض محوّلًا وينتج أنشطة الفرصة
        /// والعرض والعقد. إعادة التحويل بعقد محوّل سابقًا
        /// ومرجعه المعروف ترجع AlreadyConverted بلا أنشطة
        /// جديدة وبلا عقد ثانٍ.
        /// </summary>
        public static CrmContractConversionFlowResult ConvertToContract(
            CrmOpportunity opportunity, CrmOffer offer,
            string? contractNumber, DateOnly? startDate,
            string actor, DateTime occurredAtUtc,
            string? alreadyConvertedContractRef = null,
            IReadOnlyList<CrmFollowUp>? followUps = null)
        {
            if (opportunity == null)
                throw new ArgumentNullException(nameof(opportunity));
            if (offer == null)
                throw new ArgumentNullException(nameof(offer));
            RequireActor(actor);

            var openFollowUps = (followUps
                    ?? Array.Empty<CrmFollowUp>())
                .Where(f => f != null
                    && string.Equals(f.OpportunityId, opportunity.Id,
                        StringComparison.Ordinal)
                    && !f.IsCompleted)
                .OrderBy(f => f.DueDate)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .ToList();

            CrmContractConversionFlowResult Fail(
                IReadOnlyList<string> reasons,
                CrmContractDraft? draft = null,
                IReadOnlyList<string>? missing = null) => new(
                    false, false, draft, opportunity.Title,
                    opportunity, offer,
                    Array.Empty<RecordActivityEntry>(),
                    openFollowUps,
                    missing ?? Array.Empty<string>(), reasons);

            var validation = CrmPipelineLogic.Validate(opportunity)
                .ToList();
            if (validation.Count > 0)
                return Fail(validation);
            if (opportunity.Stage == CrmStage.Lost)
                return Fail(new[]
                {
                    "الفرصة مغلقة خسارة؛ أعد فتحها صراحة قبل "
                    + "تحويل عرضها إلى عقد."
                });

            if (offer.Status == CrmOfferStatus.Converted)
            {
                string? known = Clean(alreadyConvertedContractRef);
                string? requested = Clean(contractNumber);
                if (known != null
                    && (requested == null
                        || string.Equals(known, requested,
                            StringComparison.Ordinal)))
                    return new CrmContractConversionFlowResult(
                        true, true, null, opportunity.Title,
                        opportunity, offer,
                        Array.Empty<RecordActivityEntry>(),
                        openFollowUps,
                        Array.Empty<string>(),
                        Array.Empty<string>());
                return Fail(new[]
                {
                    known == null
                        ? "العرض موسوم محوّلًا إلى عقد لكن مرجع "
                          + "العقد السابق غير معطى؛ لا يُنشأ عقد "
                          + "ثانٍ تخمينًا."
                        : "العرض محوّل سابقًا إلى العقد «" + known
                          + "» لا إلى «" + requested + "»."
                });
            }

            if (Clean(offer.Currency) is { } offerCurrency
                && Clean(opportunity.Currency) is { } oppCurrency
                && !string.Equals(offerCurrency, oppCurrency,
                    StringComparison.OrdinalIgnoreCase))
                return Fail(new[]
                {
                    "عملة العرض «" + offerCurrency
                    + "» تختلف عن عملة الفرصة «" + oppCurrency
                    + "»؛ لا يُنشأ عقد بعملة ملتبسة."
                });

            // استكمال بلا إعادة إدخال: ما غاب من العرض ويوجد
            // في فرصته يُنسخ منها، وما اختلف يبقى كما هو
            // ليوقفه فحص التطابق في المحوّل.
            var completedOffer = offer with
            {
                OpportunityId = Clean(offer.OpportunityId)
                    ?? opportunity.Id,
                ClientName = Clean(offer.ClientName)
                    ?? opportunity.ClientName,
                Currency = Clean(offer.Currency)
                    ?? Clean(opportunity.Currency)
            };

            var conversion = CrmOfferConverter.ConvertToContractData(
                completedOffer, opportunity, contractNumber, startDate);
            if (conversion.Reasons.Count > 0)
                return Fail(conversion.Reasons);
            if (!conversion.IsComplete || conversion.Draft == null)
                return Fail(
                    Array.Empty<string>(), conversion.Draft,
                    conversion.MissingFields);

            var draft = conversion.Draft;
            string number = draft.ContractNumber!;
            var conversionDate = DateOnly.FromDateTime(occurredAtUtc);
            var updatedOpportunity = opportunity with
            {
                Stage = CrmStage.Won,
                NextFollowUpDate = null,
                LastActivityDate = conversionDate
            };
            var updatedOffer = completedOffer with
            {
                Status = CrmOfferStatus.Converted
            };

            string correlation = offer.Id;
            var activities = new List<RecordActivityEntry>
            {
                new(
                    $"crm:{opportunity.Id}:won:{offer.Id}",
                    OpportunityRef(opportunity.Id),
                    RecordActivityKind.StatusChanged,
                    occurredAtUtc, actor,
                    "أُغلقت الفرصة مكسبًا بتحويل العرض "
                    + (Clean(offer.Number) is { } offerNumber
                        ? "«" + offerNumber + "» "
                        : string.Empty)
                    + "إلى العقد «" + number + "».",
                    details: draft.TotalAmount is { } total
                        ? "إجمالي العقد المنسوخ من العرض: "
                          + total.ToString("0.00")
                          + (draft.Currency is { } currency
                              ? " " + currency
                              : string.Empty)
                          + "."
                        : null,
                    correlationId: correlation),
                new(
                    $"crm:{offer.Id}:converted:{number}",
                    OfferRef(offer.Id),
                    RecordActivityKind.StatusChanged,
                    occurredAtUtc, actor,
                    "حُوّل عرض السعر المقبول إلى العقد «"
                    + number + "» دون إعادة إدخال بنوده.",
                    correlationId: correlation),
                new(
                    $"crm:contract:{number}:created-from:{offer.Id}",
                    ContractRef(number),
                    RecordActivityKind.Created,
                    occurredAtUtc, actor,
                    "أُنشئ العقد «" + number + "» من فرصة CRM «"
                    + opportunity.Title + "» وعرضها المقبول.",
                    details: "العميل: " + draft.ClientName
                        + "؛ البنود منسوخة من العرض كما هي.",
                    correlationId: correlation)
            };

            return new CrmContractConversionFlowResult(
                true, false, draft, opportunity.Title,
                updatedOpportunity, updatedOffer, activities,
                openFollowUps, Array.Empty<string>(),
                Array.Empty<string>());
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static void RequireActor(string actor)
        {
            if (string.IsNullOrWhiteSpace(actor))
                throw new ArgumentException(
                    "فاعل النشاط مطلوب صراحة؛ لا نشاط مجهول الفاعل.",
                    nameof(actor));
        }
    }
}
