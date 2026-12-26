// ClientTransactionEditLogic.cs
// قرار مرآة الخزينة عند تعديل نوع معاملة عميل في AccountsContent.
//
// كان التعديل يحوّل أي نوع غير Income إلى مصروف خزينة، فينعكس
// اتجاه الأنواع الواردة (إيداع/دفع عميل) وتُنشأ مرآة نقدية
// لتكلفة مشتريات لا حركة خزينة لها أصلًا. هنا جدول اتجاه صريح
// لكل نوع بتعريفات FinancialSummaryService: الوارد (دخل التقارير
// الموحّد) مرآته Income من العميل إلى حساب الخزينة، والصادر
// (مصروفات الكشف المخصص الشامل) مرآته Expense من حساب الخزينة
// إلى العميل — نوع المرآة وارد/مصروف فقط حتى تبقى مرآة العميل
// مميزة عن مرايا المورد (PaySupplier) والمكتب (OfficeExpense)
// التي تشاركها RelatedAccountId.
//
// ممنوعات (برسائل عربية، بلا أي حفظ):
//  - معاملة مرتبطة بفاتورة مشتريات: تُعدَّل من الفاتورة نفسها.
//  - التحويل إلى تكلفة مشتريات من نوع آخر: لا فاتورة تُربط من
//    نافذة التعديل، والتحويل يمحو حركة خزينة حقيقية صامتًا؛
//    تكلفة المشتريات اليدوية تُسجَّل من مسار الإضافة.
//  - التحويل من تكلفة مشتريات إلى نوع نقدي بلا طريقة دفع حقيقية
//    (فارغة أو «فاتورة مشتريات»): مرآة لحساب وهمي ممنوعة؛
//    احذفها وأعد إدخالها بطريقة الدفع الصحيحة.
//  - التحويل إلى تحويل/تحويل خزينة أو مرآة أتعاب إشراف: لا
//    اتجاه نقدي لمعاملة عميل بهما، والأتعاب تُدار من فاتورتها.
// تكلفة مشتريات قائمة بلا تغيير نوعها: بلا مرآة، وأي مرآة وارد/
// مصروف شاذة مرتبطة بها تُحذف. تحويل قائم بلا تغيير نوعه:
// المرآة القائمة تبقى باتجاهها (لا يُخترع اتجاه) وتُحدَّث
// قيمتها/تاريخها فقط عند المستدعي.
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>ما يفعله تعديل معاملة العميل بمرآة الخزينة.</summary>
    public enum ClientMirrorAction
    {
        /// <summary>مرآة وارد: من العميل إلى حساب الخزينة.</summary>
        UpsertInbound,

        /// <summary>مرآة مصروف: من حساب الخزينة إلى العميل.</summary>
        UpsertOutbound,

        /// <summary>لا مرآة لهذا النوع: احذف أي مرآة وارد/مصروف قائمة.</summary>
        RemoveMirror,

        /// <summary>أبقِ المرآة القائمة باتجاهها ونوعها (حدّث مبلغها/تاريخها فقط).</summary>
        KeepMirrorAsIs,

        /// <summary>التحويل ممنوع: اعرض الرسالة ولا تحفظ شيئًا.</summary>
        Forbidden
    }

    /// <summary>قرار التعديل: الإجراء، ونوع المرآة، ورسالة المنع إن وجدت.</summary>
    public sealed record ClientTransactionEditDecision(
        ClientMirrorAction Action,
        TransactionType? MirrorType,
        string? ErrorMessage)
    {
        public bool IsForbidden => Action == ClientMirrorAction.Forbidden;
    }

    public static class ClientTransactionEditLogic
    {
        /// <summary>طريقة دفع تكلفة المشتريات اليدوية — ليست حساب خزينة.</summary>
        public const string PurchaseInvoicePaymentCode = "فاتورة مشتريات";

        /// <summary>هل طريقة الدفع حساب خزينة حقيقي يصح أن تُنشأ له مرآة؟</summary>
        public static bool HasRealPaymentCode(string? paymentCode) =>
            !string.IsNullOrWhiteSpace(paymentCode)
            && paymentCode.Trim() != PurchaseInvoicePaymentCode;

        /// <summary>
        /// اتجاه النوع نقديًا على معاملة عميل: وارد لأنواع الدخل
        /// الموحّدة، وصادر لأنواع مصروفات الكشف الشامل عدا تكلفة
        /// المشتريات (لا حركة خزينة لها)، وnull لما لا اتجاه له
        /// (تحويل/مرآة أتعاب/تكلفة مشتريات/نوع غير معروف).
        /// </summary>
        public static ClientMirrorAction? DirectionOf(TransactionType type)
        {
            if (FinancialSummaryService.IsIncomeType(type))
                return ClientMirrorAction.UpsertInbound;
            if (type != TransactionType.CostOfPurchase
                && FinancialSummaryService.IsExpenseType(
                    type, FinancialBasis.CustomStatement))
                return ClientMirrorAction.UpsertOutbound;
            return null;
        }

        public static ClientTransactionEditDecision Decide(
            TransactionType oldType, TransactionType newType,
            int? purchaseInvoiceId, string? paymentCode)
        {
            if (purchaseInvoiceId.HasValue)
                return Forbidden(
                    "هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن تعديلها من هنا حتى لا تنفصل الفاتورة عن حساب العميل أو تُنشأ مرآة خزينة وهمية. عدّل الفاتورة نفسها من صفحة المشتريات.");

            if (oldType == TransactionType.SupervisionFeeAccrual
                || newType == TransactionType.SupervisionFeeAccrual)
                return Forbidden(
                    "هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُعدَّل أو يُحوَّل إليها يدويًا من حسابات العملاء حتى لا تنفصل عن الفاتورة. عدّل الفاتورة نفسها من صفحة المشتريات.");

            if (newType == TransactionType.CostOfPurchase)
            {
                if (oldType != TransactionType.CostOfPurchase)
                    return Forbidden(
                        "لا يمكن تحويل معاملة قائمة إلى «تكلفة مشتريات» من نافذة التعديل: لا فاتورة تُربط هنا، والتحويل يمحو حركة الخزينة المسجلة. إن كانت تكلفة مشتريات فعلًا فاحذف هذه المعاملة وسجّلها من إضافة «تكلفة مشتريات»، وإن كانت مرتبطة بفاتورة فعدّل الفاتورة نفسها من صفحة المشتريات.");
                // تكلفة قائمة غير مرتبطة بفاتورة: لا مرآة خزينة لها.
                return new ClientTransactionEditDecision(
                    ClientMirrorAction.RemoveMirror, null, null);
            }

            if (FinancialSummaryService.IsTransferType(newType))
            {
                if (oldType == newType)
                    return new ClientTransactionEditDecision(
                        ClientMirrorAction.KeepMirrorAsIs, null, null);
                return Forbidden(
                    "لا يمكن تحويل معاملة عميل إلى «تحويل» أو «تحويل خزينة» من نافذة التعديل: التحويل حركة بين حسابات الخزينة لا معاملة عميل، ومرآته هنا تعكس اتجاه الخزينة. سجّل التحويل من صفحة الخزينة.");
            }

            var direction = DirectionOf(newType);
            if (direction == null)
                return Forbidden(
                    "نوع المعاملة المختار غير معروف ولا يمكن حفظه حتى لا تنعكس مرآة الخزينة. اختر واردًا أو مصروفًا أو تكلفة مشتريات.");

            if (oldType == TransactionType.CostOfPurchase
                && !HasRealPaymentCode(paymentCode))
                return Forbidden(
                    "لا يمكن تحويل «تكلفة مشتريات» إلى وارد أو مصروف من نافذة التعديل لأنها بلا طريقة دفع حقيقية، وإنشاء مرآة خزينة لحساب «فاتورة مشتريات» ممنوع. احذفها وأعد إدخالها بالنوع وطريقة الدفع الصحيحين حتى تُسجَّل حركة الخزينة على حسابها الحقيقي.");

            return new ClientTransactionEditDecision(
                direction.Value,
                direction.Value == ClientMirrorAction.UpsertInbound
                    ? TransactionType.Income
                    : TransactionType.Expense,
                null);
        }

        private static ClientTransactionEditDecision Forbidden(string message) =>
            new(ClientMirrorAction.Forbidden, null, message);
    }
}
