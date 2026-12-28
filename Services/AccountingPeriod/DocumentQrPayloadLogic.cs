using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>
    /// مدخلات حمولة QR لمستند مطبوع. عمدًا بلا بيانات شخصية:
    /// لا اسم عميل ولا هاتف ولا عنوان — كود/رقم المستند والمبلغ
    /// وبصمة المحتوى فقط، حتى لا تسرّب الورقة المطبوعة بيانات.
    /// </summary>
    public sealed record DocumentQrInput(
        string DocumentKind,
        string DocumentNumber,
        DateOnly IssueDate,
        decimal TotalAmount,
        string Currency = "EGP",
        string? IssuerTaxId = null,
        string? ContentHash = null);

    /// <summary>حمولة QR بعد فكّها والتحقق من بصمتها.</summary>
    public sealed record DocumentQrParsed(
        string Version,
        string DocumentKind,
        string DocumentNumber,
        DateOnly IssueDate,
        decimal TotalAmount,
        string Currency,
        string? IssuerTaxId,
        string? ContentHash);

    /// <summary>
    /// منطق حمولة QR للمستندات النقي: صيغة نصية
    /// مُصدَّرة الإصدار TA1 بقيم مُهرَّبة وبصمة SHA-256 مختصرة
    /// تكشف أي تعديل في الرقم أو المبلغ أو التاريخ بعد الطباعة.
    /// هذه بصمة تحقق داخلية للمكتب، وليست صيغة مصلحة الضرائب
    /// (ETA) ولا تدّعي الامتثال لها؛ الفاتورة الإلكترونية لها
    /// مسارها القائم في Services/EInvoice. بلا قاعدة ولا واجهة
    /// ولا مكتبة رسم QR — الرسم خطوة ربط لاحقة (انظر وثيقة الربط).
    /// </summary>
    public static class DocumentQrPayloadLogic
    {
        public const string CurrentVersion = "TA1";
        public const int ChecksumLength = 16;

        /// <summary>يبني الحمولة أو يرمي ArgumentException بسبب عربي واضح.</summary>
        public static string Build(DocumentQrInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            string kind = RequireToken(input.DocumentKind, "نوع المستند");
            string number = RequireToken(input.DocumentNumber, "رقم المستند");
            string currency = RequireToken(input.Currency, "العملة")
                .ToUpperInvariant();
            if (currency.Length != 3 || !IsAsciiLetters(currency))
                throw new ArgumentException("العملة يجب أن تكون رمزًا من 3 حروف مثل EGP.");
            if (input.TotalAmount < 0m)
                throw new ArgumentException(
                    "إجمالي المستند في QR لا يكون سالبًا؛ مستند الخصم/الإلغاء نوع مستقل بمبلغ موجب.");
            string? taxId = NormalizeOptional(input.IssuerTaxId);
            string? hash = NormalizeOptional(input.ContentHash)?.ToLowerInvariant();
            if (hash != null && !IsHex(hash))
                throw new ArgumentException("بصمة المحتوى يجب أن تكون سداسية عشرية (hex).");

            var sb = new StringBuilder();
            sb.Append(CurrentVersion);
            AppendField(sb, "K", kind);
            AppendField(sb, "N", number);
            AppendField(sb, "D", input.IssueDate.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture));
            AppendField(sb, "A", RoundMoney(input.TotalAmount).ToString(
                "0.00", CultureInfo.InvariantCulture));
            AppendField(sb, "C", currency);
            if (taxId != null) AppendField(sb, "T", taxId);
            if (hash != null) AppendField(sb, "H", hash);
            string body = sb.ToString();
            return body + "|S=" + Checksum(body);
        }

        /// <summary>
        /// يفك الحمولة ويتحقق من البصمة. أي تعديل أو حقل مجهول
        /// أو مكرر أو ناقص يُرفض بسبب عربي، ولا يُقبل جزئيًا.
        /// </summary>
        public static bool TryParse(
            string? payload, out DocumentQrParsed? parsed, out string error)
        {
            parsed = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(payload))
            {
                error = "حمولة QR فارغة.";
                return false;
            }
            string text = payload.Trim();
            int sep = text.LastIndexOf("|S=", StringComparison.Ordinal);
            if (sep <= 0)
            {
                error = "حمولة QR بلا بصمة تحقق.";
                return false;
            }
            string body = text[..sep];
            string checksum = text[(sep + 3)..];
            if (checksum.Length != ChecksumLength
                || !string.Equals(checksum, Checksum(body),
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "بصمة QR غير مطابقة — المستند معدَّل أو تالف.";
                return false;
            }

            string[] parts = body.Split('|');
            if (parts.Length < 6 || parts[0] != CurrentVersion)
            {
                error = "إصدار حمولة QR غير معروف.";
                return false;
            }
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq != 1)
                {
                    error = "حقل QR مشوّه.";
                    return false;
                }
                string key = parts[i][..1];
                if (!"KNDACTH".Contains(key) || fields.ContainsKey(key))
                {
                    error = "حقل QR مجهول أو مكرر.";
                    return false;
                }
                fields[key] = Unescape(parts[i][2..]);
            }
            foreach (string required in new[] { "K", "N", "D", "A", "C" })
            {
                if (!fields.TryGetValue(required, out string? v)
                    || string.IsNullOrWhiteSpace(v))
                {
                    error = "حقل QR إلزامي ناقص.";
                    return false;
                }
            }
            if (!DateOnly.TryParseExact(fields["D"], "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out DateOnly date)
                || !decimal.TryParse(fields["A"], NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal amount)
                || amount < 0m)
            {
                error = "تاريخ أو مبلغ QR غير صالح.";
                return false;
            }
            parsed = new DocumentQrParsed(
                parts[0], fields["K"], fields["N"], date, amount,
                fields["C"],
                fields.TryGetValue("T", out string? t) ? t : null,
                fields.TryGetValue("H", out string? h) ? h : null);
            return true;
        }

        /// <summary>هل الحمولة سليمة البصمة ومطابقة للمستند المتوقع؟</summary>
        public static bool Verify(string? payload, DocumentQrInput expected)
        {
            ArgumentNullException.ThrowIfNull(expected);
            if (!TryParse(payload, out DocumentQrParsed? p, out _) || p == null)
                return false;
            return string.Equals(p.DocumentKind, expected.DocumentKind?.Trim(),
                    StringComparison.Ordinal)
                && string.Equals(p.DocumentNumber, expected.DocumentNumber?.Trim(),
                    StringComparison.Ordinal)
                && p.IssueDate == expected.IssueDate
                && p.TotalAmount == RoundMoney(expected.TotalAmount)
                && string.Equals(p.Currency,
                    expected.Currency?.Trim().ToUpperInvariant(),
                    StringComparison.Ordinal)
                && string.Equals(p.IssuerTaxId,
                    NormalizeOptional(expected.IssuerTaxId), StringComparison.Ordinal)
                && string.Equals(p.ContentHash,
                    NormalizeOptional(expected.ContentHash)?.ToLowerInvariant(),
                    StringComparison.Ordinal);
        }

        /// <summary>بصمة محتوى كاملة (hex صغير) لنص قانوني يبنيه المستدعي.</summary>
        public static string ContentHashOf(string canonicalContent)
        {
            ArgumentNullException.ThrowIfNull(canonicalContent);
            return Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(canonicalContent))).ToLowerInvariant();
        }

        private static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static string Checksum(string body) =>
            ContentHashOf(body)[..ChecksumLength];

        private static void AppendField(StringBuilder sb, string key, string value) =>
            sb.Append('|').Append(key).Append('=').Append(Escape(value));

        private static string Escape(string value) => value
            .Replace("%", "%25").Replace("|", "%7C")
            .Replace("=", "%3D").Replace("\r", "%0D").Replace("\n", "%0A");

        private static string Unescape(string value)
        {
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] == '%' && i + 2 < value.Length
                    && int.TryParse(value.AsSpan(i + 1, 2),
                        NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                        out int code))
                {
                    sb.Append((char)code);
                    i += 2;
                }
                else sb.Append(value[i]);
            }
            return sb.ToString();
        }

        private static string RequireToken(string? value, string label)
        {
            string v = (value ?? string.Empty).Trim();
            if (v.Length == 0)
                throw new ArgumentException(label + " مطلوب لحمولة QR.");
            return v;
        }

        private static string? NormalizeOptional(string? value)
        {
            string v = (value ?? string.Empty).Trim();
            return v.Length == 0 ? null : v;
        }

        private static bool IsAsciiLetters(string value)
        {
            foreach (char c in value)
                if (c < 'A' || c > 'Z') return false;
            return true;
        }

        private static bool IsHex(string value)
        {
            foreach (char c in value)
                if (!Uri.IsHexDigit(c)) return false;
            return value.Length > 0;
        }
    }
}
