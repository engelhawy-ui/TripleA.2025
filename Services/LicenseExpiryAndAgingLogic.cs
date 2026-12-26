// LicenseExpiryAndAgingLogic.cs
// [بندا 18 و19] منطق نقي بلا واجهة ولا قاعدة بيانات:
//
// 18) انتهاء الرخصة الصادرة وباقي أتعاب عقد الترخيص:
//     حقول LicenseDetail (رقم/إصدار/مدة/انتهاء) موجودة بالنموذج
//     منذ زمن بلا شاشة ولا تنبيه. هنا اشتقاق الانتهاء وحساب
//     الباقي فقط؛ الشاشة في WorkflowDetailsContent، والتنبيه في
//     SmartAlertsService، وربط الوارد في AccountsContent بتأكيد فقط.
//
// 19) أعمار مديونية الموردين (0-30/31-60/+60 من تاريخ الفاتورة)
//     وأقدم عهدة مفتوحة بعمرها (FIFO) — بلا أي إدخال جديد:
//     كلاهما مشتق من الفواتير/الدفعات وحركات الخزينة القائمة.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مدة صلاحية الرخصة الصادرة واشتقاق انتهائها (بند 18).
    /// الافتراضي الموثق: رخصة البناء صالحة سنة من تاريخ صدورها
    /// (قانون البناء الموحد 119 لسنة 2008 ولائحته التنفيذية)، فالمدة
    /// الافتراضية 12 شهرًا. هي إعداد قابل للتغيير
    /// (AppSettings.LicenseValidityMonths)، وتتجاوزها كل رخصة على
    /// حدة بمدتها الخاصة (LicenseDetail.Duration بالأشهر)، ويعلو
    /// عليهما تاريخ انتهاء مكتوب صراحة في الرخصة نفسها.
    /// </summary>
    public static class LicenseExpiryLogic
    {
        /// <summary>المدة الافتراضية الموثقة: سنة واحدة = 12 شهرًا.</summary>
        public const int DefaultValidityMonths = 12;

        /// <summary>تنبيه أول قبل الانتهاء بهذا العدد من الأيام.</summary>
        public const int FirstWarningDays = 60;
        /// <summary>تنبيه عاجل قبل الانتهاء بهذا العدد من الأيام.</summary>
        public const int UrgentWarningDays = 30;

        /// <summary>أقصى مدة مقبولة (10 سنوات) حتى لا يمر خطأ كتابة صامتًا.</summary>
        public const int MaxValidityMonths = 120;

        /// <summary>تطبيع مدة من الإعدادات: غير الصالحة ترجع للافتراضي الموثق.</summary>
        public static int NormalizeSettingMonths(int? settingMonths) =>
            settingMonths is > 0 and <= MaxValidityMonths
                ? settingMonths.Value
                : DefaultValidityMonths;

        /// <summary>
        /// المدة السارية لرخصة بعينها: مدتها الخاصة إن صالحة،
        /// وإلا إعداد المكتب، وإلا الافتراضي الموثق.
        /// </summary>
        public static int EffectiveValidityMonths(int? licenseMonths, int? settingMonths) =>
            licenseMonths is > 0 and <= MaxValidityMonths
                ? licenseMonths.Value
                : NormalizeSettingMonths(settingMonths);

        /// <summary>
        /// تاريخ انتهاء الرخصة: المكتوب صراحة يعلو دائمًا؛ وإلا
        /// يُشتق من تاريخ الإصدار + المدة السارية؛ وبلا إصدار ولا
        /// انتهاء مكتوب لا تاريخ (لا يُخترع).
        /// </summary>
        public static DateTime? DeriveExpiry(
            DateTime? issueDate, int? licenseMonths, int? settingMonths,
            DateTime? explicitExpiry)
        {
            if (explicitExpiry.HasValue)
                return explicitExpiry.Value.Date;
            if (!issueDate.HasValue)
                return null;
            return issueDate.Value.Date.AddMonths(
                EffectiveValidityMonths(licenseMonths, settingMonths));
        }

        /// <summary>أيام متبقية حتى الانتهاء (سالب = منتهية منذ كذا يوم).</summary>
        public static int DaysRemaining(DateTime expiry, DateTime today) =>
            (expiry.Date - today.Date).Days;

        /// <summary>
        /// أولوية تنبيه الانتهاء، أو null إن لا تنبيه بعد:
        /// منتهية = عاجل جدًا، ≤30 يومًا = عاجل، ≤60 يومًا = متوسط.
        /// المنتهية تبقى ظاهرة حتى تُجدَّد/تُحدَّث بياناتها — اختفاؤها
        /// بعد مهلة هو ما جعل الانتهاء غير مراقب أصلًا.
        /// </summary>
        public static NotificationPriority? AlertPriority(DateTime expiry, DateTime today)
        {
            int days = DaysRemaining(expiry, today);
            if (days < 0) return NotificationPriority.Critical;
            if (days <= UrgentWarningDays) return NotificationPriority.High;
            if (days <= FirstWarningDays) return NotificationPriority.Medium;
            return null;
        }
    }

    /// <summary>عقد ترخيص مرشح لربط وارد عميل به (بند 18).</summary>
    public sealed record OpenLicenseContractCandidate(
        int ContractId, string ContractNumber, DateTime ContractDate,
        decimal TotalFees, decimal Collected, decimal Remaining);

    /// <summary>
    /// باقي أتعاب عقد الترخيص (بند 18): الإجمالي ناقص المحصّل.
    /// المحصّل = مجموع الوارد المرتبط بالعقد صراحة
    /// (Transaction.ProfessionalLicenseContractId، والدفعة الأولى
    /// المسجلة في الخزينة تُربط به أيضًا) + الدفعة الأولى غير
    /// المسجلة بعد في الخزينة (عقود قديمة: مدفوعة بحسب العقد وإن
    /// لم تُقيَّد، فلا تظهر مستحقة مرتين). لا يُستنتج تحصيل من
    /// اسم البند أو مبلغ مطابق أبدًا — الربط صريح فقط.
    /// </summary>
    public static class LicenseFeesLogic
    {
        public static decimal Collected(
            decimal downPaymentAmount, int? downPaymentTransactionId,
            decimal linkedIncomeTotal)
        {
            decimal unregisteredDown = downPaymentTransactionId.HasValue
                ? 0m
                : Math.Max(0m, downPaymentAmount);
            return Math.Max(0m, linkedIncomeTotal) + unregisteredDown;
        }

        /// <summary>الباقي المستحق (قد يكون سالبًا إن حُصّل زيادة — لا يُخفى هنا).</summary>
        public static decimal Remaining(
            decimal totalFees, decimal downPaymentAmount,
            int? downPaymentTransactionId, decimal linkedIncomeTotal) =>
            totalFees - Collected(downPaymentAmount, downPaymentTransactionId, linkedIncomeTotal);

        /// <summary>العقد «مفتوح» لاقتراح الربط ما دام عليه باقٍ موجب.</summary>
        public static bool IsOpen(decimal remaining) => remaining > 0m;

        /// <summary>
        /// ترتيب المرشحين لاقتراح الربط: الأقدم عقدًا أولًا
        /// (الأحق بالتحصيل)، والمفتوح فقط. الاقتراح لا يُنفَّذ إلا
        /// بتأكيد المستخدم — هذه الدالة ترتّب ولا تربط شيئًا.
        /// </summary>
        public static List<OpenLicenseContractCandidate> OrderCandidates(
            IEnumerable<OpenLicenseContractCandidate> candidates) =>
            candidates
                .Where(c => IsOpen(c.Remaining))
                .OrderBy(c => c.ContractDate)
                .ThenBy(c => c.ContractId)
                .ToList();
    }

    /// <summary>فاتورة شراء دافعها المكتب (مدخل أعمار المديونية).</summary>
    public sealed record InvoiceAgingInput(
        int SupplierId, int InvoiceId, DateTime InvoiceDate, decimal TotalAmount);

    /// <summary>دفعة مورد داخلة في رصيده (بصيغة SupplierBalancePaymentFilter).</summary>
    public sealed record SupplierPaymentAgingInput(
        int SupplierId, int? PurchaseInvoiceId, decimal Amount);

    /// <summary>شريحة عمر واحدة: مبلغ وعدد فواتير متبقٍّ فيها.</summary>
    public sealed record AgingBucket(decimal Amount, int InvoiceCount);

    /// <summary>نتيجة أعمار مديونية الموردين.</summary>
    public sealed record DebtAgingResult(
        AgingBucket Days0To30, AgingBucket Days31To60, AgingBucket Over60,
        DateTime? OldestUnpaidInvoiceDate, int OldestUnpaidAgeDays)
    {
        public decimal Total => Days0To30.Amount + Days31To60.Amount + Over60.Amount;
        public int InvoiceCount =>
            Days0To30.InvoiceCount + Days31To60.InvoiceCount + Over60.InvoiceCount;
    }

    /// <summary>
    /// أعمار مديونية الموردين من تاريخ الفاتورة بلا إدخال (بند 19).
    /// المتبقي لكل فاتورة: دفعاتها المرتبطة بها أولًا، ثم الدفعات
    /// غير المرتبطة (وفائض المرتبطة فوق فاتورتها) تُوزَّع على أقدم
    /// فواتير المورد نفسه أولًا (FIFO) — فالمجموع يساوي موجب رصيد
    /// كل مورد بتعريف لوحة الصباح، بلا مقاصة بين الموردين، وفواتير
    /// دفعها العميل مباشرة خارج المدخلات أصلًا (دافعها ليس المكتب).
    /// عمر الفاتورة = اليوم − تاريخها؛ المستقبلية عمرها صفر.
    /// </summary>
    public static class DebtAgingLogic
    {
        public static int AgeDays(DateTime invoiceDate, DateTime today) =>
            Math.Max(0, (today.Date - invoiceDate.Date).Days);

        /// <summary>0 = 0-30 يومًا، 1 = 31-60، 2 = أكثر من 60.</summary>
        public static int BucketIndex(int ageDays) =>
            ageDays <= 30 ? 0 : ageDays <= 60 ? 1 : 2;

        public static DebtAgingResult Compute(
            IEnumerable<InvoiceAgingInput> invoices,
            IEnumerable<SupplierPaymentAgingInput> payments,
            DateTime today)
        {
            var invoiceList = invoices
                .Where(i => i.TotalAmount > 0)
                .OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceId)
                .ToList();
            var remaining = invoiceList.ToDictionary(i => i.InvoiceId, i => i.TotalAmount);
            var byId = invoiceList.ToDictionary(i => i.InvoiceId);

            // دفعات مرتبطة بفاتورة بعينها تنقصها أولًا؛ فائضها يعود
            // لحوض المورد غير المرتبط حتى لا يضيع من الرصيد.
            var poolBySupplier = new Dictionary<int, decimal>();
            foreach (var payment in payments.Where(p => p.Amount > 0))
            {
                decimal amount = payment.Amount;
                if (payment.PurchaseInvoiceId.HasValue &&
                    byId.TryGetValue(payment.PurchaseInvoiceId.Value, out var invoice) &&
                    invoice.SupplierId == payment.SupplierId)
                {
                    decimal applied = Math.Min(amount, remaining[invoice.InvoiceId]);
                    remaining[invoice.InvoiceId] -= applied;
                    amount -= applied;
                }
                if (amount > 0)
                    poolBySupplier[payment.SupplierId] =
                        poolBySupplier.GetValueOrDefault(payment.SupplierId) + amount;
            }

            // الحوض غير المرتبط: أقدم فواتير المورد أولًا.
            foreach (var invoice in invoiceList)
            {
                if (!poolBySupplier.TryGetValue(invoice.SupplierId, out decimal pool) || pool <= 0)
                    continue;
                decimal applied = Math.Min(pool, remaining[invoice.InvoiceId]);
                remaining[invoice.InvoiceId] -= applied;
                poolBySupplier[invoice.SupplierId] = pool - applied;
            }

            var amounts = new decimal[3];
            var counts = new int[3];
            DateTime? oldestDate = null;
            int oldestAge = 0;
            foreach (var invoice in invoiceList)
            {
                decimal left = remaining[invoice.InvoiceId];
                if (left <= 0)
                    continue;
                int age = AgeDays(invoice.InvoiceDate, today);
                int bucket = BucketIndex(age);
                amounts[bucket] += left;
                counts[bucket]++;
                if (oldestDate == null || invoice.InvoiceDate.Date < oldestDate.Value)
                {
                    oldestDate = invoice.InvoiceDate.Date;
                    oldestAge = age;
                }
            }

            return new DebtAgingResult(
                new AgingBucket(amounts[0], counts[0]),
                new AgingBucket(amounts[1], counts[1]),
                new AgingBucket(amounts[2], counts[2]),
                oldestDate, oldestAge);
        }
    }

    /// <summary>عهدة مفتوحة لدى شخص: رصيدها وأقدم مبلغ لم يُصفَّ بعد وعمره.</summary>
    public sealed record OpenCustodyAging(
        int? EmployeeId, string AccountName, decimal Balance,
        DateTime? OldestOpenDate, int OldestAgeDays)
    {
        /// <summary>تجاوزت أقدم عهدة مفتوحة المدة المسموحة؟</summary>
        public bool IsOverdue(int maxAgeDays) =>
            Balance > 0 && OldestOpenDate.HasValue && OldestAgeDays > maxAgeDays;
    }

    /// <summary>
    /// أقدم عهدة مفتوحة بعمرها (بند 19) بطريقة FIFO: كل مبلغ دخل
    /// حساب عهدة «دفعة» بتاريخه، وكل صرف/تصفية منها يستهلك الأقدم
    /// أولًا، فعمر العهدة المفتوحة عمر أقدم دفعة لم تُصفَّ بعد —
    /// لا عمر آخر حركة. الربط بالموظف بمعرفه
    /// (TreasuryTransaction.EmployeeId) لا بمطابقة الاسم: حركة
    /// بمعرف تخص موظفها ولو تغيّر اسم حساب العهدة، وحركات قديمة
    /// بلا معرف تبقى على حسابها كما هي (تُطابَق بالحساب نفسه فقط
    /// لأنها لا تحمل معرفًا أصلًا، ولا يُستنتج موظفها من الاسم).
    /// </summary>
    public static class CustodyAgingLogic
    {
        /// <summary>المدة الافتراضية قبل تنبيه تجاوز العهدة (إعداد قابل للتغيير).</summary>
        public const int DefaultMaxAgeDays = 30;

        public static int NormalizeMaxAgeDays(int? settingDays) =>
            settingDays is > 0 and <= 365 ? settingDays.Value : DefaultMaxAgeDays;

        private sealed class Lot
        {
            public int? EmployeeId;
            public string Account = "";
            public DateTime Date;
            public decimal Remaining;
        }

        public static List<OpenCustodyAging> Compute(
            IEnumerable<TreasuryTransaction> transactions, DateTime today)
        {
            var lots = new List<Lot>();
            var balances = new Dictionary<string, (int? EmployeeId, string Account, decimal Balance)>();

            string Key(int? employeeId, string account) =>
                employeeId.HasValue ? $"emp:{employeeId.Value}" : $"acct:{account}";

            void AddBalance(int? employeeId, string account, decimal delta)
            {
                // حركة بلا معرف على حساب عهدة معروف صاحبه بمعرفه من
                // حركات سابقة تخص صاحب الحساب نفسه، فلا ينقسم رصيد
                // العهدة الواحدة سطرين (معرف/بلا معرف). والعكس: أول
                // حركة بمعرف على حساب قديم بلا معرف تدمج رصيده إليها.
                // حساب «عهدة» العام لموظفين مختلفين يبقى منفصلًا
                // بالمعرف — الدمج لحساب بعينه وصاحب واحد فقط.
                if (!employeeId.HasValue)
                {
                    var known = balances.Values
                        .Where(b => b.Account == account && b.EmployeeId.HasValue)
                        .Select(b => b.EmployeeId).Distinct().ToList();
                    if (known.Count == 1)
                        employeeId = known[0];
                }
                else if (balances.TryGetValue(Key(null, account), out var legacy))
                {
                    balances.Remove(Key(null, account));
                    AddBalance(employeeId, account, legacy.Balance);
                }
                string key = Key(employeeId, account);
                var current = balances.GetValueOrDefault(key);
                balances[key] = (employeeId ?? current.EmployeeId,
                    string.IsNullOrEmpty(current.Account) ? account : current.Account,
                    current.Balance + delta);
            }

            foreach (var t in transactions
                         .Where(t => t.Type != TransactionType.SupervisionFeeAccrual)
                         .OrderBy(t => t.Date).ThenBy(t => t.Id))
            {
                bool fromCustody = TreasuryBalanceService.IsCustodyAccount(t.FromAccount);
                bool toCustody = TreasuryBalanceService.IsCustodyAccount(t.ToAccount);
                if (!fromCustody && !toCustody)
                    continue;

                // الصرف/التصفية أولًا: يستهلك أقدم دفعات صاحب العهدة.
                // المطابقة بالمعرف إن وُجد في الطرفين، وإلا بنفس
                // حساب العهدة حرفيًا (حركات قديمة بلا معرف).
                if (fromCustody)
                {
                    decimal left = t.Amount;
                    foreach (var lot in lots.Where(l => l.Remaining > 0 &&
                                 ((t.EmployeeId.HasValue && l.EmployeeId == t.EmployeeId) ||
                                  l.Account == t.FromAccount)))
                    {
                        if (left <= 0) break;
                        decimal applied = Math.Min(left, lot.Remaining);
                        lot.Remaining -= applied;
                        left -= applied;
                    }
                    AddBalance(t.EmployeeId, t.FromAccount!, -t.Amount);
                }

                if (toCustody)
                {
                    lots.Add(new Lot
                    {
                        EmployeeId = t.EmployeeId,
                        Account = t.ToAccount!,
                        Date = t.Date.Date,
                        Remaining = t.Amount
                    });
                    AddBalance(t.EmployeeId, t.ToAccount!, t.Amount);
                }
            }

            var result = new List<OpenCustodyAging>();
            foreach (var entry in balances.Values.Where(b => b.Balance != 0))
            {
                var openLots = lots
                    .Where(l => l.Remaining > 0 &&
                                ((entry.EmployeeId.HasValue && l.EmployeeId == entry.EmployeeId) ||
                                 (!entry.EmployeeId.HasValue && l.Account == entry.Account &&
                                  !l.EmployeeId.HasValue)))
                    .OrderBy(l => l.Date)
                    .ToList();
                var oldest = openLots.FirstOrDefault();
                result.Add(new OpenCustodyAging(
                    entry.EmployeeId, entry.Account, entry.Balance,
                    oldest?.Date,
                    oldest == null ? 0 : Math.Max(0, (today.Date - oldest.Date).Days)));
            }

            return result
                .OrderByDescending(c => c.OldestAgeDays)
                .ThenByDescending(c => Math.Abs(c.Balance))
                .ToList();
        }
    }
}
