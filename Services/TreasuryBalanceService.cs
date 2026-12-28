// TreasuryBalanceService.cs
// التعريف الرسمي الوحيد لرصيد الخزينة (قرار المالك النهائي 2026-12-10):
// رصيد الخزينة = كاش + حساب بنكي + محفظة + عهد، وكل حساب يُحسب من
// أسماء الحسابات في الحركات (إلى − من) — نفس طريقة TreasuryPage.
// العهد (فلوس مع أفراد: مشرف موقع يحاسب صنايعية، موظف يدفع رسوم
// حكومية وتُصفّى لاحقًا) جزء من رصيد الخزينة — المال لم يخرج من
// الخزينة، انتقل فقط ليد شخص — وتُعرض أيضًا سطر تفصيل «عهد لدى
// الأفراد» بتفصيل لكل شخص.
// التعريف حسب النوع (إيرادات − مصروفات) يبقى لتحليل الفترة في
// التقارير فقط، ولا يُعرض أبدًا على أنه «رصيد الخزينة».
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>تفصيل رصيد الخزينة الرسمي لكل حساب، شاملًا العهد.</summary>
    public class TreasuryBalanceBreakdown
    {
        public decimal Cash { get; set; }
        public decimal Bank { get; set; }
        public decimal Wallet { get; set; }

        /// <summary>الرصيد الرسمي: كاش+بنك+محفظة+عهد — العهد داخله.</summary>
        public decimal Total => Cash + Bank + Wallet + Custody;

        /// <summary>إجمالي العهد لدى الأفراد — مكوّن من الرصيد الرسمي، يُعرض سطر تفصيل.</summary>
        public decimal Custody { get; set; }

        /// <summary>تفصيل العهد لكل حساب/شخص (اسم الحساب كما هو مسجل).</summary>
        public IReadOnlyDictionary<string, decimal> CustodyByPerson { get; set; } =
            new Dictionary<string, decimal>();
    }

    public static class TreasuryBalanceService
    {
        // نفس أسماء الحسابات في TreasuryPage (AccountNames) — لا تغيّرها هنا وحدها.
        public const string CashAccount = "كاش";
        public const string BankAccount = "حساب بنكي";
        public const string WalletAccount = "محفظة";
        public const string CustodyMarker = "عهدة";

        /// <summary>هل الحساب من حسابات الخزينة الرسمية؟ (كاش/بنك/محفظة/عهد).</summary>
        public static bool IsOfficialAccount(string? account) =>
            account == CashAccount ||
            account == BankAccount ||
            account == WalletAccount ||
            IsCustodyAccount(account);

        /// <summary>هل الحساب حساب عهدة («عهدة» أو «عهدة &lt;اسم&gt;»)؟</summary>
        public static bool IsCustodyAccount(string? account) =>
            account != null && account.Contains(CustodyMarker);

        /// <summary>
        /// أثر حركة واحدة على رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد):
        /// موجب عند دخول المال لحساب رسمي من الخارج، سالب عند خروجه
        /// للخارج — ومنه صرف العهدة للخارج (عهدة ← صنايعي/رسوم) يخصم
        /// من الرسمي. صفر للتحويل الداخلي بين حسابين رسميين، ومنه
        /// صرف عهدة لفرد (خزينة ← عهدة) وتصفيتها وإرجاعها للخزينة:
        /// المال ما زال داخل الرصيد الرسمي، انتقل فقط ليد شخص.
        /// </summary>
        public static decimal OfficialDelta(TreasuryTransaction transaction)
        {
            // مرآة أتعاب الإشراف المستحقة ليست نقدًا ولا تحرّك الخزينة أبدًا.
            if (transaction.Type == TransactionType.SupervisionFeeAccrual) return 0;
            decimal delta = 0;
            if (IsOfficialAccount(transaction.ToAccount))
                delta += transaction.Amount;
            if (IsOfficialAccount(transaction.FromAccount))
                delta -= transaction.Amount;
            return delta;
        }

        /// <summary>أثر حركة واحدة على إجمالي العهد لدى الأفراد.</summary>
        public static decimal CustodyDelta(TreasuryTransaction transaction)
        {
            if (transaction.Type == TransactionType.SupervisionFeeAccrual) return 0;
            decimal delta = 0;
            if (IsCustodyAccount(transaction.ToAccount))
                delta += transaction.Amount;
            if (IsCustodyAccount(transaction.FromAccount))
                delta -= transaction.Amount;
            return delta;
        }

        private static decimal AccountBalance(
            IEnumerable<TreasuryTransaction> transactions, Func<string?, bool> matches) =>
            transactions.Where(t => matches(t.ToAccount)).Sum(t => t.Amount) -
            transactions.Where(t => matches(t.FromAccount)).Sum(t => t.Amount);

        /// <summary>تفصيل الرصيد الرسمي لكل حساب شاملًا العهد بتفصيلها، من مجموعة حركات.</summary>
        public static TreasuryBalanceBreakdown GetBreakdown(IEnumerable<TreasuryTransaction> transactions)
        {
            var list = transactions.Where(t => t.Type != TransactionType.SupervisionFeeAccrual).ToList();

            var custodyByPerson = new Dictionary<string, decimal>();
            foreach (var t in list)
            {
                if (IsCustodyAccount(t.ToAccount))
                    custodyByPerson[t.ToAccount!] =
                        custodyByPerson.GetValueOrDefault(t.ToAccount!) + t.Amount;
                if (IsCustodyAccount(t.FromAccount))
                    custodyByPerson[t.FromAccount!] =
                        custodyByPerson.GetValueOrDefault(t.FromAccount!) - t.Amount;
            }

            return new TreasuryBalanceBreakdown
            {
                Cash = AccountBalance(list, a => a == CashAccount),
                Bank = AccountBalance(list, a => a == BankAccount),
                Wallet = AccountBalance(list, a => a == WalletAccount),
                Custody = custodyByPerson.Values.Sum(),
                CustodyByPerson = custodyByPerson,
            };
        }

        /// <summary>رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) من مجموعة حركات.</summary>
        public static decimal GetOfficialBalance(IEnumerable<TreasuryTransaction> transactions) =>
            GetBreakdown(transactions).Total;

        /// <summary>
        /// نفس الرصيد الرسمي بتجميع SQL (بند 20): مجموعان فقط
        /// (داخل لحساب رسمي − خارج منه) بدل تحميل كل حركات الخزينة
        /// في الذاكرة عند كل فحص إشعارات. مرآة استحقاق الأتعاب
        /// مستبعدة كما في OfficialDelta، وحساب العهدة أي اسم
        /// يحمل علامة «عهدة» كما في IsCustodyAccount.
        /// </summary>
        public static decimal GetOfficialBalance(IQueryable<TreasuryTransaction> transactions)
        {
            var cash = CashAccount;
            var bank = BankAccount;
            var wallet = WalletAccount;
            var custody = CustodyMarker;
            decimal inflow = transactions
                .Where(t => t.Type != TransactionType.SupervisionFeeAccrual &&
                            (t.ToAccount == cash || t.ToAccount == bank ||
                             t.ToAccount == wallet ||
                             (t.ToAccount != null && t.ToAccount.Contains(custody))))
                .Sum(t => (decimal?)t.Amount) ?? 0m;
            decimal outflow = transactions
                .Where(t => t.Type != TransactionType.SupervisionFeeAccrual &&
                            (t.FromAccount == cash || t.FromAccount == bank ||
                             t.FromAccount == wallet ||
                             (t.FromAccount != null && t.FromAccount.Contains(custody))))
                .Sum(t => (decimal?)t.Amount) ?? 0m;
            return inflow - outflow;
        }

        /// <summary>إجمالي العهد لدى الأفراد من مجموعة حركات (مكوّن من الرصيد الرسمي).</summary>
        public static decimal GetCustodyBalance(IEnumerable<TreasuryTransaction> transactions) =>
            transactions.Sum(CustodyDelta);

        /// <summary>
        /// رصيد حساب واحد (إلى − من) باستعلام SQL، كما كانت
        /// نوافذ التحويل/السحب المباشرة تحسبه حرفيًا قبل فصل
        /// الطبقات: حساب العهدة يجمع كل حسابات العهدة معًا
        /// (أي اسم يحمل «عهدة») لا شخصًا بعينه — سلوك قائم
        /// لم يُغيَّر في النقل (مراجعة المشرف ب 2026-12-26).
        /// </summary>
        public static async Task<decimal> GetAccountBalanceAsync(
            IQueryable<TreasuryTransaction> transactions,
            string accountToCheck)
        {
            // خطة 4 مهمة 39: رصيد الحساب سجل مديول
            // الحسابات؛ تعطيل المديول يرفض القراءة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Treasury, "treasury-account",
                accountToCheck, RecordAction.View);
            IQueryable<TreasuryTransaction> toTransactions;
            IQueryable<TreasuryTransaction> fromTransactions;

            if (accountToCheck.Contains(CustodyMarker))
            {
                toTransactions = transactions.Where(t => t.ToAccount != null && t.ToAccount.Contains(CustodyMarker));
                fromTransactions = transactions.Where(t => t.FromAccount != null && t.FromAccount.Contains(CustodyMarker));
            }
            else
            {
                toTransactions = transactions.Where(t => t.ToAccount == accountToCheck);
                fromTransactions = transactions.Where(t => t.FromAccount == accountToCheck);
            }

            decimal totalIn = await toTransactions.SumAsync(t => t.Amount);
            decimal totalOut = await fromTransactions.SumAsync(t => t.Amount);
            return totalIn - totalOut;
        }

        /// <summary>رصيد الخزينة الرسمي حتى نهاية اليوم المحدد (شاملًا حركاته).</summary>
     }
}
