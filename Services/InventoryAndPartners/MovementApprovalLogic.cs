using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>حالة اعتماد حركة مالية/مخزنية.</summary>
    public enum ApprovalState
    {
        Draft = 0,    // مسودة قابلة للتعديل
        Pending = 1,  // بانتظار الاعتماد — مقفلة للتعديل
        Approved = 2, // معتمدة — لا تعديل، تصحيحها بحركة عكسية
        Rejected = 3, // مرفوضة بسبب — تعود للتعديل وإعادة الإرسال
        Reversed = 4  // عُكست بحركة مقابلة معتمدة
    }

    /// <summary>
    /// طلب اعتماد حركة كما يحتاجه المنطق النقي: من أنشأ، المبلغ،
    /// الحالة. الهويات نصوص (اسم مستخدم/معرّف) لا كيانات قاعدة.
    /// </summary>
    public sealed record ApprovalRequest(
        string CreatorId,
        decimal Amount,
        ApprovalState State);

    /// <summary>
    /// منطق اعتماد الحركات النقي (موجة 3) — صانع/مراجع:
    /// من أنشأ الحركة لا يعتمدها بنفسه أبدًا ولو كان مسؤولًا،
    /// الاعتماد للمسؤول والمدير، وما تجاوز حدًّا مضبوطًا يحتاج
    /// المسؤول وحده. المعتمدة لا تُعدَّل ولا تُحذف: تُعكس بحركة
    /// مقابلة بسبب. الرفض والعكس بسبب إلزامي. لا حالة ولا قاعدة:
    /// كل دالة تجيب «هل يجوز؟ ولماذا لا؟» والحالة التالية.
    /// </summary>
    public static class MovementApprovalLogic
    {
        /// <summary>التعديل في المسودة والمرفوضة فقط.</summary>
        public static bool IsEditable(ApprovalState state) =>
            state is ApprovalState.Draft or ApprovalState.Rejected;

        /// <summary>هل تؤثر الحالة في الأرصدة؟ المعتمدة وحدها (والمعكوسة أثرها ملغى بعكسها).</summary>
        public static bool AffectsBalances(ApprovalState state) =>
            state == ApprovalState.Approved;

        private static bool IsApproverRole(UserRole role) =>
            role is UserRole.Admin or UserRole.Manager;

        /// <summary>إرسال للاعتماد: من مسودة/مرفوضة، بمبلغ غير صفري.</summary>
        public static SharedValidation CanSubmit(ApprovalRequest request)
        {
            var errors = new List<string>();
            if (!IsEditable(request.State))
                errors.Add("لا تُرسل للاعتماد إلا مسودة أو حركة مرفوضة أُصلحت.");
            if (request.Amount == 0m)
                errors.Add("مبلغ الحركة صفر — لا شيء لاعتماده.");
            if (string.IsNullOrWhiteSpace(request.CreatorId))
                errors.Add("منشئ الحركة غير معروف.");
            return SharedValidation.From(errors);
        }

        /// <summary>
        /// الاعتماد: حالة انتظار، دور معتمِد، ليس المنشئ نفسه،
        /// وفوق الحد (إن ضُبط) للمسؤول وحده. الحد يُقارن بالقيمة
        /// المطلقة فالمصروف الكبير كالإيراد الكبير.
        /// </summary>
        public static SharedValidation CanApprove(
            ApprovalRequest request,
            string actorId,
            UserRole actorRole,
            decimal? adminOnlyAboveAmount = null)
        {
            var errors = new List<string>();
            if (request.State != ApprovalState.Pending)
                errors.Add("الحركة ليست بانتظار الاعتماد.");
            if (!IsApproverRole(actorRole))
                errors.Add("الاعتماد للمسؤول أو المدير فقط.");
            if (SamePerson(request.CreatorId, actorId))
                errors.Add("من أنشأ الحركة لا يعتمدها بنفسه.");
            if (adminOnlyAboveAmount.HasValue
                && Math.Abs(request.Amount) > adminOnlyAboveAmount.Value
                && actorRole != UserRole.Admin)
                errors.Add("المبلغ فوق حد المدير — يحتاج اعتماد المسؤول.");
            return SharedValidation.From(errors);
        }

        /// <summary>الرفض: كالاعتماد في الدور والفصل، وبسبب إلزامي يصل المنشئ.</summary>
        public static SharedValidation CanReject(
            ApprovalRequest request,
            string actorId,
            UserRole actorRole,
            string? reason)
        {
            var errors = new List<string>();
            if (request.State != ApprovalState.Pending)
                errors.Add("لا تُرفض إلا حركة بانتظار الاعتماد.");
            if (!IsApproverRole(actorRole))
                errors.Add("الرفض للمسؤول أو المدير فقط.");
            if (SamePerson(request.CreatorId, actorId))
                errors.Add("من أنشأ الحركة لا يرفضها بنفسه — يسحبها وهي مسودة.");
            if (string.IsNullOrWhiteSpace(reason))
                errors.Add("سبب الرفض إلزامي.");
            return SharedValidation.From(errors);
        }

        /// <summary>
        /// عكس حركة معتمدة: مسؤول/مدير، ليس منشئها، بسبب. العكس
        /// نفسه حركة جديدة تمر باعتمادها الخاص — هذه الدالة تجيز
        /// بدءه فقط، والحالة تصبح Reversed بعد اعتماد العكس.
        /// </summary>
        public static SharedValidation CanReverse(
            ApprovalRequest request,
            string actorId,
            UserRole actorRole,
            string? reason)
        {
            var errors = new List<string>();
            if (request.State != ApprovalState.Approved)
                errors.Add("لا تُعكس إلا حركة معتمدة.");
            if (!IsApproverRole(actorRole))
                errors.Add("العكس للمسؤول أو المدير فقط.");
            if (SamePerson(request.CreatorId, actorId))
                errors.Add("من أنشأ الحركة لا يعكسها بنفسه.");
            if (string.IsNullOrWhiteSpace(reason))
                errors.Add("سبب العكس إلزامي.");
            return SharedValidation.From(errors);
        }

        /// <summary>سحب مسودة/مرفوضة من منشئها (حذف قبل الاعتماد فقط).</summary>
         /// <summary>الحالة بعد إجراء ناجح؛ null إن كان الانتقال غير مشروع أصلًا.</summary>
        public static ApprovalState? NextState(
            ApprovalState state, string action) =>
            (state, action) switch
            {
                (ApprovalState.Draft, "submit") => ApprovalState.Pending,
                (ApprovalState.Rejected, "submit") => ApprovalState.Pending,
                (ApprovalState.Pending, "approve") => ApprovalState.Approved,
                (ApprovalState.Pending, "reject") => ApprovalState.Rejected,
                (ApprovalState.Approved, "reverse") => ApprovalState.Reversed,
                _ => null
            };

        private static bool SamePerson(string? a, string? b) =>
            !string.IsNullOrWhiteSpace(a)
            && string.Equals(
                a.Trim(), (b ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);
    }
}
