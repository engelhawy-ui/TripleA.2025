
namespace SimpleAccountingAppNew.Services.SiteOperations
{
    /// <summary>
    /// أساس عمليات الموقع المعزول: منطق نقي فقط بلا قاعدة بيانات ولا واجهة
    /// ولا ترحيل ولا محركات خارجية. كل قرار يرجع بأسباب عربية جاهزة
    /// للعرض، والربط بالحفظ والشاشات خطوة لاحقة منفصلة.
    /// </summary>
    public sealed record SiteDecision(bool Allowed, IReadOnlyList<string> Reasons)
    {
        public static SiteDecision Allow() => new(true, Array.Empty<string>());

        public static SiteDecision Deny(params string[] reasons) =>
            new(false, reasons.Where(r => !string.IsNullOrWhiteSpace(r)).ToArray());

        public static SiteDecision FromReasons(IReadOnlyList<string> reasons) =>
            reasons.Count == 0 ? Allow() : new SiteDecision(false, reasons);
    }

    /// <summary>مساعدات نصية صغيرة مشتركة بين وحدات عمليات الموقع.</summary>
    public static class SiteText
    {
        public static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);

        public static string Clean(string? value) => (value ?? string.Empty).Trim();

        /// <summary>مقارنة أسماء أشخاص/جهات بعد إزالة المسافات الزائدة، بلا حساسية لحالة الحروف.</summary>
        public static bool SamePerson(string? a, string? b) =>
            !IsBlank(a) && !IsBlank(b) &&
            string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>حسابات مواعيد وتأخير موحّدة: التأخير بالأيام الكاملة بعد تاريخ الاستحقاق.</summary>
    public static class SiteDates
    {
        /// <summary>أيام التأخير؛ صفر إذا لم يحلّ الموعد بعد أو كان البند مغلقًا.</summary>
        public static int DaysOverdue(DateOnly dueOn, DateOnly today, bool isOpen) =>
            isOpen && today > dueOn ? today.DayNumber - dueOn.DayNumber : 0;

        public static bool IsOverdue(DateOnly dueOn, DateOnly today, bool isOpen) =>
            DaysOverdue(dueOn, today, isOpen) > 0;

        /// <summary>أيام متبقية حتى الاستحقاق؛ سالبة إذا تجاوز الموعد.</summary>
        public static int DaysRemaining(DateOnly dueOn, DateOnly today) =>
            dueOn.DayNumber - today.DayNumber;

        /// <summary>قريب الاستحقاق: مفتوح ولم يتأخر بعد وموعدُه خلال عدد الأيام المحدد.</summary>
        public static bool IsDueSoon(DateOnly dueOn, DateOnly today, bool isOpen, int withinDays = 2)
        {
            if (!isOpen || withinDays < 0) return false;
            int remaining = DaysRemaining(dueOn, today);
            return remaining >= 0 && remaining <= withinDays;
        }
    }

    /// <summary>
    /// مراجع صور/ملفات فقط: مسار أو معرّف مرفق، لا بيانات مضمّنة.
    /// يرفض الفراغ والتكرار وروابط data: وأي مرجع طويل يوحي بتضمين المحتوى نفسه.
    /// </summary>
    public static class SitePhotoRefs
    {
        public const int MaxRefLength = 1024;

        public static List<string> Validate(
            IReadOnlyList<string>? refs, string fieldNameAr, bool requireAtLeastOne)
        {
            var reasons = new List<string>();
            var list = refs ?? Array.Empty<string>();

            if (requireAtLeastOne && list.Count == 0)
                reasons.Add($"يلزم إرفاق {fieldNameAr} واحدة على الأقل (مرجع ملف فقط).");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in list)
            {
                string r = SiteText.Clean(raw);
                if (r.Length == 0)
                {
                    reasons.Add($"يوجد مرجع فارغ ضمن {fieldNameAr}.");
                    continue;
                }
                if (r.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                    r.Length > MaxRefLength)
                    reasons.Add($"مرجع {fieldNameAr} يجب أن يكون مسارًا أو معرّف ملف فقط، لا محتوى مضمّنًا.");
                if (!seen.Add(r))
                    reasons.Add($"مرجع مكرر ضمن {fieldNameAr}: {r}");
            }
            return reasons;
        }
    }
}
