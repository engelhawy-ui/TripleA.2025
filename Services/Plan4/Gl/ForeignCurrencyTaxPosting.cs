using System.Globalization;
using SimpleAccountingAppNew.Services.Plan4.Tax;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 53: عملات أجنبية وضرائب داخل GL قيودًا
    /// لا تقارير جانبية.
    ///
    /// عملات: الاعتراف الأول بسعر تاريخه، وعند التسوية
    /// النقدية الفرق بين سعر التسوية وسعر الاعتراف فرق
    /// محقق (ربح 4106/خسارة 5111) في قيد مستقل مرتبط
    /// بمستند التسوية، وإعادة تقييم البنود النقدية شهريًا
    /// بسعر الإقفال قيدٌ بتاريخ آخر يوم في الشهر يُعكس أول
    /// الشهر التالي إن اختير الأسلوب مصرّحًا. إن بقيت
    /// إعادة التقييم في القيمة الدفترية (لا عكس) فالتسوية
    /// تقاس مقابل تلك القيمة الدفترية للجزء المسوّى
    /// (RealizedDifferenceFromCarrying) لا مقابل سعر
    /// الاعتراف الأصلي، وإلا حُسب فرق إعادة التقييم مرتين.
    /// كل الأسعار مدخلة صراحة من المستدعي ومرجع مصدرها
    /// اختياري يُسجَّل في وصف القيد إن مُرّر (إلزامه قرار
    /// محاسب، مهمة 4)؛ لا سعر مخترع ولا جلب شبكي هنا،
    /// والتقريب AwayFromZero لمنزلتين والفرق هو فرق
    /// القيمتين المقرّبتين فيتوازن القيد دائمًا. التسوية
    /// الجزئية/المتكررة على المستند نفسه تمرّر مرجع حدث
    /// مميزًا فيدخل معرّف القيد ولا يصطدم بالسابقة.
    ///
    /// ضرائب: الكود المؤرخ يُحلّ من TaxCodeCatalog بتاريخ
    /// المستند (لا نسبة افتراضية)، والمبلغ ينعكس قيدًا:
    /// مخرجات قيمة مضافة دائن 2109، مدخلات قابلة للخصم
    /// مدين 1112، خصم منبع دائن 2110 — والحسابات قابلة
    /// للتصريح بغيرها من المحاسب. الوعاء هنا خالص من
    /// الضريبة؛ الشامل يُستخرج أولًا بـ TaxCalculator.
    /// مطابقة الفترة مع GL قائمة في TaxGlReconciliation.
    /// </summary>
    public sealed record FxPostingResult(
        GlJournalEntry? Entry,
        decimal RecognizedEgp,
        decimal SettlementEgp,
        decimal DifferenceEgp,
        IReadOnlyList<string> Errors)
    {
        public bool Success => Entry is not null && Errors.Count == 0;
    }

    public sealed record TaxPostingResult(
        GlJournalEntry? Entry,
        DatedTaxCode? TaxCode,
        decimal TaxAmount,
        IReadOnlyList<string> Errors)
    {
        public bool Success => Entry is not null && Errors.Count == 0;
    }

    /// <summary>
    /// جانب البند النقدي الأجنبي: أصل (ذمة عميل/نقد) ارتفاع
    /// سعره ربح، والتزام (ذمة مورد) ارتفاع سعره خسارة.
    /// التصريح به إلزامي معنويًا؛ الافتراضي أصل توافقًا مع
    /// المستدعين القائمين، وذمة المورد تمرّر Liability صراحة.
    /// </summary>
    public enum FxMonetarySide
    {
        Asset,
        Liability
    }

    public static class ForeignCurrencyTaxPosting
    {
        public const string FxGainAccount = "4106";
        public const string FxLossAccount = "5111";
        public const string VatOutputAccount = "2109";
        public const string VatInputAccount = "1112";
        public const string WithholdingAccount = "2110";

        // حدّا التخزين في Models/Plan4/GlEntities.cs
        // (EntryNumber/Description)؛ تجاوزهما خطأ معلن هنا
        // لا فشل حفظ غامض على PostgreSQL لاحقًا.
        private const int MaxEntryIdLength = 64;
        private const int MaxDescriptionLength = 500;

        private static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static string Num(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Rate(decimal value) =>
            value.ToString("0.##########",
                CultureInfo.InvariantCulture);

        private static string NormalizeCurrency(string? code) =>
            (code ?? string.Empty).Trim().ToUpperInvariant();

        private static bool IsIsoCurrency(string code) =>
            code.Length == 3
            && code.All(c => c is >= 'A' and <= 'Z');

        /// <summary>حاصل مقرّب أو خطأ فيض معلن، لا استثناء.</summary>
        private static bool TryRoundProduct(
            decimal a, decimal b, out decimal result)
        {
            try
            {
                result = Round2(a * b);
                return true;
            }
            catch (OverflowException)
            {
                result = 0m;
                return false;
            }
        }

        private static string WithOccurrence(
            string id, string? occurrenceRef) =>
            string.IsNullOrWhiteSpace(occurrenceRef)
                ? id
                : id + "-" + occurrenceRef.Trim();

        private static string WithRateSource(
            string description, string? rateSourceRef) =>
            string.IsNullOrWhiteSpace(rateSourceRef)
                ? description
                : description + "؛ مصدر السعر: "
                    + rateSourceRef.Trim();

        private static List<string> LengthErrors(
            string id, string description)
        {
            var errors = new List<string>();
            if (id.Length > MaxEntryIdLength)
                errors.Add(
                    "معرّف القيد أطول من " + MaxEntryIdLength
                    + " حرفًا (حد التخزين)؛ اختصر مرجع المستند"
                    + "/الحدث: " + id);
            if (description.Length > MaxDescriptionLength)
                errors.Add(
                    "وصف القيد أطول من " + MaxDescriptionLength
                    + " حرف (حد التخزين)؛ اختصر مرجع المصدر.");
            return errors;
        }

        /// <summary>
        /// فرق عملة محقق عند تسوية بند نقدي (ذمة عميل/مورد
        /// أو نقد أجنبي): إشارة الربح/الخسارة بحسب جانب
        /// البند مصرّحًا (أصل/التزام)، والمقابل حساب البند
        /// النقدي نفسه بأبعاده. فرق صفري = لا قيد ونجاح صريح.
        /// </summary>
        public static FxPostingResult RealizedDifference(
            GlChartOfAccounts chart,
            string sourceRef,
            DateOnly settlementDate,
            string currencyCode,
            decimal foreignAmount,
            decimal recognitionRateToEgp,
            decimal settlementRateToEgp,
            string monetaryAccountCode,
            GlDimensions? monetaryDimensions = null,
            GlDimensions? officeDimensions = null,
            FxMonetarySide side = FxMonetarySide.Asset,
            string? occurrenceRef = null,
            string? rateSourceRef = null)
        {
            var errors = ValidateFx(
                chart, sourceRef, currencyCode, foreignAmount,
                recognitionRateToEgp, settlementRateToEgp,
                monetaryAccountCode, side);
            bool okRecognized = TryRoundProduct(
                foreignAmount, recognitionRateToEgp,
                out decimal recognized);
            bool okSettlement = TryRoundProduct(
                foreignAmount, settlementRateToEgp,
                out decimal settlement);
            if (!okRecognized || !okSettlement)
                errors.Add(
                    "المبلغ الأجنبي أو سعر الصرف أكبر من أن "
                    + "يُحسب معادله بالجنيه؛ راجعهما.");
            decimal difference = settlement - recognized;
            if (errors.Count > 0)
                return new FxPostingResult(
                    null, recognized, settlement, difference, errors);
            if (difference == 0m)
                return new FxPostingResult(
                    null, recognized, settlement, 0m,
                    Array.Empty<string>());

            var office = officeDimensions
                ?? new GlDimensions(CostCenterRef: "المكتب");
            string id = WithOccurrence(
                "FX-REAL-" + sourceRef.Trim(), occurrenceRef);
            string description = WithRateSource(
                "فرق عملة محقق " + NormalizeCurrency(currencyCode)
                + " عند تسوية " + sourceRef.Trim()
                + ": " + Num(foreignAmount) + "×"
                + Rate(recognitionRateToEgp) + "→"
                + Rate(settlementRateToEgp),
                rateSourceRef);
            var lines = FxLines(
                monetaryAccountCode.Trim(), difference, side,
                monetaryDimensions, office);
            return BuildEntry(chart, id, settlementDate,
                description, lines, recognized, settlement,
                difference);
        }

        /// <summary>
        /// فرق محقق مقابل القيمة الدفترية الحالية للجزء
        /// المسوّى (بعد إعادة تقييم بقيت في الدفاتر بلا
        /// عكس، أو تسوية جزئية بقيمة دفترية مخصصة للجزء):
        /// الفرق = أجنبي × سعر التسوية − القيمة الدفترية.
        /// قياسه بسعر الاعتراف الأصلي بعد إعادة تقييم غير
        /// معكوسة يحسب فرق إعادة التقييم مرتين.
        /// </summary>
        public static FxPostingResult
            RealizedDifferenceFromCarrying(
                GlChartOfAccounts chart,
                string sourceRef,
                DateOnly settlementDate,
                string currencyCode,
                decimal foreignAmount,
                decimal carryingEgp,
                decimal settlementRateToEgp,
                string monetaryAccountCode,
                GlDimensions? monetaryDimensions = null,
                GlDimensions? officeDimensions = null,
                FxMonetarySide side = FxMonetarySide.Asset,
                string? occurrenceRef = null,
                string? rateSourceRef = null)
        {
            var errors = ValidateFx(
                chart, sourceRef, currencyCode, foreignAmount,
                1m, settlementRateToEgp, monetaryAccountCode,
                side);
            if (carryingEgp < 0m
                || carryingEgp != Round2(carryingEgp))
                errors.Add(
                    "القيمة الدفترية للجزء المسوّى سالبة أو "
                    + "بأكثر من منزلتين؛ لا تسوية على أساس غامض.");
            if (!TryRoundProduct(
                    foreignAmount, settlementRateToEgp,
                    out decimal settlement))
                errors.Add(
                    "المبلغ الأجنبي أو سعر التسوية أكبر من أن "
                    + "يُحسب معادله بالجنيه؛ راجعهما.");
            decimal difference = settlement - carryingEgp;
            if (errors.Count > 0)
                return new FxPostingResult(
                    null, carryingEgp, settlement, difference,
                    errors);
            if (difference == 0m)
                return new FxPostingResult(
                    null, carryingEgp, settlement, 0m,
                    Array.Empty<string>());

            var office = officeDimensions
                ?? new GlDimensions(CostCenterRef: "المكتب");
            string id = WithOccurrence(
                "FX-REAL-" + sourceRef.Trim(), occurrenceRef);
            string description = WithRateSource(
                "فرق عملة محقق " + NormalizeCurrency(currencyCode)
                + " عند تسوية " + sourceRef.Trim()
                + " مقابل قيمة دفترية " + Num(carryingEgp)
                + ": " + Num(foreignAmount) + "×"
                + Rate(settlementRateToEgp),
                rateSourceRef);
            var lines = FxLines(
                monetaryAccountCode.Trim(), difference, side,
                monetaryDimensions, office);
            return BuildEntry(chart, id, settlementDate,
                description, lines, carryingEgp, settlement,
                difference);
        }

        /// <summary>
        /// إعادة تقييم بند نقدي أجنبي بسعر إقفال الشهر:
        /// القيمة الدفترية الحالية بالجنيه مصرّحة، والهدف
        /// أجنبي × سعر الإقفال، والفرق قيد بتاريخ الإقفال.
        /// </summary>
        public static FxPostingResult MonthEndRevaluation(
            GlChartOfAccounts chart,
            string sourceRef,
            DateOnly closingDate,
            string currencyCode,
            decimal foreignAmount,
            decimal carryingEgp,
            decimal closingRateToEgp,
            string monetaryAccountCode,
            GlDimensions? monetaryDimensions = null,
            GlDimensions? officeDimensions = null,
            FxMonetarySide side = FxMonetarySide.Asset,
            string? occurrenceRef = null,
            string? rateSourceRef = null)
        {
            var errors = ValidateFx(
                chart, sourceRef, currencyCode, foreignAmount,
                1m, closingRateToEgp, monetaryAccountCode, side);
            // إعادة التقييم الشهرية بتاريخ إقفال الشهر
            // فعلًا؛ تاريخ منتصف شهر يسمّى إقفالًا يحرّك
            // ربحًا في فترة لم تُقفل بعد.
            if (closingDate.Day != DateTime.DaysInMonth(
                    closingDate.Year, closingDate.Month))
                errors.Add(
                    "تاريخ إعادة التقييم " + closingDate
                        .ToString("yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                    + " ليس آخر يوم في شهره؛ إعادة التقييم "
                    + "الشهرية بسعر إقفال الشهر وتاريخه.");
            if (carryingEgp < 0m
                || carryingEgp != Round2(carryingEgp))
                errors.Add(
                    "القيمة الدفترية بالجنيه سالبة أو بأكثر من " +
                    "منزلتين؛ لا إعادة تقييم على أساس غامض.");
            if (!TryRoundProduct(
                    foreignAmount, closingRateToEgp,
                    out decimal target))
                errors.Add(
                    "المبلغ الأجنبي أو سعر الإقفال أكبر من أن "
                    + "يُحسب معادله بالجنيه؛ راجعهما.");
            decimal difference = target - carryingEgp;
            if (errors.Count > 0)
                return new FxPostingResult(
                    null, carryingEgp, target, difference, errors);
            if (difference == 0m)
                return new FxPostingResult(
                    null, carryingEgp, target, 0m,
                    Array.Empty<string>());

            var office = officeDimensions
                ?? new GlDimensions(CostCenterRef: "المكتب");
            string id = WithOccurrence(
                "FX-REVAL-" + sourceRef.Trim() + "-"
                + closingDate.ToString("yyyyMM",
                    CultureInfo.InvariantCulture),
                occurrenceRef);
            string description = WithRateSource(
                "إعادة تقييم " + NormalizeCurrency(currencyCode)
                + " " + sourceRef.Trim()
                + " بسعر إقفال " + closingDate.ToString(
                    "yyyy-MM", CultureInfo.InvariantCulture)
                + ": " + Num(foreignAmount) + "×"
                + Rate(closingRateToEgp)
                + " مقابل دفتري " + Num(carryingEgp),
                rateSourceRef);
            var lines = FxLines(
                monetaryAccountCode.Trim(), difference, side,
                monetaryDimensions, office);
            return BuildEntry(chart, id, closingDate,
                description, lines, carryingEgp, target,
                difference);
        }

        /// <summary>
        /// قيد ضريبة من كود مؤرخ: الأساس × نسبة النسخة
        /// السارية بتاريخ المستند. الاتجاه مصرّح: مخرجات
        /// (دائن مستحق مقابل مدين الطرف)، مدخلات (مدين أصل
        /// ضريبي مقابل دائن الطرف)، خصم منبع (مدين الطرف
        /// مقابل دائن مستحق التوريد).
        /// </summary>
        public static TaxPostingResult TaxEntry(
            GlChartOfAccounts chart,
            TaxCodeCatalog catalog,
            string taxCode,
            string sourceRef,
            DateOnly documentDate,
            decimal taxableBase,
            TaxPostingDirection direction,
            string counterAccountCode,
            GlDimensions? counterDimensions = null,
            string? taxAccountOverride = null,
            string? occurrenceRef = null)
        {
            var errors = new List<string>();
            if (!Enum.IsDefined(direction))
                errors.Add(
                    "اتجاه قيد الضريبة غير مصرّح (مخرجات/"
                    + "مدخلات/خصم منبع)؛ قيمة غير معرّفة لا "
                    + "تُفسَّر خصم منبع صامتًا.");
            if (chart is null) errors.Add("شجرة الحسابات غير موجودة.");
            if (catalog is null) errors.Add("كتالوج الأكواد الضريبية غير موجود.");
            if (string.IsNullOrWhiteSpace(sourceRef))
                errors.Add("مرجع مستند الضريبة فارغ.");
            if (taxableBase <= 0m
                || taxableBase != Round2(taxableBase))
                errors.Add(
                    "وعاء الضريبة يجب أن يكون موجبًا بمنزلتين كحد أقصى.");
            if (string.IsNullOrWhiteSpace(counterAccountCode))
                errors.Add("حساب الطرف المقابل للضريبة غير مصرّح.");
            if (errors.Count > 0)
                return new TaxPostingResult(
                    null, null, 0m, errors);

            var resolution = catalog!.Resolve(
                taxCode, documentDate,
                direction == TaxPostingDirection.Withholding
                    ? Plan4TaxKind.Withholding
                    : Plan4TaxKind.Vat);
            if (!resolution.Success)
                return new TaxPostingResult(
                    null, null, 0m,
                    new[] { resolution.ErrorMessage
                        ?? "كود ضريبي غير سارٍ في تاريخ المستند." });

            var code = resolution.TaxCode!;
            decimal tax;
            try
            {
                tax = Round2(
                    taxableBase * code.RatePercent / 100m);
            }
            catch (OverflowException)
            {
                return new TaxPostingResult(
                    null, code, 0m,
                    new[]
                    {
                        "وعاء الضريبة أكبر من أن تُحسب "
                        + "ضريبته؛ راجعه."
                    });
            }
            if (tax == 0m)
                return new TaxPostingResult(
                    null, code, 0m, Array.Empty<string>());

            string taxAccount = string.IsNullOrWhiteSpace(
                    taxAccountOverride)
                ? direction switch
                {
                    TaxPostingDirection.VatOutput =>
                        VatOutputAccount,
                    TaxPostingDirection.VatInput =>
                        VatInputAccount,
                    _ => WithholdingAccount
                }
                : taxAccountOverride.Trim();
            string counter = counterAccountCode.Trim();
            if (counter == taxAccount)
                return new TaxPostingResult(
                    null, code, tax,
                    new[]
                    {
                        "حساب الطرف المقابل هو حساب الضريبة " +
                        "نفسه؛ المستند لا يقابل نفسه."
                    });
            var lines = direction == TaxPostingDirection.VatInput
                ? new[]
                {
                    GlJournalLine.DebitLine(taxAccount, tax),
                    GlJournalLine.CreditLine(
                        counter, tax, counterDimensions)
                }
                : new[]
                {
                    GlJournalLine.DebitLine(
                        counter, tax, counterDimensions),
                    GlJournalLine.CreditLine(taxAccount, tax)
                };

            string id = WithOccurrence(
                "TAX-" + code.Code + "-" + sourceRef.Trim(),
                occurrenceRef);
            string description =
                "ضريبة " + code.Name + " (" + code.Code
                + ") على مستند " + sourceRef.Trim()
                + ": وعاء " + Num(taxableBase) + "×"
                + Rate(code.RatePercent) + "%";
            var lengthErrors = LengthErrors(id, description);
            if (lengthErrors.Count > 0)
                return new TaxPostingResult(
                    null, code, tax, lengthErrors);
            // طرف رقابي (عميل مخرجات/مورد مدخلات وخصم منبع):
            // قيد الضريبة حركة دفتره المساعد نفسه لا قيد يدوي
            // يرفضه التحقق، وإلا ما انعكست الضريبة قيدًا على
            // ذمة الطرف أصلًا.
            var control = chart!.Find(counter);
            var entry = control is { IsControl: true }
                ? GlJournalEntry.CreateFromSubledger(
                    id, documentDate, description,
                    control.ControlModule, sourceRef.Trim(), lines)
                : GlJournalEntry.CreateManual(
                    id, documentDate, description, lines);
            var validation = entry.Validate(chart!);
            if (validation.Count > 0)
                return new TaxPostingResult(
                    null, code, tax, validation);
            return new TaxPostingResult(
                entry, code, tax, Array.Empty<string>());
        }

        /// <summary>
        /// أسطر فرق العملة بإشارة الجانب: مدين البند النقدي
        /// الموقّع = الفرق للأصل وعكسه للالتزام؛ موجبُه ربح
        /// دائن وسالبُه خسارة مدينة. ذمة مورد ارتفع سعرها
        /// خسارة لا ربح — وهو ما كان ينقلب بلا جانب مصرّح.
        /// </summary>
        private static GlJournalLine[] FxLines(
            string monetaryAccountCode,
            decimal difference,
            FxMonetarySide side,
            GlDimensions? monetaryDimensions,
            GlDimensions office)
        {
            decimal signedMonetaryDebit =
                side == FxMonetarySide.Liability
                    ? -difference
                    : difference;
            return signedMonetaryDebit > 0m
                ? new[]
                {
                    GlJournalLine.DebitLine(
                        monetaryAccountCode, signedMonetaryDebit,
                        monetaryDimensions),
                    GlJournalLine.CreditLine(
                        FxGainAccount, signedMonetaryDebit)
                }
                : new[]
                {
                    GlJournalLine.DebitLine(
                        FxLossAccount, -signedMonetaryDebit, office),
                    GlJournalLine.CreditLine(
                        monetaryAccountCode, -signedMonetaryDebit,
                        monetaryDimensions)
                };
        }

        private static FxPostingResult BuildEntry(
            GlChartOfAccounts chart, string id, DateOnly date,
            string description, GlJournalLine[] lines,
            decimal recognized, decimal settlement,
            decimal difference)
        {
            var lengthErrors = LengthErrors(id, description);
            if (lengthErrors.Count > 0)
                return new FxPostingResult(
                    null, recognized, settlement, difference,
                    lengthErrors);
            // بند نقدي رقابي (عملاء/موردون) لا يقبل قيدًا
            // يدويًا: فرق العملة حركة دفتره المساعد نفسه.
            GlJournalEntry entry;
            var control = lines
                .Select(l => chart.Find(l.AccountCode))
                .FirstOrDefault(a => a is { IsControl: true });
            if (control is not null)
                entry = GlJournalEntry.CreateFromSubledger(
                    id, date, description, control.ControlModule,
                    id, lines);
            else
                entry = GlJournalEntry.CreateManual(
                    id, date, description, lines);
            var validation = entry.Validate(chart);
            if (validation.Count > 0)
                return new FxPostingResult(
                    null, recognized, settlement, difference,
                    validation);
            return new FxPostingResult(
                entry, recognized, settlement, difference,
                Array.Empty<string>());
        }

        private static List<string> ValidateFx(
            GlChartOfAccounts chart, string sourceRef,
            string currencyCode, decimal foreignAmount,
            decimal rateA, decimal rateB,
            string monetaryAccountCode,
            FxMonetarySide side)
        {
            var errors = new List<string>();
            if (chart is null) errors.Add("شجرة الحسابات غير موجودة.");
            if (!Enum.IsDefined(side))
                errors.Add(
                    "جانب البند النقدي غير مصرّح (أصل/التزام)؛ "
                    + "قيمة غير معرّفة لا تُفسَّر أصلًا صامتًا "
                    + "فتنقلب إشارة الربح/الخسارة.");
            if (string.IsNullOrWhiteSpace(sourceRef))
                errors.Add("مرجع مستند العملة فارغ.");
            string currency = NormalizeCurrency(currencyCode);
            if (!IsIsoCurrency(currency) || currency == "EGP")
                errors.Add(
                    "عملة أجنبية مصرّحة بكود ISO من ثلاث حروف "
                    + "غير الجنيه شرط فرق العملة.");
            if (foreignAmount <= 0m)
                errors.Add("المبلغ الأجنبي يجب أن يكون موجبًا.");
            if (rateA <= 0m || rateB <= 0m)
                errors.Add(
                    "أسعار الصرف مدخلة صراحة وموجبة؛ لا سعر مخترع.");
            if (string.IsNullOrWhiteSpace(monetaryAccountCode))
                errors.Add("حساب البند النقدي غير مصرّح.");
            else if (chart is not null)
            {
                var monetary = chart.Find(
                    monetaryAccountCode.Trim());
                if (monetary is null)
                    errors.Add(
                        "حساب البند النقدي " + monetaryAccountCode
                        + " غير موجود في الشجرة.");
                else if (!monetary.IsPostable || !monetary.IsActive)
                    errors.Add(
                        "حساب البند النقدي " + monetaryAccountCode
                        + " تجميعي أو موقوف لا يقبل فرق عملة.");
                else if (monetary.Code is FxGainAccount
                         or FxLossAccount)
                    errors.Add(
                        "حساب البند النقدي هو حساب فرق العملة " +
                        "نفسه؛ المستند لا يقابل نفسه.");
            }
            return errors;
        }
    }

    public enum TaxPostingDirection
    {
        VatOutput,
        VatInput,
        Withholding
    }
}
