// LicenseFeePassThroughLogic.cs
// تمرير رسوم الترخيص بأمانة: العميل يسلّم المكتب
// مبالغ رسوم جهات (جهاز/مجمعة/دمغات/إشغال…) ليُسدّدها عنه،
// فهي أمانة عابرة لا إيراد مكتب ولا مصروف مكتب. الخلط بينها
// وبين الأتعاب هو أصل أخطاء «الرصيد لا يصفّر» — هنا تُفصل
// حسابيًا بمنطق نقي قبل أي قيد:
//
// - لكل بند رسم: مستحق مؤكد أو تقديري (المجمعة تقديرية دائمًا
//   حتى تأتي مطالبتها)، ومستلم من العميل، ومسدد للجهة، ومردود.
// - المُمسك أمانة = المستلم − المسدد − المردود، ولا يجوز أن
//   يصير سالبًا أبدًا: لا سداد من جيب المكتب باسم العميل،
//   ولا ردّ أكثر مما أُمسك.
// - لا سداد لجهة بمبلغ تقديري: التقديري يُستلم أمانة إن سلّمه
//   العميل، لكن سداده ينتظر مبلغًا مؤكدًا بمطالبة/إيصال.
// - كل خطة قيد تخرج موسومة «ليست إيراد مكتب» صراحة حتى لا
//   تدخل أتعابًا أو ربحًا في أي تقرير لاحق.
//
// هذا منطق تخطيط وتحقق نقي بلا قاعدة بيانات: الترحيل الفعلي
// (قيود خزينة/عميل وجدول أمانات) قرار بنية ومراجعة سند قبل
// لمس البيانات الحية — انظر docs/WEB-SERVICE-LAYER.md §الأمانات.
// ما هنا هو العقد الذي سينفّذه الترحيل حرفيًا متى اعتُمد.

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نوع حركة أمانة رسوم.</summary>
    public enum FeeTrustMovementKind
    {
        /// <summary>استلام مبلغ رسم من العميل أمانة لدى المكتب.</summary>
        ReceivedFromClient,

        /// <summary>سداد مبلغ رسم مؤكد للجهة نيابة عن العميل.</summary>
        PaidToAuthority,

        /// <summary>ردّ فائض أمانة للعميل بعد السداد/الإلغاء.</summary>
        RefundedToClient
    }

    /// <summary>
    /// بند رسم واحد لعميل/عقد: جهته ومبلغه المستحق وهل هو
    /// مؤكد بمطالبة أم تقديري، وما تحرك عليه حتى الآن.
    /// </summary>
    public sealed record FeeTrustItem(
        string AuthorityName,
        string Description,
        decimal AmountDue,
        bool IsEstimate,
        decimal ReceivedFromClient,
        decimal PaidToAuthority,
        decimal RefundedToClient)
    {
        /// <summary>المُمسك أمانة الآن لهذا البند.</summary>
        public decimal Held =>
            ReceivedFromClient - PaidToAuthority - RefundedToClient;

        /// <summary>المتبقي مستحقًا للجهة لم يُسدد بعد.</summary>
        public decimal RemainingDue => AmountDue - PaidToAuthority;

        /// <summary>المتبقي استلامه من العميل ليكتمل المستحق.</summary>
        public decimal RemainingToReceive =>
            AmountDue - ReceivedFromClient;
    }

    /// <summary>نتيجة فحص حركة أمانة مقترحة، بسبب عربي عند الرفض.</summary>
    public sealed record FeeTrustCheck(bool Allowed, string? Reason)
    {
        public static readonly FeeTrustCheck Ok = new(true, null);
        public static FeeTrustCheck Reject(string reason) =>
            new(false, reason);
    }

    /// <summary>
    /// سطر خطة قيد أمانة: ما سيُرحَّل متى اعتُمد الترحيل.
    /// IsOfficeIncome دائمًا false — الأمانة لا تصير أتعابًا
    /// بأي مسار، وهذا الوسم هو حارس التقارير لاحقًا.
    /// </summary>
    public sealed record FeeTrustPostingLine(
        FeeTrustMovementKind Kind,
        string AuthorityName,
        decimal Amount,
        bool IsOfficeIncome,
        string Description);

    public static class LicenseFeePassThroughLogic
    {
        /// <summary>فحص سلامة بند قائم قبل أي حركة جديدة عليه.</summary>
        public static FeeTrustCheck CheckItem(FeeTrustItem? item)
        {
            if (item == null)
                return FeeTrustCheck.Reject("حدّد بند الرسم أولًا.");
            if (string.IsNullOrWhiteSpace(item.AuthorityName))
                return FeeTrustCheck.Reject(
                    "بند رسم بلا جهة لا يُمرَّر — سمِّ الجهة (جهاز/مجمعة/…).");
            if (item.AmountDue < 0 || item.ReceivedFromClient < 0
                || item.PaidToAuthority < 0 || item.RefundedToClient < 0)
                return FeeTrustCheck.Reject(
                    "مبالغ الأمانة لا تكون سالبة؛ صحّح البند أولًا.");
            if (item.Held < 0)
                return FeeTrustCheck.Reject(
                    "المُمسك أمانة سالب: سُدّد/رُدّ أكثر مما استُلم من العميل — راجع الحركات قبل أي حركة جديدة.");
            if (item.PaidToAuthority > item.AmountDue)
                return FeeTrustCheck.Reject(
                    "المسدد للجهة أكبر من المستحق المؤكد — راجع البند قبل أي حركة جديدة.");
            return FeeTrustCheck.Ok;
        }

        /// <summary>
        /// فحص حركة مقترحة على بند: الاستلام مفتوح حتى يكتمل
        /// المستحق (والزيادة أمانة فائضة تُردّ لا تُبتلع)،
        /// والسداد بمؤكد فقط وبحدّي المُمسك والمتبقي مستحقًا،
        /// والردّ بحدّ المُمسك.
        /// </summary>
        public static FeeTrustCheck CheckMovement(
            FeeTrustItem? item, FeeTrustMovementKind kind, decimal amount)
        {
            FeeTrustCheck itemCheck = CheckItem(item);
            if (!itemCheck.Allowed)
                return itemCheck;
            if (amount <= 0)
                return FeeTrustCheck.Reject(
                    "مبلغ الحركة يجب أن يكون موجبًا.");

            return kind switch
            {
                FeeTrustMovementKind.ReceivedFromClient =>
                    FeeTrustCheck.Ok,
                FeeTrustMovementKind.PaidToAuthority =>
                    CheckAuthorityPayment(item!, amount),
                FeeTrustMovementKind.RefundedToClient =>
                    amount <= item!.Held
                        ? FeeTrustCheck.Ok
                        : FeeTrustCheck.Reject(
                            $"الردّ ({amount:N2}) أكبر من المُمسك أمانة ({item.Held:N2}) — لا يُردّ ما لم يُستلم."),
                _ => FeeTrustCheck.Reject("نوع حركة أمانة غير معروف.")
            };
        }

        private static FeeTrustCheck CheckAuthorityPayment(
            FeeTrustItem item, decimal amount)
        {
            if (item.IsEstimate)
                return FeeTrustCheck.Reject(
                    $"«{item.AuthorityName}» مبلغ تقديري لا يُسدَّد به لجهة — انتظر المطالبة المؤكدة ثم حدّث المستحق وسدّد.");
            if (amount > item.Held)
                return FeeTrustCheck.Reject(
                    $"السداد ({amount:N2}) أكبر من المُمسك أمانة من العميل ({item.Held:N2}) — استلم الفرق أولًا، ولا يُسدَّد من جيب المكتب باسم العميل.");
            if (amount > item.RemainingDue)
                return FeeTrustCheck.Reject(
                    $"السداد ({amount:N2}) أكبر من المتبقي مستحقًا للجهة ({item.RemainingDue:N2}).");
            return FeeTrustCheck.Ok;
        }

        /// <summary>
        /// تطبيق حركة مُفحوصة على البند وإنتاج سطر خطة قيدها.
        /// يرمي عند حركة مرفوضة — الفحص قبل التطبيق دائمًا.
        /// </summary>
        public static (FeeTrustItem Updated, FeeTrustPostingLine Line)
            ApplyMovement(
                FeeTrustItem item, FeeTrustMovementKind kind, decimal amount)
        {
            FeeTrustCheck check = CheckMovement(item, kind, amount);
            if (!check.Allowed)
                throw new InvalidOperationException(check.Reason);

            FeeTrustItem updated = kind switch
            {
                FeeTrustMovementKind.ReceivedFromClient => item with
                {
                    ReceivedFromClient = item.ReceivedFromClient + amount
                },
                FeeTrustMovementKind.PaidToAuthority => item with
                {
                    PaidToAuthority = item.PaidToAuthority + amount
                },
                _ => item with
                {
                    RefundedToClient = item.RefundedToClient + amount
                }
            };

            string description = kind switch
            {
                FeeTrustMovementKind.ReceivedFromClient =>
                    $"أمانة رسوم {item.AuthorityName} مستلمة من العميل — ليست أتعاب مكتب",
                FeeTrustMovementKind.PaidToAuthority =>
                    $"سداد رسوم {item.AuthorityName} للجهة من أمانة العميل",
                _ => $"ردّ فائض أمانة رسوم {item.AuthorityName} للعميل"
            };

            return (updated, new FeeTrustPostingLine(
                kind, item.AuthorityName.Trim(), amount,
                IsOfficeIncome: false, description));
        }

        /// <summary>
        /// ملخص أمانات عميل/عقد: إجمالي المُمسك، والمتبقي
        /// استلامه، والمتبقي سداده، وهل صُفّرت الأمانة كلها
        /// (لا مُمسك ولا متبقٍّ) فيُقفل ملف الرسوم بأمان.
        /// </summary>
        public sealed record FeeTrustSummary(
            decimal TotalHeld,
            decimal TotalRemainingToReceive,
            decimal TotalRemainingDue,
            bool IsFullySettled);

        public static FeeTrustSummary Summarize(
            IEnumerable<FeeTrustItem> items)
        {
            List<FeeTrustItem> list = (items
                ?? Enumerable.Empty<FeeTrustItem>()).ToList();
            decimal held = list.Sum(i => i.Held);
            decimal toReceive = list.Sum(
                i => Math.Max(0m, i.RemainingToReceive));
            decimal remainingDue = list.Sum(
                i => Math.Max(0m, i.RemainingDue));
            return new FeeTrustSummary(
                held, toReceive, remainingDue,
                IsFullySettled: held == 0m && remainingDue == 0m);
        }
    }
}
