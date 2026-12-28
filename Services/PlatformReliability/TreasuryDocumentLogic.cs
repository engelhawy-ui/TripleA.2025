// TreasuryDocumentLogic.cs — «خزينة موثقة»: منطق نقي لتوثيق
// حركة الخزينة بمستندها (2026-12-26).
//
// ما كان موجودًا قبل هذا الملف ولا يُكرَّر هنا:
// - حركة الخزينة نفسها وأرصدتها وتقاريرها (TreasuryTransaction
//   وTreasuryBalanceService وتقارير الخزينة)، ومن سجّلها
//   (CreatedByUserId/Username)، وتدقيق تغييراتها بسلسلة تجزئة
//   (DataAuditService يشمل TreasuryTransaction).
// الناقص: لا حقل في حركة الخزينة اليوم لمستند مؤيد (رقم سند
// قبض/صرف أو تحويل بنكي أو شيك أو فاتورة) ولا لمرفقه، فلا
// يمكن إثبات «هذه الحركة موثقة» ولا كشف تكرار رقم مستند.
// هذا الملف عقد التوثيق وحكمه النقي فقط: لا أعمدة ولا ترحيل
// ولا شاشة — ربطه بكيان الخزينة قرار ترحيل مستقل للمنسق/سند،
// وعندها تُحفظ الحقول كما هي هنا حرفيًا.
//
// كل المبالغ decimal؛ مطابقة مبلغ المستند بمبلغ الحركة
// بسماحية قرش واحد (0.01) لا أكثر، فلا يمر فرق حقيقي صامتًا.
using System.Text;

namespace SimpleAccountingAppNew.Services.PlatformReliability
{
    /// <summary>نوع المستند المؤيد لحركة خزينة.</summary>
    public enum TreasuryDocumentKind
    {
        /// <summary>سند قبض (وارد).</summary>
        ReceiptVoucher,
        /// <summary>سند صرف (منصرف).</summary>
        PaymentVoucher,
        /// <summary>تحويل/إيداع بنكي أو محفظة برقم عملية.</summary>
        BankTransfer,
        /// <summary>شيك.</summary>
        Cheque,
        /// <summary>فاتورة مورد/عميل.</summary>
        Invoice,
        /// <summary>عقد أو محضر.</summary>
        Contract,
        /// <summary>مستند آخر يسميه المستخدم في البيان.</summary>
        Other
    }

    /// <summary>
    /// دليل توثيق حركة واحدة: نوع المستند ورقمه وجهته وتاريخه
    /// ومبلغه كما هو مكتوب فيه، وبصمة مرفقه إن وُجدت صورة/مسح.
    /// الرقم نصي دائمًا (أرقام سندات بأصفار بادئة وحروف)،
    /// والمبلغ decimal كما في المستند لا كما في الحركة.
    /// </summary>
    public sealed record TreasuryDocumentEvidence(
        TreasuryDocumentKind Kind,
        string? ReferenceNumber,
        string? Issuer,
        DateTime? DocumentDate,
        decimal? DocumentAmount,
        string? AttachmentFileName,
        string? AttachmentSha256Hex);

    /// <summary>
    /// سياسة التوثيق كما يقررها المكتب: فوق أي مبلغ يصبح
    /// المستند إلزاميًا، وهل يُشترط مرفق مصوَّر أم يكفي رقم
    /// المستند. الافتراضي هنا محافظ للعرض فقط — تفعيل الإلزام
    /// قرار باشمهندس/سند، وهذا المنطق يحكم ولا يفرض وحده.
    /// </summary>
    public sealed record TreasuryDocumentPolicy(
        decimal? RequireDocumentAboveAmount,
        bool RequireAttachment,
        bool InternalTransferExempt)
    {
        /// <summary>سياسة عرض: مستند لكل حركة، بلا اشتراط مرفق.</summary>
        public static TreasuryDocumentPolicy DisplayDefault =>
            new(0m, RequireAttachment: false,
                InternalTransferExempt: true);
    }

