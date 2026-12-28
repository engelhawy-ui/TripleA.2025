using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — موجة 3 (مطابقة الأرقام): إثبات مطابقة الدفتر
    /// الظلي (GL التجريبي في <see cref="GlLedger"/>) مقابل أرقام
    /// التشغيل القائمة، حسابًا بحساب، بفروق صفرية حصرًا.
    /// وحدة نقية معزولة: لا قاعدة بيانات ولا بيانات حية ولا
    /// تفعيل رسمي؛ أرقام التشغيل تصل لقطةً مصرّحة من المستدعي
    /// (بعد ربطها بأكواد الشجرة) ولا تُقرأ من أي مصدر هنا.
    ///
    /// قواعد الحكم الصارمة:
    /// - لا سماح إطلاقًا: الفرق صفر تمامًا للقرش، ولا تقريب
    ///   صامت؛ أي مبلغ بأكثر من منزلتين عشريتين مدخل غير صالح.
    /// - الفرق = الظلي − التشغيلي، واصطلاح الإشارة موحّد
    ///   للطرفين: موجب مدين، سالب دائن (كما في ميزان المراجعة).
    /// - غياب حساب من طرف لا يُخفى: يظهر في سطره صراحة، ولا
    ///   يطابق إلا صفرًا مصرّحًا في الطرف الآخر (حساب بلا حركة
    ///   لا يظهر في ميزان المراجعة أصلًا)؛ وغيابه مقابل مبلغ
    ///   غير صفري فرقٌ كامل بقيمة ذلك المبلغ.
    /// - لقطة فارغة من الطرفين ليست إثباتًا (مطابقة خاوية
    ///   مرفوضة)، ومدخل غير صالح (كود مكرر/فارغ/مبطّن
    ///   بمسافات، حساب غير موجود أو تجميعي عند توفر الشجرة)
    ///   يمنع الإثبات ولا يُسوَّى صامتًا.
    /// - الإثبات يشمل المجاميع أيضًا: إجمالي المدين وإجمالي
    ///   الدائن وصافي كل طرف، فلا يكفي تطابق حسابات مختارة.
    /// </summary>

    /// <summary>
    /// سطر لقطة تشغيلية واحد: رصيد موقّع لحساب قابل للترحيل
    /// (موجب مدين، سالب دائن) كما استُخرج من نظام التشغيل
    /// القائم بعد ربطه بكود الشجرة.
    /// </summary>
    public sealed record OperationalBalanceLine(
        string AccountCode,
        decimal SignedBalance,
        string? AccountNameAr = null);

    /// <summary>حكم الإثبات النهائي.</summary>
    public enum ReconciliationProofVerdict
    {
        /// <summary>مطابقة مثبتة: كل الفروق صفرية والمجاميع صفرية الفروق.</summary>
        Proven,

        /// <summary>مدخل صالح لكن توجد فروق غير صفرية.</summary>
        DifferencesFound,

        /// <summary>مدخل غير صالح أو لقطة خاوية؛ لا حكم بالمطابقة.</summary>
        InvalidInput
    }

    /// <summary>
    /// سطر مقارنة واحد لحساب واحد. القيمة الغائبة من طرف تبقى
    /// <c>null</c> ظاهرة في <see cref="ShadowBalance"/> أو
    /// <see cref="OperationalBalance"/> بدل أن تُعرض صفرًا
    /// مصرّحًا، و<see cref="Difference"/> محسوب بالغياب صفرًا
    /// لغرض الحكم وحده مع بقاء الغياب موثّقًا في السطر.
    /// </summary>
    public sealed record ReconciliationProofLine(
        string AccountCode,
        string? AccountNameAr,
        decimal? ShadowBalance,
        decimal? OperationalBalance,
        decimal Difference)
    {
        public bool PresentInShadow => ShadowBalance.HasValue;
        public bool PresentInOperational => OperationalBalance.HasValue;

        /// <summary>مطابق = فرق صفري تمامًا، بلا أي سماح.</summary>
        public bool IsMatch => Difference == 0m;

        /// <summary>وصف الحضور بالعربية للتقرير.</summary>
        public string PresenceArabic => (PresentInShadow, PresentInOperational) switch
        {
            (true, true) => "موجود في الطرفين",
            (true, false) => "غائب من التشغيلي",
            (false, true) => "غائب من الظلي",
            _ => "غائب من الطرفين"
        };
    }

    /// <summary>
    /// نتيجة الإثبات كاملة: الحكم، سطر لكل حساب باتحاد
    /// الطرفين مرتبًا بالكود، مجاميع الطرفين وفروقها، أخطاء
    /// المدخل إن وجدت، وبصمة محتوى حتمية تربط التقرير
    /// بأرقامه (تغيّر أي قرش يغيّرها، وترتيب إدخال اللقطة
    /// لا يغيّرها).
    /// </summary>
    public sealed record ReconciliationProofResult(
        DateOnly AsOf,
        ReconciliationProofVerdict Verdict,
        IReadOnlyList<ReconciliationProofLine> Lines,
        IReadOnlyList<string> Errors,
        decimal ShadowDebitTotal,
        decimal ShadowCreditTotal,
        decimal OperationalDebitTotal,
        decimal OperationalCreditTotal,
        string Fingerprint)
    {
        /// <summary>إثبات تام = حكم «مثبتة» وحده؛ لا أغلبية ولا تقريب.</summary>
        public bool IsProven => Verdict == ReconciliationProofVerdict.Proven;

        public decimal ShadowNet => ShadowDebitTotal - ShadowCreditTotal;
        public decimal OperationalNet =>
            OperationalDebitTotal - OperationalCreditTotal;

        public decimal DebitTotalDifference =>
            ShadowDebitTotal - OperationalDebitTotal;
        public decimal CreditTotalDifference =>
            ShadowCreditTotal - OperationalCreditTotal;
        public decimal NetDifference => ShadowNet - OperationalNet;

        public int MatchedCount => Lines.Count(l => l.IsMatch);
        public int DifferenceCount => Lines.Count(l => !l.IsMatch);

        /// <summary>كل الفروق صفرية حسابًا ومجاميعَ (شرط الإثبات الرقمي).</summary>
        public bool AllDifferencesZero =>
            Lines.Count > 0 &&
            DifferenceCount == 0 &&
            DebitTotalDifference == 0m &&
            CreditTotalDifference == 0m &&
            NetDifference == 0m;

        /// <summary>
        /// تقرير عربي حتمي الترتيب والصياغة: الحكم أولًا، ثم
        /// المجاميع وفروقها، ثم سطر لكل حساب (الظلي،
        /// التشغيلي، الفرق، الحضور)، ثم الخلاصة والبصمة.
        /// الأرقام بصيغة ثابتة (منزلتان عشريتان، بلا فواصل
        /// آلاف غامضة) حتى يُقارن التقرير نصيًا بين تشغيلين.
        /// </summary>
        public string BuildArabicReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("إثبات مطابقة الدفتر الظلي مقابل أرقام التشغيل");
            sb.AppendLine($"تاريخ المطابقة (حتى): {AsOf:yyyy-MM-dd}");
            sb.AppendLine(Verdict switch
            {
                ReconciliationProofVerdict.Proven =>
                    "الحكم: مطابقة مثبتة — كل الفروق صفرية.",
                ReconciliationProofVerdict.DifferencesFound =>
                    "الحكم: لم تثبت المطابقة — توجد فروق غير صفرية.",
                _ => "الحكم: لا إثبات — المدخل غير صالح أو اللقطة خاوية."
            });
            sb.AppendLine(
                "اصطلاح الإشارة: الموجب مدين والسالب دائن، " +
                "والفرق = الظلي − التشغيلي، ولا سماح ولا تقريب.");
            sb.AppendLine();

            if (Errors.Count > 0)
            {
                sb.AppendLine("أخطاء المدخل:");
                foreach (var error in Errors)
                    sb.AppendLine($"- {error}");
                sb.AppendLine();
            }

            sb.AppendLine("المجاميع:");
            sb.AppendLine(
                $"- إجمالي المدين: ظلي {Money(ShadowDebitTotal)} | " +
                $"تشغيلي {Money(OperationalDebitTotal)} | " +
                $"الفرق {Money(DebitTotalDifference)}");
            sb.AppendLine(
                $"- إجمالي الدائن: ظلي {Money(ShadowCreditTotal)} | " +
                $"تشغيلي {Money(OperationalCreditTotal)} | " +
                $"الفرق {Money(CreditTotalDifference)}");
            sb.AppendLine(
                $"- الصافي (مدين − دائن): ظلي {Money(ShadowNet)} | " +
                $"تشغيلي {Money(OperationalNet)} | " +
                $"الفرق {Money(NetDifference)}");
            sb.AppendLine();

            sb.AppendLine(
                $"الحسابات: {Lines.Count} | مطابقة {MatchedCount} | " +
                $"بها فرق {DifferenceCount}");
            foreach (var line in Lines)
            {
                var name = string.IsNullOrWhiteSpace(line.AccountNameAr)
                    ? string.Empty
                    : $" ({line.AccountNameAr})";
                sb.AppendLine(
                    $"- {line.AccountCode}{name}: " +
                    $"ظلي {MoneyOrAbsent(line.ShadowBalance)} | " +
                    $"تشغيلي {MoneyOrAbsent(line.OperationalBalance)} | " +
                    $"الفرق {Money(line.Difference)} | " +
                    $"{(line.IsMatch ? "مطابق" : "فرق")} | " +
                    line.PresenceArabic);
            }
            sb.AppendLine();

            sb.AppendLine(IsProven
                ? "الخلاصة: إثبات مطابقة تامة؛ أرقام الظلي تساوي " +
                  "أرقام التشغيل حسابًا بحساب ومجموعًا بمجموع، " +
                  "وكل الفروق صفرية."
                : "الخلاصة: لا يُعتمد الظلي بديلًا عن التشغيل " +
                  "بهذه الأرقام؛ تُحسم الفروق/الأخطاء أعلاه " +
                  "ثم يُعاد الإثبات من لقطة جديدة.");
            sb.AppendLine($"بصمة المحتوى: {Fingerprint}");
            return sb.ToString().TrimEnd();
        }

        private static string Money(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string MoneyOrAbsent(decimal? value) =>
            value.HasValue ? Money(value.Value) : "غائب";
    }

    /// <summary>
    /// محرك الإثبات النقي. المدخل الخاطئ لا يرمي استثناءً بل
    /// يرجع حكم <see cref="ReconciliationProofVerdict.InvalidInput"/>
    /// بأخطاء عربية صريحة، لأن بوابة الاعتماد تحتاج تقريرًا
    /// بالرفض لا انهيارًا.
    /// </summary>
    public static class ReconciliationProof
    {
        /// <summary>
        /// إثبات من دفتر ظلي حي في الذاكرة: الظلي هو ميزان
        /// مراجعته حتى <paramref name="asOf"/>، وأكواد
        /// التشغيل تُفحص ضد شجرته (موجودة وقابلة للترحيل)
        /// وأسماؤها العربية منها.
        /// </summary>
        public static ReconciliationProofResult Prove(
            GlLedger? shadowLedger,
            IReadOnlyList<OperationalBalanceLine>? operational,
            DateOnly asOf)
        {
            if (shadowLedger is null)
                return Invalid(asOf, new[] { "الدفتر الظلي غير موجود." });

            return ProveCore(
                shadowLedger.TrialBalance(asOf),
                operational,
                asOf,
                shadowLedger.Chart);
        }

        /// <summary>
        /// إثبات من لقطتين مصرّحتين (ظلي مستخرج سلفًا مقابل
        /// تشغيلي) بلا شجرة: تُفحص الأكواد شكلًا وتكرارًا
        /// ومبالغَ، ولا يُدّعى فحص وجودها في دليل حسابات.
        /// </summary>
        public static ReconciliationProofResult Prove(
            IReadOnlyDictionary<string, decimal>? shadowBalances,
            IReadOnlyList<OperationalBalanceLine>? operational,
            DateOnly asOf) =>
            ProveCore(shadowBalances, operational, asOf, chart: null);

        private static ReconciliationProofResult ProveCore(
            IReadOnlyDictionary<string, decimal>? shadowBalances,
            IReadOnlyList<OperationalBalanceLine>? operational,
            DateOnly asOf,
            GlChartOfAccounts? chart)
        {
            var errors = new List<string>();

            if (shadowBalances is null)
                errors.Add("لقطة الدفتر الظلي غير موجودة.");
            if (operational is null)
                errors.Add("لقطة أرقام التشغيل غير موجودة.");
            if (errors.Count > 0)
                return Invalid(asOf, errors);

            var shadow = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var pair in shadowBalances!)
            {
                ValidateCode(pair.Key, "الظلي", errors);
                ValidateAmount(pair.Value, pair.Key, "الظلي", errors);
                if (!string.IsNullOrWhiteSpace(pair.Key) &&
                    !shadow.TryAdd(pair.Key, pair.Value))
                    errors.Add($"كود الحساب {pair.Key} مكرر في اللقطة الظلية.");
            }

            var operationalByCode =
                new Dictionary<string, OperationalBalanceLine>(StringComparer.Ordinal);
            foreach (var line in operational!)
            {
                if (line is null)
                {
                    errors.Add("يوجد سطر تشغيلي فارغ في اللقطة.");
                    continue;
                }
                ValidateCode(line.AccountCode, "التشغيلي", errors);
                ValidateAmount(line.SignedBalance, line.AccountCode,
                    "التشغيلي", errors);
                if (string.IsNullOrWhiteSpace(line.AccountCode))
                    continue;
                if (!operationalByCode.TryAdd(line.AccountCode, line))
                    errors.Add(
                        $"كود الحساب {line.AccountCode} مكرر في اللقطة التشغيلية.");
                else if (chart is not null)
                {
                    var account = chart.Find(line.AccountCode);
                    if (account is null)
                        errors.Add(
                            $"الحساب التشغيلي {line.AccountCode} غير موجود في شجرة الحسابات.");
                    else if (!account.IsPostable)
                        errors.Add(
                            $"الحساب التشغيلي {account.Code} ({account.NameAr}) تجميعي؛ المطابقة على الحسابات القابلة للترحيل فقط.");
                }
            }

            // مطابقة خاوية ليست إثباتًا: لا حسابات في أي طرف.
            if (shadow.Count == 0 && operationalByCode.Count == 0)
                errors.Add(
                    "اللقطتان فارغتان؛ المطابقة الخاوية ليست إثباتًا.");

            var codes = new SortedSet<string>(StringComparer.Ordinal);
            codes.UnionWith(shadow.Keys);
            codes.UnionWith(operationalByCode.Keys);

            var lines = new List<ReconciliationProofLine>();
            foreach (var code in codes)
            {
                decimal? shadowBalance =
                    shadow.TryGetValue(code, out var s) ? s : null;
                decimal? operationalBalance =
                    operationalByCode.TryGetValue(code, out var o)
                        ? o.SignedBalance
                        : null;
                var name = chart?.Find(code)?.NameAr
                           ?? operationalByCode.GetValueOrDefault(code)?.AccountNameAr;
                lines.Add(new ReconciliationProofLine(
                    code,
                    string.IsNullOrWhiteSpace(name) ? null : name,
                    shadowBalance,
                    operationalBalance,
                    (shadowBalance ?? 0m) - (operationalBalance ?? 0m)));
            }

            var result = new ReconciliationProofResult(
                asOf,
                ReconciliationProofVerdict.InvalidInput,
                lines,
                errors,
                DebitTotal(shadow.Values),
                CreditTotal(shadow.Values),
                DebitTotal(operationalByCode.Values.Select(l => l.SignedBalance)),
                CreditTotal(operationalByCode.Values.Select(l => l.SignedBalance)),
                Fingerprint(asOf, lines));

            if (errors.Count > 0)
                return result;

            return result with
            {
                Verdict = result.AllDifferencesZero
                    ? ReconciliationProofVerdict.Proven
                    : ReconciliationProofVerdict.DifferencesFound
            };
        }

        private static ReconciliationProofResult Invalid(
            DateOnly asOf, IReadOnlyList<string> errors) =>
            new(asOf,
                ReconciliationProofVerdict.InvalidInput,
                Array.Empty<ReconciliationProofLine>(),
                errors,
                0m, 0m, 0m, 0m,
                Fingerprint(asOf, Array.Empty<ReconciliationProofLine>()));

        private static void ValidateCode(
            string? code, string sideArabic, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(code))
                errors.Add($"يوجد حساب بلا كود في الطرف {sideArabic}.");
            else if (code != code.Trim())
                errors.Add(
                    $"كود الحساب «{code}» في الطرف {sideArabic} يحمل مسافات طرفية؛ لا قصّ صامت.");
        }

        private static void ValidateAmount(
            decimal amount, string? code, string sideArabic,
            List<string> errors)
        {
            if (decimal.Round(amount, 2) != amount)
                errors.Add(
                    $"رصيد الحساب {code} في الطرف {sideArabic} بأكثر من منزلتين عشريتين؛ لا تقريب صامت في الإثبات.");
        }

        private static decimal DebitTotal(IEnumerable<decimal> balances) =>
            balances.Where(b => b > 0m).Sum();

        private static decimal CreditTotal(IEnumerable<decimal> balances) =>
            balances.Where(b => b < 0m).Sum(b => -b);

        /// <summary>
        /// بصمة SHA-256 لمحتوى قانوني مرتب بالكود: التاريخ
        /// وكل حساب بقيمتيه (الغائب علامة صريحة لا صفر)،
        /// فتثبت أن التقرير صدر عن هذه الأرقام بعينها.
        /// </summary>
        private static string Fingerprint(
            DateOnly asOf, IReadOnlyList<ReconciliationProofLine> lines)
        {
            var canonical = new StringBuilder();
            canonical.Append(asOf.ToString("yyyy-MM-dd",
                CultureInfo.InvariantCulture));
            foreach (var line in lines.OrderBy(
                         l => l.AccountCode, StringComparer.Ordinal))
            {
                canonical.Append('\n')
                    .Append(line.AccountCode).Append('|')
                    .Append(CanonicalAmount(line.ShadowBalance)).Append('|')
                    .Append(CanonicalAmount(line.OperationalBalance));
            }
            return Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(canonical.ToString())));
        }

        private static string CanonicalAmount(decimal? value) =>
            value.HasValue
                ? value.Value.ToString("0.00", CultureInfo.InvariantCulture)
                : "absent";
    }
}
