
namespace SimpleAccountingAppNew.Services.SiteOperations
{
    // ================= فحوصات الجودة والسلامة =================

    /// <summary>نوع فحص الموقع.</summary>
    public enum InspectionKind
    {
        Quality, // جودة تنفيذ/استلام بند
        Safety   // سلامة وصحة مهنية
    }

    /// <summary>نتيجة فحص.</summary>
    public enum InspectionResult
    {
        Pending,         // مجدول لم يُنفَّذ بعد
        Passed,          // ناجح
        PassedWithNotes, // ناجح بملاحظات
        Failed,          // راسب/مرفوض
        NotApplicable    // لا ينطبق، بسبب مكتوب
    }

    /// <summary>
    /// فحص موقع واحد: مفتش وموعد وموقع ونتيجة، وصور بمراجع ملفات فقط.
    /// </summary>
    public sealed record InspectionItem(
        string Id,
        InspectionKind Kind,
        string Title,
        string Location,
        string Inspector,
        DateOnly ScheduledOn,
        InspectionResult Result = InspectionResult.Pending,
        DateOnly? DoneOn = null,
        IReadOnlyList<string>? PhotoRefs = null,
        string? Notes = null);

    public sealed record InspectionSummary(
        int Total, int Pending, int Overdue, int Passed, int Failed,
        int FailedSafety, double PassRatePercent);

    /// <summary>
    /// منطق الفحوصات النقي: الرسوب يحتاج دليلًا (صورة مرجعية وملاحظة)،
    /// ولا نتيجة بتاريخ مستقبلي، وتأخير المجدول، ونسبة نجاح. بلا حفظ.
    /// </summary>
    public static class InspectionLogic
    {
        public static string KindAr(InspectionKind kind) =>
            kind == InspectionKind.Safety ? "سلامة" : "جودة";

        public static string ResultAr(InspectionResult result) => result switch
        {
            InspectionResult.Pending => "مجدول بانتظار التنفيذ",
            InspectionResult.Passed => "ناجح",
            InspectionResult.PassedWithNotes => "ناجح بملاحظات",
            InspectionResult.Failed => "راسب",
            InspectionResult.NotApplicable => "لا ينطبق",
            _ => result.ToString()
        };

        public static SiteDecision ValidateCreate(InspectionItem item)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(item.Id)) reasons.Add("معرّف الفحص مطلوب.");
            if (SiteText.IsBlank(item.Title)) reasons.Add("عنوان الفحص مطلوب.");
            if (SiteText.IsBlank(item.Location)) reasons.Add("موقع الفحص مطلوب.");
            if (SiteText.IsBlank(item.Inspector)) reasons.Add("المفتش المسؤول مطلوب.");
            reasons.AddRange(SitePhotoRefs.Validate(
                item.PhotoRefs, "صور الفحص", requireAtLeastOne: false));
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>
        /// تسجيل نتيجة لفحص مجدول: تاريخ تنفيذ غير مستقبلي، ورسوب
        /// موثّق بصورة وملاحظة، و«لا ينطبق» و«ناجح بملاحظات» بسبب مكتوب.
        /// </summary>
        public static SiteDecision CanRecordResult(
            InspectionItem item, InspectionResult result, DateOnly doneOn,
            DateOnly today, IReadOnlyList<string>? photoRefs, string? notes)
        {
            var reasons = new List<string>();
            if (item.Result != InspectionResult.Pending)
                reasons.Add($"سُجلت نتيجة هذا الفحص أصلًا: «{ResultAr(item.Result)}».");
            if (result == InspectionResult.Pending)
                reasons.Add("«مجدول» ليست نتيجة فحص.");
            if (doneOn > today)
                reasons.Add("تاريخ تنفيذ الفحص لا يكون في المستقبل.");
            if (result == InspectionResult.Failed)
            {
                if (SiteText.IsBlank(notes))
                    reasons.Add("رسوب الفحص يحتاج ملاحظة تشرح سبب الرفض.");
                reasons.AddRange(SitePhotoRefs.Validate(
                    photoRefs, "صور دليل الرسوب", requireAtLeastOne: true));
            }
            if (result is InspectionResult.PassedWithNotes or InspectionResult.NotApplicable
                && SiteText.IsBlank(notes))
                reasons.Add($"نتيجة «{ResultAr(result)}» تحتاج ملاحظة مكتوبة.");
            if (result != InspectionResult.Failed)
                reasons.AddRange(SitePhotoRefs.Validate(
                    photoRefs, "صور الفحص", requireAtLeastOne: false));
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>فحص سلامة راسب خطورة فورية، لا مجرد بند متابعة.</summary>
        public static bool IsCriticalSafetyFailure(InspectionItem item) =>
            item.Kind == InspectionKind.Safety && item.Result == InspectionResult.Failed;

        public static bool IsOverdue(InspectionItem item, DateOnly today) =>
            SiteDates.IsOverdue(item.ScheduledOn, today,
                item.Result == InspectionResult.Pending);

        public static InspectionSummary Summarize(
            IEnumerable<InspectionItem> items, DateOnly today)
        {
            var list = items.ToList();
            int passed = list.Count(i => i.Result is InspectionResult.Passed
                or InspectionResult.PassedWithNotes);
            int failed = list.Count(i => i.Result == InspectionResult.Failed);
            int decided = passed + failed;
            return new InspectionSummary(
                Total: list.Count,
                Pending: list.Count(i => i.Result == InspectionResult.Pending),
                Overdue: list.Count(i => IsOverdue(i, today)),
                Passed: passed,
                Failed: failed,
                FailedSafety: list.Count(IsCriticalSafetyFailure),
                PassRatePercent: decided == 0 ? 0 : Math.Round(100.0 * passed / decided, 1));
        }
    }

