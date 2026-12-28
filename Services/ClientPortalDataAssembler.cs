using System.Globalization;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عقد/مشروع كما يمرره المستدعي لبوابة العميل. قائمة بيضاء
    /// كبيانات الصفحة نفسها: لا هاتف ولا ملاحظات داخلية ولا
    /// معرّفات داخلية في هذا النوع أصلًا. PaidAmount يُمرَّر فقط
    /// حين يعرفه المستدعي من ربط صريح (لا يُستنتج من المبالغ)؛
    /// غيابه يُخفي «المسدد/المتبقي» بدل اختراعهما.
    /// </summary>
    public sealed class ClientPortalContractSource
    {
        public string? Title { get; init; }
        public string? Reference { get; init; }
        public string? Status { get; init; }
        public decimal? TotalAmount { get; init; }
        public decimal? PaidAmount { get; init; }
        /// <summary>المؤرشف لا يظهر في بوابة العميل.</summary>
        public bool IsArchived { get; init; }
        public IReadOnlyList<ClientPortalStage> Stages { get; init; }
            = Array.Empty<ClientPortalStage>();
    }

    /// <summary>
    /// دفعة واردة من العميل كما تظهر له: بيان موجه للعميل فقط
    /// (بند الحركة) — لا ملاحظات داخلية تمر من هنا.
    /// </summary>
    public sealed class ClientPortalPaymentSource
    {
        public DateTime Date { get; init; }
        public string? Description { get; init; }
        public string? Method { get; init; }
        public decimal Amount { get; init; }
    }

    /// <summary>
    /// تجميع نقي لبيانات بوابة العميل من مصادر يمررها المستدعي:
    /// بلا واجهة ولا قاعدة بيانات ولا شبكة ولا رفع — صالح كما هو
    /// لبوابة الويب. الرفع نفسه يبقى على آلية رابط الكشف القائمة
    /// (ClientStatementLinkService.CreateLinkAsync) فيرث الرابط
    /// العشوائي والصلاحية والإلغاء دون أي قناة جديدة.
    /// </summary>
    public static class ClientPortalDataAssembler
    {
        /// <summary>عدد آخر الدفعات المعروضة افتراضيًا في البوابة.</summary>
        public const int DefaultMaxPayments = 10;

        /// <summary>
        /// تفسير إشارة الرصيد كما يحسبه كشف الحساب (وارد − منصرف
        /// − أتعاب إشراف مستحقة): الموجب متبقٍ لصالح العميل لدى
        /// المكتب، والسالب مستحق على العميل للمكتب، والصفر مسدد.
        /// </summary>
        public static string BalanceCaptionFor(decimal balance)
        {
            if (balance > 0.005m)
                return "رصيد متبقٍ لصالحك لدى المكتب";
            if (balance < -0.005m)
                return "رصيد مستحق عليك للمكتب";
            return "لا رصيد متبقٍ — الحساب مسدد";
        }

        public static ClientPortalPackageData Assemble(
            string? officeName,
            string? clientName,
            decimal? balance,
            IEnumerable<ClientPortalContractSource>? contracts,
            IEnumerable<ClientPortalPaymentSource>? payments,
            DateTime issuedAt,
            DateTime linkExpiresAt,
            int maxPayments = DefaultMaxPayments)
        {
            if (maxPayments < 0)
                throw new ArgumentOutOfRangeException(nameof(maxPayments));

            var contractList = (contracts
                    ?? Enumerable.Empty<ClientPortalContractSource>())
                .Where(c => c != null && !c.IsArchived)
                .Select(c => new ClientPortalContract
                {
                    Title = c.Title,
                    Reference = c.Reference,
                    Status = c.Status,
                    TotalAmount = c.TotalAmount,
                    PaidAmount = c.PaidAmount,
                    // المتبقي حساب صريح فقط حين يُعرف الطرفان؛
                    // لا يُقصّ عند الصفر حتى يظهر أي سداد زائد كما هو.
                    RemainingAmount = c.TotalAmount.HasValue
                        && c.PaidAmount.HasValue
                        ? c.TotalAmount.Value - c.PaidAmount.Value
                        : (decimal?)null,
                    Stages = c.Stages ?? Array.Empty<ClientPortalStage>()
                })
                .ToList();

            var paymentList = (payments
                    ?? Enumerable.Empty<ClientPortalPaymentSource>())
                .Where(p => p != null)
                .OrderByDescending(p => p.Date)
                .Take(maxPayments)
                .Select(p => new ClientPortalPayment
                {
                    Date = p.Date,
                    Description = p.Description,
                    Method = p.Method,
                    Amount = p.Amount
                })
                .ToList();

            return new ClientPortalPackageData
            {
                OfficeName = officeName,
                ClientName = clientName,
                Balance = balance,
                BalanceCaption = balance.HasValue
                    ? BalanceCaptionFor(balance.Value)
                    : null,
                IssuedAt = issuedAt,
                LinkExpiresAt = linkExpiresAt,
                Contracts = contractList,
                RecentPayments = paymentList
            };
        }

        /// <summary>
        /// نص مرافقة رابط البوابة (واتساب/حافظة): يصرّح أن الرابط
        /// خاص وصالح حتى تاريخه، ولا يُرسل تلقائيًا من أي مكان —
        /// المستدعي يفتح المحادثة والمستخدم يراجع ويرسل بنفسه.
        /// </summary>
        public static string BuildShareMessage(
            string? officeName, string url, DateTime expiresAtLocal)
        {
            string office = string.IsNullOrWhiteSpace(officeName)
                ? "المكتب"
                : officeName.Trim();
            string expiry = expiresAtLocal.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture);
            return $"بوابة العميل الخاصة بك من {office}: رصيدك وعقودك "
                + "ومراحل عملك وآخر دفعاتك في صفحة واحدة.\n"
                + $"الرابط خاص بك وصالح حتى {expiry}، فلا تشاركه مع غيرك:\n"
                + url;
        }
    }
}
