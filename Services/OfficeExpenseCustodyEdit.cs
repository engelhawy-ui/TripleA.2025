using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نتيجة حسم صاحب عهدة مصروف مكتب عند الحفظ: حساب الخزينة الذي
    /// ستُكتب به المرآة، ورقم الموظف المرتبط بها، وهل بقي صاحب العهدة
    /// الأصلي كما هو دون اختيار صريح بتبديله.
    /// </summary>
    internal sealed record OfficeExpenseCustodyResolution(
        string FromAccount, int? EmployeeId, bool PreservedExistingOwner);

    /// <summary>
    /// قواعد صاحب عهدة مصروف المكتب عند التعديل — منطق نقي بلا واجهة
    /// ولا قاعدة بيانات، حتى يُختبر مباشرة.
    ///
    /// مصدر الحقيقة لصاحب العهدة هو حركة الخزينة المرآة للمصروف:
    /// FromAccount = «عهدة {اسم صاحب العهدة}» وEmployeeId رقمه.
    /// اسم المستلم (Receiver) ليس صاحب العهدة: قد يدفع صاحب العهدة
    /// لمورد أو لموظف آخر، فلا يُستنتج منه صاحب العهدة أبدًا.
    ///
    /// القاعدة: تعديل المبلغ/البيان/أي حقل آخر لا يبدّل صاحب العهدة؛
    /// لا يتبدّل إلا باختيار صريح لموظف مختلف في قائمة «صاحب العهدة».
    /// </summary>
    internal static class OfficeExpenseCustodyEdit
    {
        public const string CustodyPaymentMethod = "من العهدة";
        private const string CustodyAccountPrefix = "عهدة ";

        /// <summary>اسم صاحب العهدة من حساب المرآة «عهدة {الاسم}»؛ غيره = لا عهدة.</summary>
        public static string? OwnerNameFromAccount(string? fromAccount)
        {
            var account = fromAccount?.Trim();
            if (account == null || !account.StartsWith(CustodyAccountPrefix, StringComparison.Ordinal))
                return null;
            var owner = account[CustodyAccountPrefix.Length..].Trim();
            return owner.Length > 0 ? owner : null;
        }

        /// <summary>
        /// الموظف الذي تُهيَّأ به قائمة صاحب العهدة عند فتح التعديل:
        /// صاحب العهدة الحالي من المرآة (برقمه أولًا، ثم باسمه إن لم
        /// تحمل المرآة رقمًا) — لا المستلم. إن حملت المرآة رقم موظف
        /// غير موجود بين المرشحين فلا سقوط لمطابقة الاسم، حتى لا
        /// يُنسب المصروف لشخص آخر يحمل الاسم نفسه؛ تبقى القائمة فارغة
        /// والحفظ يحفظ المرآة الأصلية كما هي (انظر ResolveForSave).
        /// </summary>
        public static int? ResolveInitialEmployeeId(
            IEnumerable<(int Id, string Name)> candidates,
            string? mirrorFromAccount,
            int? mirrorEmployeeId)
        {
            var list = candidates.ToList();
            if (mirrorEmployeeId.HasValue)
                return list.Any(c => c.Id == mirrorEmployeeId.Value)
                    ? mirrorEmployeeId.Value
                    : null;

            var ownerName = OwnerNameFromAccount(mirrorFromAccount);
            if (ownerName == null)
                return null;
            foreach (var candidate in list)
            {
                if (string.Equals(candidate.Name?.Trim(), ownerName, StringComparison.Ordinal))
                    return candidate.Id;
            }
            return null;
        }

        /// <summary>
        /// حسم صاحب العهدة عند حفظ مصروف مدفوع «من العهدة».
        /// <paramref name="selectedEmployeeId"/>/<paramref name="selectedEmployeeName"/>
        /// اختيار المستخدم الحالي في قائمة صاحب العهدة (قد يكون فارغًا
        /// إن كان صاحب العهدة الأصلي خارج القائمة: مستقيلًا مثلًا أو
        /// مرآة قديمة بلا موظف معروف)، و<paramref name="existingMirrorFromAccount"/>/
        /// <paramref name="existingMirrorEmployeeId"/> مرآة المصروف قبل
        /// التعديل (null عند الإضافة أو إن لم توجد مرآة).
        ///
        /// - لا اختيار + مرآة عهدة قائمة: تبقى المرآة بحسابها ورقمها
        ///   حرفيًا — تعديل مبلغ/بيان لا يعيد تعيين صاحب العهدة، ولا
        ///   يُجبر المستخدم على اختيار بديل لمجرد الحفظ.
        /// - اختيار هو صاحب العهدة نفسه (بالرقم، أو بالاسم لمرآة قديمة
        ///   بلا رقم): يبقى حساب المرآة ورقمها حرفيًا، فلا ينقسم رصيد
        ///   العهدة على حسابين إن تغيّر اسم الموظف بعد التسجيل.
        /// - اختيار موظف مختلف: هذا هو التبديل الصريح الوحيد، فيُكتب
        ///   حساب «عهدة {الاسم الجديد}» ورقمه.
        /// - لا اختيار ولا مرآة عهدة: null — على الواجهة طلب اختيار
        ///   صريح، ولا يُخترع صاحب عهدة من المستلم.
        /// </summary>
        public static OfficeExpenseCustodyResolution? ResolveForSave(
            int? selectedEmployeeId,
            string? selectedEmployeeName,
            string? existingMirrorFromAccount,
            int? existingMirrorEmployeeId)
        {
            string? existingOwnerName = OwnerNameFromAccount(existingMirrorFromAccount);
            string? selectedName = selectedEmployeeName?.Trim();

            if (selectedEmployeeId == null && string.IsNullOrEmpty(selectedName))
            {
                return existingOwnerName != null
                    ? new OfficeExpenseCustodyResolution(
                        existingMirrorFromAccount!.Trim(), existingMirrorEmployeeId, true)
                    : null;
            }

            if (string.IsNullOrEmpty(selectedName))
                return null;

            bool sameOwner = existingOwnerName != null &&
                (existingMirrorEmployeeId.HasValue
                    ? selectedEmployeeId == existingMirrorEmployeeId.Value
                    : string.Equals(selectedName, existingOwnerName, StringComparison.Ordinal));
            if (sameOwner)
            {
                return new OfficeExpenseCustodyResolution(
                    existingMirrorFromAccount!.Trim(), existingMirrorEmployeeId, true);
            }

            return new OfficeExpenseCustodyResolution(
                CustodyAccountPrefix + selectedName, selectedEmployeeId, false);
        }
    }
}