    /// <summary>حالة توثيق حركة بعد الحكم عليها.</summary>
    public enum TreasuryDocumentationStatus
    {
        /// <summary>مستند كامل مطابق غير مكرر.</summary>
        Documented,
        /// <summary>مستند موجود لكن ناقص أو غير مطابق.</summary>
        PartiallyDocumented,
        /// <summary>لا مستند رغم أن السياسة تطلبه.</summary>
        Undocumented,
        /// <summary>السياسة لا تطلب مستندًا لهذه الحركة.</summary>
        NotRequired
    }

    /// <summary>حكم التوثيق مع أسبابه العربية جاهزة للعرض.</summary>
    public sealed record TreasuryDocumentationVerdict(
        TreasuryDocumentationStatus Status,
        IReadOnlyList<string> IssuesArabic)
    {
        public bool IsDocumented =>
            Status == TreasuryDocumentationStatus.Documented;
    }

    /// <summary>
    /// حكم توثيق حركة خزينة نقي: مبلغ الحركة ونوعها ودليلها
    /// والسياسة وأرقام مستندات الحركات الأخرى (لكشف التكرار)
    /// مدخلات صريحة — لا قاعدة بيانات ولا جلسة ولا قرص.
    /// </summary>
    public static class TreasuryDocumentLogic
    {
        /// <summary>سماحية مطابقة مبلغ المستند بمبلغ الحركة.</summary>
        public const decimal AmountTolerance = 0.01m;

        public static string KindDisplayName(
            TreasuryDocumentKind kind) => kind switch
        {
            TreasuryDocumentKind.ReceiptVoucher => "سند قبض",
            TreasuryDocumentKind.PaymentVoucher => "سند صرف",
            TreasuryDocumentKind.BankTransfer => "تحويل بنكي/محفظة",
            TreasuryDocumentKind.Cheque => "شيك",
            TreasuryDocumentKind.Invoice => "فاتورة",
            TreasuryDocumentKind.Contract => "عقد/محضر",
            _ => "مستند آخر"
        };

        /// <summary>
        /// تطبيع رقم مستند للمقارنة وكشف التكرار: أرقام عربية
        /// مشرقية (٠١٢٣) وفارسية (۰۱۲۳) إلى غربية، إزالة
        /// المسافات، وحروف كبيرة. الأصفار البادئة تبقى: «٠٠١٢»
        /// و«12» رقما سند مختلفان على الورق فلا يُدمجان.
        /// </summary>
        public static string NormalizeReference(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return string.Empty;
            var builder = new StringBuilder(reference.Length);
            foreach (char c in reference.Trim())
            {
                if (char.IsWhiteSpace(c))
                    continue;
                builder.Append(c switch
                {
                    >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                    >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                    _ => char.ToUpperInvariant(c)
                });
            }
            return builder.ToString();
        }

