using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>بند أتعاب: أساس (تكلفة/قيمة أعمال) × نسبة أتعاب المكتب.</summary>
    public sealed record FeeExtractLineInput(
        string Description, decimal BaseAmount, decimal FeeRatePercent);

    /// <summary>
    /// مدخلات مستخلص أتعاب مقيّد (مجمّد عند الإصدار). النسب كلها
    /// مدخلات من العقد/المستدعي — لا نسبة ضريبية مفترضة هنا:
    /// VAT والخصم من المنبع يُمرَّران صراحة (صفر إن لم ينطبقا)،
    /// وأساس حسابهما إجمالي الأتعاب قبل الاستقطاعات (افتراض
    /// موثق يحتاج تأكيد المحاسب عند الربط، انظر وثيقة الربط).
    /// </summary>
    public sealed record RestrictedFeeExtractInput(
        string ExtractNumber,
        DateOnly IssueDate,
        string ClientCode,
        IReadOnlyList<FeeExtractLineInput> Lines,
        decimal PreviouslyCertifiedFees = 0m,
        decimal? ContractFeeCap = null,
        decimal RetentionPercent = 0m,
        decimal VatPercent = 0m,
        decimal WithholdingPercent = 0m,
        decimal AdvanceDeduction = 0m,
        string? IssuerTaxId = null);

    /// <summary>حالة المستخلص بعد الحساب والقيود.</summary>
    public enum FeeExtractStatus
    {
        /// <summary>صالح للإصدار والتجميد.</summary>
        Issuable,
        /// <summary>يتجاوز سقف أتعاب العقد — لا يُصدر كما هو.</summary>
        BlockedOverCap,
        /// <summary>مدخلات غير صالحة.</summary>
        Invalid
    }

    /// <summary>
    /// نتيجة حساب المستخلص: مبالغ مقربة لقروش، وبصمة لقطة مجمّدة
    /// وحمولة QR عند الصلاحية فقط. لا مال يتحرك هنا أبدًا.
    /// </summary>
    public sealed record RestrictedFeeExtractResult(
        FeeExtractStatus Status,
        IReadOnlyList<string> Errors,
        decimal GrossFees,
        decimal CumulativeCertifiedFees,
        decimal ExcessOverCap,
        decimal MaxIssuableGrossFees,
        decimal RetentionAmount,
        decimal VatAmount,
        decimal WithholdingAmount,
        decimal NetDue,
        string? SnapshotHash,
        string? QrPayload);

    /// <summary>
    /// منطق مستخلص الأتعاب المقيّد النقي (بند 14):
    /// أتعاب لكل بند مقربة لقروش، قيد سقف العقد على التراكمي
    /// (السابق المعتمد + هذا المستخلص)، استقطاعات ونسب صريحة،
    /// ولقطة قانونية ببصمة SHA-256 تُطبع حمولتها QR على المستخلص
    /// فينكشف أي تعديل بعد الإصدار. التجميد الفعلي (حفظ لقطة لا
    /// تُعدَّل وتزامنها) خطوة ربط لاحقة بلا ترحيل في هذه الموجة.
    /// </summary>
    public static class RestrictedFeeExtractLogic
    {
        public const string DocumentKind = "FEE-EXTRACT";

        public static RestrictedFeeExtractResult Compute(
            RestrictedFeeExtractInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(input.ExtractNumber))
                errors.Add("رقم المستخلص مطلوب.");
            if (string.IsNullOrWhiteSpace(input.ClientCode))
                errors.Add("كود العميل مطلوب (كود فقط، لا اسم في اللقطة).");
            if (input.Lines == null || input.Lines.Count == 0)
                errors.Add("المستخلص بلا بنود أتعاب.");
            if (input.PreviouslyCertifiedFees < 0m)
                errors.Add("الأتعاب المعتمدة سابقًا لا تكون سالبة.");
            if (input.ContractFeeCap is < 0m)
                errors.Add("سقف أتعاب العقد لا يكون سالبًا.");
            CheckPercent(errors, input.RetentionPercent, "نسبة الاستقطاع/الضمان");
            CheckPercent(errors, input.VatPercent, "نسبة ضريبة القيمة المضافة");
            CheckPercent(errors, input.WithholdingPercent, "نسبة الخصم من المنبع");
            if (input.AdvanceDeduction < 0m)
                errors.Add("خصم الدفعة المقدمة لا يكون سالبًا.");

            decimal gross = 0m;
            if (input.Lines != null)
            {
                foreach (FeeExtractLineInput line in input.Lines)
                {
                    if (string.IsNullOrWhiteSpace(line.Description))
                        errors.Add("بند أتعاب بلا وصف.");
                    if (line.BaseAmount < 0m)
                        errors.Add("أساس بند أتعاب سالب.");
                    if (line.FeeRatePercent < 0m || line.FeeRatePercent > 100m)
                        errors.Add("نسبة أتعاب بند خارج 0–100%.");
                    gross += Round(line.BaseAmount * line.FeeRatePercent / 100m);
                }
            }
            gross = Round(gross);
            decimal cumulative = Round(input.PreviouslyCertifiedFees + gross);
            decimal excess = input.ContractFeeCap.HasValue
                ? Round(Math.Max(0m, cumulative - input.ContractFeeCap.Value))
                : 0m;
            decimal maxIssuable = input.ContractFeeCap.HasValue
                ? Round(Math.Max(0m,
                    input.ContractFeeCap.Value - input.PreviouslyCertifiedFees))
                : gross;

            decimal retention = Round(gross * input.RetentionPercent / 100m);
            decimal vat = Round(gross * input.VatPercent / 100m);
            decimal withholding = Round(gross * input.WithholdingPercent / 100m);
            decimal net = Round(gross + vat - retention - withholding
                - input.AdvanceDeduction);
            if (errors.Count == 0 && net < 0m)
                errors.Add("صافي المستخلص سالب — راجع الاستقطاعات والدفعة المقدمة.");

            if (errors.Count > 0)
                return new RestrictedFeeExtractResult(
                    FeeExtractStatus.Invalid, errors, gross, cumulative,
                    excess, maxIssuable, retention, vat, withholding, net,
                    null, null);
            if (excess > 0m)
                return new RestrictedFeeExtractResult(
                    FeeExtractStatus.BlockedOverCap,
                    new[]
                    {
                        $"التراكمي {cumulative:0.00} يتجاوز سقف العقد " +
                        $"{input.ContractFeeCap!.Value:0.00} بمقدار {excess:0.00}؛ " +
                        $"أقصى أتعاب قابلة للإصدار الآن {maxIssuable:0.00}."
                    },
                    gross, cumulative, excess, maxIssuable, retention, vat,
                    withholding, net, null, null);

            string snapshot = CanonicalSnapshot(input, gross, cumulative,
                retention, vat, withholding, net);
            string hash = DocumentQrPayloadLogic.ContentHashOf(snapshot);
            string qr = DocumentQrPayloadLogic.Build(new DocumentQrInput(
                DocumentKind, input.ExtractNumber.Trim(), input.IssueDate,
                net, "EGP", input.IssuerTaxId, hash));
            return new RestrictedFeeExtractResult(
                FeeExtractStatus.Issuable, Array.Empty<string>(), gross,
                cumulative, 0m, maxIssuable, retention, vat, withholding,
                net, hash, qr);
        }

        /// <summary>
        /// النص القانوني للقطة المجمّدة: ترتيب ثابت وتنسيق ثابت
        /// بلا ثقافة محلية، فتتطابق البصمة على أي جهاز.
        /// </summary>
        public static string CanonicalSnapshot(
            RestrictedFeeExtractInput input, decimal grossFees,
            decimal cumulativeCertifiedFees, decimal retentionAmount,
            decimal vatAmount, decimal withholdingAmount, decimal netDue)
        {
            var sb = new StringBuilder();
            sb.Append("FEE-EXTRACT-v1");
            Field(sb, "number", input.ExtractNumber.Trim());
            Field(sb, "date", input.IssueDate.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture));
            Field(sb, "client", input.ClientCode.Trim());
            Field(sb, "previously", Money(input.PreviouslyCertifiedFees));
            Field(sb, "cap", input.ContractFeeCap.HasValue
                ? Money(input.ContractFeeCap.Value) : "-");
            if (input.Lines != null)
                foreach (FeeExtractLineInput line in input.Lines)
                {
                    Field(sb, "line", line.Description.Trim());
                    Field(sb, "base", Money(line.BaseAmount));
                    Field(sb, "rate", Money(line.FeeRatePercent));
                    Field(sb, "fee", Money(Round(
                        line.BaseAmount * line.FeeRatePercent / 100m)));
                }
            Field(sb, "retentionPct", Money(input.RetentionPercent));
            Field(sb, "vatPct", Money(input.VatPercent));
            Field(sb, "withholdingPct", Money(input.WithholdingPercent));
            Field(sb, "advance", Money(input.AdvanceDeduction));
            Field(sb, "gross", Money(grossFees));
            Field(sb, "cumulative", Money(cumulativeCertifiedFees));
            Field(sb, "retention", Money(retentionAmount));
            Field(sb, "vat", Money(vatAmount));
            Field(sb, "withholding", Money(withholdingAmount));
            Field(sb, "net", Money(netDue));
            return sb.ToString();
        }

        private static void Field(StringBuilder sb, string key, string value) =>
            sb.Append('\n').Append(key).Append('=')
              .Append(value.Replace("\\", "\\\\").Replace("\n", "\\n"));

        private static string Money(decimal value) =>
            Round(value).ToString("0.00", CultureInfo.InvariantCulture);

        private static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static void CheckPercent(
            List<string> errors, decimal percent, string label)
        {
            if (percent < 0m || percent > 100m)
                errors.Add(label + " خارج 0–100%.");
        }
    }
}
