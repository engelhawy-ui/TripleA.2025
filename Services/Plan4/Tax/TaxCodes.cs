
namespace SimpleAccountingAppNew.Services.Plan4.Tax
{
    /// <summary>نوع الكود الضريبي: قيمة مضافة أو خصم من المنبع.</summary>
    public enum Plan4TaxKind
    {
        Vat = 0,
        Withholding = 1
    }

    /// <summary>
    /// نسخة مؤرخة من كود ضريبي. النسبة <see cref="RatePercent"/>
    /// مدخلة صراحة دائمًا من المستدعي (المستخدم/المحاسب) ولا توجد
    /// في هذه الوحدة أي نسبة قانونية أو افتراضية مخترعة؛ حتى
    /// النسبة الصفرية يجب أن تُدخل صراحة كصفر. السريان شامل
    /// الطرفين: من <see cref="EffectiveFrom"/> إلى
    /// <see cref="EffectiveTo"/>، وغياب تاريخ الانتهاء يعني
    /// نسخة مفتوحة النهاية حتى تُستبدل بنسخة لاحقة غير متداخلة.
    /// <see cref="SourceReference"/> مرجع اختياري لمصدر النسبة
    /// المدخلة (مستند/قرار/تعليمات) كما سجّله المدخِل.
    /// </summary>
    public sealed record DatedTaxCode(
        string Code,
        string Name,
        Plan4TaxKind Kind,
        decimal RatePercent,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo = null,
        string? SourceReference = null)
    {
        /// <summary>هل النسخة سارية في هذا التاريخ (شامل الطرفين)؟</summary>
        public bool IsEffectiveOn(DateOnly date) =>
            date >= EffectiveFrom
            && (!EffectiveTo.HasValue || date <= EffectiveTo.Value);
    }

    /// <summary>
    /// نتيجة حلّ كود ضريبي في تاريخ: إما النسخة السارية، أو رفض
    /// بسبب عربي وكود خطأ ثابت. لا يوجد أي رجوع احتياطي لأقرب
    /// نسبة أو نسبة افتراضية عند غياب نسخة سارية.
    /// </summary>
    public sealed class TaxCodeResolution
    {
        private TaxCodeResolution(
            DatedTaxCode? taxCode, string? errorCode, string? errorMessage)
        {
            TaxCode = taxCode;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        public bool Success => TaxCode != null;
        public DatedTaxCode? TaxCode { get; }
        public string? ErrorCode { get; }
        public string? ErrorMessage { get; }

        internal static TaxCodeResolution Ok(DatedTaxCode taxCode) =>
            new(taxCode, null, null);

        internal static TaxCodeResolution Fail(
            string errorCode, string errorMessage) =>
            new(null, errorCode, errorMessage);
    }

    /// <summary>
    /// كتالوج أكواد ضريبية مؤرخة: الكود الواحد قد تكون له نسخ
    /// متعاقبة بنسب مختلفة عبر الزمن، بشرط عدم التداخل وثبات
    /// النوع. التحقق يجمع كل الأخطاء بالعربية ولا يصلح شيئًا
    /// صامتًا. منطق نقي: لا قاعدة بيانات ولا واجهة ولا شبكة،
    /// وكل مبلغ/نسبة decimal.
    /// </summary>
    public sealed class TaxCodeCatalog
    {
        private readonly List<DatedTaxCode> _codes;

        public TaxCodeCatalog(IEnumerable<DatedTaxCode> codes)
        {
            if (codes == null) throw new ArgumentNullException(nameof(codes));

            var materialized = codes.ToList();
            if (materialized.Any(c => c == null))
                throw new ArgumentException(
                    "يوجد كود ضريبي فارغ في الكتالوج.", nameof(codes));

            _codes = materialized
                .Select(c => c with
                {
                    Code = (c.Code ?? string.Empty).Trim(),
                    Name = (c.Name ?? string.Empty).Trim(),
                    SourceReference = string.IsNullOrWhiteSpace(c.SourceReference)
                        ? null
                        : c.SourceReference.Trim()
                })
                .ToList();
            Errors = Validate(_codes);
        }

        /// <summary>كل النسخ المدخلة بعد تشذيب النصوص، كما هي.</summary>
        public IReadOnlyList<DatedTaxCode> Codes => _codes;

        /// <summary>أخطاء التحقق بالعربية؛ فارغة يعني كتالوجًا صالحًا.</summary>
        public IReadOnlyList<string> Errors { get; }

        public bool IsValid => Errors.Count == 0;

