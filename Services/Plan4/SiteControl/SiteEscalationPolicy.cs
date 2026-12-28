
namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>
    /// سياسة تصعيد المتأخر النقية: عتبات أيام التأخير حسب الأولوية،
    /// وسلسلة إشعار تبدأ بمن الكرة في ملعبه ثم المحقّق/الرافع ثم
    /// جهة التصعيد الإداري، بلا تكرار الشخص نفسه في مستويين متتاليين
    /// ما أمكن. لا إرسال هنا؛ الإشعار يُبنى فقط.
    ///
    /// العتبات (أيام تأخير كاملة بعد يوم الاستحقاق):
    ///   منخفضة: تذكير 2، تصعيد 5، إداري 10
    ///   عادية:  تذكير 1، تصعيد 3، إداري 7
    ///   عالية:  تذكير 1، تصعيد 2، إداري 5
    ///   حرجة:   تذكير 1، تصعيد 2، إداري 4
    /// </summary>
    public static class SiteEscalationPolicy
    {
        public static SiteEscalationLevel LevelFor(
            SiteControlItem item, DateOnly today)
        {
            if (item is null) throw new ArgumentNullException(nameof(item));

            var days = item.DaysOverdue(today);
            if (days <= 0) return SiteEscalationLevel.None;

            var (reminder, escalated, management) = Thresholds(item.Priority);
            if (days >= management) return SiteEscalationLevel.Management;
            if (days >= escalated) return SiteEscalationLevel.Escalated;
            if (days >= reminder) return SiteEscalationLevel.Reminder;
            return SiteEscalationLevel.None;
        }

        private static (int Reminder, int Escalated, int Management)
            Thresholds(SiteItemPriority priority) => priority switch
            {
                SiteItemPriority.Low => (2, 5, 10),
                SiteItemPriority.High => (1, 2, 5),
                SiteItemPriority.Critical => (1, 2, 4),
                _ => (1, 3, 7)
            };

        /// <summary>
        /// سلسلة الإشعار بترتيب المستويات: من الكرة في ملعبه أولًا
        /// (المسؤول عادة، والمحقّق أثناء انتظار التحقق)، ثم المحقّق
        /// فالرافع، ثم جهة التصعيد الإداري؛ تُحذف التكرارات مع حفظ
        /// الترتيب، فإذا لم يبق إلا شخص واحد وصله كل المستويات.
        /// </summary>
        public static IReadOnlyList<string> NotifyChain(SiteControlItem item)
        {
            if (item is null) throw new ArgumentNullException(nameof(item));

            var chain = new List<string>();
            void Add(string? person)
            {
                if (string.IsNullOrWhiteSpace(person)) return;
                var trimmed = person.Trim();
                foreach (var existing in chain)
                {
                    if (string.Equals(
                            existing, trimmed,
                            StringComparison.OrdinalIgnoreCase))
                        return;
                }
                chain.Add(trimmed);
            }

            Add(item.BallInCourt);
            Add(item.Verifier);
            Add(item.RaisedBy);
            Add(item.EscalationTo);
            return chain;
        }

        /// <summary>إشعار المستوى الحالي، أو null إن لم يحن تصعيد.</summary>
        public static SiteEscalationNotice? NoticeFor(
            SiteControlItem item, DateOnly today)
        {
            var level = LevelFor(item, today);
            if (level == SiteEscalationLevel.None) return null;

            var chain = NotifyChain(item);
            if (chain.Count == 0) return null;

            var index = Math.Min((int)level - 1, chain.Count - 1);
            var days = item.DaysOverdue(today);
            var message =
                $"{SiteControlLabels.EscalationArabic(level)}: " +
                $"{SiteControlLabels.KindArabic(item.Kind)} {item.Code} " +
                $"«{item.Title}» متأخر {days} يوم عن استحقاق " +
                $"{item.DueDate:yyyy-MM-dd}، والحالة " +
                $"{SiteControlLabels.StatusArabic(item.Status)}.";

            return new SiteEscalationNotice(
                item.Id, item.Code, item.Kind, level, days,
                item.DueDate, chain[index], message);
        }
    }
}
