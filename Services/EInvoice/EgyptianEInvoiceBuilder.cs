using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleAccountingAppNew.Services.EInvoice
{
    /// <summary>طرف فاتورة إلكترونية: مصدّر أو مستقبِل.</summary>
    public sealed class EgyptianEInvoiceParty
    {
        /// <summary>نوع الطرف في منظومة ETA: B منشأة / P شخص / F أجنبي.</summary>
        public string Type { get; set; } = string.Empty;
        /// <summary>الرقم الضريبي (B) أو الرقم القومي (P) أو رقم الهوية (F).</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>المحافظة — تُكتب في JSON بالمفتاح governate كما في ETA.</summary>
        public string Governorate { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Street { get; set; } = string.Empty;
    }

    /// <summary>سطر فاتورة قبل الحساب.</summary>
    public sealed class EgyptianEInvoiceLineInput
    {
        public string Description { get; set; } = string.Empty;
        /// <summary>كود الصنف كما يزوّده الباشمهندس (نظام التكويد يُحسم قبل الإرسال).</summary>
        public string ItemCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        /// <summary>سعر الوحدة بالجنيه قبل ضريبة القيمة المضافة.</summary>
        public decimal UnitPrice { get; set; }
        /// <summary>نسبة ضريبة القيمة المضافة بالمئة: 14 تعني 14%.</summary>
        public decimal VatRatePercent { get; set; }
    }

    /// <summary>مدخلات بناء مستند فاتورة إلكترونية مصرية.</summary>
    public sealed class EgyptianEInvoiceInput
    {
        public EgyptianEInvoiceParty? Issuer { get; set; }
        public EgyptianEInvoiceParty? Receiver { get; set; }
        public List<EgyptianEInvoiceLineInput>? Lines { get; set; }
        public DateTimeOffset DateTimeIssued { get; set; }
        /// <summary>
        /// الرقم الداخلي للفاتورة عند المصدّر (internalID في ETA).
        /// اختياري هنا، لكنه مطلوب قبل الإرسال ومسؤولية تفرّده على المستدعي.
        /// </summary>
        public string? InternalId { get; set; }
        /// <summary>
        /// كود نشاط المموّل (taxpayerActivityCode في ETA).
        /// لا يُخترع: يُمرَّر من الباشمهندس، وغيابه يبقي الحقل خارج JSON.
        /// </summary>
        public string? TaxpayerActivityCode { get; set; }
    }

    /// <summary>سطر محسوب: إجمالي بيع وضريبة وإجمالي سطر، كلها بقرشين.</summary>
    public sealed record EgyptianEInvoiceComputedLine(
        string Description,
        string ItemCode,
        decimal Quantity,
        decimal UnitPrice,
        decimal VatRatePercent,
        decimal SalesTotal,
        decimal TaxAmount,
        decimal LineTotal);

    /// <summary>نتيجة البناء: JSON المستند وإجمالياته المحسوبة.</summary>
    public sealed class EgyptianEInvoiceResult
    {
        public string Json { get; init; } = string.Empty;
        public DateTimeOffset DateTimeIssuedUtc { get; init; }
        public IReadOnlyList<EgyptianEInvoiceComputedLine> Lines { get; init; }
            = Array.Empty<EgyptianEInvoiceComputedLine>();
        public decimal TotalSalesAmount { get; init; }
        public decimal TotalDiscountAmount { get; init; }
        public decimal NetAmount { get; init; }
        public decimal TotalTaxAmount { get; init; }
        public decimal TotalAmount { get; init; }
        /// <summary>دائمًا false: هذا الباني لا يوقّع.</summary>
        public bool IsSigned => false;
        /// <summary>دائمًا false: هذا الباني لا يرسل شيئًا لأي جهة.</summary>
        public bool IsSubmitted => false;
    }

    /// <summary>أخطاء تحقق الفاتورة الإلكترونية برسائل عربية جاهزة للعرض.</summary>
    public sealed class EgyptianEInvoiceValidationException
        : InvalidOperationException
    {
        public EgyptianEInvoiceValidationException(
            IReadOnlyList<string> errors)
            : base(string.Join(Environment.NewLine, errors))
        {
            Errors = errors;
        }

        public IReadOnlyList<string> Errors { get; }
    }

    /// <summary>
    /// أساس الفاتورة الإلكترونية المصرية (ETA) — باني نقي فقط:
    /// تحقق صريح وحساب إجماليات وضريبة وإنتاج JSON ببنية مستند ETA
    /// (documentType = I). لا قاعدة بيانات ولا واجهة ولا شبكة هنا.
    ///
    /// حدود صريحة لا تُنسى:
    /// - الناتج غير موقّع وغير مرسَل؛ حقل التوقيع signatures يخرج
    ///   فارغًا عمدًا، وIsSigned/IsSubmitted دائمًا false.
    /// - الإرسال الفعلي يحتاج تسجيلًا في منظومة ETA وختمًا
    ///   إلكترونيًا وبيانات اعتماد وأكواد أصناف/نشاط من الباشمهندس،
    ///   ولا شيء من ذلك موجود أو مخترع في هذا الملف.
    /// - قبل أي إرسال مستقبلي يجب حسم ما لم يُخترع هنا: نظام تكويد
    ///   الصنف (EGS/GS1) ووحدة القياس ونوع الضريبة الفرعي subType
    ///   وكود النشاط والرقم الداخلي، ثم مطابقة المستند لمخطط ETA
    ///   الرسمي وبيئة الاختبار؛ هذا JSON مسودة بنيوية لا ضمان قبول.
    /// - لا خصومات في المدخلات الحالية، فإجمالي الخصم صفر صراحة
    ///   والصافي يساوي إجمالي البيع.
    /// - العملة جنيه مصري (EGP) والدولة EG والفرع الرئيسي branchID = 0
    ///   افتراضات معلنة تُراجع عند التكامل الفعلي.
    /// </summary>
    public static class EgyptianEInvoiceBuilder
    {
        /// <summary>إصدار بنية مستند ETA (documentTypeVersion).</summary>
        public const string DocumentTypeVersion = "1.0";

        /// <summary>نوع مستند الفاتورة في ETA.</summary>
        public const string DocumentType = "I";

        /// <summary>كود ضريبة القيمة المضافة في ETA.</summary>
        public const string VatTaxType = "T1";

        /// <summary>
        /// تحقق صريح يجمع كل الأخطاء برسائل عربية دون رمي استثناء.
        /// قائمة فارغة تعني أن المدخلات صالحة للبناء.
        /// </summary>
        public static IReadOnlyList<string> Validate(
            EgyptianEInvoiceInput? input)
        {
            var errors = new List<string>();
            if (input == null)
            {
                errors.Add("بيانات الفاتورة الإلكترونية غير موجودة.");
                return errors;
            }

            ValidateParty(input.Issuer, "المصدّر", isIssuer: true, errors);
            ValidateParty(input.Receiver, "المستقبِل", isIssuer: false, errors);

            if (input.DateTimeIssued == default)
                errors.Add("تاريخ ووقت إصدار الفاتورة غير مضبوط.");

            if (input.Lines == null || input.Lines.Count == 0)
            {
                errors.Add("الفاتورة بلا سطور؛ أضف سطرًا واحدًا على الأقل.");
                return errors;
            }

            for (int i = 0; i < input.Lines.Count; i++)
            {
                var line = input.Lines[i];
                int number = i + 1;
                if (line == null)
                {
                    errors.Add($"السطر {number} فارغ.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line.Description))
                    errors.Add($"وصف السطر {number} فارغ.");
                if (string.IsNullOrWhiteSpace(line.ItemCode))
                    errors.Add($"كود صنف السطر {number} فارغ.");
                if (line.Quantity <= 0)
                    errors.Add($"كمية السطر {number} يجب أن تكون أكبر من صفر.");
                if (line.UnitPrice <= 0)
                    errors.Add($"سعر وحدة السطر {number} يجب أن يكون أكبر من صفر.");
                if (line.VatRatePercent < 0 || line.VatRatePercent > 100)
                    errors.Add(
                        $"نسبة ضريبة القيمة المضافة في السطر {number} " +
                        "يجب أن تكون بين 0 و100 بالمئة.");
            }

            return errors;
        }

        /// <summary>
        /// يبني المستند أو يرمي EgyptianEInvoiceValidationException
        /// بكل رسائل التحقق العربية. الحساب decimal والتقريب لقرشين
        /// (نصف قرش لأعلى) على مستوى السطر، والإجماليات مجموع
        /// السطور المقرّبة حتى يتطابق JSON مع نفسه.
        /// </summary>
        public static EgyptianEInvoiceResult Build(
            EgyptianEInvoiceInput input)
        {
            var errors = Validate(input);
            if (errors.Count > 0)
                throw new EgyptianEInvoiceValidationException(errors);

            var issuer = input.Issuer!;
            var receiver = input.Receiver!;

            var computed = new List<EgyptianEInvoiceComputedLine>();
            foreach (var line in input.Lines!)
            {
                decimal salesTotal = Money(line.Quantity * line.UnitPrice);
                decimal taxAmount = Money(
                    salesTotal * line.VatRatePercent / 100m);
                computed.Add(new EgyptianEInvoiceComputedLine(
                    Clean(line.Description),
                    Clean(line.ItemCode),
                    line.Quantity,
                    line.UnitPrice,
                    line.VatRatePercent,
                    salesTotal,
                    taxAmount,
                    salesTotal + taxAmount));
            }

            decimal totalSales = computed.Sum(l => l.SalesTotal);
            decimal totalTax = computed.Sum(l => l.TaxAmount);
            // لا خصومات في المدخلات الحالية: صفر صريح لا غائب
            decimal totalDiscount = 0m;
            decimal netAmount = totalSales - totalDiscount;
            decimal totalAmount = netAmount + totalTax;
            var issuedUtc = input.DateTimeIssued.ToUniversalTime();

            var invoiceLines = new JsonArray();
            foreach (var line in computed)
            {
                invoiceLines.Add(new JsonObject
                {
                    ["description"] = line.Description,
                    ["itemCode"] = line.ItemCode,
                    ["quantity"] = JsonValue.Create(line.Quantity),
                    ["unitValue"] = new JsonObject
                    {
                        ["currencySold"] = "EGP",
                        ["amountEGP"] = JsonValue.Create(line.UnitPrice)
                    },
                    ["salesTotal"] = JsonValue.Create(line.SalesTotal),
                    ["discount"] = new JsonObject
                    {
                        ["rate"] = JsonValue.Create(0m),
                        ["amount"] = JsonValue.Create(0m)
                    },
                    ["netTotal"] = JsonValue.Create(line.SalesTotal),
                    ["itemsDiscount"] = JsonValue.Create(0m),
                    ["totalTaxableFees"] = JsonValue.Create(0m),
                    ["valueDifference"] = JsonValue.Create(0m),
                    ["taxableItems"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["taxType"] = VatTaxType,
                            ["amount"] = JsonValue.Create(line.TaxAmount),
                            ["rate"] = JsonValue.Create(line.VatRatePercent)
                        }
                    },
                    ["total"] = JsonValue.Create(line.LineTotal)
                });
            }

            var root = new JsonObject
            {
                ["issuer"] = PartyJson(issuer),
                ["receiver"] = PartyJson(receiver),
                ["documentType"] = DocumentType,
                ["documentTypeVersion"] = DocumentTypeVersion,
                ["dateTimeIssued"] = issuedUtc.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture)
            };

            // لا تُخترع أكواد: الحقل يدخل فقط إذا زوّده المستدعي
            if (!string.IsNullOrWhiteSpace(input.TaxpayerActivityCode))
                root["taxpayerActivityCode"] =
                    Clean(input.TaxpayerActivityCode);
            if (!string.IsNullOrWhiteSpace(input.InternalId))
                root["internalID"] = Clean(input.InternalId);

            root["invoiceLines"] = invoiceLines;
            root["totalDiscountAmount"] = JsonValue.Create(totalDiscount);
            root["totalSalesAmount"] = JsonValue.Create(totalSales);
            root["netAmount"] = JsonValue.Create(netAmount);
            root["taxTotals"] = new JsonArray
            {
                new JsonObject
                {
                    ["taxType"] = VatTaxType,
                    ["amount"] = JsonValue.Create(totalTax)
                }
            };
            root["totalAmount"] = JsonValue.Create(totalAmount);
            root["extraDiscountAmount"] = JsonValue.Create(0m);
            root["totalItemsDiscountAmount"] = JsonValue.Create(0m);
            // توقيع فارغ صريح: المستند غير موقّع وغير مرسَل
            root["signatures"] = new JsonArray
            {
                new JsonObject
                {
                    ["signatureType"] = "I",
                    ["value"] = string.Empty
                }
            };

            string json = root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

            return new EgyptianEInvoiceResult
            {
                Json = json,
                DateTimeIssuedUtc = issuedUtc,
                Lines = computed,
                TotalSalesAmount = totalSales,
                TotalDiscountAmount = totalDiscount,
                NetAmount = netAmount,
                TotalTaxAmount = totalTax,
                TotalAmount = totalAmount
            };
        }

        private static void ValidateParty(
            EgyptianEInvoiceParty? party, string label, bool isIssuer,
            List<string> errors)
        {
            if (party == null)
            {
                errors.Add($"بيانات {label} غير موجودة.");
                return;
            }

            string type = Clean(party.Type).ToUpperInvariant();
            if (type != "B" && type != "P" && type != "F")
                errors.Add(
                    $"نوع {label} يجب أن يكون B (منشأة) أو P (شخص) " +
                    "أو F (أجنبي).");

            string id = Clean(party.Id);
            if (isIssuer)
            {
                // الرقم الضريبي للمصدّر 9 أرقام دائمًا
                if (!IsDigits(id, 9))
                    errors.Add(
                        "الرقم الضريبي للمصدّر يجب أن يكون 9 أرقام بالضبط.");
            }
            else if (type == "B")
            {
                if (!IsDigits(id, 9))
                    errors.Add(
                        "الرقم الضريبي للمستقبِل (منشأة) يجب أن يكون " +
                        "9 أرقام بالضبط.");
            }
            else if (type == "P")
            {
                if (!IsDigits(id, 14))
                    errors.Add(
                        "الرقم القومي للمستقبِل (شخص) يجب أن يكون " +
                        "14 رقمًا بالضبط.");
            }
            else if (type == "F" && id.Length == 0)
            {
                errors.Add("رقم هوية المستقبِل الأجنبي فارغ.");
            }

            if (string.IsNullOrWhiteSpace(party.Name))
                errors.Add($"اسم {label} فارغ.");
            if (string.IsNullOrWhiteSpace(party.Governorate))
                errors.Add($"محافظة عنوان {label} فارغة.");
            if (string.IsNullOrWhiteSpace(party.City))
                errors.Add($"مدينة عنوان {label} فارغة.");
            if (string.IsNullOrWhiteSpace(party.Street))
                errors.Add($"شارع عنوان {label} فارغ.");
        }

        private static JsonObject PartyJson(EgyptianEInvoiceParty party) =>
            new JsonObject
            {
                ["address"] = new JsonObject
                {
                    // الفرع الرئيسي افتراض معلن يُراجع عند التكامل
                    ["branchID"] = "0",
                    ["country"] = "EG",
                    // مفتاح ETA نفسه مكتوب governate لا governorate
                    ["governate"] = Clean(party.Governorate),
                    ["regionCity"] = Clean(party.City),
                    ["street"] = Clean(party.Street)
                },
                ["type"] = Clean(party.Type).ToUpperInvariant(),
                ["id"] = Clean(party.Id),
                ["name"] = Clean(party.Name)
            };

        private static bool IsDigits(string value, int length) =>
            value.Length == length && value.All(c => c >= '0' && c <= '9');

        private static string Clean(string? value) =>
            (value ?? string.Empty).Trim();

        private static decimal Money(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
