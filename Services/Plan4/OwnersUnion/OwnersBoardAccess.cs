using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهمة 60 (الموجة الثانية): قصر عضو مجلس
    /// الاتحاد على اتحاده المرتبط في الخدمة نفسها.
    /// الدور <see cref="UserRole.BoardMember"/> مرتبط
    /// باتحاد قائم واحد عبر User.OwnersAssociationId،
    /// واتحاد Plan4 المقابل مفتاحه "existing-{id}" كما
    /// تنشئه الشاشة. عضو مجلس بلا ربط، أو يطلب اتحادًا
    /// غير المرتبط، يُرفض برسالة عربية قبل أي قراءة —
    /// فشل مغلق لا عرض شامل. غير عضو المجلس لا يمسه
    /// هذا الحارس (صلاحياته القائمة تحكمه)، وغياب
    /// الجلسة مسار داخلي باصطلاح طبقة الخدمة القائم.
    /// الكتابة لعضو المجلس ممنوعة أصلًا في
    /// OwnersSectionAccess (قراءة فقط).
    /// </summary>
    public static class OwnersBoardAccess
    {
        public static bool IsBoardMember =>
            CurrentUser.LoggedInUser?.Role
                == UserRole.BoardMember;

        /// <summary>اتحاد عضو المجلس الحالي أو null لغيره/بلا ربط.</summary>
        public static int? LinkedExistingAssociationId =>
            IsBoardMember
                ? CurrentUser.LoggedInUser?.OwnersAssociationId
                : null;

        /// <summary>مفتاح اتحاد Plan4 المقابل لاتحاد قائم.</summary>
        public static string Plan4KeyForExisting(
            int existingAssociationId) =>
            "existing-" + existingAssociationId.ToString(
                CultureInfo.InvariantCulture);

        /// <summary>
        /// حارس نطاق على اتحاد قائم بعينه: عضو المجلس لا
        /// يمر إلا لاتحاده المرتبط.
        /// </summary>
        public static void RequireExistingAssociation(
            int existingAssociationId)
        {
            if (!IsBoardMember) return;
            int? linked = LinkedExistingAssociationId;
            if (linked is null or <= 0)
                throw new OwnersUnionFundException(
                    "حساب عضو المجلس غير مرتبط باتحاد ملاك " +
                    "بعد؛ اطلب من المسؤول ربطه باتحاده من " +
                    "إدارة المستخدمين قبل العرض.");
            if (linked.Value != existingAssociationId)
                throw new OwnersUnionFundException(
                    "عضو المجلس مقصور على اتحاده المرتبط " +
                    "وحده؛ هذا الاتحاد خارج نطاق حسابك.");
        }

        /// <summary>
        /// حارس نطاق على اتحاد Plan4: يُحلّ مفتاحه إلى
        /// الاتحاد القائم المرتبط ويُقارن. اتحاد Plan4
        /// بلا مفتاح existing-… خارج نطاق أي عضو مجلس.
        /// </summary>
        public static void RequirePlan4Association(
            DbContext context, long plan4AssociationId)
        {
            if (!IsBoardMember) return;
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            string? key = context.Set<Plan4OwnersAssociation>()
                .AsNoTracking()
                .Where(a => a.Id == plan4AssociationId)
                .Select(a => a.AssociationKey)
                .FirstOrDefault();
            const string prefix = "existing-";
            if (key == null
                || !key.StartsWith(prefix,
                    StringComparison.Ordinal)
                || !int.TryParse(key[prefix.Length..],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int existingId))
                throw new OwnersUnionFundException(
                    "هذا الاتحاد غير مربوط باتحاد قائم في " +
                    "نطاق عضو المجلس؛ العرض مقصور على " +
                    "اتحادك المرتبط وحده.");
            RequireExistingAssociation(existingId);
        }

        /// <summary>نطاق قراءة بوحدة Plan4: اتحادها يحسم.</summary>
        public static void RequirePlan4Unit(
            DbContext context, long unitId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersUnit>().AsNoTracking()
                .Where(u => u.Id == unitId)
                .Select(u => (long?)u.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>نطاق قراءة بحساب بنكي Plan4.</summary>
        public static void RequirePlan4BankAccount(
            DbContext context, long bankAccountId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersBankAccount>().AsNoTracking()
                .Where(a => a.Id == bankAccountId)
                .Select(a => (long?)a.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>نطاق قراءة بخطة رسوم Plan4.</summary>
        public static void RequirePlan4FeePlan(
            DbContext context, long feePlanId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersFeePlan>().AsNoTracking()
                .Where(f => f.Id == feePlanId)
                .Select(f => (long?)f.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        // مهمة 60 (إكمال): قراءة مفردة بمعرّف كيان غير
        // الاتحاد/الوحدة/البنك/خطة الرسوم تُحلّ إلى اتحادها
        // قبل العرض — اجتماع/قرار/مطالبة/إيصال/خطة صيانة/
        // أمر شغل من اتحاد آخر مرفوض لعضو المجلس ولو عرف
        // المعرّف، فلا ثغرة قراءة عبر المستودع مباشرة.

        /// <summary>نطاق قراءة باجتماع Plan4.</summary>
        public static void RequirePlan4Meeting(
            DbContext context, long meetingId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersMeeting>().AsNoTracking()
                .Where(m => m.Id == meetingId)
                .Select(m => (long?)m.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>نطاق قراءة بقرار: اتحاد اجتماعه يحسم.</summary>
        public static void RequirePlan4Resolution(
            DbContext context, long resolutionId)
        {
            if (!IsBoardMember) return;
            long? meetingId = context
                .Set<Plan4OwnersResolution>().AsNoTracking()
                .Where(r => r.Id == resolutionId)
                .Select(r => (long?)r.MeetingId)
                .FirstOrDefault();
            if (meetingId is null or <= 0)
                throw new OwnersUnionFundException(
                    "السجل المطلوب خارج نطاق عضو المجلس " +
                    "أو غير موجود في اتحاده المرتبط.");
            RequirePlan4Meeting(context, meetingId.Value);
        }

        /// <summary>نطاق قراءة بمطالبة Plan4.</summary>
        public static void RequirePlan4Claim(
            DbContext context, long claimRowId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersClaim>().AsNoTracking()
                .Where(c => c.Id == claimRowId)
                .Select(c => (long?)c.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>نطاق قراءة برقم إيصال Plan4.</summary>
        public static void RequirePlan4ReceiptNumber(
            DbContext context, string? number)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersReceipt>().AsNoTracking()
                .Where(r => r.Number == number)
                .Select(r => (long?)r.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>نطاق قراءة بخطة صيانة Plan4.</summary>
        public static void RequirePlan4MaintenancePlan(
            DbContext context, long planId)
        {
            if (!IsBoardMember) return;
            long? associationId = context
                .Set<Plan4OwnersMaintenancePlan>().AsNoTracking()
                .Where(x => x.Id == planId)
                .Select(x => (long?)x.AssociationId)
                .FirstOrDefault();
            RequireResolved(context, associationId);
        }

        /// <summary>
        /// نطاق مفتاح اتحاد Plan4 نصيًا (بحث بالمفتاح):
        /// عضو المجلس لا يبحث إلا بمفتاح اتحاده المرتبط.
        /// </summary>
        public static void RequirePlan4AssociationKey(
            string? associationKey)
        {
            if (!IsBoardMember) return;
            int? linked = LinkedExistingAssociationId;
            if (linked is null or <= 0
                || !string.Equals(associationKey,
                    Plan4KeyForExisting(linked.Value),
                    StringComparison.Ordinal))
                throw new OwnersUnionFundException(
                    "عضو المجلس مقصور على اتحاده المرتبط " +
                    "وحده؛ هذا الاتحاد خارج نطاق حسابك.");
        }

        private static void RequireResolved(
            DbContext context, long? associationId)
        {
            if (associationId is null or <= 0)
                throw new OwnersUnionFundException(
                    "السجل المطلوب خارج نطاق عضو المجلس " +
                    "أو غير موجود في اتحاده المرتبط.");
            RequirePlan4Association(
                context, associationId.Value);
        }

        /// <summary>
        /// تحقق ربط مستخدم قبل حفظه (إدارة المستخدمين):
        /// عضو المجلس يحتاج اتحادًا، وغيره لا يحمل ربطًا
        /// يلتبس نطاقه. يرجع رسالة عربية أو null للصالح.
        /// </summary>
        public static string? ValidateUserLink(
            UserRole role, int? ownersAssociationId)
        {
            if (role == UserRole.BoardMember)
                return ownersAssociationId is > 0
                    ? null
                    : "دور عضو مجلس الاتحاد يحتاج اختيار " +
                      "الاتحاد المرتبط به قبل الحفظ.";
            return ownersAssociationId is null
                ? null
                : "ربط اتحاد الملاك لعضو المجلس وحده؛ " +
                  "أزل الربط أو اجعل الدور عضو مجلس اتحاد.";
        }
    }
}
