// ClientCustodyPaymentLogic.cs
// «عهدة» وجهةً لدفعة واردة من عميل في إدارة حسابات العملاء
// (AccountsContent)، كما هي مصدرًا لمصروف عميل من قبل: العميل دفع،
// والمال لم يدخل كاش/بنك/محفظة بل صار في يد موظف بعينه، فحساب
// الخزينة المقابل هو «عهدة {اسم الموظف}» نفسه الذي يبنيه مسار
// المصروف، ومرآة الخزينة واحدة واردة من العميل إلى ذلك الحساب:
// مستحق العميل ينخفض بحركة الوارد، وعهدة الموظف تزيد بالمرآة،
// ورصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) يزيد مرة واحدة لأن
// الطرف الآخر للمرآة اسم العميل لا حساب خزينة رسمي آخر.
// هنا قواعد الطريقة والحساب وبناء المرآة نقيةً بلا واجهة وبلا
// قاعدة بيانات، حتى يستعملها الإضافة والتعديل والإيصال معًا
// فلا تتباعد تسمية الحساب بين مسار وآخر.
using System;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public static class ClientCustodyPaymentLogic
    {
        /// <summary>طريقة الدفع «عهدة» كما تُحفظ في PaymentCode.</summary>
        public const string CustodyPaymentMethod = "عهدة";

        /// <summary>طريقة الدفع «بنك» كما تُحفظ في PaymentCode.</summary>
        public const string BankPaymentMethod = "بنك";

        /// <summary>
        /// هل تفرض طريقة الدفع اختيار موظف؟ العهدة وحدها: بلا
        /// موظف لا صاحب للعهدة ولا حساب «عهدة {الاسم}» يُقيد له،
        /// فلا تُحفظ الحركة أصلًا. واردة كانت أم مصروفة.
        /// </summary>
        public static bool RequiresEmployee(string? paymentMethod) =>
            string.Equals(paymentMethod?.Trim(), CustodyPaymentMethod,
                StringComparison.Ordinal);

        /// <summary>
        /// اسم حساب الخزينة المقابل لطريقة دفع حركة عميل:
        /// عهدة + موظف = «عهدة {الاسم}»، بنك = «حساب بنكي»،
        /// وغيرهما اسم الطريقة نفسه (كاش/محفظة). عند تعديل حركة
        /// عهدة لم يعد موظفها موجودًا يبقى حساب مرآتها القائم كما
        /// هو بدل تدهوره إلى «عهدة» عامة تنقل المال من عهدة شخص
        /// بعينه إلى حساب بلا صاحب؛ وبلا مرآة قائمة أيضًا تبقى
        /// «عهدة» كما كانت تُقيد تاريخيًا. طريقة فارغة (حركة قديمة
        /// بلا كود) تعيد حساب المرآة القائم إن وُجد، وإلا فارغًا
        /// فلا يُخترع حساب.
        /// </summary>
        public static string TreasuryAccountName(
            string? paymentMethod,
            string? employeeName,
            string? existingCustodyAccount = null)
        {
            string method = paymentMethod?.Trim() ?? string.Empty;
            if (RequiresEmployee(method))
            {
                if (!string.IsNullOrWhiteSpace(employeeName))
                    return $"{CustodyPaymentMethod} {employeeName.Trim()}";
                if (!string.IsNullOrWhiteSpace(existingCustodyAccount)
                    && TreasuryBalanceService.IsCustodyAccount(
                        existingCustodyAccount.Trim()))
                    return existingCustodyAccount.Trim();
                return CustodyPaymentMethod;
            }
            if (method == BankPaymentMethod)
                return TreasuryBalanceService.BankAccount;
            if (method.Length == 0)
                return existingCustodyAccount?.Trim() ?? string.Empty;
            return method;
        }

        /// <summary>
        /// حساب العهدة في مرآة قائمة أيًا كان طرفه (واردة: إلى،
        /// مصروفة: من)، أو null إن لم يكن أي طرف حساب عهدة.
        /// يُستخدم عند التعديل والإيصال لحفظ هوية صاحب العهدة
        /// كما قُيدت فعلًا.
        /// </summary>
        public static string? ExistingCustodyAccount(
            TreasuryTransaction? mirror)
        {
            if (mirror == null)
                return null;
            if (TreasuryBalanceService.IsCustodyAccount(mirror.ToAccount))
                return mirror.ToAccount!.Trim();
            if (TreasuryBalanceService.IsCustodyAccount(mirror.FromAccount))
                return mirror.FromAccount!.Trim();
            return null;
        }

        /// <summary>
        /// مرآة خزينة جديدة لحركة عميل: الوارد من العميل إلى حساب
        /// الخزينة (ومنه «عهدة {الموظف}»)، والمصروف بالعكس.
        /// مرآة واحدة فقط لكل حركة — لا قيد ثانٍ للعهدة فوقها.
        /// </summary>
        public static TreasuryTransaction CreateMirror(
            TransactionType mirrorType,
            bool inbound,
            string clientName,
            string item,
            DateTime date,
            decimal amount,
            int relatedAccountId,
            int? employeeId,
            string treasuryAccountName)
        {
            var mirror = new TreasuryTransaction
            {
                RelatedAccountId = relatedAccountId
            };
            ApplyMirror(mirror, mirrorType, inbound, clientName, item,
                date, amount, employeeId, treasuryAccountName);
            return mirror;
        }

        /// <summary>
        /// كتابة قيم المرآة على كائن قائم (تعديل حركة) أو جديد
        /// (إضافة): الاتجاه والمبلغ والتاريخ والوصف والموظف، مع
        /// إبقاء رقم المرآة وربطها ومعرّف مزامنتها كما هي عند
        /// التعديل فلا تُنشأ مرآة ثانية ولا ينقطع الربط.
        /// </summary>
        public static void ApplyMirror(
            TreasuryTransaction mirror,
            TransactionType mirrorType,
            bool inbound,
            string clientName,
            string item,
            DateTime date,
            decimal amount,
            int? employeeId,
            string treasuryAccountName)
        {
            if (mirror == null)
                throw new ArgumentNullException(nameof(mirror));
            mirror.Type = mirrorType;
            mirror.Date = date;
            mirror.Amount = amount;
            mirror.Description = $"معاملة للعميل {clientName} - {item}";
            mirror.FromAccount = inbound ? clientName : treasuryAccountName;
            mirror.ToAccount = inbound ? treasuryAccountName : clientName;
            mirror.EmployeeId = employeeId;
        }
    }
}
