// FinancialSummaryService.ClientBalance.cs
// شريحة رصيد العميل من FinancialSummaryService (تعريف كشف
// العميل الضيق وتصفية مكرر مرايا أوامر التغيير) في ملف جزئي
// من الخدمة نفسها: تعريف واحد لا نسخة موازية. فُصلت حتى
// يربط مضيف بوابة API المنفصل (PortalHost، خطة 4 مهمتا
// 76/77) هذه الشريحة وحدها فلا يجرّ تقارير الخزينة ولا
// AppDbContext إلى عملية المضيف، ويبقى رصيد البوابة بتعريف
// البرنامج المعتمد حرفيًا. توثيق التعريف الكامل في رأس
// FinancialSummaryService.cs.
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public static partial class FinancialSummaryService
    {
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

        /// <summary>هل النوع ينقص رصيد العميل خصمًا (مصروف/مشتريات/مرآة أتعاب)؟</summary>
        public static bool IsClientBalanceDebitType(TransactionType type) =>
            ClientBalanceDebitTypes.Contains(type);

    }
}
