using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بيانات اعتماد تجاوز واحد كما حكمتها
    /// OverrunPolicyService وجمعها حوار الاعتماد: الفحوص
    /// المتجاوزة وحدها بأرقامها، والتصنيف والسبب والمعتمد.
    /// يحملها OverrunApprovalDialog.Result إلى مسار الحفظ
    /// فيسجّلها OverrunApprovalService في جدول الاعتمادات
    /// المستقل داخل معاملة الحركة نفسها.
    /// </summary>
    public sealed record OverrunApprovalData(
        string MovementLabel,
        IReadOnlyList<OverrunCheck> OverrunChecks,
        string ReasonCategory,
        string ReasonText,
        string ApproverUsername,
        UserRole? ApproverRole);

    /// <summary>
    /// تسجيل اعتمادات تجاوز الرصيد في جدولها المستقل وضبط
    /// حدّي التجاوز (نقطة Claude 8). التسجيل إضافة إلى
    /// سياق الحركة قبل حفظها بلا حفظ مستقل هنا: الاعتماد
    /// والحركة ونص سبب التدقيق في معاملة واحدة، فلا اعتماد
    /// يتيم ولا تجاوز بلا سجل. الإنفاذ (صلاحية/سبب/حد
    /// صلب) باقٍ في OverrunPolicyService؛ هنا تحقق دفاعي
    /// أخير قبل الإدراج حتى لا يدخل الجدول صف ناقص من أي
    /// مستدعٍ، والحارس المركزي يمنع تعديل/حذف الصفوف.
    /// </summary>
    public static class OverrunApprovalService
    {
        /// <summary>
        /// بناء صف الاعتماد من بياناته (نقي، للاختبار):
        /// يرفض بلا فحص متجاوز أو سبب ناقص أو معتمد مجهول.
        /// </summary>
        public static BalanceOverrunApproval BuildEntity(
            OverrunApprovalData data,
            string? relatedEntityType = null,
            int? relatedEntityId = null,
            DateTime? occurredAtUtc = null)
        {
            ArgumentNullException.ThrowIfNull(data);
            var overruns = data.OverrunChecks
                .Where(c => c.IsOverrun).ToList();
            if (overruns.Count == 0)
                throw new InvalidOperationException(
                    "لا يُسجَّل اعتماد تجاوز بلا تجاوز فعلي.");
            if (overruns.Any(c => c.BreachesHardFloor))
                throw new InvalidOperationException(
                    "فحص منكسر الحد الصلب لا يُعتمد ولا يُسجَّل اعتمادًا.");
            if (!OverrunPolicyService.IsReasonComplete(
                    data.ReasonCategory, data.ReasonText))
                throw new InvalidOperationException(
                    "اعتماد التجاوز يحتاج تصنيف سبب ونصًا كافيًا قبل تسجيله.");
            if (string.IsNullOrWhiteSpace(data.ApproverUsername))
                throw new InvalidOperationException(
                    "اعتماد التجاوز يحتاج معتمِدًا معروفًا للتدقيق.");
            if (string.IsNullOrWhiteSpace(data.MovementLabel))
                throw new InvalidOperationException(
                    "اعتماد التجاوز يحتاج وصف الحركة المعتمدة.");

            string summary =
                OverrunPolicyService.DescribeChecks(overruns);
            if (summary.Length > 2000)
                summary = summary[..1999] + "…";
            string reason = data.ReasonText.Trim();
            if (reason.Length > 1000)
                reason = reason[..999] + "…";

            return new BalanceOverrunApproval
            {
                OccurredAtUtc = occurredAtUtc ?? DateTime.UtcNow,
                MovementLabel = data.MovementLabel.Trim(),
                RelatedEntityType =
                    string.IsNullOrWhiteSpace(relatedEntityType)
                        ? null : relatedEntityType.Trim(),
                RelatedEntityId = relatedEntityId,
                ApproverUsername = data.ApproverUsername.Trim(),
                ApproverRole = data.ApproverRole?.ToString(),
                ReasonCategory = data.ReasonCategory.Trim(),
                ReasonText = reason,
                ChecksSummary = summary,
                MaxOverrunAmount = overruns.Max(c => c.OverrunAmount),
                MovementAmount = overruns[0].Amount
            };
        }

        /// <summary>
        /// إضافة صف الاعتماد إلى سياق الحركة قبل حفظها (بلا
        /// SaveChanges هنا — معاملة المستدعي تحفظ الكل معًا).
        /// بلا بيانات (لا تجاوز) لا شيء يُضاف. جلسة موجودة
        /// بلا صلاحية الاعتماد تُرفض هنا أيضًا.
        /// </summary>
        public static BalanceOverrunApproval? AddToContext(
            AppDbContext context,
            OverrunApprovalData? data,
            string? relatedEntityType = null,
            int? relatedEntityId = null)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (data == null) return null;
            if (PermissionService.CurrentRole.HasValue)
                PermissionService.RequireCurrentUser(
                    AppPermission.ApproveBalanceOverrun);
            var entity = BuildEntity(
                data, relatedEntityType, relatedEntityId);
            context.BalanceOverrunApprovals.Add(entity);
            return entity;
        }

        /// <summary>أحدث الاعتمادات لشاشة الاعتمادات (قراءة فقط).</summary>
        public static IReadOnlyList<BalanceOverrunApproval> ListRecent(
            AppDbContext context, int take = 200)
        {
            ArgumentNullException.ThrowIfNull(context);
            return context.BalanceOverrunApprovals.AsNoTracking()
                .OrderByDescending(a => a.OccurredAtUtc)
                .Take(Math.Clamp(take, 1, 1000))
                .ToList();
        }

        // ---------- ضبط حدّي التجاوز من الشاشة ----------

        /// <summary>
        /// تحقق حدّي التجاوز قبل حفظهما في الإعدادات: كلاهما
        /// صفر أو سالب (حد موجب يحوّل التجاوز إلى سماح
        /// صامت)، وحد العهدة لا ينزل تحت حد الخزينة العام
        /// (العهدة أشد لا أرخى). يعيد أسباب الرفض بالعربية
        /// وفارغًا عند القبول.
        /// </summary>
        public static IReadOnlyList<string> ValidateFloors(
            decimal treasuryFloor, decimal custodyFloor)
        {
            var errors = new List<string>();
            if (treasuryFloor > 0m)
                errors.Add(
                    "حد تجاوز الخزينة يجب أن يكون صفرًا أو سالبًا؛ " +
                    "الحد الموجب يسمح بالتجاوز بلا اعتماد.");
            if (custodyFloor > 0m)
                errors.Add(
                    "حد تجاوز العهدة يجب أن يكون صفرًا أو سالبًا؛ " +
                    "عهدة موظف لا تُسحب فوق رصيدها إلا باعتماد داخل الحد.");
            if (custodyFloor < treasuryFloor)
                errors.Add(
                    "حد العهدة لا ينزل تحت حد الخزينة العام — " +
                    "العهدة أشد ضبطًا من الكاش والبنك لا أرخى.");
            return errors;
        }

        /// <summary>
        /// تطبيق حدّين متحقق منهما على إعدادات محمّلة (نقي،
        /// للاختبار؛ الحفظ على المستدعي بـSaveSettings).
        /// </summary>
        public static void ApplyFloors(
            AppSettings settings,
            decimal treasuryFloor, decimal custodyFloor)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var errors = ValidateFloors(treasuryFloor, custodyFloor);
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    string.Join(" ", errors));
            settings.OverrunTreasuryHardFloor = treasuryFloor;
            settings.OverrunCustodyHardFloor = custodyFloor;
        }
    }
}
