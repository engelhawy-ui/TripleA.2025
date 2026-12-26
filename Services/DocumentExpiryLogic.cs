using System;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حالة مستند مشتقة من تاريخه وتأجيله لحظة الحساب.</summary>
    public enum DocumentExpiryDerivedState
    {
        NoDate,
        Valid,
        ExpiringSoon,
        Expired,
        Snoozed,
        Renewed,
        Closed
    }

    /// <summary>
    /// منطق تنبيه انتهاء المستندات النقي (بند 11) بلا قاعدة
    /// ولا واجهة: مدة تنبيه لكل سجل قابلة للضبط، أولوية
    /// متدرجة، والمنتهي يبقى ظاهرًا حتى يُجدَّد أو يُغلق
    /// صراحة (لا يُقفل تلقائيًا — شرط سند)، والتأجيل بتاريخ
    /// وسبب وسقف: مرة واحدة بحد أقصى ومجموع بحد أقصى في
    /// دورة الانتهاء، ويعود التنبيه وحده بعد التاريخ.
    /// </summary>
    public static class DocumentExpiryLogic
    {
        public const int DefaultLeadDays = 30;
        public const int SlowProcedureLeadDays = 60;
        public const int MinLeadDays = 1;
        public const int MaxLeadDays = 365;
        public const int UrgentDays = 7;

        /// <summary>سقف التأجيل الواحد بالأيام.</summary>
        public const int MaxSnoozeDaysPerTime = 30;

        /// <summary>سقف مجموع التأجيل في دورة انتهاء واحدة بالأيام.</summary>
        public const int MaxSnoozeTotalDays = 90;

        /// <summary>مدة افتراضية لنوع المستند من إعدادي المكتب المضبوطين.</summary>
        public static int DefaultLeadDaysFor(
            string? kind, int? defaultLeadDays = null,
            int? slowLeadDays = null) =>
            NormalizeLeadDays(
                DocumentExpiryKinds.IsSlowProcedure(kind)
                    ? slowLeadDays ?? SlowProcedureLeadDays
                    : defaultLeadDays ?? DefaultLeadDays,
                DocumentExpiryKinds.IsSlowProcedure(kind)
                    ? SlowProcedureLeadDays
                    : DefaultLeadDays);

        /// <summary>مدة غير صالحة ترجع لافتراضي نوعها، والصالح يُقيَّد بالحدين.</summary>
        public static int NormalizeLeadDays(int? leadDays, int fallback)
        {
            if (!leadDays.HasValue || leadDays.Value <= 0)
                return Math.Clamp(fallback, MinLeadDays, MaxLeadDays);
            return Math.Clamp(leadDays.Value, MinLeadDays, MaxLeadDays);
        }

        public static int? DaysRemaining(DateTime? expiryDate, DateTime today) =>
            expiryDate.HasValue
                ? (expiryDate.Value.Date - today.Date).Days
                : null;

        public static bool IsSnoozed(DocumentExpiry document, DateTime today) =>
            document.State == DocumentExpiryStates.Active
            && document.SnoozedUntil.HasValue
            && document.SnoozedUntil.Value.Date >= today.Date;

        public static DocumentExpiryDerivedState Derive(
            DocumentExpiry document, DateTime today)
        {
            if (document.State == DocumentExpiryStates.Renewed)
                return DocumentExpiryDerivedState.Renewed;
            if (document.State == DocumentExpiryStates.Closed)
                return DocumentExpiryDerivedState.Closed;
            if (!document.ExpiryDate.HasValue)
                return DocumentExpiryDerivedState.NoDate;
            if (IsSnoozed(document, today))
                return DocumentExpiryDerivedState.Snoozed;
            int days = DaysRemaining(document.ExpiryDate, today)!.Value;
            if (days < 0)
                return DocumentExpiryDerivedState.Expired;
            return days <= NormalizeLeadDays(
                    document.AlertLeadDays, DefaultLeadDays)
                ? DocumentExpiryDerivedState.ExpiringSoon
                : DocumentExpiryDerivedState.Valid;
        }

        public static string StateLabel(
            DocumentExpiry document, DateTime today) =>
            Derive(document, today) switch
            {
                DocumentExpiryDerivedState.NoDate =>
                    "بلا تاريخ — يحتاج استكمال",
                DocumentExpiryDerivedState.Valid => "ساري",
                DocumentExpiryDerivedState.ExpiringSoon => "قرب ينتهي",
                DocumentExpiryDerivedState.Expired => "منتهي",
                DocumentExpiryDerivedState.Snoozed =>
                    $"مؤجل حتى {document.SnoozedUntil!.Value:yyyy-MM-dd}",
                DocumentExpiryDerivedState.Renewed => "جُدّد",
                _ => "مغلق"
            };

        /// <summary>
        /// أولوية التنبيه الحي أو null إن لا تنبيه الآن: خارج
        /// مدة التنبيه، أو مؤجل ساري التأجيل، أو مجدَّد/مغلق،
        /// أو بلا تاريخ. المنتهي عاجل جدًا ويبقى حتى تجديد/
        /// إغلاق؛ وخلال أسبوع عاجل؛ وداخل المدة متوسط.
        /// </summary>
        public static NotificationPriority? AlertPriority(
            DocumentExpiry document, DateTime today)
        {
            var state = Derive(document, today);
            if (state is not (DocumentExpiryDerivedState.ExpiringSoon
                    or DocumentExpiryDerivedState.Expired))
                return null;
            int days = DaysRemaining(document.ExpiryDate, today)!.Value;
            if (days < 0 || days == 0)
                return NotificationPriority.Critical;
            return days <= UrgentDays
                ? NotificationPriority.High
                : NotificationPriority.Medium;
        }

        /// <summary>
        /// تحقق تأجيل مقترح قبل حفظه: سبب إلزامي، تاريخ
        /// مستقبلي، لا يتجاوز سقف المرة ولا سقف المجموع
        /// المتبقي. يعيد رسالة الرفض العربية أو null إن صالح،
        /// وعدد أيام التأجيل المحسوب من اليوم حتى التاريخ.
        /// </summary>
        public static string? ValidateSnooze(
            DocumentExpiry document, DateTime snoozedUntil,
            string? reason, DateTime today, out int snoozeDays)
        {
            snoozeDays = (snoozedUntil.Date - today.Date).Days;
            if (document.State != DocumentExpiryStates.Active)
                return "لا يُؤجَّل تنبيه مستند مجدَّد أو مغلق.";
            if (!document.ExpiryDate.HasValue)
                return "المستند بلا تاريخ انتهاء فلا تنبيه له يُؤجَّل؛ سجّل تاريخه أولًا.";
            if (string.IsNullOrWhiteSpace(reason))
                return "سبب التأجيل إلزامي — اكتب لماذا يُؤجَّل التنبيه.";
            if (snoozeDays <= 0)
                return "تاريخ التأجيل يجب أن يكون بعد اليوم.";
            if (snoozeDays > MaxSnoozeDaysPerTime)
                return $"سقف التأجيل الواحد {MaxSnoozeDaysPerTime} يومًا؛ اختر تاريخًا أقرب.";
            int remaining = MaxSnoozeTotalDays
                - Math.Max(0, document.SnoozedTotalDays);
            if (remaining <= 0)
                return $"استُنفد سقف مجموع التأجيل ({MaxSnoozeTotalDays} يومًا) لهذا المستند؛ جدّده أو أغلقه بسبب صريح.";
            if (snoozeDays > remaining)
                return $"المتبقي من سقف التأجيل {remaining} يومًا فقط؛ اختر تاريخًا داخل المتبقي.";
            return null;
        }
    }
}
