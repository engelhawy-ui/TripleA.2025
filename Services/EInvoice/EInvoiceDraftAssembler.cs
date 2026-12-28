using System.Text;

namespace SimpleAccountingAppNew.Services.EInvoice
{
    /// <summary>
    /// مصدر مسودة فاتورة إلكترونية كما تجمعه الواجهة (أو بوابة ويب
    /// لاحقًا) من عقد/دفعة وما يؤكده المستخدم في حوار المسودة.
    /// كل الحقول نصوص/أرقام خام قابلة للتحرير قبل التوليد؛ لا شيء
    /// هنا يُستنتج من قاعدة بيانات ولا يُخترع: كود الصنف ونسبة
    /// الضريبة وكود النشاط وأجزاء العنوان يدخلها/يؤكدها المستخدم،
    /// والمبلغ هو قيمة السطر قبل ضريبة القيمة المضافة كما يشترط
    /// <see cref="EgyptianEInvoiceBuilder"/>.
    /// </summary>
    public sealed class EInvoiceDraftSource
    {
        public string? IssuerName { get; set; }
        /// <summary>الرقم الضريبي للمصدّر (9 أرقام) — من العقد إن وُجد.</summary>
        public string? IssuerTaxId { get; set; }
        public string? IssuerGovernorate { get; set; }
        public string? IssuerCity { get; set; }
        public string? IssuerStreet { get; set; }

        /// <summary>B منشأة / P شخص / F أجنبي — يؤكده المستخدم.</summary>
        public string ReceiverType { get; set; } = "P";
        /// <summary>رقم ضريبي (B) أو قومي (P) أو هوية (F) للمستقبِل.</summary>
        public string? ReceiverId { get; set; }
        public string? ReceiverName { get; set; }
        public string? ReceiverGovernorate { get; set; }
        public string? ReceiverCity { get; set; }
        public string? ReceiverStreet { get; set; }

        /// <summary>وصف الخدمة/الدفعة كما سيظهر في سطر الفاتورة.</summary>
        public string? Description { get; set; }
        /// <summary>كود الصنف — لا يُخترع؛ غيابه يوقف التوليد برسالة تحقق.</summary>
        public string? ItemCode { get; set; }
        /// <summary>قيمة السطر بالجنيه قبل ضريبة القيمة المضافة.</summary>
        public decimal Amount { get; set; }
        /// <summary>نسبة الضريبة بالمئة كما يؤكدها المستخدم (14 تعني 14%).</summary>
        public decimal VatRatePercent { get; set; }

        public string? InternalId { get; set; }
        public string? TaxpayerActivityCode { get; set; }
        public DateTimeOffset IssuedAt { get; set; }
    }

    /// <summary>
    /// ربط نقي بين مصدر مسودة (عقد/دفعة + تأكيد المستخدم) وباني
    /// الفاتورة الإلكترونية: تحويل فقط، بلا واجهة ولا قاعدة بيانات
    /// ولا شبكة ولا توقيع ولا إرسال — صالح كما هو لبوابة الويب.
    /// الناتج دائمًا مسودة JSON غير موقعة وغير مرسلة؛ الإرسال
    /// الفعلي يحتاج منظومة ETA (تسجيل وختم إلكتروني واعتماد
    /// وأكواد) وهو خارج هذا المسار تمامًا.
    /// </summary>
    public static class EInvoiceDraftAssembler
    {
        /// <summary>
        /// تنبيه صريح يجب أن يرافق المسودة في أي واجهة تعرضها أو
        /// تحفظها، حتى لا تُقرأ المسودة كفاتورة رسمية.
        /// </summary>
        public const string DraftWarning =
            "تنبيه: هذه مسودة JSON فقط — غير موقعة وغير مرسلة إلى " +
            "مصلحة الضرائب، ولا تُعد فاتورة إلكترونية رسمية. الإرسال " +
            "الفعلي يحتاج التسجيل في منظومة الفاتورة الإلكترونية ETA " +
            "وختمًا إلكترونيًا وبيانات اعتماد وأكواد أصناف ونشاط معتمدة.";

