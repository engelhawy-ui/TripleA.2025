// AiAccountingNotes.cs
// المولّد الواحد لملاحظات وأمثلة الذكاء الاصطناعي المحاسبية
// (BusinessNotes وأمثلة few-shot في GeminiAIService). كل صيغة
// هنا تُبنى من ثوابت FinancialSummaryService ومن أرقام التعدادات
// نفسها، فلا توجد أرقام أنواع مكتوبة يدويًا تتقادم عند تغيير
// تعريف: دخل التقارير الموحّد وأسس المصروفات، رصيد العميل
// الضيق (وارد − مصروف/مشتريات/مرآة أتعاب إشراف خصمًا)، رصيد
// المورد بفلتر الدافع Office فقط (ودفعاته العادية كما في كشف
// المورد)، ورصيد الخزينة الرسمي كاش+بنك+محفظة+عهد بأسماء
// حسابات TreasuryBalanceService مع استبعاد المرآة.
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    internal static class AiAccountingNotes
    {
        private static string Num(TransactionType type) =>
            ((int)type).ToString(CultureInfo.InvariantCulture);

        private static string DisplayName(Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            var attribute = field?.GetCustomAttribute<DisplayAttribute>();
            return attribute?.Name ?? value.ToString();
        }

        /// <summary>قائمة SQL رقمية: 0,5,10 — من الثوابت لا يدويًا.</summary>
        private static string SqlList(IEnumerable<TransactionType> types) =>
            string.Join(",", types.Select(Num));

        /// <summary>قائمة عربية بالأرقام والأسماء: 0 (وارد)، 5 (إيداع).</summary>
        private static string NamedList(IEnumerable<TransactionType> types) =>
            string.Join("، ", types.Select(t => $"{Num(t)} ({DisplayName(t)})"));

        /// <summary>كتالوج تعداد كامل بأرقامه الحالية من التعداد نفسه.</summary>
        private static string Catalogue<TEnum>(Func<TEnum, string> label)
            where TEnum : struct, Enum =>
            string.Join("، ", Enum.GetValues<TEnum>()
                .OrderBy(v => Convert.ToInt32(v, CultureInfo.InvariantCulture))
                .Select(v =>
                    $"{Convert.ToInt32(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)}={label(v)}"));

        private static string PayerLabel(PurchaseInvoicePayer payer) => payer switch
        {
            PurchaseInvoicePayer.Office => "المكتب",
            PurchaseInvoicePayer.ClientDirectPaid => "العميل دفع مباشرة",
            PurchaseInvoicePayer.ClientDirectPayable => "العميل سيدفع مباشرة",
            _ => payer.ToString()
        };

        private static string EmployeeStatusLabel(EmployeeStatus status) => status switch
        {
            EmployeeStatus.Active => "نشط",
            EmployeeStatus.OnLeave => "إجازة",
            EmployeeStatus.Resigned => "مستقيل",
            EmployeeStatus.Terminated => "منتهي خدمته",
            EmployeeStatus.Retired => "متقاعد",
            _ => status.ToString()
        };

        private static int PayerNum(PurchaseInvoicePayer payer) => (int)payer;

        /// <summary>أسماء حسابات الخزينة الرسمية كقائمة SQL نصية.</summary>
        private static string OfficialAccountsSqlList() =>
            string.Join(",", new[]
                {
                    TreasuryBalanceService.CashAccount,
                    TreasuryBalanceService.BankAccount,
                    TreasuryBalanceService.WalletAccount
                }
                .Select(a => $"'{a.Replace("'", "''")}'"));

        private static string CustodyLikeSql() =>
            $"'%{TreasuryBalanceService.CustodyMarker.Replace("'", "''")}%'";

        /// <summary>
        /// ملاحظات العمل المرسلة للنموذج مع كل سؤال — الصيغ
        /// المحاسبية مولّدة من الثوابت، وبقية النص كما كان.
        /// </summary>
        public static string BusinessNotes
        {
            get
            {
                var income = FinancialSummaryService.IncomeTypes;
                var operatingExpense = FinancialSummaryService
                    .ExpenseTypes(FinancialBasis.Operating);
                var treasuryExpense = FinancialSummaryService
                    .ExpenseTypes(FinancialBasis.TreasuryByType);
                var mirror = FinancialSummaryService.NonCashMirrorTypes;
                var clientCredit = FinancialSummaryService.ClientBalanceCreditTypes;
                var clientDebit = FinancialSummaryService.ClientBalanceDebitTypes;
                var officePayer = FinancialSummaryService.SupplierDebtPayer;
                var clientDirectPayers = Enum.GetValues<PurchaseInvoicePayer>()
                    .Where(p => p != officePayer)
                    .ToArray();

                return
                    "نظام محاسبة لمكتب هندسي في مصر: عملاء، موردون، عقود، موظفون، خزينة، مشاريع، فواتير ومدفوعات. " +
                    "إدارة المعاملات والمشاريع الهندسية وإدارة رخص البناء والتصاريح. " +
                    "الأرقام المالية قد تكون مخزنة كنص. العملة جنيه مصري (ج.م). " +
                    "القوانين واللوائح المصرية للهندسة والبناء تنطبق على هذا النظام. " +
                    "\n\nقواعد حسابات الخزينة: " +
                    "- أرصدة الحسابات في جدول TreasuryAccounts (الاسم الحساب، الرصيد المتتبع يدوياً للإشارة فقط). " +
                    "- حركات الخزينة الفعلية في TreasuryTransactions. " +
                    $"- قيم Type (نفس التعداد في Transactions وTreasuryTransactions): {Catalogue<TransactionType>(t => DisplayName(t))}. " +
                    $"- الدخل الموحّد في التقارير = Type IN ({SqlList(income)}) أي {NamedList(income)}. " +
                    $"- مصروفات الأساس التشغيلي (تقارير/معاملات) = Type IN ({SqlList(operatingExpense)}) أي {NamedList(operatingExpense)}؛ " +
                    $"ومصروفات تحليل حركات الخزينة حسب النوع = Type IN ({SqlList(treasuryExpense)}) أي {NamedList(treasuryExpense)} " +
                    "باستثناء صادر غير تشغيلي لا يُعرض مصروف تشغيل: مرآة مصروف «شخصي» " +
                    "(Type مصروف مكتب وRelatedAccountId رقم مصروف في OfficeExpenses حيث ExpenseType='شخصي') " +
                    "ومسحوبات الشركاء (Type سحب وToAccount يبدأ بـ'شريك:') — يُعرضان سطرًا منفصلًا " +
                    "ويبقيان صادرًا نقديًا في رصيد الخزينة الرسمي. " +
                    $"مرآة أتعاب الإشراف Type IN ({SqlList(mirror)}) أي {NamedList(mirror)} ليست دخلًا ولا مصروف مكتب ولا حركة خزينة على أي أساس. " +
                    $"- رصيد العميل (تعريف كشف العميل الضيق، ليس دخل التقارير) = مجموع معاملاته في Transactions حيث Type IN ({SqlList(clientCredit)}) أي {NamedList(clientCredit)} " +
                    $"ناقص مجموع Type IN ({SqlList(clientDebit)}) أي {NamedList(clientDebit)} — مرآة أتعاب الإشراف تُخصم من رصيد العميل خصمًا (المستحق عليه الأتعاب فقط، لا قيمة خامات دفعها مباشرة)، " +
                    "ولا يوجد عمود رصيد جاهز. مرآة أتعاب أمر تغيير مكررة من جهازين (نفس ChangeOrderId) تُحسب مرة واحدة بالأقدم تاريخًا. " +
                    $"- قيم PurchaseInvoices.Payer: {Catalogue<PurchaseInvoicePayer>(PayerLabel)}. " +
                    $"- رصيد المورد المستحق على المكتب = مجموع فواتيره في PurchaseInvoices حيث Payer = {PayerNum(officePayer).ToString(CultureInfo.InvariantCulture)} ({PayerLabel(officePayer)}) فقط " +
                    $"ناقص مجموع دفعاته في SupplierPayments حيث PurchaseInvoiceId IS NULL أو الفاتورة المرتبطة بها Payer = {PayerNum(officePayer).ToString(CultureInfo.InvariantCulture)}. " +
                    $"فواتير Payer IN ({string.Join(",", clientDirectPayers.Select(p => PayerNum(p).ToString(CultureInfo.InvariantCulture)))}) دفعها العميل مباشرة ليست مديونية على المكتب (مسددة أو مستحقة على العميل) فتُستبعد من الرصيد، " +
                    "وأي دفعة مرتبطة خطأً بفاتورة عميل مباشرة تُستبعد من الدائن أيضًا. " +
                    "- رصيد كل حساب الحقيقي = مجموع(Amount حيث ToAccount = اسم الحساب) - مجموع(Amount حيث FromAccount = اسم الحساب). " +
                    $"- رصيد الخزينة الرسمي = كاش+بنك+محفظة+عهد من أسماء الحسابات في TreasuryTransactions: ToAccount/FromAccount في ({TreasuryBalanceService.CashAccount}، {TreasuryBalanceService.BankAccount}، {TreasuryBalanceService.WalletAccount}) أو حساب عهدة يحتوي «{TreasuryBalanceService.CustodyMarker}»، " +
                    $"مع استبعاد مرآة أتعاب الإشراف Type IN ({SqlList(mirror)}) حتى لو ظهرت في حركات الخزينة. لا تحسب رصيد الخزينة من مجاميع أنواع الدخل/المصروفات. " +
                    "- لا تستخدم عمود Balance في أي جدول لحساب الرصيد، فقط للعرض. " +
                    "\n\nجداول المصدر: " +
                    "- TreasuryTransactions هو مصدر الحقيقة لحسابات الخزينة (كاش، بنك، محفظة، عهد). " +
                    "- Transactions هو معاملات العملاء والموردين والعمال فقط (ديون، مستحقات، مدفوعات). " +
                    "- لا تحسب رصيد الخزينة من Transactions أبدًا. " +
                    "- لا تحسب رصيد العملاء من TreasuryTransactions أبدًا. " +
                    "\n\nالعلاقات المهمة: " +
                    "- Clients.ID ← Transactions.ClientId (معاملات العملاء). " +
                    "- SuppliersOrContractors.ID ← PurchaseInvoices.SupplierOrContractorId وSupplierPayments.SupplierOrContractorId (فواتير ودفعات الموردين). " +
                    "- PurchaseInvoices.ID ← SupplierPayments.PurchaseInvoiceId (قد تكون NULL لدفعة غير مرتبطة بفاتورة) وTransactions.PurchaseInvoiceId. " +
                    "- Clients.ID ← PurchaseInvoices.ClientId (عميل الفاتورة). " +
                    $"- Employees.Id ← TreasuryTransactions.EmployeeId (حركات الخزينة بالموظفين). Employees.Status: {Catalogue<EmployeeStatus>(EmployeeStatusLabel)} — النشطون Status IN ({(int)EmployeeStatus.Active},{(int)EmployeeStatus.OnLeave}).";
            }
        }

        /// <summary>
        /// أمثلة few-shot الافتراضية — كل استعلام محاسبي فيها
        /// مولّد من الثوابت نفسها (رصيد عميل بالمرآة خصمًا،
        /// إيرادات بالدخل الموحّد، مستحق مورد بفلتر الدافع،
        /// خزينة رسمية بالحسابات لا بالأنواع).
        /// </summary>
        public static string FewShotExamples
        {
            get
            {
                var income = FinancialSummaryService.IncomeTypes;
                var mirror = FinancialSummaryService.NonCashMirrorTypes;
                var clientCredit = FinancialSummaryService.ClientBalanceCreditTypes;
                var clientDebit = FinancialSummaryService.ClientBalanceDebitTypes;
                var clientAll = clientCredit.Concat(clientDebit).ToArray();
                var officePayer = PayerNum(FinancialSummaryService.SupplierDebtPayer)
                    .ToString(CultureInfo.InvariantCulture);
                var officialAccounts = OfficialAccountsSqlList();
                var custodyLike = CustodyLikeSql();

                return $@"
Examples:
Question: كم عدد العملاء؟
Answer: SELECT COUNT(*) AS ""عدد العملاء"" FROM Clients

Question: من أكبر العملاء رصيداً؟
Answer: SELECT c.OwnerName AS ""العميل"", ROUND(SUM(CASE WHEN t.Type IN ({SqlList(clientCredit)}) THEN CAST(t.Amount AS REAL) ELSE -CAST(t.Amount AS REAL) END),2) AS ""الرصيد"" FROM Clients c JOIN Transactions t ON t.ClientId = c.ID WHERE t.Type IN ({SqlList(clientAll)}) GROUP BY c.ID, c.OwnerName ORDER BY 2 DESC LIMIT 5

Question: من أكبر الموردين مستحقاً على المكتب؟
Answer: SELECT s.Name AS ""المورد"", ROUND(COALESCE((SELECT SUM(CAST(pi.TotalAmount AS REAL)) FROM PurchaseInvoices pi WHERE pi.SupplierOrContractorId = s.ID AND pi.Payer = {officePayer}),0) - COALESCE((SELECT SUM(CAST(sp.Amount AS REAL)) FROM SupplierPayments sp LEFT JOIN PurchaseInvoices lpi ON lpi.ID = sp.PurchaseInvoiceId WHERE sp.SupplierOrContractorId = s.ID AND (sp.PurchaseInvoiceId IS NULL OR lpi.Payer = {officePayer})),0),2) AS ""المستحق"" FROM SuppliersOrContractors s ORDER BY 2 DESC LIMIT 5

Question: كم المشاريع النشطة؟
Answer: SELECT COUNT(*) AS ""المشاريع قيد التنفيذ"" FROM SiteProjects WHERE Status = 'قيد التنفيذ'

Question: ما إجمالي الإيرادات هذا الشهر؟
Answer: SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS ""إيرادات الشهر"" FROM Transactions WHERE Type IN ({SqlList(income)}) AND strftime('%Y-%m', Date) = strftime('%Y-%m','now','localtime')

Question: ما رصيد الخزينة الحالي؟
Answer: SELECT ROUND(COALESCE(SUM(CASE WHEN ToAccount IN ({officialAccounts}) OR ToAccount LIKE {custodyLike} THEN CAST(Amount AS REAL) ELSE 0 END),0) - COALESCE(SUM(CASE WHEN FromAccount IN ({officialAccounts}) OR FromAccount LIKE {custodyLike} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS ""رصيد الخزينة الرسمي"" FROM TreasuryTransactions WHERE Type NOT IN ({SqlList(mirror)})";
            }
        }
    }
}
