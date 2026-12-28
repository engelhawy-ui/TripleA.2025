// ForeignCurrencyPaymentLogic.cs
// دفع عميل بعملة أخرى غير الجنيه: العملة والمبلغ الأصلي وسعر
// الصرف الصريح الذي يدخله المستخدم (جنيه لكل وحدة عملة) تُحفظ
// كما هي، والمعادل بالجنيه يُحسب decimal ويُقرَّب لقرشين
// (AwayFromZero) ويُخزَّن في Amount نفسه — فمعنى كل الأرصدة
// والإجماليات والمرايا القائمة بالجنيه لا يتغير إطلاقًا، ولا
// سعر سوق يُجلب أو يُفترض أبدًا. طبقة نقية بلا WPF وبلا قاعدة
// بيانات (قابلة للويب لاحقًا): الواجهة تجمع المدخلات وتعرض
// المعادل، وهنا التحقق والحساب والوصف والتطبيق على الحركة
// ومرآة الخزينة معًا حتى لا تتباعد القيم بينهما.
using System.Globalization;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public static class ForeignCurrencyPaymentLogic
    {
        /// <summary>عملة الحساب الأساسية؛ دفع بها لا حقول أجنبية له.</summary>
        public const string BaseCurrencyCode = "EGP";

        /// <summary>عملة قابلة للاختيار: كود ISO واسم عربي للعرض.</summary>
        public sealed record CurrencyOption(string Code, string ArabicName)
        {
            public string Display => $"{ArabicName} ({Code})";
        }

        /// <summary>
        /// عملات الاختيار في واجهة تسجيل الدفعة، الجنيه أولًا
        /// (الافتراضي) ثم الشائعة في دفعات العملاء. القائمة
        /// للاختيار فقط؛ التحقق يقبل أي كود ISO من ثلاث حروف
        /// حتى لا تحبس القائمةُ عملةً حقيقية خارجها.
        /// </summary>
        public static IReadOnlyList<CurrencyOption> CurrencyOptions { get; } =
            new[]
            {
                new CurrencyOption("EGP", "جنيه مصري"),
                new CurrencyOption("USD", "دولار أمريكي"),
                new CurrencyOption("EUR", "يورو"),
                new CurrencyOption("GBP", "جنيه إسترليني"),
                new CurrencyOption("SAR", "ريال سعودي"),
                new CurrencyOption("AED", "درهم إماراتي"),
                new CurrencyOption("KWD", "دينار كويتي"),
                new CurrencyOption("QAR", "ريال قطري"),
                new CurrencyOption("CHF", "فرنك سويسري"),
                new CurrencyOption("CAD", "دولار كندي"),
                new CurrencyOption("AUD", "دولار أسترالي"),
                new CurrencyOption("CNY", "يوان صيني"),
                new CurrencyOption("TRY", "ليرة تركية"),
                new CurrencyOption("JPY", "ين ياباني"),
            };

        /// <summary>
        /// دفعة أجنبية محسومة: ما دفعه العميل فعلًا وسعر الصرف
        /// الصريح ومعادله بالجنيه مقربًا لقرشين. AmountEgp هو
        /// ما يُخزَّن في Amount ويحرك الأرصدة والخزينة.
        /// </summary>
        public sealed record ForeignPayment(
            string CurrencyCode,
            decimal OriginalAmount,
            decimal ExchangeRateToEgp,
            decimal AmountEgp);

        /// <summary>هل الكود عملة أجنبية (غير الجنيه وغير فارغ)؟</summary>
        public static bool IsForeignCurrency(string? currencyCode)
        {
            string code = NormalizeCurrencyCode(currencyCode);
            return code.Length > 0
                && !string.Equals(code, BaseCurrencyCode,
                    StringComparison.Ordinal);
        }

        /// <summary>تطبيع كود العملة: قصّ وتكبير حروف؛ الفارغ يبقى فارغًا.</summary>
        public static string NormalizeCurrencyCode(string? currencyCode) =>
            (currencyCode ?? string.Empty).Trim().ToUpperInvariant();

        private static bool IsValidCurrencyCode(string code) =>
            code.Length == 3
            && code[0] is >= 'A' and <= 'Z'
            && code[1] is >= 'A' and <= 'Z'
            && code[2] is >= 'A' and <= 'Z';

        /// <summary>
        /// المعادل بالجنيه: مبلغ أصلي × سعر صريح، decimal
        /// بتقريب قرشين AwayFromZero (نصف القرش لأعلى كما في
        /// التعامل النقدي، لا تقريب مصرفي صامت).
        /// </summary>
        public static decimal EquivalentEgp(
            decimal originalAmount, decimal exchangeRateToEgp) =>
            Math.Round(originalAmount * exchangeRateToEgp, 2,
                MidpointRounding.AwayFromZero);

        /// <summary>
        /// حسم مدخلات دفعة أجنبية أو رفضها برسالة عربية صريحة:
        /// عملة ISO غير الجنيه، مبلغ أصلي موجب، سعر صرف صريح
        /// موجب يدخله المستخدم (لا افتراضي ولا سوق)، ومعادل
        /// موجب بعد التقريب. أي نقص يرفض الحفظ كله فلا تُسجَّل
        /// حركة جنيه ناقصة التفسير.
        /// </summary>
        public static bool TryCreate(
            string? currencyCode,
            decimal? originalAmount,
            decimal? exchangeRateToEgp,
            out ForeignPayment? payment,
            out string? error)
        {
            payment = null;
            error = null;
            string code = NormalizeCurrencyCode(currencyCode);
            if (!IsValidCurrencyCode(code)
                || string.Equals(code, BaseCurrencyCode,
                    StringComparison.Ordinal))
            {
                error = "اختر عملة الدفع الأجنبية أولًا.";
                return false;
            }
            if (!originalAmount.HasValue || originalAmount.Value <= 0m)
            {
                error = $"أدخل المبلغ الأصلي المدفوع بالعملة ({code}) أكبر من صفر.";
                return false;
            }
            if (!exchangeRateToEgp.HasValue || exchangeRateToEgp.Value <= 0m)
            {
                error = "أدخل سعر الصرف صراحةً (جنيه لكل وحدة عملة) أكبر من صفر — لا يُفترض أي سعر.";
                return false;
            }
            decimal amountEgp;
            try
            {
                amountEgp = EquivalentEgp(
                    originalAmount.Value, exchangeRateToEgp.Value);
            }
            catch (OverflowException)
            {
                error = "المبلغ الأصلي أو سعر الصرف أكبر من أن يُحسب معادله بالجنيه؛ راجعهما.";
                return false;
            }
            if (amountEgp <= 0m)
            {
                error = "المعادل بالجنيه بعد التقريب لقرشين صفر؛ راجع المبلغ الأصلي وسعر الصرف.";
                return false;
            }
            payment = new ForeignPayment(
                code, originalAmount.Value, exchangeRateToEgp.Value, amountEgp);
            return true;
        }

        /// <summary>
        /// قراءة سعر صرف مكتوب يدويًا: أرقام عربية/غربية وعلامة
        /// عشرية واحدة (نقطة أو فاصلة أو ٫) بأي عدد خانات بعدها
        /// — فاصلة السعر عشرية دائمًا هنا، بخلاف قارئ المبالغ
        /// الذي يعدّها آلافًا إن تبعها أكثر من رقمين (سعر مثل
        /// 48,5000 كان سيُقرأ 485000). فارغ/غير رقمي يعيد null
        /// ويُترك للتحقق أن يصيغ الرسالة.
        /// </summary>
        public static decimal? TryParseExchangeRate(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            string normalized = ArabicTextNormalizer.NormalizeDigits(text.Trim())
                .Replace("٫", ".")
                .Replace(" ", string.Empty)
                .Replace(" ", string.Empty);
            if (!normalized.Contains('.')
                && normalized.IndexOf(',') >= 0
                && normalized.IndexOf(',') == normalized.LastIndexOf(','))
            {
                normalized = normalized.Replace(',', '.');
            }
            else
            {
                normalized = normalized.Replace(",", string.Empty);
            }
            return decimal.TryParse(normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal value)
                ? value : null;
        }

        /// <summary>
        /// وصف صريح للدفعة الأجنبية للكشف والمرآة والجدول:
        /// «دُفع 1,000.00 USD بسعر صرف 48.5000 ج.م = 48,500.00 ج.م».
        /// السعر يُعرض بخاناته كما أُدخل بلا تقريب يخفيه.
        /// </summary>
        public static string Describe(ForeignPayment payment)
        {
            if (payment == null)
                throw new ArgumentNullException(nameof(payment));
            return Describe(payment.CurrencyCode, payment.OriginalAmount,
                payment.ExchangeRateToEgp, payment.AmountEgp);
        }

        /// <summary>وصف من الحقول المخزنة؛ null إن لم تكن أجنبية مكتملة.</summary>
        public static string? Describe(
            string? currencyCode,
            decimal? originalAmount,
            decimal? exchangeRateToEgp,
            decimal amountEgp)
        {
            if (!IsForeignCurrency(currencyCode)
                || !originalAmount.HasValue
                || !exchangeRateToEgp.HasValue)
                return null;
            string code = NormalizeCurrencyCode(currencyCode);
            return $"دُفع {Money(originalAmount.Value)} {code} " +
                   $"بسعر صرف {Rate(exchangeRateToEgp.Value)} ج.م " +
                   $"= {Money(amountEgp)} ج.م";
        }

        /// <summary>وصف حركة عميل؛ null للجنيه/القديم بلا حقول.</summary>
        public static string? Describe(Transaction transaction)
        {
            if (transaction == null)
                throw new ArgumentNullException(nameof(transaction));
            return Describe(transaction.OriginalCurrency,
                transaction.OriginalAmount,
                transaction.ExchangeRateToEgp,
                transaction.Amount);
        }

        /// <summary>وصف مرآة خزينة؛ null للجنيه/القديم بلا حقول.</summary>
        public static string? Describe(TreasuryTransaction mirror)
        {
            if (mirror == null)
                throw new ArgumentNullException(nameof(mirror));
            return Describe(mirror.OriginalCurrency,
                mirror.OriginalAmount,
                mirror.ExchangeRateToEgp,
                mirror.Amount);
        }

        private static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string Rate(decimal value) =>
            value.ToString("0.0000000000", CultureInfo.InvariantCulture)
                .TrimEnd('0').TrimEnd('.') is { Length: > 0 } trimmed
                ? trimmed
                : "0";

        /// <summary>
        /// كتابة حقول الدفعة الأجنبية على حركة عميل (أو مسحها
        /// عند null = دفع بالجنيه). Amount لا يُمسّ هنا — من
        /// يستدعي يخزّن AmountEgp فيه صراحةً حتى يبقى معنى
        /// الرصيد بالجنيه ظاهرًا في مسار الحفظ نفسه.
        /// </summary>
        public static void ApplyTo(Transaction transaction, ForeignPayment? payment)
        {
            if (transaction == null)
                throw new ArgumentNullException(nameof(transaction));
            transaction.OriginalCurrency = payment?.CurrencyCode;
            transaction.OriginalAmount = payment?.OriginalAmount;
            transaction.ExchangeRateToEgp = payment?.ExchangeRateToEgp;
        }

        /// <summary>
        /// كتابة الحقول نفسها على مرآة الخزينة وإلحاق الوصف
        /// الصريح بوصفها (مرة واحدة؛ إعادة التطبيق عند التعديل
        /// لا تكرره لأن الوصف يُبنى من جديد قبلها في مسار
        /// التعديل، والفحص هنا دفاع ثانٍ). Amount المرآة جنيه
        /// كما كان — الحقول الأصلية تفسير لا قيد ثانٍ.
        /// </summary>
        public static void ApplyTo(TreasuryTransaction mirror, ForeignPayment? payment)
        {
            if (mirror == null)
                throw new ArgumentNullException(nameof(mirror));
            mirror.OriginalCurrency = payment?.CurrencyCode;
            mirror.OriginalAmount = payment?.OriginalAmount;
            mirror.ExchangeRateToEgp = payment?.ExchangeRateToEgp;
            if (payment != null)
            {
                string description = Describe(payment);
                string current = mirror.Description?.Trim() ?? string.Empty;
                if (!current.Contains(description, StringComparison.Ordinal))
                {
                    mirror.Description = current.Length == 0
                        ? description
                        : $"{current} — {description}";
                }
            }
        }

        /// <summary>
        /// إعادة بناء الدفعة من حقول حركة مخزنة للتعديل/التكرار؛
        /// null إن كانت بالجنيه أو ناقصة الحقول (قديمة) فلا
        /// يُخترع سعر لها. المعادل يُعاد حسابه من الأصلي×السعر
        /// لا يُقرأ من Amount حتى يكشف أي انفصال بينهما.
        /// </summary>
        public static ForeignPayment? FromTransaction(Transaction transaction)
        {
            if (transaction == null)
                throw new ArgumentNullException(nameof(transaction));
            return TryCreate(transaction.OriginalCurrency,
                    transaction.OriginalAmount,
                    transaction.ExchangeRateToEgp,
                    out ForeignPayment? payment, out _)
                ? payment
                : null;
        }

        /// <summary>
        /// هل حقول الحركة الأجنبية متسقة مع مبلغها بالجنيه؟
        /// حركة جنيه/قديمة متسقة بتعريفها؛ أجنبية لا بد أن
        /// يساوي Amount معادلَ أصليها×سعرها مقربًا لقرشين،
        /// وإلا فالكشف سيكذب بأحد الرقمين.
        /// </summary>
        public static bool IsConsistent(Transaction transaction)
        {
            if (transaction == null)
                throw new ArgumentNullException(nameof(transaction));
            if (!IsForeignCurrency(transaction.OriginalCurrency))
                return true;
            ForeignPayment? payment = FromTransaction(transaction);
            return payment != null && payment.AmountEgp == transaction.Amount;
        }
    }
}
