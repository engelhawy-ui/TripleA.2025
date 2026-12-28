
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>درجة تنبيه التحصيل بحسب أيام التأخر.</summary>
    public enum CollectionSeverity
    {
        /// <summary>استحقاق قادم داخل نافذة التنبيه المبكر.</summary>
        Upcoming,
        /// <summary>مستحق اليوم.</summary>
        DueToday,
        /// <summary>تأخر بسيط: تذكير ودي.</summary>
        Gentle,
        /// <summary>تأخر متوسط: متابعة جادة.</summary>
        Firm,
        /// <summary>تأخر طويل: تصعيد للإدارة.</summary>
        Escalated,
        /// <summary>تأخر حرج يستوجب إجراءً حاسمًا.</summary>
        Critical
    }

    /// <summary>
    /// حدود درجات التحصيل بالأيام. الافتراضي: تنبيه مبكر قبل
    /// 7 أيام، ودي حتى 7 أيام تأخر، جاد حتى 30، تصعيد حتى 60،
    /// وما زاد حرج.
    /// </summary>
    public sealed record CollectionPolicy(
        int UpcomingWindowDays = 7,
        int GentleMaxOverdueDays = 7,
        int FirmMaxOverdueDays = 30,
        int EscalatedMaxOverdueDays = 60)
    {
        public static CollectionPolicy Default => new();

        public bool IsValid =>
            UpcomingWindowDays >= 0
            && GentleMaxOverdueDays >= 1
            && FirmMaxOverdueDays > GentleMaxOverdueDays
            && EscalatedMaxOverdueDays > FirmMaxOverdueDays;
    }

    /// <summary>مبلغ مستحق التحصيل (فاتورة أو دفعة عقد) بيانات فقط.</summary>
    public sealed record ReceivableDue(
        string Id,
        string ClientName,
        string Reference,
        DateOnly DueDate,
        decimal Amount,
        decimal PaidAmount = 0m,
        DateOnly? LastReminderDate = null)
    {
        /// <summary>المتبقي غير المسدد.</summary>
        public decimal Outstanding =>
            CommercialMoney.Round(Amount - PaidAmount);

        public bool IsSettled => Outstanding <= 0m;
    }

    /// <summary>تنبيه تحصيل جاهز للعرض، دون أي إرسال.</summary>
    public sealed record CollectionAlert(
        ReceivableDue Receivable,
        int DaysOverdue,
        decimal Outstanding,
        CollectionSeverity Severity,
        string Message);

    /// <summary>ملخص تنبيهات التحصيل في يوم معين.</summary>
    public sealed record CollectionSummary(
        int AlertCount,
        int OverdueCount,
        decimal TotalOutstanding,
        decimal OverdueOutstanding,
        IReadOnlyDictionary<CollectionSeverity, int> CountBySeverity);

    /// <summary>
    /// منطق تنبيهات التحصيل النقي: مستحقات بدرجات بحسب التأخر
    /// ونص تذكير عربي جاهز للعرض أو النسخ. لا إرسال ولا قنوات
    /// هنا إطلاقًا؛ الإرسال خطوة ربط لاحقة بقرار صريح.
    /// </summary>
    public static class CollectionReminderLogic
    {
        public static string SeverityLabel(CollectionSeverity severity) =>
            severity switch
            {
                CollectionSeverity.Upcoming => "استحقاق قادم",
                CollectionSeverity.DueToday => "مستحق اليوم",
                CollectionSeverity.Gentle => "تذكير ودي",
                CollectionSeverity.Firm => "متابعة جادة",
                CollectionSeverity.Escalated => "تصعيد",
                CollectionSeverity.Critical => "حرج",
                _ => "غير معروفة"
            };

        /// <summary>
        /// درجة التنبيه من أيام التأخر (السالب يعني الاستحقاق
        /// لم يحن بعد)، أو فارغة إن كان الاستحقاق أبعد من نافذة
        /// التنبيه المبكر فلا تنبيه بعد.
        /// </summary>
        public static CollectionSeverity? SeverityFor(
            int daysOverdue, CollectionPolicy? policy = null)
        {
            var p = policy ?? CollectionPolicy.Default;
            if (daysOverdue < -p.UpcomingWindowDays) return null;
            if (daysOverdue < 0) return CollectionSeverity.Upcoming;
            if (daysOverdue == 0) return CollectionSeverity.DueToday;
            if (daysOverdue <= p.GentleMaxOverdueDays)
                return CollectionSeverity.Gentle;
            if (daysOverdue <= p.FirmMaxOverdueDays)
                return CollectionSeverity.Firm;
            if (daysOverdue <= p.EscalatedMaxOverdueDays)
                return CollectionSeverity.Escalated;
            return CollectionSeverity.Critical;
        }

        /// <summary>أخطاء التحقق بالعربية، وفارغة إن كان المستحق سليمًا.</summary>
        public static IReadOnlyList<string> Validate(
            ReceivableDue receivable)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(receivable.Id))
                errors.Add("معرف المستحق مطلوب.");
            if (string.IsNullOrWhiteSpace(receivable.ClientName))
                errors.Add("اسم العميل مطلوب.");
            if (string.IsNullOrWhiteSpace(receivable.Reference))
                errors.Add("مرجع المستحق (فاتورة أو عقد) مطلوب.");
            if (receivable.Amount <= 0m)
                errors.Add("قيمة المستحق أكبر من صفر.");
            if (receivable.PaidAmount < 0m)
                errors.Add("المسدد لا يكون سالبًا.");
            if (receivable.PaidAmount > receivable.Amount)
                errors.Add("المسدد أكبر من قيمة المستحق.");
            return errors;
        }

        /// <summary>نص التذكير العربي بحسب الدرجة، للعرض فقط.</summary>
        public static string BuildMessage(
            ReceivableDue receivable, int daysOverdue,
            CollectionSeverity severity)
        {
            var amount = receivable.Outstanding.ToString("N2");
            var due = receivable.DueDate.ToString("yyyy-MM-dd");
            return severity switch
            {
                CollectionSeverity.Upcoming =>
                    $"تذكير مبكر: يستحق على {receivable.ClientName} "
                    + $"مبلغ {amount} عن {receivable.Reference} "
                    + $"بتاريخ {due}.",
                CollectionSeverity.DueToday =>
                    $"مستحق اليوم: على {receivable.ClientName} مبلغ "
                    + $"{amount} عن {receivable.Reference}.",
                CollectionSeverity.Gentle =>
                    $"تذكير ودي: تأخر سداد مبلغ {amount} المستحق على "
                    + $"{receivable.ClientName} عن {receivable.Reference} "
                    + $"منذ {daysOverdue} يوم (الاستحقاق {due}).",
                CollectionSeverity.Firm =>
                    $"متابعة جادة: ما زال مبلغ {amount} مستحقًا على "
                    + $"{receivable.ClientName} عن {receivable.Reference} "
                    + $"متأخرًا {daysOverdue} يومًا، نرجو السداد أو تحديد موعد.",
                CollectionSeverity.Escalated =>
                    $"تصعيد: مبلغ {amount} على {receivable.ClientName} "
                    + $"عن {receivable.Reference} متأخر {daysOverdue} "
                    + "يومًا ويحتاج تدخل الإدارة.",
                _ =>
                    $"تنبيه حرج: مبلغ {amount} على {receivable.ClientName} "
                    + $"عن {receivable.Reference} متأخر {daysOverdue} "
                    + "يومًا ويستوجب إجراءً حاسمًا."
            };
        }

        /// <summary>
        /// بناء التنبيهات المستحقة اليوم: تُستبعد المسددة والأبعد
        /// من نافذة التنبيه المبكر، وتُرتب بالأشد درجة ثم الأكثر
        /// تأخرًا ثم الأكبر مبلغًا.
        /// </summary>
        public static IReadOnlyList<CollectionAlert> BuildAlerts(
            IEnumerable<ReceivableDue> receivables, DateOnly today,
            CollectionPolicy? policy = null)
        {
            var p = policy ?? CollectionPolicy.Default;
            if (!p.IsValid)
                throw new ArgumentException(
                    "حدود درجات التحصيل غير متسقة.", nameof(policy));
            var alerts = new List<CollectionAlert>();
            foreach (var receivable in receivables)
            {
                if (receivable.IsSettled) continue;
                var daysOverdue =
                    today.DayNumber - receivable.DueDate.DayNumber;
                if (SeverityFor(daysOverdue, p) is not { } severity)
                    continue;
                alerts.Add(new CollectionAlert(
                    receivable, daysOverdue, receivable.Outstanding,
                    severity,
                    BuildMessage(receivable, daysOverdue, severity)));
            }
            return alerts
                .OrderByDescending(a => a.Severity)
                .ThenByDescending(a => a.DaysOverdue)
                .ThenByDescending(a => a.Outstanding)
                .ToList();
        }

        public static CollectionSummary Summarize(
            IReadOnlyList<CollectionAlert> alerts)
        {
            var overdue = alerts.Where(a => a.DaysOverdue > 0).ToList();
            var bySeverity = Enum.GetValues<CollectionSeverity>()
                .ToDictionary(
                    s => s,
                    s => alerts.Count(a => a.Severity == s));
            return new CollectionSummary(
                alerts.Count,
                overdue.Count,
                CommercialMoney.Round(alerts.Sum(a => a.Outstanding)),
                CommercialMoney.Round(overdue.Sum(a => a.Outstanding)),
                bySeverity);
        }
    }
}
