// FinancialSummaryService.cs
// [بند 6] المصدر الحسابي الواحد الموحّد لتعريفات الدخل/الإيراد
// والمصروفات في كل التقارير: التقارير المتقدمة، لوحة التحكم،
// تقارير الخزينة، التقرير المخصص. لا شاشة ولا بانٍ يعرّف مجموعة
// أنواع بنفسه بعد الآن — الكل يستدعي هذه الخدمة، فأي تعديل مستقبلي
// في تعريف يحدث هنا مرة واحدة وينعكس في كل مكان يستخدم الأساس نفسه.
//
// التعريف الموحّد للدخل (واحد في كل التقارير، بلا استثناء):
//   وارد + إيداع + دفع عميل (Income / Deposit / CustomerPayment).
//
// المصروفات تختلف باختلاف الأساس المحاسبي، والفروق حقيقية ومسمّاة
// صراحة في مخرجات كل تقرير — لا توحيد قسري يغيّر رقمًا بلا تسمية:
//  1) Operating (تشغيلي/استحقاق): مصروف + سحب + دفع مورد + مصروف
//     مكتب + تكلفة مشتريات + صندوق عهدة. يستخدمه: لوحة التحكم
//     (من جدول المعاملات Transactions) والتقارير المتقدمة —
//     بطاقاتها من حركات الخزينة والتحليلات الشهرية/الفئات/العملاء
//     من المعاملات، واختلاف مصدر الجدول مصرّح به في المخرجات.
//     فواتير المشتريات لا تُضاف أبدًا (ازدواج مع CostOfPurchase).
//  2) TreasuryByType (حركات خزينة حسب النوع — تحليل نقدي للفترة):
//     سحب + مصروف + مصروف مكتب + دفع مورد + إصدار التزام،
//     باستثناء صادر غير تشغيلي لا يظهر مصروف تشغيل: مرآة مصروف
//     «شخصي» (OfficeExpense مرتبطة بمصروف شخصي) ومسحوبات
//     الشركاء (سحب إلى «شريك: ...» أو مرتبط بقيد جارٍ) —
//     يُعرضان سطرًا منفصلًا «صادر غير تشغيلي» ويبقيان صادرًا
//     نقديًا في دفتر الحركات ورصيد الخزينة الرسمي كما هما.
//     يستخدمه: بطاقات/مستندات تقارير الخزينة. لا تكلفة مشتريات ولا صندوق
//     عهدة (قيود استحقاق لا حركة نقدية خزينة)، وإصدار الالتزام
//     صادر نقدي من الخزينة. هذا تحليل فترة فقط — رصيد الخزينة
//     الرسمي (كاش+بنك+محفظة+عهد) تعريفه حسابي في
//     TreasuryBalanceService ولا يُشتق من هذه المجاميع.
//  3) CustomStatement (كشف مخصص شامل): أساس Operating مضافًا إليه
//     إصدار التزام + أخرى، حتى يُصنَّف كل نوع غير التحويل ومرآة
//     أتعاب الإشراف إيرادًا أو مصروفًا ويتحرك الرصيد الجاري باتجاه
//     كل حركة نقدية. الفرق عن
//     التقارير المتقدمة مسمّى بمبلغيه في مستند التقرير المخصص.
//
// مرآة أتعاب الإشراف (TransactionType.SupervisionFeeAccrual):
// قيد استحقاق على العميل لعرض الأتعاب المستحقة في كشفه، وليست
// دخل مكتب (الدخل هو الأتعاب المحصّلة فعلًا بوارد/دفع عميل) ولا
// مصروف مكتب ولا حركة خزينة. لذلك هي خارج مجموعتي الإيرادات
// والمصروفات على كل أساس — بما فيه الكشف المخصص الشامل — ولا
// تدخل رصيد الخزينة الرسمي حتى لو ظهرت خطأً في جدول حركات
// الخزينة (GetTreasuryBasedSummary يستبعدها قبل حساب الرصيد).
// وفواتير الشراء التي دفعها العميل مباشرة
// (PurchaseInvoice.Payer != Office) ليست تكلفة مكتب ولا مديونية
// مورد: لا CostOfPurchase ولا SupplierPayment لها أصلًا، وأي جمع
// لفواتير المشتريات في التقارير يقتصر على فواتير المكتب مع عرض
// فواتير العميل المباشرة توثيقيًا خارج الإجماليات.
//
// رصيد العميل تعريف ضيق آخر (كشف العميل وملخص الأرصدة):
// وارد فقط يزيده، ومصروف + تكلفة مشتريات + مرآة أتعاب الإشراف
// تنقصه خصمًا (المستحق على العميل هو الأتعاب فقط، لا قيمة
// خامات دفعها مباشرة). ليس هو دخل التقارير الموحّد أعلاه:
// الإيداع ودفع العميل لا يدخلان رصيد العميل بهذا التعريف.
// ثوابته ClientBalanceCreditTypes/ClientBalanceDebitTypes هنا
// حتى تُولَّد منها ملاحظات/أمثلة الذكاء الاصطناعي فلا تتقادم.
//
// رصيد المورد المستحق على المكتب (كشف المورد): فواتير
// PurchaseInvoices بدافع SupplierDebtPayer (Office) فقط —
// فواتير دفع العميل مباشرة توثيقية خارج الرصيد مسددة كانت أو
// مستحقة على العميل — ناقص دفعات SupplierPayments العادية:
// بلا فاتورة مرتبطة، أو مرتبطة بفاتورة Office. أي دفعة مرتبطة
// خطأً بفاتورة عميل مباشرة مستبعدة من الدائن كما في الكشف
// (SupplierBalancePaymentFilter هو صيغة الاستبعاد نفسها).
//
// تعريفات ضيقة مسمّاة (ليست الدخل العام، ولا تُقرأ على أنها هو):
//  - IsClientRevenueType: وارد + دفع عميل فقط (بلا إيداع) —
//    «أعلى العملاء» في لوحة التحكم؛ الإيداع ليس إيراد عميل.
//  - IsPerformanceIncomeType / IsPerformanceExpenseType: وارد فقط
//    مقابل مصروف + تكلفة مشتريات — تحليل الأداء وأهم المصروفات
//    في تقارير الخزينة، مصرّح بهما في ترويسة كل مستند.
//
// ملاحظة تاريخية: كانت هنا طريقتان ميتتان بلا مستدعٍ بعد مرحلة 3
// (GetAdvancedOverviewSummary وGetTransactionsBasedMonthlySummary
// ونوعاهما) فحُذفتا في بند 6؛ بقيت الخدمة لأنها أصبحت المصدر
// الموحّد نفسه، وبقي GetTreasuryBasedSummary لمستدعيه القائم
// (بطاقات تقارير الخزينة) بنفس أرقامه تمامًا.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>أساس تعريف المصروفات — انظر توثيق رأس الملف.</summary>
    public enum FinancialBasis
    {
        /// <summary>تشغيلي/استحقاق: لوحة التحكم والتقارير المتقدمة.</summary>
        Operating,

        /// <summary>حركات خزينة حسب النوع: تحليل فترة نقدي في تقارير الخزينة.</summary>
        TreasuryByType,

        /// <summary>كشف مخصص شامل: كل غير التحويل إيراد أو مصروف.</summary>
        CustomStatement
    }

    /// <summary>اتجاه نوع حركة على أساس معيّن.</summary>
    public enum FinancialDirection
    {
        Income,
        Expense,

        /// <summary>خارج مجموعتي الإيرادات والمصروفات على هذا الأساس
        /// (تحويل، أو نوع لا يدخل في تعريف الأساس).</summary>
        Outside
    }

    /// <summary>إجماليات إيرادات/مصروفات مجموعة صفوف على أساس واحد.</summary>
    public readonly record struct IncomeExpenseTotals(
        decimal Income, decimal Expense, int IncomeCount, int ExpenseCount)
    {
        public decimal Net => Income - Expense;
    }

    /// <summary>نتيجة بطاقات تقارير الخزينة (أساس TreasuryByType + الرصيد الرسمي).</summary>
    public class TreasurySummary
    {
        /// <summary>إيرادات كل الفترات حسب النوع — تحليل فترة، ليست الرصيد.</summary>
        public decimal TotalIncome { get; set; }
        /// <summary>مصروفات تشغيلية كل الفترات حسب النوع (بلا شخصي/مسحوبات شركاء) — تحليل فترة، ليست الرصيد.</summary>
        public decimal TotalExpenses { get; set; }
        /// <summary>صادر غير تشغيلي كل الفترات: شخصي + مسحوبات شركاء (نقدي، ليس مصروف تشغيل).</summary>
        public decimal TotalNonOperatingOutflow { get; set; }
        /// <summary>رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) بتفصيله.</summary>
        public TreasuryBalanceBreakdown BalanceBreakdown { get; set; } = new TreasuryBalanceBreakdown();
        public decimal CurrentBalance => BalanceBreakdown.Total;
        /// <summary>عهد لدى الأفراد — سطر تفصيل، داخل CurrentBalance أصلًا.</summary>
        public decimal CustodyBalance => BalanceBreakdown.Custody;
        /// <summary>حركة الرصيد الرسمي اليوم (لنسبة التغير).</summary>
        public decimal TodayOfficialDelta { get; set; }
        public decimal TodayIncome { get; set; }
        /// <summary>مصروفات اليوم التشغيلية (بلا شخصي/مسحوبات شركاء).</summary>
        public decimal TodayExpense { get; set; }
        /// <summary>صادر غير تشغيلي اليوم: شخصي + مسحوبات شركاء.</summary>
        public decimal TodayNonOperatingOutflow { get; set; }
        public decimal NetToday => TodayIncome - TodayExpense;
        public int TodayIncomeCount { get; set; }
        public int TodayExpenseCount { get; set; }
    }

    public static class FinancialSummaryService
    {
        // ---------- التعريفات نفسها: مصفوفات واحدة تشتق منها كل الصيغ ----------
        // (المصفوفة تصلح أيضًا داخل استعلام EF: Contains تُترجم إلى IN.)

        /// <summary>أنواع الدخل الموحّدة في كل التقارير: وارد/إيداع/دفع عميل.</summary>
        public static readonly TransactionType[] IncomeTypes =
        {
            TransactionType.Income,
            TransactionType.Deposit,
            TransactionType.CustomerPayment
        };

        /// <summary>مصروفات الأساس التشغيلي (Operating).</summary>
        public static readonly TransactionType[] OperatingExpenseTypes =
        {
            TransactionType.Expense,
            TransactionType.Withdrawal,
            TransactionType.PaySupplier,
            TransactionType.OfficeExpense,
            TransactionType.CostOfPurchase,
            TransactionType.PettyCash
        };

        /// <summary>مصروفات أساس الخزينة حسب النوع (TreasuryByType).</summary>
        public static readonly TransactionType[] TreasuryExpenseTypes =
        {
            TransactionType.Withdrawal,
            TransactionType.Expense,
            TransactionType.OfficeExpense,
            TransactionType.PaySupplier,
            TransactionType.IssueCommitment
        };

        /// <summary>مصروفات الكشف المخصص الشامل (CustomStatement).</summary>
        public static readonly TransactionType[] CustomExpenseTypes =
        {
            TransactionType.Expense,
            TransactionType.Withdrawal,
            TransactionType.OfficeExpense,
            TransactionType.PaySupplier,
            TransactionType.IssueCommitment,
            TransactionType.CostOfPurchase,
            TransactionType.PettyCash,
            TransactionType.Other
        };

        /// <summary>أنواع التحويل: لا إيراد ولا مصروف على أي أساس.</summary>
        public static readonly TransactionType[] TransferTypes =
        {
            TransactionType.Transfer,
            TransactionType.TreasuryTransfer
        };

        /// <summary>
        /// قيود مرآة غير نقدية: استحقاق أتعاب إشراف على العميل.
        /// ليست دخلًا (الدخل هو المحصّل فقط) ولا مصروف مكتب ولا
        /// حركة خزينة — خارج كل الأسس، ورصيدها في الخزينة صفر.
        /// </summary>
        public static readonly TransactionType[] NonCashMirrorTypes =
        {
            TransactionType.SupervisionFeeAccrual
        };

        /// <summary>
        /// أنواع تزيد رصيد العميل (تعريف كشف العميل الضيق، لا دخل
        /// التقارير الموحّد): وارد فقط — الإيداع ودفع العميل خارجان.
        /// </summary>
        public static readonly TransactionType[] ClientBalanceCreditTypes =
        {
            TransactionType.Income
        };

        /// <summary>
        /// أنواع تنقص رصيد العميل خصمًا: مصروف + تكلفة مشتريات +
        /// مرآة أتعاب الإشراف المستحقة (من NonCashMirrorTypes حتى
        /// لا تنفصل المرآة عن تعريفها). قيمة خامات دفعها العميل
        /// مباشرة خارج الرصيد؛ المستحق عليه هو الأتعاب فقط.
        /// </summary>
        public static readonly TransactionType[] ClientBalanceDebitTypes =
            new[] { TransactionType.Expense, TransactionType.CostOfPurchase }
                .Concat(NonCashMirrorTypes)
                .ToArray();

        /// <summary>
        /// دافع فاتورة الشراء الوحيد الذي يصنع مديونية مورد على
        /// المكتب. فواتير دفع العميل مباشرة (Payer != Office)
        /// توثيقية خارج رصيد المورد في الكشف والتنبيه وملاحظات AI.
        /// </summary>
        public const PurchaseInvoicePayer SupplierDebtPayer =
            PurchaseInvoicePayer.Office;

        /// <summary>
        /// دفعات المورد الداخلة في رصيده المستحق، بصيغة كشف المورد
        /// نفسها: دفعة بلا فاتورة مرتبطة، أو مرتبطة بفاتورة
        /// <see cref="SupplierDebtPayer"/>. الدفعة المرتبطة خطأً
        /// بفاتورة دفعها العميل مباشرة مستبعدة (لا SupplierPayment
        /// لها بالتصميم). تعبير قابل للترجمة في استعلام EF.
        /// </summary>
        public static readonly Expression<Func<SupplierPayment, bool>>
            SupplierBalancePaymentFilter =
                sp => sp.PurchaseInvoice == null
                      || sp.PurchaseInvoice.Payer == SupplierDebtPayer;

        // الصيغة نفسها مترجمة للذاكرة (لا نسخة ثانية من الشرط).
        private static readonly Func<SupplierPayment, bool>
            SupplierBalancePaymentPredicate =
                SupplierBalancePaymentFilter.Compile();

        /// <summary>
        /// «المتبقي للمورد بعد الدفعة» في إيصال دفع المورد، بتعريف
        /// كشف المورد ولوحة الصباح حرفيًا: فواتير المورد بدافع
        /// <see cref="SupplierDebtPayer"/> فقط حتى تاريخ الدفعة،
        /// ناقص دفعاته الداخلة في رصيده
        /// (<see cref="SupplierBalancePaymentFilter"/>) حتى هذه
        /// الدفعة (تاريخ ثم رقم). فواتير دفعها العميل مباشرة
        /// ودفعاتها المرتبطة بها خارجة تمامًا: المتبقي مديونية
        /// مكتب فقط. الدفعات المرتبطة يجب أن تحمل فاتورتها
        /// (PurchaseInvoice) محمّلة حتى يعمل الفلتر.
        /// </summary>
        public static decimal SupplierRemainingAfterPayment(
            IEnumerable<PurchaseInvoice> invoices,
            IEnumerable<SupplierPayment> payments,
            int supplierId, DateTime paymentDate, int paymentId)
        {
            decimal invoicesTotal = invoices
                .Where(pi => pi.SupplierOrContractorId == supplierId
                             && pi.Payer == SupplierDebtPayer
                             && pi.InvoiceDate <= paymentDate)
                .Sum(pi => pi.TotalAmount);
            decimal paidTotal = payments
                .Where(sp => sp.SupplierOrContractorId == supplierId
                             && SupplierBalancePaymentPredicate(sp)
                             && (sp.PaymentDate < paymentDate
                                 || (sp.PaymentDate == paymentDate
                                     && sp.ID <= paymentId)))
                .Sum(sp => sp.Amount);
            return invoicesTotal - paidTotal;
        }

        /// <summary>
        /// إجمالي مستحق فواتير موردين مفلترة بتعريف كشف المورد:
        /// مجموع (إجمالي الفاتورة − مدفوعها المرتبط) موقّعًا لكل
        /// فواتير المجموعة — فاتورة مدفوعة زيادة بواقيها سالب
        /// يخصم من الإجمالي كما في الكشف، لا يُستبعد فيضخّم
        /// المستحق بجمع البواقي الموجبة فقط. قائمة الاختيار قد
        /// تعرض المفتوحة فقط، والإجمالي للمجموعة المفلترة كلها.
        /// </summary>
        public static decimal SupplierInvoicesOutstandingTotal(
            IEnumerable<PurchaseInvoice> invoices,
            IReadOnlyDictionary<int, decimal> paidByInvoiceId) =>
            invoices.Sum(pi => pi.TotalAmount
                - paidByInvoiceId.GetValueOrDefault(pi.ID));

        /// <summary>
        /// المستحق الفعلي حسب فلاتر صفحة مدفوعات الموردين: بواقي
        /// الفواتير المفلترة موقّعة (أعلاه) ناقص دفعات «على
        /// الحساب» — دفعات بلا فاتورة مرتبطة — المطابقة لنطاق
        /// الفلتر نفسه: المورد المحدد إن وُجد، والعميل المحدد إن
        /// وُجد (بـ CustomerId على الدفعة، فدفعة على الحساب بلا
        /// عميل لا تُنسب لعميل بعينه)، وتاريخ الدفع داخل فترة
        /// التاريخ إن حُددت (الفترة تطبق على تاريخ الفاتورة في
        /// القائمة وعلى تاريخ دفعة على الحساب هنا). بلا فلاتر
        /// الناتج هو مستحق الموردين الفعلي بتعريف الكشف: كل
        /// فواتير المكتب ناقص كل دفعات رصيد المورد (مرتبطة وعلى
        /// الحساب) — تجاهل على الحساب كان يضخّم الترويسة
        /// بملايين مسددة فعلًا. الدفعات المرتبطة بفاتورة لا
        /// تُخصم هنا ثانية: مدفوعها داخل بواقي فواتيرها أصلًا.
        /// </summary>
        public static decimal SupplierFilteredOutstandingTotal(
            IEnumerable<PurchaseInvoice> filteredInvoices,
            IReadOnlyDictionary<int, decimal> paidByInvoiceId,
            IEnumerable<SupplierPayment> onAccountCandidates,
            int? supplierId, int? clientId,
            DateTime? fromDate, DateTime? toDate)
        {
            // المستحق الفعلي مجموع أرصدة الموردين الموجبة بعد
            // خصم دفعات على الحساب من موردها: فائض مورد مدفوع
            // زيادة لا يخفي مستحق مورد آخر (الصافي الكلي كان
            // 38,760.99 بينما المستحق الحقيقي 333,818.59).
            var nets = new Dictionary<(int, int?), decimal>();
            foreach (var invoice in filteredInvoices)
            {
                var key = (invoice.SupplierOrContractorId,
                    clientId.HasValue ? invoice.ClientId : (int?)null);
                nets.TryGetValue(key, out var current);
                nets[key] = current + invoice.TotalAmount
                    - (paidByInvoiceId.TryGetValue(invoice.ID, out var paid)
                        ? paid : 0m);
            }
            foreach (var payment in onAccountCandidates.Where(sp =>
                         !sp.PurchaseInvoiceId.HasValue
                         && (!supplierId.HasValue
                             || sp.SupplierOrContractorId == supplierId.Value)
                         && (!clientId.HasValue
                             || sp.CustomerId == clientId.Value)
                         && (!fromDate.HasValue
                             || sp.PaymentDate >= fromDate.Value)
                         && (!toDate.HasValue
                             || sp.PaymentDate <= toDate.Value)))
            {
                var key = (payment.SupplierOrContractorId,
                    clientId.HasValue ? payment.CustomerId : (int?)null);
                nets.TryGetValue(key, out var current);
                nets[key] = current - payment.Amount;
            }
            return nets.Values.Where(v => v > 0).Sum();
        }

        /// <summary>مجموعة أنواع المصروفات لأساس معيّن.</summary>
        public static TransactionType[] ExpenseTypes(FinancialBasis basis) => basis switch
        {
            FinancialBasis.Operating => OperatingExpenseTypes,
            FinancialBasis.TreasuryByType => TreasuryExpenseTypes,
            FinancialBasis.CustomStatement => CustomExpenseTypes,
            _ => throw new ArgumentOutOfRangeException(nameof(basis), basis, "أساس مالي غير معروف")
        };

        // ---------- التصنيف ----------

        /// <summary>الدخل الموحّد: وارد/إيداع/دفع عميل — في كل التقارير.</summary>
        public static bool IsIncomeType(TransactionType type) => IncomeTypes.Contains(type);

        /// <summary>هل النوع مصروف على الأساس المحدد؟</summary>
        public static bool IsExpenseType(TransactionType type, FinancialBasis basis) =>
            ExpenseTypes(basis).Contains(type);

        /// <summary>هل النوع تحويل (خارج الإيرادات والمصروفات دائمًا)؟</summary>
        public static bool IsTransferType(TransactionType type) => TransferTypes.Contains(type);

        /// <summary>
        /// هل النوع مرآة استحقاق أتعاب إشراف؟ قيد على العميل فقط:
        /// لا دخل مكتب ولا مصروف مكتب ولا حركة خزينة على أي أساس.
        /// </summary>
        public static bool IsSupervisionFeeMirrorType(TransactionType type) =>
            NonCashMirrorTypes.Contains(type);

        /// <summary>هل النوع يزيد رصيد العميل بتعريف كشفه (وارد فقط)؟</summary>
        public static bool IsClientBalanceCreditType(TransactionType type) =>
            ClientBalanceCreditTypes.Contains(type);

        /// <summary>
        /// تصفية مكرر تأكيد أتعاب أمر تغيير من جهازين قبل
        /// المزامنة (بند 7، مراجعة سند): مرآتان/استحقاقان
        /// لنفس الأمر يبقيان في السجل، والأول زمنيًا يحكم
        /// أي حساب وحده — دالة واحدة مشتركة قبل أي جمع
        /// لرصيد عميل أو مستحق، لا قيد فريد يرفض الدمج.
        /// </summary>
        public static List<Transaction> DeduplicateChangeOrderMirrors(
            IEnumerable<Transaction> transactions) =>
            transactions
                .Select((t, i) => (t, i))
                .GroupBy(x => x.t.ChangeOrderId.HasValue
                    && x.t.Type
                        == TransactionType.SupervisionFeeAccrual
                    ? $"CO:{x.t.ChangeOrderId.Value}"
                    : $"T:{x.i}")
                .Select(g => g.OrderBy(x => x.t.Date)
                    .ThenBy(x => x.t.ID).First().t)
                .ToList();

        /// <summary>نفس القاعدة على سجل الاستحقاق نفسه.</summary>
        public static List<SupervisionFeeAccrual>
            DeduplicateChangeOrderAccruals(
                IEnumerable<SupervisionFeeAccrual> accruals) =>
            accruals
                .Select((a, i) => (a, i))
                .GroupBy(x => x.a.SourceType
                        == SupervisionAccrualSource.ChangeOrder
                        && x.a.SourceId.HasValue
                    ? $"CO:{x.a.SourceId.Value}"
                    : $"A:{x.i}")
                .Select(g => g.OrderBy(x => x.a.CreatedAt)
                    .ThenBy(x => x.a.Id).First().a)
                .ToList();

        /// <summary>هل النوع ينقص رصيد العميل خصمًا (مصروف/مشتريات/مرآة أتعاب)؟</summary>
        public static bool IsClientBalanceDebitType(TransactionType type) =>
            ClientBalanceDebitTypes.Contains(type);

        /// <summary>اتجاه النوع على أساس معيّن: إيراد/مصروف/خارج المجموعتين
        /// (مرآة أتعاب الإشراف Outside دائمًا — ليست دخلًا ولا مصروفًا).</summary>
        public static FinancialDirection DirectionOf(TransactionType type, FinancialBasis basis) =>
            IsIncomeType(type) ? FinancialDirection.Income :
            IsExpenseType(type, basis) ? FinancialDirection.Expense :
            FinancialDirection.Outside;

        /// <summary>إيراد عميل (وارد + دفع عميل، بلا إيداع) — «أعلى العملاء» فقط.</summary>
        public static bool IsClientRevenueType(TransactionType type) =>
            type == TransactionType.Income ||
            type == TransactionType.CustomerPayment;

        // ---------- صادر غير تشغيلي في تقارير الخزينة ----------

        /// <summary>بادئة حساب مسحوبات الشريك في حركات الخزينة («شريك: الاسم»).</summary>
        public const string PartnerWithdrawalAccountPrefix = "شريك:";

        /// <summary>
        /// مسحوبات شريك: سحب إلى حساب «شريك: ...» أو حركة مرتبطة
        /// بقيد جارٍ للشريك (partnerTreasuryTransactionIds من
        /// PartnerCurrentEntries). توزيع ربح لا مصروف تشغيل.
        /// </summary>
        public static bool IsPartnerWithdrawal(
            TreasuryTransaction transaction,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            transaction.Type == TransactionType.Withdrawal
            && ((transaction.ToAccount != null
                 && transaction.ToAccount.StartsWith(
                     PartnerWithdrawalAccountPrefix, StringComparison.Ordinal))
                || (partnerTreasuryTransactionIds?.Contains(transaction.Id)
                    ?? false));

        /// <summary>
        /// مرآة مصروف «شخصي» في الخزينة: نوع OfficeExpense
        /// وRelatedAccountId رقم مصروف شخصي (personalExpenseIds
        /// من OfficeExpenses حيث ExpenseType = «شخصي»). مرايا
        /// قديمة بلا ربط لا تُعرَّف فتبقى كما هي — لا تخمين.
        /// </summary>
        public static bool IsPersonalExpenseMirror(
            TreasuryTransaction transaction,
            IReadOnlySet<int>? personalExpenseIds) =>
            transaction.Type == TransactionType.OfficeExpense
            && transaction.RelatedAccountId.HasValue
            && (personalExpenseIds?.Contains(
                    transaction.RelatedAccountId.Value) ?? false);

        /// <summary>صادر نقدي غير تشغيلي: شخصي أو مسحوبات شركاء.</summary>
        public static bool IsNonOperatingTreasuryOutflow(
            TreasuryTransaction transaction,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            IsPersonalExpenseMirror(transaction, personalExpenseIds)
            || IsPartnerWithdrawal(
                transaction, partnerTreasuryTransactionIds);

        /// <summary>نتيجة تحليل خزينة حسب النوع مع فصل غير التشغيلي.</summary>
        public readonly record struct TreasuryTypeTotals(
            IncomeExpenseTotals Operating,
            decimal NonOperatingOutflow,
            int NonOperatingCount);

        /// <summary>
        /// إيرادات/مصروفات تشغيلية حركات خزينة على أساس
        /// TreasuryByType مع فصل الشخصي ومسحوبات الشركاء في
        /// NonOperatingOutflow — لا يدخلان مصروفات التشغيل،
        /// ويبقيان صادرًا نقديًا في الدفتر والرصيد الرسمي.
        /// </summary>
        public static TreasuryTypeTotals SummarizeTreasury(
            IEnumerable<TreasuryTransaction> rows,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            decimal income = 0, expense = 0, nonOperating = 0;
            int incomeCount = 0, expenseCount = 0, nonOperatingCount = 0;
            foreach (var row in rows)
            {
                if (IsNonOperatingTreasuryOutflow(
                        row, personalExpenseIds,
                        partnerTreasuryTransactionIds))
                {
                    nonOperating += row.Amount;
                    nonOperatingCount++;
                }
                else if (IsIncomeType(row.Type))
                {
                    income += row.Amount;
                    incomeCount++;
                }
                else if (IsExpenseType(row.Type, FinancialBasis.TreasuryByType))
                {
                    expense += row.Amount;
                    expenseCount++;
                }
            }
            return new TreasuryTypeTotals(
                new IncomeExpenseTotals(
                    income, expense, incomeCount, expenseCount),
                nonOperating, nonOperatingCount);
        }

        /// <summary>وارد تحليل الأداء: نوع «وارد» فقط — تعريف ضيق مسمّى.</summary>
        public static bool IsPerformanceIncomeType(TransactionType type) =>
            type == TransactionType.Income;

        /// <summary>صادر تحليل الأداء/أهم المصروفات: مصروف + تكلفة مشتريات فقط.</summary>
        public static bool IsPerformanceExpenseType(TransactionType type) =>
            type == TransactionType.Expense ||
            type == TransactionType.CostOfPurchase;

        // ---------- الجمع الموحّد ----------

        /// <summary>مجموع الدخل الموحّد لصفوف أي جدول (معاملات أو حركات خزينة أو صفوف لقطة).</summary>
        public static decimal SumIncome<T>(
            IEnumerable<T> rows, Func<T, TransactionType> typeOf, Func<T, decimal> amountOf) =>
            rows.Where(r => IsIncomeType(typeOf(r))).Sum(amountOf);

        /// <summary>مجموع المصروفات على أساس محدد لصفوف أي جدول.</summary>
        public static decimal SumExpense<T>(
            IEnumerable<T> rows, FinancialBasis basis,
            Func<T, TransactionType> typeOf, Func<T, decimal> amountOf) =>
            rows.Where(r => IsExpenseType(typeOf(r), basis)).Sum(amountOf);

        /// <summary>
        /// إيرادات ومصروفات وعدداهما في مرور واحد على الصفوف — الرقم
        /// الذي تعرضه البطاقات والجداول الشهرية في كل الشاشات.
        /// </summary>
        public static IncomeExpenseTotals Summarize<T>(
            IEnumerable<T> rows, FinancialBasis basis,
            Func<T, TransactionType> typeOf, Func<T, decimal> amountOf)
        {
            decimal income = 0, expense = 0;
            int incomeCount = 0, expenseCount = 0;
            foreach (var row in rows)
            {
                var type = typeOf(row);
                if (IsIncomeType(type))
                {
                    income += amountOf(row);
                    incomeCount++;
                }
                else if (IsExpenseType(type, basis))
                {
                    expense += amountOf(row);
                    expenseCount++;
                }
            }
            return new IncomeExpenseTotals(income, expense, incomeCount, expenseCount);
        }

        // ---------- بطاقات تقارير الخزينة (المستدعي القائم) ----------

        /// <summary>
        /// بطاقات تقارير الخزينة: الرصيد الرسمي لكل الحسابات من
        /// TreasuryBalanceService، وإيرادات/مصروفات كل الفترات واليوم
        /// حسب النوع على أساس TreasuryByType (تحليل فترة فقط).
        /// </summary>
        public static TreasurySummary GetTreasuryBasedSummary(AppDbContext context)
        {
            var today = DateTime.Today;

            // مرآة أتعاب الإشراف ليست حركة خزينة أبدًا: تُستبعد قبل
            // أي جمع أو رصيد رسمي حتى لو وُجدت خطأً في هذا الجدول،
            // لأن OfficialDelta حسابي بالحسابات لا بالنوع.
            var allTreasuryTransactions = context.TreasuryTransactions
                .Where(t => !NonCashMirrorTypes.Contains(t.Type))
                .ToList();
            // فصل غير التشغيلي (شخصي/مسحوبات شركاء) عن مصروفات
            // التشغيل — الرصيد الرسمي أدناه نقدي كما هو بلا فصل.
            var personalExpenseIds = context.OfficeExpenses
                .Where(e => e.ExpenseType == "شخصي")
                .Select(e => e.ID).ToHashSet();
            var partnerTreasuryIds = context.PartnerCurrentEntries
                .Where(e => e.Kind == PartnerCurrentEntryKind.Withdrawal
                            && e.TreasuryTransactionId.HasValue)
                .Select(e => e.TreasuryTransactionId!.Value).ToHashSet();
            var allTime = SummarizeTreasury(
                allTreasuryTransactions,
                personalExpenseIds, partnerTreasuryIds);

            var todayTreasuryTransactions = allTreasuryTransactions
                .Where(t => t.Date.Date == today)
                .ToList();
            var todayTotals = SummarizeTreasury(
                todayTreasuryTransactions,
                personalExpenseIds, partnerTreasuryIds);

            return new TreasurySummary
            {
                TotalIncome = allTime.Operating.Income,
                TotalExpenses = allTime.Operating.Expense,
                TotalNonOperatingOutflow = allTime.NonOperatingOutflow,
                BalanceBreakdown = TreasuryBalanceService.GetBreakdown(allTreasuryTransactions),
                TodayOfficialDelta = todayTreasuryTransactions.Sum(TreasuryBalanceService.OfficialDelta),
                TodayIncome = todayTotals.Operating.Income,
                TodayExpense = todayTotals.Operating.Expense,
                TodayNonOperatingOutflow = todayTotals.NonOperatingOutflow,
                TodayIncomeCount = todayTotals.Operating.IncomeCount,
                TodayExpenseCount = todayTotals.Operating.ExpenseCount
            };
        }
    }
}