        /// <summary>تحويل المصدر إلى مدخلات الباني دون أي افتراض خفي.</summary>
        public static EgyptianEInvoiceInput ToInput(EInvoiceDraftSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return new EgyptianEInvoiceInput
            {
                Issuer = new EgyptianEInvoiceParty
                {
                    Type = "B",
                    Id = Clean(source.IssuerTaxId),
                    Name = Clean(source.IssuerName),
                    Governorate = Clean(source.IssuerGovernorate),
                    City = Clean(source.IssuerCity),
                    Street = Clean(source.IssuerStreet)
                },
                Receiver = new EgyptianEInvoiceParty
                {
                    Type = Clean(source.ReceiverType).ToUpperInvariant(),
                    Id = Clean(source.ReceiverId),
                    Name = Clean(source.ReceiverName),
                    Governorate = Clean(source.ReceiverGovernorate),
                    City = Clean(source.ReceiverCity),
                    Street = Clean(source.ReceiverStreet)
                },
                DateTimeIssued = source.IssuedAt,
                InternalId = NullIfBlank(source.InternalId),
                TaxpayerActivityCode = NullIfBlank(source.TaxpayerActivityCode),
                Lines = new System.Collections.Generic.List<EgyptianEInvoiceLineInput>
                {
                    new EgyptianEInvoiceLineInput
                    {
                        Description = Clean(source.Description),
                        ItemCode = Clean(source.ItemCode),
                        Quantity = 1m,
                        UnitPrice = source.Amount,
                        VatRatePercent = source.VatRatePercent
                    }
                }
            };
        }

        /// <summary>
        /// نوع مستقبِل مقترح من طول الرقم فقط (9 = منشأة، 14 = شخص)
        /// ليؤكده المستخدم في الحوار — اقتراح عرض لا حسم، وأي رقم
        /// آخر يبقى «شخص» افتراضيًا قابلًا للتغيير.
        /// </summary>
        public static string InferReceiverType(string? receiverId)
        {
            string id = DigitsOnly(receiverId);
            return id.Length == 9 ? "B" : "P";
        }

        /// <summary>
        /// رقم داخلي مقترح للمسودة من مرجع العقد/الدفعة القائم،
        /// قابل للتحرير؛ تفرّده قبل أي إرسال مستقبلي مسؤولية
        /// المستخدم كما ينص الباني.
        /// </summary>
        public static string SuggestInternalId(
            string? contractNumber, string? paymentCode, int? transactionId)
        {
            string reference = FirstNonBlank(contractNumber, paymentCode)
                ?? (transactionId.HasValue
                    ? "TX-" + transactionId.Value.ToString(
                        System.Globalization.CultureInfo.InvariantCulture)
                    : string.Empty);
            return reference.Length == 0
                ? "DRAFT"
                : "DRAFT-" + reference;
        }

        /// <summary>
        /// اسم ملف مقترح لحفظ المسودة: حروف/أرقام لاتينية وشرطات
        /// فقط حتى يصلح على أي نظام ملفات، وبادئة draft صريحة حتى
        /// لا يُقرأ الملف المحفوظ كفاتورة رسمية.
        /// </summary>
        public static string SuggestFileName(string? internalId, DateTime date)
        {
            var sb = new StringBuilder();
            foreach (char c in Clean(internalId))
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_')
                    sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-')
                    sb.Append('-');
            }
            string slug = sb.ToString().Trim('-');
            if (slug.Length == 0) slug = "draft";
            string stamp = date.ToString(
                "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            return $"einvoice-draft-{slug}-{stamp}.json";
        }

        private static string Clean(string? value) =>
            (value ?? string.Empty).Trim();

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string DigitsOnly(string? value) =>
            new string(Clean(value).Where(c => c >= '0' && c <= '9').ToArray());

        private static string? FirstNonBlank(params string?[] values) =>
            values.Select(NullIfBlank).FirstOrDefault(v => v != null);
    }
}