        /// <summary>
        /// الحكم على حركة واحدة. isInternalTransfer تحويل بين
        /// حسابات الخزينة نفسها (نقدي/بنك/محفظة) لا طرف خارجي
        /// له، فيُعفى إن قالت السياسة ذلك. existingReferences
        /// أرقام مستندات الحركات الأخرى بنفس النوع كما هي
        /// مخزنة؛ التطبيع هنا فلا يحتاج المستدعي تطبيعها.
        /// </summary>
        public static TreasuryDocumentationVerdict Evaluate(
            decimal transactionAmount,
            bool isInternalTransfer,
            TreasuryDocumentEvidence? evidence,
            TreasuryDocumentPolicy policy,
            IEnumerable<string?>? existingReferences = null)
        {
            policy ??= TreasuryDocumentPolicy.DisplayDefault;
            decimal amount = Math.Abs(transactionAmount);

            bool required =
                policy.RequireDocumentAboveAmount.HasValue
                && amount > policy.RequireDocumentAboveAmount.Value
                && !(isInternalTransfer
                     && policy.InternalTransferExempt);
            if (!required && evidence == null)
                return new TreasuryDocumentationVerdict(
                    TreasuryDocumentationStatus.NotRequired,
                    Array.Empty<string>());

            var issues = new List<string>();
            if (evidence == null)
            {
                issues.Add(
                    "حركة بلا مستند مؤيد: أضف رقم سند القبض/الصرف " +
                    "أو رقم عملية التحويل أو الفاتورة.");
                return new TreasuryDocumentationVerdict(
                    TreasuryDocumentationStatus.Undocumented, issues);
            }

            string normalized =
                NormalizeReference(evidence.ReferenceNumber);
            if (normalized.Length == 0)
                issues.Add(
                    $"رقم {KindDisplayName(evidence.Kind)} مفقود.");
            else if (existingReferences != null
                     && existingReferences.Any(other =>
                         NormalizeReference(other) == normalized))
                issues.Add(
                    $"رقم {KindDisplayName(evidence.Kind)} " +
                    $"«{evidence.ReferenceNumber?.Trim()}» مستخدم " +
                    "في حركة أخرى — راجع التكرار قبل الحفظ.");

            if (!evidence.DocumentDate.HasValue)
                issues.Add("تاريخ المستند مفقود.");

            if (!evidence.DocumentAmount.HasValue)
                issues.Add("مبلغ المستند غير مدخل للمطابقة.");
            else if (Math.Abs(
                         Math.Abs(evidence.DocumentAmount.Value)
                         - amount) > AmountTolerance)
                issues.Add(
                    "مبلغ المستند لا يطابق مبلغ الحركة " +
                    $"(المستند {evidence.DocumentAmount.Value:0.00}، " +
                    $"الحركة {amount:0.00}).");

            bool hasAttachment =
                !string.IsNullOrWhiteSpace(
                    evidence.AttachmentFileName)
                && SiteUpdateGuard.IsSha256Hex(
                    evidence.AttachmentSha256Hex);
            if (!string.IsNullOrWhiteSpace(
                    evidence.AttachmentFileName)
                && !SiteUpdateGuard.IsSha256Hex(
                    evidence.AttachmentSha256Hex))
                issues.Add(
                    "مرفق المستند بلا بصمة SHA-256 صالحة، " +
                    "فلا يثبت أن الصورة هي نفسها لاحقًا.");
            if (policy.RequireAttachment && !hasAttachment)
                issues.Add(
                    "السياسة تشترط صورة/مسح المستند مرفقًا بالحركة.");

            return new TreasuryDocumentationVerdict(
                issues.Count == 0
                    ? TreasuryDocumentationStatus.Documented
                    : TreasuryDocumentationStatus.PartiallyDocumented,
                issues);
        }

        /// <summary>
        /// ملخص توثيق فترة: كم حركة موثقة/جزئية/بلا مستند من
        /// أحكام جاهزة — لشارة «خزينة موثقة» في التقارير دون
        /// إعادة حساب الحكم في الواجهة.
        /// </summary>
        public static (int Documented, int Partial,
            int Undocumented, int NotRequired) Summarize(
            IEnumerable<TreasuryDocumentationVerdict> verdicts)
        {
            int documented = 0, partial = 0,
                undocumented = 0, notRequired = 0;
            foreach (TreasuryDocumentationVerdict verdict
                     in verdicts ?? Array.Empty<
                         TreasuryDocumentationVerdict>())
            {
                switch (verdict?.Status)
                {
                    case TreasuryDocumentationStatus.Documented:
                        documented++;
                        break;
                    case TreasuryDocumentationStatus
                        .PartiallyDocumented:
                        partial++;
                        break;
                    case TreasuryDocumentationStatus.Undocumented:
                        undocumented++;
                        break;
                    default:
                        notRequired++;
                        break;
                }
            }
            return (documented, partial, undocumented, notRequired);
        }
    }
}
