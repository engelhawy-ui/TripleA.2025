using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق «إدخال أسرع» النقي (بند 9): ترتيب اقتراحات البنود/الوصف
    /// من القيم السابقة، وأهلية/مسودات «تكرار» حركة عميل ومصروف
    /// مكتب، ومسودة الدفعة التالية للمورد، وقرار عرض زر طباعة
    /// الإيصال في توست النجاح. بلا واجهة وبلا قاعدة بيانات — الشاشات
    /// تجلب القيم السابقة وتمررها هنا، والحفظ نفسه يمر دائمًا بمسار
    /// الحفظ الأصلي في كل شاشة (بمراياه وصلاحياته) لا من هنا.
    /// </summary>
    public static class FasterEntryLogic
    {
        // ---------- اقتراحات من السابق ----------

        /// <summary>قيمة سابقة واحدة مع تاريخ حركتها (للترتيب بالتكرار ثم الأحدث).</summary>
        public sealed record SuggestionSource(string? Value, DateTime Date);

        /// <summary>
        /// تطبيع قيمة اقتراح: قصّ الأطراف وطيّ المسافات الداخلية
        /// المتكررة لمسافة واحدة، حتى لا تتكرر «أتعاب  إشراف» و
        /// «أتعاب إشراف» كاقتراحين.
        /// </summary>
        public static string NormalizeSuggestionValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            return string.Join(" ",
                value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>
        /// ترتيب الاقتراحات من القيم السابقة: الأكثر تكرارًا أولًا،
        /// وعند التساوي الأحدث تاريخًا، ثم أبجديًا لثبات الترتيب.
        /// الفارغ يُتجاهل، والمكرر باختلاف مسافات/حالة أحرف لاتينية
        /// يُدمج ويُعرض بأحدث صياغة له.
        /// </summary>
        public static IReadOnlyList<string> RankSuggestions(
            IEnumerable<SuggestionSource> previous, int max = 30)
        {
            if (previous == null || max <= 0)
                return Array.Empty<string>();

            return previous
                .Select(p => new
                {
                    Value = NormalizeSuggestionValue(p.Value),
                    p.Date
                })
                .Where(p => p.Value.Length > 0)
                .GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    // أحدث صياغة هي المعروضة (حالة الأحرف كما كُتبت أخيرًا)
                    Value = g.OrderByDescending(p => p.Date).First().Value,
                    Count = g.Count(),
                    LastDate = g.Max(p => p.Date)
                })
                .OrderByDescending(g => g.Count)
                .ThenByDescending(g => g.LastDate)
                .ThenBy(g => g.Value, StringComparer.Ordinal)
                .Take(max)
                .Select(g => g.Value)
                .ToList();
        }

        /// <summary>
        /// تصفية الاقتراحات المرتبة بما كتبه المستخدم: ما يبدأ بالنص
        /// قبل ما يحتويه، وبترتيب التكرار/الحداثة داخل كل مجموعة.
        /// النص الفارغ يعيد أول القائمة، والمطابق تمامًا للنص يُستبعد
        /// حتى لا تظهر قائمة باقتراح هو ما كُتب أصلًا.
        /// </summary>
        public static IReadOnlyList<string> FilterSuggestions(
            IReadOnlyList<string> ranked, string? text, int max = 10)
        {
            if (ranked == null || ranked.Count == 0 || max <= 0)
                return Array.Empty<string>();

            var needle = NormalizeSuggestionValue(text);
            if (needle.Length == 0)
                return ranked.Take(max).ToList();

            // المقارنة بتطبيع البحث العربي الموحد على الطرفين
            // («إيجار» يطابق «ايجار») والمعروض يبقى بصياغته الأصلية
            var normalizedNeedle = ArabicTextNormalizer.NormalizeForSearch(needle);
            if (normalizedNeedle.Length == 0)
                return ranked.Take(max).ToList();

            var prefix = new List<string>();
            var contains = new List<string>();
            foreach (var candidate in ranked)
            {
                var normalizedCandidate =
                    ArabicTextNormalizer.NormalizeForSearch(candidate);
                if (normalizedCandidate == normalizedNeedle)
                    continue;
                if (normalizedCandidate.StartsWith(normalizedNeedle,
                        StringComparison.Ordinal))
                    prefix.Add(candidate);
                else if (normalizedCandidate.Contains(normalizedNeedle,
                             StringComparison.Ordinal))
                    contains.Add(candidate);
            }
            return prefix.Concat(contains).Take(max).ToList();
        }

        // ---------- صلاحيات التكرار وزر الإيصال ----------

        /// <summary>
        /// التكرار إضافة جديدة: العارض لا يكرر، والمحاسب/الموظف/
        /// المدير يكررون بصلاحية الإضافة نفسها (v02.15.01).
        /// </summary>
        public static bool CanDuplicate(UserRole? role)
            => PermissionService.Can(role, AppPermission.Create);

        /// <summary>
        /// زر «طباعة إيصال» في التوست: لإضافة جديدة مؤهلة لإيصال
        /// فقط، ولمن يملك صلاحية الطباعة — الموظف يضيف بلا طباعة
        /// فلا يُعرض له زر يرفضه حارس الطباعة عند الضغط.
        /// </summary>
        public static bool ShouldOfferReceiptPrint(
            UserRole? role, bool wasNewEntry, bool receiptEligible)
            => wasNewEntry && receiptEligible
               && PermissionService.Can(role, AppPermission.Print);

        // ---------- تكرار حركة عميل ----------

        /// <summary>نتيجة فحص أهلية التكرار، بسبب عربي جاهز للعرض عند الرفض.</summary>
        public sealed record DuplicateCheck(bool Allowed, string? Reason)
        {
            public static readonly DuplicateCheck Ok = new(true, null);
            public static DuplicateCheck Reject(string reason) => new(false, reason);
        }

        /// <summary>
        /// حركة العميل القابلة للتكرار هي الوارد/المصروف اليدوي فقط.
        /// المرتبطة بفاتورة مشتريات وأتعاب الإشراف المستحقة وتكلفة
        /// المشتريات تُدار من فاتورتها، وتكرارها يدويًا يفصلها عنها
        /// أو يضاعف تكلفة بلا فاتورة — تُرفض بسبب صريح.
        /// </summary>
        public static DuplicateCheck CheckClientTransactionDuplicate(
            Transaction? source)
        {
            if (source == null)
                return DuplicateCheck.Reject("حدّد حركة من الجدول أولًا لتكرارها.");
            if (source.Type == TransactionType.SupervisionFeeAccrual)
                return DuplicateCheck.Reject(
                    "هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُكرَّر يدويًا حتى لا تنفصل عن الفاتورة.");
            if (source.PurchaseInvoiceId.HasValue)
                return DuplicateCheck.Reject(
                    "هذه المعاملة مرتبطة بفاتورة مشتريات ولا تُكرَّر من هنا حتى لا تنفصل عن فاتورتها. كرّر من صفحة المشتريات إن لزم.");
            if (source.Type is not (TransactionType.Income or TransactionType.Expense))
                return DuplicateCheck.Reject(
                    "التكرار للوارد والمصروف اليدوي فقط؛ هذه الحركة من نوع آخر يُدار من مصدره.");
            if (!source.ClientId.HasValue)
                return DuplicateCheck.Reject(
                    "هذه الحركة بلا عميل مرتبط، فلا يمكن تكرارها في حساب عميل.");
            if (source.Amount <= 0)
                return DuplicateCheck.Reject(
                    "مبلغ هذه الحركة غير موجب، فلا تُكرَّر كما هي؛ صحّحها أولًا.");
            if (string.IsNullOrWhiteSpace(source.Item))
                return DuplicateCheck.Reject(
                    "بند هذه الحركة فارغ، فلا تُكرَّر كما هي؛ صحّحها أولًا.");
            return DuplicateCheck.Ok;
        }

        /// <summary>
        /// مسودة تكرار حركة عميل بتاريخ اليوم: نفس العميل والبند
        /// والمبلغ والنوع وطريقة الدفع والموظف والملاحظات، بلا رقم
        /// وبلا رابط فاتورة وبلا أرشفة وبمعرّف مزامنة جديد. المسودة
        /// لا تُحفظ هنا — الشاشة تملأ بها نموذج الإضافة وتمره بمسار
        /// الحفظ الأصلي فتُنشأ مرآة الخزينة من جديد كأي إضافة.
        /// </summary>
        public static Transaction BuildClientTransactionDuplicate(
            Transaction source, DateTime today)
        {
            var check = CheckClientTransactionDuplicate(source);
            if (!check.Allowed)
                throw new InvalidOperationException(check.Reason);

            return new Transaction
            {
                ID = 0,
                ClientId = source.ClientId,
                Item = source.Item.Trim(),
                Amount = source.Amount,
                // دفعة أجنبية تُكرَّر بحقولها الأصلية كما هي
                // (عملة/أصلي/سعر) فيعيد مسار الإضافة حساب
                // معادلها نفسه؛ بلا حقول تبقى جنيهًا.
                OriginalCurrency = source.OriginalCurrency,
                OriginalAmount = source.OriginalAmount,
                ExchangeRateToEgp = source.ExchangeRateToEgp,
                Date = today.Date,
                Notes = source.Notes,
                Type = source.Type,
                PaymentCode = source.PaymentCode ?? string.Empty,
                Operation = source.Operation ?? string.Empty,
                EmployeeId = source.EmployeeId,
                PaymentStatus = "Paid",
                PurchaseInvoiceId = null,
                IsArchived = false,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
        }

        // ---------- تكرار مصروف مكتب ----------

        public static DuplicateCheck CheckOfficeExpenseDuplicate(
            OfficeExpense? source)
        {
            if (source == null)
                return DuplicateCheck.Reject("حدّد مصروفًا من الجدول أولًا لتكراره.");
            if (source.Amount <= 0)
                return DuplicateCheck.Reject(
                    "مبلغ هذا المصروف غير موجب، فلا يُكرَّر كما هو؛ صحّحه أولًا.");
            if (string.IsNullOrWhiteSpace(source.Description))
                return DuplicateCheck.Reject(
                    "وصف هذا المصروف فارغ، فلا يُكرَّر كما هو؛ صحّحه أولًا.");
            return DuplicateCheck.Ok;
        }

        /// <summary>
        /// مسودة تكرار مصروف مكتب بتاريخ اليوم: نفس الوصف والمبلغ
        /// والنوع والفئة وطريقة الدفع والمستلم والملاحظات، بلا رقم
        /// وبمعرّف مزامنة جديد. مرآة الخزينة وصاحب العهدة لا
        /// يُنسخان كروابط — الشاشة تعيد اشتقاقهما في مسار الحفظ
        /// الأصلي (صاحب العهدة من مرآة الأصل اختيارًا في النموذج).
        /// </summary>
        public static OfficeExpense BuildOfficeExpenseDuplicate(
            OfficeExpense source, DateTime today)
        {
            var check = CheckOfficeExpenseDuplicate(source);
            if (!check.Allowed)
                throw new InvalidOperationException(check.Reason);

            return new OfficeExpense
            {
                ID = 0,
                Description = source.Description.Trim(),
                Amount = source.Amount,
                Date = today.Date,
                Notes = source.Notes,
                Category = source.Category ?? string.Empty,
                PaymentMethod = source.PaymentMethod ?? string.Empty,
                Receiver = source.Receiver,
                ExpenseType = string.IsNullOrWhiteSpace(source.ExpenseType)
                    ? "مكتب" : source.ExpenseType,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
        }

        // ---------- دفعة المورد التالية (حفظ وإضافة أخرى) ----------

        /// <summary>
        /// مسودة دفعة مورد جديدة بعد حفظ سابق: يُبقى المورد وطريقة
        /// الدفع والتاريخ (وموظف العهدة إن كانت الطريقة عهدة)،
        /// ويُصفَّر المبلغ وتُمسح الملاحظات وروابط الفاتورة والعميل
        /// والعقد حتى لا تُدفع الفاتورة نفسها مرتين بالقصور الذاتي.
        /// </summary>
        public static SupplierPayment BuildNextSupplierPayment(
            int supplierId, string? paymentMethod, DateTime paymentDate,
            int? employeeId, string transactionNumber)
        {
            return new SupplierPayment
            {
                ID = 0,
                SupplierOrContractorId = supplierId,
                Amount = 0m,
                PaymentDate = paymentDate.Date,
                PaymentMethod = paymentMethod ?? string.Empty,
                EmployeeId = paymentMethod == "عهدة" ? employeeId : null,
                PurchaseInvoiceId = null,
                CustomerId = null,
                ContractId = null,
                SupervisionItemId = null,
                Notes = null,
                TransactionNumber = transactionNumber ?? string.Empty,
                OfficeFeePercentage = 0m,
                OfficeFeeAmount = 0m,
                DeductedFromClient = false,
                CreatedDate = DateTime.Now,
                LastModifiedDate = DateTime.Now,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
        }
    }
}
