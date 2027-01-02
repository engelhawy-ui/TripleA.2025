using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// أرقام عرض مرقمة داخل مشروع (بند 10 ثم بند 7 — تعميم
    /// بمراجعة سند القبلية لا نسخ): جهازان أنشآ الرقم نفسه معًا
    /// قبل المزامنة فلا قيد فريد يرفض الدمج ولا رقم يُعاد
    /// كتابته في التاريخ؛ الأول بترتيب ثابت (الإنشاء ثم المعرّف)
    /// يظهر بلا لاحقة والمكرر بلاحقة /2 /3 مع علم تكرار ظاهر.
    /// الهوية الحاكمة تبقى صف الكيان وأحداثه لا رقم العرض.
    /// </summary>
    public static class DisplayNumbers
    {
        public static Dictionary<int, (string Display, bool Duplicate)>
            For<T>(
                IReadOnlyList<T> items,
                Func<T, int> id,
                Func<T, int?> number,
                Func<T, DateTime> createdAt,
                string prefix)
        {
            var result = new Dictionary<int, (string, bool)>();
            foreach (var group in items
                         .Where(i => number(i).HasValue)
                         .GroupBy(i => number(i)!.Value))
            {
                var ordered = group
                    .OrderBy(createdAt).ThenBy(id).ToList();
                for (int i = 0; i < ordered.Count; i++)
                    result[id(ordered[i])] = (
                        i == 0
                            ? $"{prefix}-{group.Key:000}"
                            : $"{prefix}-{group.Key:000}/{i + 1}",
                        ordered.Count > 1);
            }
            return result;
        }
    }

    /// <summary>
    /// منع اعتماد الذات المشترك (بند 10 ثم بند 7 — مساعد واحد
    /// بمراجعة سند القبلية): من أنشأ/أصدر/طلب لا يعتمد بنفسه
    /// بالمفتاح لا بالاسم، والاستثناء الوحيد لمكتب الشخص
    /// الواحد بسبب إلزامي يُطبع «استثنائي» ويدخل التدقيق —
    /// لا تجاوز صامت أبدًا، ورفض الخدمة قبل أي حدث أو حالة.
    /// والاستثناء نفسه مرفوض متى وُجد معتمد آخر نشط في
    /// حسابات البرنامج (نمط SupplierQuoteService.HasOtherApprover
    /// في بند 13): العلم والسبب لا يتجاوزان وجود البديل.
    /// </summary>
    public static class SelfApprovalGuard
    {
        /// <summary>
        /// هل الفاعلان الشخص نفسه؟ غياب مفتاح أي طرف لا يثبت
        /// ذاتًا ولا ينفيها — الخدمة ترفض الاعتماد بلا جلسة أصلًا.
        /// </summary>
        public static bool IsSelfApproval(
            int? originatorUserKey, int? approverUserKey) =>
            originatorUserKey.HasValue
            && approverUserKey.HasValue
            && originatorUserKey.Value == approverUserKey.Value;

        /// <summary>
        /// هل يوجد معتمد آخر متاح غير هذا الفاعل؟ حساب نشط
        /// بدور مسؤول أو مدير — فحص نظامي من جدول المستخدمين،
        /// بنفس منطق SupplierQuoteService.HasOtherApprover.
        /// </summary>
        public static Task<bool> HasOtherApproverAsync(
            IQueryable<User> users, int? actorUserKey) =>
            users.AsNoTracking().AnyAsync(u =>
                u.IsActive
                && (u.Role == UserRole.Admin
                    || u.Role == UserRole.Manager)
                && (!actorUserKey.HasValue
                    || u.Id != actorUserKey.Value));

        /// <summary>
        /// يحسم الاعتماد بثلاث حالات صريحة لاعتماد الذات:
        /// (1) وُجد معتمد آخر نشط = رفض برسالة تذكره حتى مع
        /// علم الاستثناء والسبب؛ (2) لا معتمد آخر + علم
        /// استثناء + سبب مكتوب = استثناء موثق يعيد true؛
        /// (3) لا سبب (أو لا علم) = رفض. غير الذات يعيد false.
        /// </summary>
        public static bool Resolve(
            int? originatorUserKey, int? approverUserKey,
            bool exceptionalApproval, string? exceptionalReason,
            bool hasOtherApprover,
            string denialMessage,
            string otherApproverDenialMessage,
            Func<string, Exception> exceptionFactory)
        {
            if (!IsSelfApproval(originatorUserKey, approverUserKey))
                return false;
            if (hasOtherApprover)
                throw exceptionFactory(otherApproverDenialMessage);
            if (!exceptionalApproval
                || string.IsNullOrWhiteSpace(exceptionalReason))
                throw exceptionFactory(denialMessage);
            return true;
        }
    }
}
