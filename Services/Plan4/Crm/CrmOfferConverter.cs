
namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>
    /// تحويل عرض سعر مقبول إلى بيانات عقد (خطة 4، مسار 4/20).
    /// قاعدة صارمة: لا رقم يُخترع. الكمية وسعر الوحدة والخصم
    /// والضريبة والعملة ورقم العقد وتاريخ البدء تُنسخ كما أُدخلت
    /// أو تبقى فارغة وتُذكر في النواقص؛ الفراغ لا يصير صفرًا،
    /// ورقم العقد لا يُولَّد، وتاريخ البدء لا يُؤخذ من اليوم.
    /// الحساب الوحيد المسموح اشتقاق ظاهر: إجمالي بند من كميته
    /// وسعره، ومجاميع من البنود والخصم والضريبة المُدخلة، كل
    /// خطوة مقرّبة لخانتين عشريتين بعيدًا عن الصفر. لا حفظ هنا
    /// ولا تغيير لحالة العرض؛ وسمه «محوّل» مسؤولية المستدعي
    /// بعد إنشاء العقد فعلًا.
    /// </summary>
    public static class CrmOfferConverter
    {
        private static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static string StatusLabel(CrmOfferStatus status) =>
            status switch
            {
                CrmOfferStatus.Draft => "مسودة",
                CrmOfferStatus.Sent => "مُرسل",
                CrmOfferStatus.Accepted => "مقبول",
                CrmOfferStatus.Rejected => "مرفوض",
                CrmOfferStatus.Expired => "منتهي الصلاحية",
                CrmOfferStatus.Converted => "محوّل إلى عقد",
                _ => "غير معروفة"
            };

        /// <summary>
        /// أخطاء بنيوية في العرض تمنع أي حساب موثوق (قيم سالبة أو
        /// نسب خارج المدى أو تواريخ مقلوبة)، بالعربية. النواقص
        /// ليست أخطاء هنا؛ تُجمع عند التحويل.
        /// </summary>
        public static IReadOnlyList<string> Validate(CrmOffer offer)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(offer.Id))
                errors.Add("معرف عرض السعر مطلوب.");
            if (!Enum.IsDefined(offer.Status))
                errors.Add("حالة عرض السعر غير معروفة.");
            if (offer.IssueDate is { } issue
                && offer.ValidUntil is { } valid
                && valid < issue)
                errors.Add("نهاية صلاحية العرض لا تسبق تاريخ إصداره.");
            foreach (var line in offer.Lines)
            {
                if (line.Quantity is <= 0m)
                    errors.Add("كمية كل بند أكبر من صفر إن أُدخلت.");
                if (line.UnitPrice is < 0m)
                    errors.Add("سعر الوحدة لا يكون سالبًا.");
            }
            if (offer.DiscountPercent is { } discountPercent
                && (discountPercent < 0m || discountPercent > 100m))
                errors.Add("نسبة الخصم بين صفر و100 بالمئة.");
            if (offer.DiscountAmount is < 0m)
                errors.Add("مبلغ الخصم لا يكون سالبًا.");
            if (offer.TaxPercent is { } taxPercent
                && (taxPercent < 0m || taxPercent > 100m))
                errors.Add("نسبة الضريبة بين صفر و100 بالمئة.");
            return errors;
        }

        /// <summary>
        /// تحويل عرض مقبول إلى بيانات عقد. رقم العقد وتاريخ البدء
        /// يعطيهما المستدعي أو يبقيان فارغين في النواقص. النتيجة
        /// كاملة فقط إن خلت النواقص والأسباب معًا.
        /// </summary>
        public static CrmOfferConversionResult ConvertToContractData(
            CrmOffer offer,
            string? contractNumber = null,
            DateOnly? startDate = null) =>
            ConvertToContractData(offer, null, contractNumber, startDate);

        /// <summary>
        /// التحويل نفسه مع فرصة مرتبطة للتحقق من التطابق: اختلاف
        /// معرف الفرصة أو اسم العميل بين العرض والفرصة سبب مانع،
        /// فلا تُنسخ بيانات عميل على عقد عميل آخر.
        /// </summary>
        public static CrmOfferConversionResult ConvertToContractData(
            CrmOffer offer,
            CrmOpportunity? opportunity,
            string? contractNumber = null,
            DateOnly? startDate = null)
        {
            var reasons = new List<string>(Validate(offer));
            if (offer.Status == CrmOfferStatus.Converted)
                reasons.Add("عرض السعر محوّل إلى عقد من قبل.");
            else if (offer.Status != CrmOfferStatus.Accepted)
                reasons.Add(
                    "لا يُحوَّل إلى عقد إلا عرض مقبول، وحالته «"
                    + StatusLabel(offer.Status) + "».");
            if (opportunity is not null)
            {
                if (offer.OpportunityId is { } linkedId
                    && !string.Equals(
                        linkedId, opportunity.Id,
                        StringComparison.Ordinal))
                    reasons.Add(
                        "العرض مرتبط بفرصة أخرى غير المعطاة.");
                if (!string.IsNullOrWhiteSpace(offer.ClientName)
                    && !string.Equals(
                        offer.ClientName.Trim(),
                        opportunity.ClientName.Trim(),
                        StringComparison.Ordinal))
                    reasons.Add(
                        "اسم العميل في العرض يختلف عنه في الفرصة.");
            }
            if (reasons.Count > 0)
                return new CrmOfferConversionResult(
                    false, null,
                    Array.Empty<string>(), reasons);

            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(contractNumber))
                missing.Add("رقم العقد");
            if (startDate is null)
                missing.Add("تاريخ بدء العقد");
            if (string.IsNullOrWhiteSpace(offer.ClientName))
                missing.Add("اسم العميل");
            if (string.IsNullOrWhiteSpace(offer.Currency))
                missing.Add("العملة");
            if (offer.Lines.Count == 0)
                missing.Add("بنود العرض");

            var lines = new List<CrmContractLine>();
            for (var i = 0; i < offer.Lines.Count; i++)
            {
                var line = offer.Lines[i];
                var label = "البند " + (i + 1);
                if (string.IsNullOrWhiteSpace(line.Description))
                    missing.Add(label + ": الوصف");
                if (line.Quantity is null)
                    missing.Add(label + ": الكمية");
                if (string.IsNullOrWhiteSpace(line.Unit))
                    missing.Add(label + ": الوحدة");
                if (line.UnitPrice is null)
                    missing.Add(label + ": سعر الوحدة");
                lines.Add(new CrmContractLine(
                    line.Description,
                    line.Quantity,
                    line.Unit,
                    line.UnitPrice,
                    line.Quantity is { } quantity
                        && line.UnitPrice is { } unitPrice
                        ? Round(quantity * unitPrice)
                        : null));
            }

            decimal? subtotal = lines.Count > 0
                && lines.All(l => l.LineTotal is not null)
                ? Round(lines.Sum(l => l.LineTotal!.Value))
                : null;

            // الخصم: نسبة و/أو مبلغ كما أُدخلا. غيابهما معًا يعني
            // «غير محدد» لا «لا خصم»، فلا يُفترض صفر.
            decimal? discountTotal = null;
            if (offer.DiscountPercent is null
                && offer.DiscountAmount is null)
            {
                missing.Add("الخصم (صفر صريح إن لم يوجد خصم)");
            }
            else if (subtotal is { } knownSubtotal)
            {
                var percentPart = offer.DiscountPercent is { } percent
                    ? Round(knownSubtotal * percent / 100m)
                    : 0m;
                var amountPart = offer.DiscountAmount ?? 0m;
                discountTotal = Round(percentPart + amountPart);
                if (discountTotal > knownSubtotal)
                {
                    return new CrmOfferConversionResult(
                        false, null, missing,
                        new[]
                        {
                            "الخصم المُدخل أكبر من مجموع البنود، "
                            + "فلا يُقصّ صامتًا إلى المجموع."
                        });
                }
            }

            decimal? net = subtotal is { } sub
                && discountTotal is { } discount
                ? Round(sub - discount)
                : null;

            decimal? taxAmount = null;
            if (offer.TaxPercent is null)
            {
                missing.Add("الضريبة (صفر صريح إن لم توجد ضريبة)");
            }
            else if (net is { } knownNet)
            {
                taxAmount = Round(
                    knownNet * offer.TaxPercent.Value / 100m);
            }

            decimal? total = net is { } finalNet
                && taxAmount is { } finalTax
                ? Round(finalNet + finalTax)
                : null;

            var draft = new CrmContractDraft(
                string.IsNullOrWhiteSpace(contractNumber)
                    ? null
                    : contractNumber.Trim(),
                string.IsNullOrWhiteSpace(offer.ClientName)
                    ? null
                    : offer.ClientName.Trim(),
                offer.Id,
                offer.Number,
                offer.OpportunityId,
                startDate,
                string.IsNullOrWhiteSpace(offer.Currency)
                    ? null
                    : offer.Currency.Trim(),
                lines,
                subtotal,
                discountTotal,
                net,
                taxAmount,
                total,
                offer.Terms);
            return new CrmOfferConversionResult(
                missing.Count == 0,
                draft,
                missing,
                Array.Empty<string>());
        }
    }
}
