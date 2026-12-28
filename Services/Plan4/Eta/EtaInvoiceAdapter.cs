using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.EInvoice;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// بيانات طرف كما يؤكدها المستدعي لمسودة ETA: الاسم والرقم
    /// الضريبي وأجزاء العنوان (محافظة/مدينة/شارع). لا شيء هنا
    /// يُستنتج أو يُفكَّك من نص عنوان حر؛ ما لم يُزوَّد يبقى ناقصًا
    /// ويظهر في أخطاء التحويل بدل أن يُخترع.
    /// </summary>
    public sealed record EtaAdapterParty(
        string? Name,
        string? TaxId,
        string? Governorate,
        string? City,
        string? Street);

    /// <summary>
    /// ربط سطر فاتورة قائمة بما لا تحمله الفاتورة أصلًا: كود الصنف
    /// ونسبة ضريبة القيمة المضافة بالمئة (14 تعني 14%). النسبة
    /// قابلة للفراغ عمدًا: الفراغ يعني «غير مؤكدة» ويوقف التحويل،
    /// والصفر الصريح وحده يعني سطرًا بلا ضريبة؛ لا نسبة افتراضية
    /// في هذا المحول أبدًا. أسعار وحدات الفاتورة تُعامل كما يشترط
    /// <see cref="EgyptianEInvoiceBuilder"/>: قبل ضريبة القيمة
    /// المضافة، ويتحقق المحول من ذلك بمطابقة الإجمالي المحسوب
    /// شاملًا الضريبة مع إجمالي الفاتورة المسجل قرشًا بقرش.
    /// </summary>
    public sealed record EtaAdapterLineMapping(
        string? ItemCode,
        decimal? VatRatePercent);

    /// <summary>
    /// خيارات تحويل فاتورة شراء قائمة إلى مسودة ETA. الاتجاه ثابت
    /// وصريح: المورد هو المصدّر والمكتب هو المستقبِل، فالمسودة
    /// للمراجعة والمطابقة الداخلية؛ إرسال فاتورة المورد إلى
    /// المنظومة مسؤولية مصدّرها، وهذا المحول لا يوقّع ولا يرسل
    /// شيئًا لأي جهة في كل الأحوال.
    /// اسم المصدّر ورقمه الضريبي يرجعان لبيانات المورد المسجلة إن
    /// تُركا فارغين هنا، أما أجزاء عنوانه وبيانات المستقبِل كلها
    /// فيزوّدها المستدعي لأن الفاتورة لا تحملها مقسّمة.
    /// </summary>
    public sealed class EtaInvoiceAdapterOptions
    {
        /// <summary>المصدّر (المورد): الاسم/الرقم اختياريان هنا للرجوع للمورد، والعنوان مطلوب.</summary>
        public EtaAdapterParty? Issuer { get; init; }

        /// <summary>المستقبِل (المكتب) كاملًا كما يؤكده المستدعي.</summary>
        public EtaAdapterParty? Receiver { get; init; }

        /// <summary>
        /// ربط كل سطر بكوده ونسبته، بنفس ترتيب بنود الفاتورة
        /// وعددها بالضبط؛ اختلاف العدد يوقف التحويل حتى لا ينزاح
        /// كود أو نسبة إلى سطر غير سطرها.
        /// </summary>
        public IReadOnlyList<EtaAdapterLineMapping>? Lines { get; init; }

        /// <summary>
        /// تاريخ ووقت الإصدار كما يؤكده المستدعي؛ تاريخه يجب أن
        /// يطابق تاريخ الفاتورة المسجل، فلا يُخترع وقت ولا يُنقل
        /// تاريخ الفاتورة صامتًا.
        /// </summary>
        public DateTimeOffset IssuedAt { get; init; }

        /// <summary>
        /// الرقم الداخلي (internalID). الفراغ يعني الاشتقاق
        /// الحتمي «PI-{معرف الفاتورة}» حتى لا تتكرر مسودتان
        /// لفاتورة واحدة برقمين مختلفين.
        /// </summary>
        public string? InternalId { get; init; }

        /// <summary>كود نشاط المموّل إن زوّده المستدعي؛ لا يُخترع.</summary>
        public string? TaxpayerActivityCode { get; init; }
    }

    /// <summary>خطأ تحويل واحد: كود ثابت ورسالة عربية جاهزة للعرض.</summary>
    public sealed record EtaInvoiceAdapterError(string Code, string Message);

    /// <summary>
    /// مسودة ETA ناتجة من فاتورة قائمة: مدخلات الباني ومستنده
    /// المحسوب ومستند دورة الحياة بحالة مسودة وبصمة حمولته.
    /// غير موقعة وغير مرسلة دائمًا، ولا تُقرأ كفاتورة رسمية.
    /// </summary>
    public sealed class EtaInvoiceDraft
    {
        internal EtaInvoiceDraft(
            int sourceInvoiceId,
            string sourceInvoiceNumber,
            EgyptianEInvoiceInput input,
            EgyptianEInvoiceResult built,
            EtaDocument document)
        {
            SourceInvoiceId = sourceInvoiceId;
            SourceInvoiceNumber = sourceInvoiceNumber;
            Input = input;
            Built = built;
            Document = document;
        }

        /// <summary>معرف فاتورة الشراء القائمة التي جاءت منها المسودة.</summary>
        public int SourceInvoiceId { get; }

        /// <summary>رقم فاتورة الشراء كما هو مسجل عند المورد.</summary>
        public string SourceInvoiceNumber { get; }

        /// <summary>الرقم الداخلي للمسودة (internalID في JSON).</summary>
        public string InternalId => Document.InternalId;

        /// <summary>مدخلات الباني كما حُوّلت، للمراجعة قبل أي خطوة لاحقة.</summary>
        public EgyptianEInvoiceInput Input { get; }

        /// <summary>المستند المحسوب: JSON غير موقّع وإجمالياته.</summary>
        public EgyptianEInvoiceResult Built { get; }

        /// <summary>مستند دورة الحياة بحالة مسودة وبصمة الحمولة.</summary>
        public EtaDocument Document { get; }

        /// <summary>تنبيه صريح يجب أن يرافق المسودة أينما عُرضت أو حُفظت.</summary>
        public string Warning => EInvoiceDraftAssembler.DraftWarning;

        /// <summary>دائمًا false: المحول لا يوقّع.</summary>
        public bool IsSigned => false;

        /// <summary>دائمًا false: المحول لا يرسل شيئًا لأي جهة.</summary>
        public bool IsSubmitted => false;
    }

    /// <summary>
    /// نتيجة التحويل: إما مسودة كاملة، أو كل أخطاء التحويل مجمعة
    /// بلا مسودة جزئية؛ فلا يدخل مستند نصف صالح دورة الحياة.
    /// </summary>
    public sealed class EtaInvoiceAdapterResult
    {
        private EtaInvoiceAdapterResult(
            EtaInvoiceDraft? draft,
            IReadOnlyList<EtaInvoiceAdapterError> errors)
        {
            Draft = draft;
            Errors = errors;
        }

        public bool Success => Draft != null;
        public EtaInvoiceDraft? Draft { get; }
        public IReadOnlyList<EtaInvoiceAdapterError> Errors { get; }

        internal static EtaInvoiceAdapterResult Ok(EtaInvoiceDraft draft) =>
            new EtaInvoiceAdapterResult(
                draft, Array.Empty<EtaInvoiceAdapterError>());

        internal static EtaInvoiceAdapterResult Fail(
            IReadOnlyList<EtaInvoiceAdapterError> errors) =>
            new EtaInvoiceAdapterResult(null, errors);
    }

    /// <summary>
    /// محول نقي من فواتير الشراء القائمة إلى مسودات ETA (خطة 4،
    /// موجة 4): يقرأ الفاتورة وبنودها وموردها كما هي دون تعديلها،
    /// ويكمل ما لا تحمله (أكواد الأصناف ونسب الضريبة والعناوين
    /// المقسّمة وبيانات المكتب) من خيارات يؤكدها المستدعي، ثم
    /// يبني المستند بالباني القائم ويسجّله مسودة في دورة الحياة
    /// ببصمة SHA-256 لحمولته.
    ///
    /// حدود صريحة:
    /// - لا إرسال ولا توقيع ولا شبكة ولا قاعدة بيانات ولا واجهة؛
    ///   الناتج مسودة JSON غير موقعة وغير مرسلة للمراجعة فقط.
    /// - لا رقم يُخترع: كود صنف أو نسبة ضريبة أو جزء عنوان أو
    ///   كود نشاط غائب يوقف التحويل بخطأ عربي، ولا نسبة افتراضية.
    /// - أسعار الوحدات قبل الضريبة كما يشترط الباني؛ إن لم يطابق
    ///   الإجمالي المحسوب شاملًا الضريبة إجمالي الفاتورة المسجل
    ///   بالقرش رُفض التحويل بدل تعديل أيٍّ منهما صامتًا، فقد
    ///   تكون الأسعار شاملة الضريبة أصلًا أو النسبة غير صحيحة.
    /// - فاتورة غير محفوظة (بلا معرف) لا تُحوَّل، حتى يبقى الرقم
    ///   الداخلي المشتق فريدًا وقابلًا للتتبع لمصدره.
    /// </summary>
    public static class EtaInvoiceAdapter
    {
        /// <summary>
        /// تحويل فاتورة شراء قائمة واحدة إلى مسودة ETA أو أخطاء
        /// مجمعة. الفاتورة ومصدرها لا يُعدَّلان أبدًا.
        /// </summary>
        public static EtaInvoiceAdapterResult Convert(
            PurchaseInvoice invoice,
            EtaInvoiceAdapterOptions options)
        {
            if (invoice == null)
                throw new ArgumentNullException(nameof(invoice));
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            var errors = new List<EtaInvoiceAdapterError>();
            var items = invoice.Items?.ToList()
                ?? new List<PurchaseInvoiceItem>();

            if (invoice.ID <= 0)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.invoice_not_saved",
                    "الفاتورة غير محفوظة بعد (بلا معرف)؛ احفظها أولًا "
                    + "حتى ترتبط المسودة بمصدر ثابت."));
            if (string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.invoice_number_required",
                    "رقم الفاتورة فارغ."));
            if (invoice.InvoiceDate == default)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.invoice_date_required",
                    "تاريخ الفاتورة غير مضبوط."));
            if (invoice.TotalAmount <= 0m
                || decimal.Round(invoice.TotalAmount, 2)
                    != invoice.TotalAmount)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.total_invalid",
                    "إجمالي الفاتورة يجب أن يكون موجبًا وبقرشين على "
                    + "الأكثر دون تقريب صامت."));
            if (options.IssuedAt == default)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.issued_at_required",
                    "تاريخ ووقت إصدار المسودة مطلوبان كما يؤكدهما "
                    + "المستخدم."));
            else if (invoice.InvoiceDate != default
                && options.IssuedAt.Date != invoice.InvoiceDate.Date)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.issued_at_mismatch",
                    "تاريخ إصدار المسودة لا يطابق تاريخ الفاتورة "
                    + "المسجل؛ صحّح أحدهما صراحة قبل التحويل."));

            ValidateItems(items, options.Lines, errors);

            var issuer = ResolveIssuer(invoice, options.Issuer, errors);
            var receiver = ToParty(options.Receiver);

            if (errors.Count > 0)
                return EtaInvoiceAdapterResult.Fail(errors);

            var input = new EgyptianEInvoiceInput
            {
                Issuer = issuer,
                Receiver = receiver,
                DateTimeIssued = options.IssuedAt,
                InternalId = ResolveInternalId(invoice, options),
                TaxpayerActivityCode =
                    NullIfBlank(options.TaxpayerActivityCode),
                Lines = items.Select((item, index) =>
                    new EgyptianEInvoiceLineInput
                    {
                        Description = DescriptionOf(item),
                        ItemCode = Clean(options.Lines![index].ItemCode),
                        Quantity = item.Quantity!.Value,
                        UnitPrice = item.UnitPrice!.Value,
                        VatRatePercent =
                            options.Lines[index].VatRatePercent!.Value
                    }).ToList()
            };

            // تحقق الباني نفسه (أرقام ضريبية وعناوين وأكواد) يبقى
            // مصدر الحقيقة الواحد؛ تُنقل رسائله العربية كما هي.
            foreach (string message in EgyptianEInvoiceBuilder.Validate(input))
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.validation", message));
            if (errors.Count > 0)
                return EtaInvoiceAdapterResult.Fail(errors);

            var built = EgyptianEInvoiceBuilder.Build(input);
            if (built.TotalAmount != invoice.TotalAmount)
            {
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.total_mismatch",
                    "الإجمالي المحسوب شاملًا الضريبة ("
                    + Money(built.TotalAmount)
                    + " جنيه) لا يطابق إجمالي الفاتورة المسجل ("
                    + Money(invoice.TotalAmount)
                    + " جنيه)؛ راجع كون أسعار الوحدات قبل الضريبة "
                    + "ونسب الضريبة المؤكدة، فلن يُعدَّل أي إجمالي "
                    + "صامتًا."));
                return EtaInvoiceAdapterResult.Fail(errors);
            }

            string payloadHash = Sha256Hex(built.Json);
            var document = new EtaDocumentLifecycleService().CreateDraft(
                input.InternalId!,
                EtaDocumentKind.Invoice,
                built.TotalAmount,
                payloadHash);

            return EtaInvoiceAdapterResult.Ok(new EtaInvoiceDraft(
                invoice.ID,
                Clean(invoice.InvoiceNumber),
                input,
                built,
                document));
        }

        /// <summary>
        /// تحويل دفعة فواتير قائمة بترتيبها: فشل فاتورة لا يوقف
        /// الباقي، وتكرار نفس الفاتورة أو نفس الرقم الداخلي داخل
        /// الدفعة يُرفض في موضعه حتى لا تنشأ مسودتان لمصدر واحد.
        /// </summary>
        public static IReadOnlyList<EtaInvoiceAdapterResult> ConvertMany(
            IEnumerable<(PurchaseInvoice Invoice,
                EtaInvoiceAdapterOptions Options)> batch)
        {
            if (batch == null)
                throw new ArgumentNullException(nameof(batch));

            var results = new List<EtaInvoiceAdapterResult>();
            var seenInvoiceIds = new HashSet<int>();
            var seenInternalIds =
                new HashSet<string>(StringComparer.Ordinal);

            foreach (var (invoice, options) in batch)
            {
                if (invoice != null
                    && invoice.ID > 0
                    && !seenInvoiceIds.Add(invoice.ID))
                {
                    results.Add(EtaInvoiceAdapterResult.Fail(
                        new[]
                        {
                            new EtaInvoiceAdapterError(
                                "eta.adapter.duplicate_invoice",
                                "الفاتورة نفسها مكررة داخل الدفعة؛ "
                                + "لن تنشأ لها مسودة ثانية.")
                        }));
                    continue;
                }

                var result = Convert(invoice!, options);
                if (result.Success
                    && !seenInternalIds.Add(result.Draft!.InternalId))
                {
                    result = EtaInvoiceAdapterResult.Fail(new[]
                    {
                        new EtaInvoiceAdapterError(
                            "eta.adapter.duplicate_internal_id",
                            "الرقم الداخلي «" + result.Draft.InternalId
                            + "» مستخدم لمسودة سابقة داخل الدفعة؛ "
                            + "غيّره صراحة قبل التحويل.")
                    });
                }
                results.Add(result);
            }

            return results;
        }

        private static void ValidateItems(
            List<PurchaseInvoiceItem> items,
            IReadOnlyList<EtaAdapterLineMapping>? mappings,
            List<EtaInvoiceAdapterError> errors)
        {
            if (items.Count == 0)
            {
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.items_required",
                    "الفاتورة بلا بنود؛ لن يُخترع سطر من إجماليها."));
                return;
            }

            if (mappings == null || mappings.Count != items.Count)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.line_mappings_mismatch",
                    "ربط أكواد الأصناف ونسب الضريبة يجب أن يكون "
                    + "بعدد بنود الفاتورة نفسه وبترتيبها."));

            for (int i = 0; i < items.Count; i++)
            {
                int number = i + 1;
                var item = items[i];
                if (item == null)
                {
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.item_empty",
                        "بند الفاتورة " + number + " فارغ."));
                    continue;
                }
                if (DescriptionOf(item).Length == 0)
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.item_description_required",
                        "وصف بند الفاتورة " + number + " فارغ."));
                if (!item.Quantity.HasValue || item.Quantity.Value <= 0m)
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.item_quantity_invalid",
                        "كمية بند الفاتورة " + number
                        + " يجب أن تكون مدخلة وأكبر من صفر."));
                if (!item.UnitPrice.HasValue || item.UnitPrice.Value <= 0m)
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.item_unit_price_invalid",
                        "سعر وحدة بند الفاتورة " + number
                        + " يجب أن يكون مدخلًا وأكبر من صفر قبل "
                        + "الضريبة."));

                if (mappings == null || i >= mappings.Count)
                    continue;
                var mapping = mappings[i];
                if (mapping == null
                    || string.IsNullOrWhiteSpace(mapping.ItemCode))
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.item_code_required",
                        "كود صنف بند الفاتورة " + number
                        + " غير مؤكد؛ لن يُخترع."));
                if (mapping?.VatRatePercent == null)
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.vat_rate_required",
                        "نسبة ضريبة بند الفاتورة " + number
                        + " غير مؤكدة؛ أدخلها صراحة ولو صفرًا."));
                else if (mapping.VatRatePercent.Value < 0m
                    || mapping.VatRatePercent.Value > 100m)
                    errors.Add(new EtaInvoiceAdapterError(
                        "eta.adapter.vat_rate_invalid",
                        "نسبة ضريبة بند الفاتورة " + number
                        + " يجب أن تكون بين 0 و100 بالمئة."));
            }
        }

        private static EgyptianEInvoiceParty ResolveIssuer(
            PurchaseInvoice invoice,
            EtaAdapterParty? supplied,
            List<EtaInvoiceAdapterError> errors)
        {
            var supplier = invoice.SupplierOrContractor;
            string suppliedTaxId = DigitsOnly(supplied?.TaxId);
            string supplierTaxId = DigitsOnly(supplier?.TaxNumber);

            // رقم ضريبي مؤكد يخالف رقم المورد المسجل يعني أن
            // المسودة ستُنسب لطرف غير مورد الفاتورة؛ يُرفض صراحة.
            if (suppliedTaxId.Length > 0
                && supplierTaxId.Length > 0
                && suppliedTaxId != supplierTaxId)
                errors.Add(new EtaInvoiceAdapterError(
                    "eta.adapter.issuer_tax_id_mismatch",
                    "الرقم الضريبي المؤكد للمصدّر يخالف الرقم "
                    + "الضريبي المسجل لمورد الفاتورة؛ صحّح أحدهما "
                    + "قبل التحويل."));

            return new EgyptianEInvoiceParty
            {
                Type = "B",
                Id = suppliedTaxId.Length > 0
                    ? suppliedTaxId
                    : supplierTaxId,
                Name = FirstNonBlank(supplied?.Name, supplier?.Name),
                Governorate = Clean(supplied?.Governorate),
                City = Clean(supplied?.City),
                Street = Clean(supplied?.Street)
            };
        }

        private static EgyptianEInvoiceParty ToParty(
            EtaAdapterParty? party) =>
            new EgyptianEInvoiceParty
            {
                // المستقبِل هو المكتب: منشأة دائمًا في هذا الاتجاه.
                Type = "B",
                Id = DigitsOnly(party?.TaxId),
                Name = Clean(party?.Name),
                Governorate = Clean(party?.Governorate),
                City = Clean(party?.City),
                Street = Clean(party?.Street)
            };

        private static string ResolveInternalId(
            PurchaseInvoice invoice,
            EtaInvoiceAdapterOptions options) =>
            NullIfBlank(options.InternalId)
            ?? "PI-" + invoice.ID.ToString(CultureInfo.InvariantCulture);

        private static string DescriptionOf(PurchaseInvoiceItem item) =>
            FirstNonBlank(item.ItemDescription, item.GeneralItem);

        private static string Sha256Hex(string payload)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(
                    Encoding.UTF8.GetBytes(payload));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                    sb.Append(b.ToString(
                        "x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static string Money(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Clean(string? value) =>
            (value ?? string.Empty).Trim();

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // الرقم الضريبي أرقام فقط في ETA؛ الفواصل المسجلة
        // (شرطات/مسافات) تُنزع، ولا يُكمل رقم ناقص أبدًا.
        private static string DigitsOnly(string? value) =>
            new string(Clean(value)
                .Where(c => c >= '0' && c <= '9').ToArray());

        private static string FirstNonBlank(params string?[] values) =>
            values.Select(Clean).FirstOrDefault(v => v.Length > 0)
            ?? string.Empty;
    }
}
