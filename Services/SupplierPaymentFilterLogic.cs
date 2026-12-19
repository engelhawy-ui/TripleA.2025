using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// فلاتر صفحة مدفوعات الموردين (من تاريخ/إلى تاريخ/أقل مبلغ)
    /// كما تُطبَّق على جدول المدفوعات نفسه: التاريخ على تاريخ
    /// الدفع (اليوم كاملًا شاملًا الطرفين، كما في نطاق
    /// الطباعة/التصدير القائم) والمبلغ الأدنى على مبلغ الدفعة.
    /// نفس قيم الفلاتر تُصفّي في الصفحة قائمة الفواتير المستحقة
    /// أيضًا لكن على تاريخ الفاتورة وإجماليها (استعلامها القائم
    /// كما هو بلا تغيير)، فلا يختلف معنى «نفس الشروط» بين
    /// الجدولين إلا بحقل التاريخ/المبلغ الخاص بكلٍّ منهما.
    /// منطق نقي بلا واجهة ولا قاعدة بيانات حتى يُختبر مباشرة،
    /// وتشترك فيه إعادة بناء الجدول المعروض واختيار نطاق
    /// الطباعة/التصدير فلا يتباعد تعريف الفلتر بينهما.
    /// </summary>
    public sealed record SupplierPaymentFilter(
        DateTime? FromDate,
        DateTime? ToDate,
        decimal? MinAmount)
    {
        /// <summary>لا فلتر مفعَّل: الجدول يعرض كل المدفوعات.</summary>
        public bool HasAny => FromDate.HasValue || ToDate.HasValue || MinAmount.HasValue;

        /// <summary>هل تطابق الدفعة كل الشروط المفعَّلة؟</summary>
        public bool Matches(SupplierPayment payment)
        {
            ArgumentNullException.ThrowIfNull(payment);
            return (!FromDate.HasValue
                    || payment.PaymentDate.Date >= FromDate.Value.Date)
                && (!ToDate.HasValue
                    || payment.PaymentDate.Date <= ToDate.Value.Date)
                && (!MinAmount.HasValue
                    || payment.Amount >= MinAmount.Value);
        }

        /// <summary>
        /// المدفوعات المطابقة بترتيب ورودها نفسه (الفرز إن لزم
        /// على المستدعي: الجدول يبقي ترتيب التحميل، ونطاق
        /// الطباعة/التصدير يفرز بالأحدث كما كان).
        /// </summary>
        public List<SupplierPayment> Apply(IEnumerable<SupplierPayment> payments)
        {
            ArgumentNullException.ThrowIfNull(payments);
            return payments.Where(Matches).ToList();
        }
    }
}