    // ================= قائمة الملاحظات Punch List =================

    /// <summary>خطورة ملاحظة تسليم.</summary>
    public enum PunchSeverity
    {
        Low,
        Medium,
        High,
        Critical // مانعة للتسليم
    }

    /// <summary>حالة ملاحظة قائمة تسليم.</summary>
    public enum PunchState
    {
        Open,
        InProgress,           // جارٍ الإصلاح
        ReadyForVerification, // أُصلحت بانتظار التحقق
        Closed,               // مغلقة بعد تحقق
        Deferred,             // مؤجلة باتفاق
        NotDefect             // ليست عيبًا
    }

    /// <summary>
    /// ملاحظة تسليم بصور قبل/بعد بمراجع ملفات فقط، ومسؤول إصلاح
    /// وموعد، ومتحقق مختلف عن المسؤول عند الإغلاق.
    /// </summary>
    public sealed record PunchListItem(
        string Id,
        string Title,
        string Location,
        string Trade,
        string Responsible,
        DateOnly RaisedOn,
        DateOnly DueOn,
        PunchSeverity Severity,
        PunchState State,
        IReadOnlyList<string> BeforePhotoRefs,
        IReadOnlyList<string>? AfterPhotoRefs = null,
        string? RaisedBy = null,
        string? VerifiedBy = null);

    public sealed record PunchSummary(
        int Total, int Open, int Overdue, int CriticalOpen,
        int ReadyForVerification, int Closed, double ClosurePercent,
        bool CanHandOver);

    /// <summary>
    /// منطق Punch list النقي: صورة قبل عند الرصد، صورة بعد قبل
    /// التحقق، إغلاق بمتحقق غير المسؤول، ومانع تسليم واضح. بلا حفظ.
    /// </summary>
    public static class PunchListLogic
    {
        public static string SeverityAr(PunchSeverity severity) => severity switch
        {
            PunchSeverity.Low => "منخفضة",
            PunchSeverity.Medium => "متوسطة",
            PunchSeverity.High => "عالية",
            PunchSeverity.Critical => "حرجة مانعة للتسليم",
            _ => severity.ToString()
        };

        public static string StateAr(PunchState state) => state switch
        {
            PunchState.Open => "مفتوحة",
            PunchState.InProgress => "جارٍ الإصلاح",
            PunchState.ReadyForVerification => "بانتظار التحقق",
            PunchState.Closed => "مغلقة",
            PunchState.Deferred => "مؤجلة باتفاق",
            PunchState.NotDefect => "ليست عيبًا",
            _ => state.ToString()
        };

        /// <summary>غير منتهية: كل ما عدا المغلقة و«ليست عيبًا»؛ المؤجلة تظل التزامًا قائمًا.</summary>
        public static bool IsUnresolved(PunchState state) =>
            state is not (PunchState.Closed or PunchState.NotDefect);

