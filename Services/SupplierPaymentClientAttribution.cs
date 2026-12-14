using System;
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
