using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>ملخص قائمة تسليم مشروع لحظة الحساب.</summary>
    public sealed record SnagSummary(
        int Total, int Open, int BlockersOpen, int Overdue,
        int AwaitingVerification, int ClosedApproved,
        int Deferred, int NotDefect, double ClosurePercent);

    /// <summary>
    /// منطق بند التسليم النقي (بند 10): انتقالات حالة مسموحة،
    /// اشتقاق الحالة الحاكمة من الأحداث لا من عمود، سياسة دليل
    /// الإغلاق بحسب الخطورة والنوع، ومنع اعتماد الذات بالمفتاح.
    /// بلا قاعدة ولا واجهة حتى يُختبر مباشرة.
    /// </summary>
    public static class SnagLogic
    {
        /// <summary>حرف أساسية مقترحة؛ الإضافة الحرة تُحفظ نصًا وتُقترح من سابق.</summary>
        public static readonly string[] BaseTrades =
        {
            "محارة ودهانات", "سيراميك ورخام", "سباكة", "كهرباء",
            "نجارة وأبواب", "ألوميتال وزجاج", "جبس وأسقف",
            "عزل", "تكييف وتهوية", "واجهات", "أعمال خارجية", "أخرى"
        };

        private static readonly Dictionary<string, HashSet<string>> Allowed =
            new()
            {
                [SnagStates.Open] = new()
                {
                    SnagStates.InRepair, SnagStates.AwaitingVerification,
                    SnagStates.Deferred, SnagStates.NotDefect
                },
                [SnagStates.Reopened] = new()
                {
                    SnagStates.InRepair, SnagStates.AwaitingVerification,
                    SnagStates.Deferred, SnagStates.NotDefect
                },
                [SnagStates.InRepair] = new()
                {
                    SnagStates.AwaitingVerification,
                    SnagStates.Deferred, SnagStates.NotDefect
                },
                [SnagStates.AwaitingVerification] = new()
                {
                    // اعتماد إغلاق، أو إعادة للمنفذ، أو تأجيل/ليس عيبًا بقرار معتمِد
                    SnagStates.ClosedApproved, SnagStates.InRepair,
                    SnagStates.Deferred, SnagStates.NotDefect
                },
                [SnagStates.Deferred] = new()
                {
                    SnagStates.Open, SnagStates.InRepair,
                    SnagStates.AwaitingVerification, SnagStates.NotDefect
                },
                [SnagStates.ClosedApproved] = new() { SnagStates.Reopened },
                [SnagStates.NotDefect] = new() { SnagStates.Reopened }
            };

        /// <summary>هل الانتقال من حالة لحالة مسموح أصلًا؟</summary>
        public static bool IsTransitionAllowed(string? from, string? to)
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
                return false;
            return Allowed.TryGetValue(from, out var targets)
                   && targets.Contains(to);
        }

        /// <summary>نوع الحدث المقابل لانتقال حالة.</summary>
        public static string EventTypeFor(string from, string to) => to switch
        {
            SnagStates.InRepair when from == SnagStates.AwaitingVerification
                => SiteNoteEventTypes.ClosureReturned,
            SnagStates.InRepair => SiteNoteEventTypes.RepairStarted,
            SnagStates.AwaitingVerification
                => SiteNoteEventTypes.VerificationRequested,
            SnagStates.ClosedApproved => SiteNoteEventTypes.ClosureApproved,
            SnagStates.Deferred => SiteNoteEventTypes.Deferred,
            SnagStates.NotDefect => SiteNoteEventTypes.NotDefect,
            SnagStates.Reopened => SiteNoteEventTypes.Reopened,
            _ => SiteNoteEventTypes.FieldsEdited
        };

        /// <summary>انتقالات تشترط سببًا صريحًا لا يمر بدونه.</summary>
        public static bool RequiresReason(string from, string to) =>
            to is SnagStates.Deferred or SnagStates.NotDefect
                or SnagStates.Reopened
            || (to == SnagStates.InRepair
                && from == SnagStates.AwaitingVerification);

        /// <summary>
        /// هل يلزم دليل مرفق لطلب التحقق/الإغلاق؟ مانع ورئيسي:
        /// صورة «بعد» إلزامية، والمستندي: مرفق مستند إلزامي مهما
        /// كانت خطورته، والبسيط غير المستندي يُغلق بتعليق موثق
        /// (إجابات سند المحسومة على سؤال 13.7-2).
        /// </summary>
        public static bool EvidenceRequired(string? kind, string? severity) =>
            kind == SnagKinds.Documentary
            || severity is SnagSeverities.Blocker or SnagSeverities.Major;

        /// <summary>دور المرفق المطلوب دليلًا لهذا البند.</summary>
        public static string RequiredEvidenceRole(string? kind) =>
            kind == SnagKinds.Documentary
                ? SnagAttachmentRoles.Document
                : SnagAttachmentRoles.After;

        /// <summary>
        /// منع اعتماد الذات بالمفتاح لا بالاسم: من سجّل طلب
        /// التحقق لا يعتمد إغلاقه. غياب مفتاح أي طرف لا يثبت
        /// ذاتًا ولا ينفيها — الخدمة ترفض الاعتماد بلا جلسة أصلًا،
        /// وطلب تحقق قديم بلا مفتاح يُعتمد من معتمِد معروف.
        /// </summary>
        public static bool IsSelfApproval(
            int? verificationRequestedByUserKey, int? approverUserKey) =>
            verificationRequestedByUserKey.HasValue
            && approverUserKey.HasValue
            && verificationRequestedByUserKey.Value == approverUserKey.Value;

        /// <summary>
        /// الحالة الحاكمة مشتقة من الأحداث مرتبة بوقتها ثم
        /// بمعرفها (حسم تعادل حتمي عند تساوي الطابع بين جهازين):
        /// آخر حدث غيّر حالة هو الحالة، وعدد إعادة الفتح عدّ
        /// أحداثها، وآخر طلب تحقق/اعتماد بفاعلهما. بلا أحداث
        /// (بند قبل هذه الميزة أو ذاكرة فقط) ترجع الذاكرة.
        /// تعارض إغلاق/إعادة فتح بين جهازين لا يُخفى: الأحداث
        /// كلها باقية باتحاد GUID، والأحدث زمنيًا يحكم العرض
        /// وتاريخ البند يظهر الطرفين لمن يراجع.
        /// </summary>
        public static DerivedSnagState Derive(
            IEnumerable<SiteNoteEvent> events, string? cachedState)
        {
            var ordered = events
                .OrderBy(e => e.OccurredAtUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            string? state = null;
            int reopenCount = 0;
            int? verificationBy = null;
            int? approvedBy = null;
            bool exceptional = false;
            DateTime? closedAt = null;
            foreach (var e in ordered)
            {
                if (!string.IsNullOrWhiteSpace(e.ToState))
                    state = e.ToState;
                switch (e.EventType)
                {
                    case SiteNoteEventTypes.Reopened:
                        reopenCount++;
                        closedAt = null;
                        exceptional = false;
                        break;
                    case SiteNoteEventTypes.VerificationRequested:
                        verificationBy = e.ActorUserKey;
                        break;
                    case SiteNoteEventTypes.ClosureApproved:
                        approvedBy = e.ActorUserKey;
                        exceptional = e.IsExceptionalApproval;
                        closedAt = e.OccurredAtUtc;
                        break;
                }
            }
            return new DerivedSnagState(
                state ?? cachedState ?? SnagStates.Open,
                reopenCount, verificationBy, approvedBy,
                exceptional, closedAt, ordered.Count);
        }

        /// <summary>مرآة Status العامة (ثلاث قيم فقط) من حالة التسليم.</summary>
        public static string GeneralStatusFor(string? snagState) =>
            snagState switch
            {
                SnagStates.ClosedApproved => "مغلقة",
                SnagStates.NotDefect => "مغلقة",
                SnagStates.InRepair => "قيد المعالجة",
                SnagStates.AwaitingVerification => "قيد المعالجة",
                _ => "مفتوحة"
            };

        /// <summary>هل البند متأخر؟ موعد يدوي فات وما زال مفتوحًا.</summary>
        public static bool IsOverdue(
            string? state, DateTime? dueDate, DateTime today) =>
            SnagStates.IsStillOpen(state)
            && dueDate.HasValue
            && dueDate.Value.Date < today.Date;

        /// <summary>ملخص قائمة من حالات مشتقة ومواعيد.</summary>
        public static SnagSummary Summarize(
            IReadOnlyList<(string State, string? Severity, DateTime? DueDate)> items,
            DateTime today)
        {
            int closed = items.Count(i => i.State == SnagStates.ClosedApproved);
            int notDefect = items.Count(i => i.State == SnagStates.NotDefect);
            int decidable = items.Count - notDefect;
            return new SnagSummary(
                Total: items.Count,
                Open: items.Count(i => SnagStates.IsStillOpen(i.State)),
                BlockersOpen: items.Count(i =>
                    i.Severity == SnagSeverities.Blocker
                    && SnagStates.IsStillOpen(i.State)),
                Overdue: items.Count(i => IsOverdue(i.State, i.DueDate, today)),
                AwaitingVerification: items.Count(i =>
                    i.State == SnagStates.AwaitingVerification),
                ClosedApproved: closed,
                Deferred: items.Count(i => i.State == SnagStates.Deferred),
                NotDefect: notDefect,
                ClosurePercent: decidable <= 0
                    ? 100d
                    : Math.Round(100d * closed / decidable, 1));
        }

        /// <summary>
        /// تحذير مانع مفتوح قبل تسليم/ختامي/إفراج (بند 8 لاحقًا
        /// يعيد استعماله): نص عربي أو null إن لا مانع مفتوح.
        /// التجاوز موثق بسبب عند المستدعي، لا منع صلب الآن.
        /// </summary>
        public static string? BlockerWarning(int blockersOpen) =>
            blockersOpen <= 0
                ? null
                : $"تنبيه: يوجد {blockersOpen} بند تسليم «مانع» ما زال مفتوحًا. " +
                  "الاستمرار رغم ذلك يحتاج سبب تجاوز موثقًا يظهر في التقرير والتدقيق.";
    }

    /// <summary>حالة بند مشتقة من أحداثه.</summary>
    public sealed record DerivedSnagState(
        string State, int ReopenCount,
        int? VerificationRequestedByUserKey,
        int? ClosureApprovedByUserKey,
        bool ClosureWasExceptional,
        DateTime? ClosedAtUtc, int EventCount);
}
