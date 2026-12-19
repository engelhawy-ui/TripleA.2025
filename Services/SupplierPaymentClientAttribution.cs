using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// إسناد دفعة المورد إلى عميل واحد فقط عند تصفية كشف المورد بعميل.
    ///
    /// القاعدة: عميل الفاتورة المرتبطة هو المرجع (هو نفسه عميل حركة
    /// تكلفة المشتريات في حساب العميل وعميل مدين الفاتورة في كشف
    /// المورد)، وCustomerId في الدفعة نسخة منه تفرضها واجهة الدفعات
    /// عند اختيار الفاتورة. فإن اختلفا (بيانات قديمة، أو تعديل عميل
    /// الفاتورة بعد تسجيل الدفعة) تُحسب الدفعة على عميل الفاتورة وحده
    /// — لا على العميلين معًا كما كان يفعل شرط OR السابق — ويُسمّى
    /// الاختلاف صراحة في المخرج. وإن لم يكن للفاتورة عميل، أو لم ترتبط
    /// الدفعة بفاتورة أصلًا، فالمرجع هو CustomerId المسجل بالدفعة.
    /// </summary>
    public static class SupplierPaymentClientAttribution
    {
        /// <summary>العميل الوحيد الذي تُحسب عليه الدفعة، أو null إن لم يُسند لعميل.</summary>
        public static int? EffectiveClientId(SupplierPayment payment)
            => payment.PurchaseInvoice?.ClientId ?? payment.CustomerId;

        /// <summary>
        /// صيغة الاستعلام نفسها لقاعدة البيانات: COALESCE لعميل الفاتورة
        /// ثم عميل الدفعة، فلا تظهر الدفعة إلا في كشف عميل واحد.
        /// </summary>
        public static Expression<Func<SupplierPayment, bool>> ForClient(int clientId)
            => sp => (sp.PurchaseInvoice!.ClientId ?? sp.CustomerId) == clientId;

        /// <summary>
        /// صيغة الاستعلام لعميل الدفعة الفعّال نفسه (COALESCE لعميل
        /// الفاتورة ثم عميل الدفعة)، لجلب معرّفات عملاء دفعات مورد
        /// دون تحميل الدفعات كاملة.
        /// </summary>
        public static Expression<Func<SupplierPayment, int?>> EffectiveClientIdSelector
            => sp => sp.PurchaseInvoice!.ClientId ?? sp.CustomerId;

        /// <summary>
        /// عملاء قائمة فلتر كشف حساب مورد: المتميزون من عملاء فواتير
        /// المورد وعملاء دفعاته الفعّالين بقاعدة الإسناد نفسها — فيدخل
        /// عميل دفعة مقدمة بلا فاتورة، وعميل فاتورة مرتبطة بدفعة مسجلة
        /// على عميل آخر، ولا يدخل العميل المسجل المختلف ولا عميل لا
        /// علاقة له بالمورد. بلا تقييد بفترة تاريخ: القائمة تعرّف
        /// الفلتر، والفترة تُطبَّق على حركات الكشف لا على خياراته.
        /// </summary>
        public static IReadOnlyList<int> DistinctStatementClientIds(
            IEnumerable<int?> invoiceClientIds,
            IEnumerable<int?> paymentEffectiveClientIds)
            => invoiceClientIds
                .Concat(paymentEffectiveClientIds)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

        /// <summary>
        /// العميل الذي يبقى مختارًا في فلتر الكشف بعد إعادة بناء
        /// القائمة (تبديل مورد مثلًا): المختار السابق إن ظل ضمن
        /// عملاء المورد الجديد، وإلا 0 وهو «كل العملاء».
        /// </summary>
        public static int PreservedClientFilterId(
            int? previousClientId, IReadOnlyCollection<int> availableClientIds)
            => previousClientId is int previous
               && previous != 0
               && availableClientIds.Contains(previous)
                ? previous
                : 0;

        /// <summary>اختلاف صريح: للفاتورة عميل وللدفعة عميل آخر مختلف.</summary>
        public static bool HasClientMismatch(SupplierPayment payment)
            => payment.PurchaseInvoice?.ClientId is int invoiceClientId
               && payment.CustomerId is int paymentClientId
               && invoiceClientId != paymentClientId;

        /// <summary>
        /// اسم العميل المحسوبة عليه الدفعة مع تسمية أي اختلاف صراحة،
        /// حتى لا يقرأ الكشف اسمًا ويُحسب المبلغ على عميل آخر بصمت.
        /// </summary>
        public static string ClientDisplayName(SupplierPayment payment)
        {
            string? invoiceClientName = payment.PurchaseInvoice?.Client?.OwnerName;
            string? paymentClientName = payment.Client?.OwnerName;

            if (HasClientMismatch(payment))
            {
                return $"{invoiceClientName ?? "غير محدد"} " +
                       $"(تنبيه: الدفعة مسجلة على عميل «{paymentClientName ?? "غير محدد"}» " +
                       "وعميل الفاتورة مختلف — حُسبت على عميل الفاتورة فقط)";
            }

            if (payment.PurchaseInvoice != null
                && payment.PurchaseInvoice.ClientId == null
                && payment.CustomerId != null)
            {
                return $"{paymentClientName ?? "غير محدد"} " +
                       "(عميل الفاتورة غير محدد — حُسبت على عميل الدفعة المسجل)";
            }

            return invoiceClientName ?? paymentClientName ?? "غير محدد";
        }
    }
}