        public static SiteDecision ValidateCreate(PunchListItem item)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(item.Id)) reasons.Add("معرّف الملاحظة مطلوب.");
            if (SiteText.IsBlank(item.Title)) reasons.Add("عنوان الملاحظة مطلوب.");
            if (SiteText.IsBlank(item.Location)) reasons.Add("موقع الملاحظة مطلوب.");
            if (SiteText.IsBlank(item.Trade)) reasons.Add("بند/حرفة الملاحظة مطلوب.");
            if (SiteText.IsBlank(item.Responsible)) reasons.Add("المسؤول عن الإصلاح مطلوب.");
            if (item.DueOn < item.RaisedOn) reasons.Add("موعد الإصلاح لا يسبق تاريخ رصد الملاحظة.");
            reasons.AddRange(SitePhotoRefs.Validate(
                item.BeforePhotoRefs, "صور قبل الإصلاح", requireAtLeastOne: true));
            reasons.AddRange(SitePhotoRefs.Validate(
                item.AfterPhotoRefs, "صور بعد الإصلاح", requireAtLeastOne: false));
            return SiteDecision.FromReasons(reasons);
        }

        public static bool IsTransitionAllowed(PunchState from, PunchState to) => (from, to) switch
        {
            (PunchState.Open, PunchState.InProgress) => true,
            (PunchState.Open, PunchState.Deferred) => true,
            (PunchState.Open, PunchState.NotDefect) => true,
            (PunchState.InProgress, PunchState.ReadyForVerification) => true,
            (PunchState.InProgress, PunchState.Deferred) => true,
            (PunchState.ReadyForVerification, PunchState.Closed) => true,
            (PunchState.ReadyForVerification, PunchState.InProgress) => true, // إعادة إصلاح
            (PunchState.Deferred, PunchState.Open) => true,
            (PunchState.Closed, PunchState.Open) => true,                     // إعادة فتح
            (PunchState.NotDefect, PunchState.Open) => true,
            _ => false
        };

        /// <summary>جاهزية التحقق: إصلاح جارٍ اكتمل وصور بعد موثقة بمراجع.</summary>
        public static SiteDecision CanMarkReadyForVerification(
            PunchListItem item, IReadOnlyList<string>? afterPhotoRefs)
        {
            var reasons = new List<string>();
            if (item.State != PunchState.InProgress)
                reasons.Add($"لا تُعرض للتحقق ملاحظة حالتها «{StateAr(item.State)}».");
            reasons.AddRange(SitePhotoRefs.Validate(
                afterPhotoRefs, "صور بعد الإصلاح", requireAtLeastOne: true));
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>الإغلاق بعد التحقق فقط، وبمتحقق غير مسؤول الإصلاح، وبصور بعد موجودة.</summary>
        public static SiteDecision CanClose(PunchListItem item, string? verifiedBy)
        {
            var reasons = new List<string>();
            if (item.State != PunchState.ReadyForVerification)
                reasons.Add($"لا تُغلق ملاحظة حالتها «{StateAr(item.State)}»؛ الإغلاق بعد عرضها للتحقق.");
            if (SiteText.IsBlank(verifiedBy)) reasons.Add("المتحقق من الإصلاح مطلوب.");
            else if (SiteText.SamePerson(verifiedBy, item.Responsible))
                reasons.Add("لا يتحقق مسؤول الإصلاح من عمله بنفسه.");
            reasons.AddRange(SitePhotoRefs.Validate(
                item.AfterPhotoRefs, "صور بعد الإصلاح", requireAtLeastOne: true));
            return SiteDecision.FromReasons(reasons);
        }

        public static bool IsOverdue(PunchListItem item, DateOnly today) =>
            SiteDates.IsOverdue(item.DueOn, today,
                item.State is PunchState.Open or PunchState.InProgress
                    or PunchState.ReadyForVerification);

        public static int DaysOverdue(PunchListItem item, DateOnly today) =>
            SiteDates.DaysOverdue(item.DueOn, today,
                item.State is PunchState.Open or PunchState.InProgress
                    or PunchState.ReadyForVerification);

        /// <summary>
        /// مانع تسليم: ملاحظة حرجة غير منتهية (حتى المؤجلة)، أو عالية
        /// متأخرة عن موعدها. المؤجلة غير الحرجة باتفاق لا تمنع وحدها.
        /// </summary>
        public static bool BlocksHandover(PunchListItem item, DateOnly today) =>
            (item.Severity == PunchSeverity.Critical && IsUnresolved(item.State))
            || (item.Severity == PunchSeverity.High && IsOverdue(item, today));

        public static PunchSummary Summarize(
            IEnumerable<PunchListItem> items, DateOnly today)
        {
            var list = items.ToList();
            int closed = list.Count(i => i.State == PunchState.Closed);
            int notDefect = list.Count(i => i.State == PunchState.NotDefect);
            int denominator = list.Count - notDefect;
            return new PunchSummary(
                Total: list.Count,
                Open: list.Count(i => IsUnresolved(i.State)),
                Overdue: list.Count(i => IsOverdue(i, today)),
                CriticalOpen: list.Count(i => i.Severity == PunchSeverity.Critical
                                               && IsUnresolved(i.State)),
                ReadyForVerification: list.Count(
                    i => i.State == PunchState.ReadyForVerification),
                Closed: closed,
                ClosurePercent: denominator <= 0
                    ? 100
                    : Math.Round(100.0 * closed / denominator, 1),
                CanHandOver: !list.Any(i => BlocksHandover(i, today)));
        }
    }
}