        /// <summary>
        /// حلّ النسخة السارية من الكود في تاريخ الحركة. الكود غير
        /// حساس لحالة الأحرف. عند غياب الكود أو غياب نسخة سارية
        /// في التاريخ (قبل أول نسخة، أو في فجوة، أو بعد آخر
        /// نسخة منتهية) يُرفض الحل صراحة دون اختراع نسبة.
        /// </summary>
        public TaxCodeResolution Resolve(
            string code, DateOnly date, Plan4TaxKind? expectedKind = null)
        {
            if (!IsValid)
                return TaxCodeResolution.Fail(
                    "catalog-invalid",
                    "كتالوج الأكواد الضريبية غير صالح: "
                    + string.Join(" ", Errors));

            string wanted = (code ?? string.Empty).Trim();
            if (wanted.Length == 0)
                return TaxCodeResolution.Fail(
                    "code-empty", "الكود الضريبي فارغ.");

            var versions = _codes
                .Where(c => string.Equals(
                    c.Code, wanted, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (versions.Count == 0)
                return TaxCodeResolution.Fail(
                    "code-unknown",
                    $"الكود الضريبي «{wanted}» غير معرّف في الكتالوج.");

            var effective = versions.FirstOrDefault(c => c.IsEffectiveOn(date));
            if (effective == null)
                return TaxCodeResolution.Fail(
                    "code-not-effective",
                    $"لا توجد نسخة سارية من الكود «{wanted}» في تاريخ "
                    + $"{date:yyyy-MM-dd}؛ أدخل نسخة مؤرخة تغطي هذا "
                    + "التاريخ بدل افتراض نسبة.");

            if (expectedKind.HasValue && effective.Kind != expectedKind.Value)
                return TaxCodeResolution.Fail(
                    "code-kind-mismatch",
                    $"الكود «{wanted}» نوعه {KindName(effective.Kind)} "
                    + $"وليس {KindName(expectedKind.Value)}.");

            return TaxCodeResolution.Ok(effective);
        }

        internal static string KindName(Plan4TaxKind kind) =>
            kind == Plan4TaxKind.Vat
                ? "ضريبة قيمة مضافة"
                : "خصم من المنبع";

        private static IReadOnlyList<string> Validate(
            IReadOnlyList<DatedTaxCode> codes)
        {
            var errors = new List<string>();

            foreach (var code in codes)
            {
                string label = code.Code.Length == 0
                    ? "كود ضريبي بلا رمز"
                    : $"الكود «{code.Code}»";
                if (code.Code.Length == 0)
                    errors.Add("يوجد كود ضريبي برمز فارغ.");
                if (code.Name.Length == 0)
                    errors.Add($"{label}: الاسم فارغ.");
                if (code.RatePercent < 0m || code.RatePercent > 100m)
                    errors.Add(
                        $"{label}: النسبة المدخلة {code.RatePercent} خارج "
                        + "المدى 0–100%.");
                if (code.EffectiveTo.HasValue
                    && code.EffectiveTo.Value < code.EffectiveFrom)
                    errors.Add(
                        $"{label}: تاريخ انتهاء السريان قبل تاريخ بدئه.");
            }

            foreach (var group in codes
                         .Where(c => c.Code.Length > 0)
                         .GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase))
            {
                var versions = group
                    .OrderBy(c => c.EffectiveFrom)
                    .ThenBy(c => c.EffectiveTo ?? DateOnly.MaxValue)
                    .ToList();

                if (versions.Select(c => c.Kind).Distinct().Count() > 1)
                    errors.Add(
                        $"الكود «{group.Key}» تغيّر نوعه بين نسخه؛ "
                        + "النوع ثابت للكود الواحد عبر الزمن.");

                for (int i = 1; i < versions.Count; i++)
                {
                    var previous = versions[i - 1];
                    var current = versions[i];
                    DateOnly previousEnd =
                        previous.EffectiveTo ?? DateOnly.MaxValue;
                    if (current.EffectiveFrom <= previousEnd)
                        errors.Add(
                            $"الكود «{group.Key}» له نسختان متداخلتان في "
                            + $"السريان حول {current.EffectiveFrom:yyyy-MM-dd}؛ "
                            + "أنهِ النسخة السابقة قبل بدء اللاحقة.");
                }
            }

            return errors;
        }
    }

    /// <summary>تقريب نقود الوحدة: قرشان، نصف بعيدًا عن الصفر.</summary>
    internal static class Plan4TaxMoney
    {
        public static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
