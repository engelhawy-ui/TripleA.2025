
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// منطق أوامر شغل اتحاد الملاك النقي: آلة حالات صريحة،
    /// ومواعيد SLA بحسب الأولوية، وتصعيد التأخر، وملخصات.
    ///
    /// دورة الحياة:
    /// New ← Assigned ← InProgress ⇄ OnHold ← Completed
    /// ← Verified ← Closed، والإلغاء من أي حالة مفتوحة.
    /// لا قفز فوق الإتمام إلى التحقق/الإغلاق، ولا إعادة فتح
    /// لمغلق/ملغي من هذا المنطق (أمر جديد بمرجع للأصل).
    /// </summary>
    public static class OwnersWorkOrderLogic
    {
        private static readonly IReadOnlyDictionary<
            WorkOrderStatus, WorkOrderStatus[]> Allowed =
            new Dictionary<WorkOrderStatus, WorkOrderStatus[]>
            {
                [WorkOrderStatus.New] = new[]
                {
                    WorkOrderStatus.Assigned, WorkOrderStatus.Cancelled
                },
                [WorkOrderStatus.Assigned] = new[]
                {
                    WorkOrderStatus.InProgress, WorkOrderStatus.OnHold,
                    WorkOrderStatus.Cancelled
                },
                [WorkOrderStatus.InProgress] = new[]
                {
                    WorkOrderStatus.OnHold, WorkOrderStatus.Completed,
                    WorkOrderStatus.Cancelled
                },
                [WorkOrderStatus.OnHold] = new[]
                {
                    WorkOrderStatus.InProgress, WorkOrderStatus.Assigned,
                    WorkOrderStatus.Cancelled
                },
                [WorkOrderStatus.Completed] = new[]
                {
                    WorkOrderStatus.Verified,
                    // إعادة للتنفيذ إن رفض التحقق العمل.
                    WorkOrderStatus.InProgress
                },
                [WorkOrderStatus.Verified] = new[]
                {
                    WorkOrderStatus.Closed
                },
                [WorkOrderStatus.Closed] = Array.Empty<WorkOrderStatus>(),
                [WorkOrderStatus.Cancelled] = Array.Empty<WorkOrderStatus>()
            };

        public static bool IsOpen(WorkOrderStatus status) =>
            status is WorkOrderStatus.New or WorkOrderStatus.Assigned
                or WorkOrderStatus.InProgress or WorkOrderStatus.OnHold;

        public static bool IsTerminal(WorkOrderStatus status) =>
            status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled;

        public static IReadOnlyList<WorkOrderStatus> AllowedNext(
            WorkOrderStatus from) =>
            Allowed.TryGetValue(from, out var next)
                ? next
                : Array.Empty<WorkOrderStatus>();

        /// <summary>
        /// فحص انتقال حالة مع متطلبات كل خطوة: إسناد بمسنَد
        /// إليه، إتمام بمنفِّذ وملحوظة (وتكلفة فعلية إن اشترطت
        /// السياسة)، تحقق بمتحقق غير المنفِّذ إن اشترطت.
        /// candidate هو الأمر بعد تعديلات المستدعي المقترحة.
        /// </summary>
        public static WorkOrderTransitionCheck CheckTransition(
            OwnersWorkOrder current,
            OwnersWorkOrder candidate,
            WorkOrderStatus target,
            WorkOrderSlaPolicy policy)
        {
            ArgumentNullException.ThrowIfNull(current);
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(policy);
            var issues = new List<GovernanceIssue>();

            if (candidate.Id != current.Id ||
                candidate.AssociationId != current.AssociationId)
                issues.Add(new("WORKORDER_IDENTITY_CHANGED",
                    "لا يتغير معرّف أمر الشغل أو اتحاده أثناء الانتقال."));

            if (!AllowedNext(current.Status).Contains(target))
                issues.Add(new("WORKORDER_TRANSITION_NOT_ALLOWED",
                    $"الانتقال من «{StatusText(current.Status)}» إلى " +
                    $"«{StatusText(target)}» غير مسموح في دورة حياة " +
                    "أمر الشغل."));

            if ((target is WorkOrderStatus.Assigned
                    or WorkOrderStatus.InProgress) &&
                string.IsNullOrWhiteSpace(candidate.AssignedTo))
                issues.Add(new("WORKORDER_ASSIGNEE_REQUIRED",
                    "إسناد/بدء أمر الشغل يتطلب مسنَدًا إليه."));

            if (target == WorkOrderStatus.Completed)
            {
                if (string.IsNullOrWhiteSpace(candidate.CompletedBy))
                    issues.Add(new("WORKORDER_COMPLETED_BY_REQUIRED",
                        "إتمام أمر الشغل يتطلب اسم المنفِّذ."));
                if (string.IsNullOrWhiteSpace(candidate.CompletionNote))
                    issues.Add(new("WORKORDER_COMPLETION_NOTE_REQUIRED",
                        "إتمام أمر الشغل يتطلب ملحوظة بما تم تنفيذه."));
                if (!candidate.CompletedAt.HasValue)
                    issues.Add(new("WORKORDER_COMPLETED_AT_REQUIRED",
                        "إتمام أمر الشغل يتطلب تاريخ/وقت الإتمام."));
                else if (candidate.CompletedAt.Value < candidate.CreatedAt)
                    issues.Add(new("WORKORDER_COMPLETED_BEFORE_CREATED",
                        "تاريخ الإتمام قبل تاريخ إنشاء أمر الشغل."));
                if (policy.RequireActualCostOnCompletion &&
                    !candidate.ActualCost.HasValue)
                    issues.Add(new("WORKORDER_ACTUAL_COST_REQUIRED",
                        "سياسة الاتحاد تشترط التكلفة الفعلية قبل " +
                        "إتمام أمر الشغل."));
            }

            if (target == WorkOrderStatus.Verified)
            {
                if (string.IsNullOrWhiteSpace(candidate.VerifiedBy))
                    issues.Add(new("WORKORDER_VERIFIER_REQUIRED",
                        "التحقق من أمر الشغل يتطلب اسم المتحقق."));
                else if (policy.RequireDifferentVerifier &&
                         string.Equals(candidate.VerifiedBy.Trim(),
                             candidate.CompletedBy?.Trim(),
                             StringComparison.OrdinalIgnoreCase))
                    issues.Add(new("WORKORDER_VERIFIER_SAME_AS_COMPLETER",
                        "المتحقق من التنفيذ يجب أن يكون غير المنفِّذ " +
                        "بحسب سياسة الاتحاد."));
            }

            if (candidate.EstimatedCost is < 0m ||
                candidate.ActualCost is < 0m)
                issues.Add(new("WORKORDER_COST_NEGATIVE",
                    "تكاليف أمر الشغل لا تكون سالبة."));

            return new WorkOrderTransitionCheck(issues.Count == 0, issues);
        }

        public static string StatusText(WorkOrderStatus status) =>
            status switch
            {
                WorkOrderStatus.New => "جديد",
                WorkOrderStatus.Assigned => "مسنَد",
                WorkOrderStatus.InProgress => "قيد التنفيذ",
                WorkOrderStatus.OnHold => "موقوف مؤقتًا",
                WorkOrderStatus.Completed => "تم التنفيذ",
                WorkOrderStatus.Verified => "تم التحقق",
                WorkOrderStatus.Closed => "مغلق",
                WorkOrderStatus.Cancelled => "ملغي",
                _ => status.ToString()
            };

        // ---------- SLA والتصعيد ----------

        /// <summary>موعد استحقاق أمر من إنشائه وأولويته والسياسة.</summary>
        public static DateTime ComputeDueAt(
            DateTime createdAt, WorkOrderPriority priority,
            WorkOrderSlaPolicy policy)
        {
            ArgumentNullException.ThrowIfNull(policy);
            int hours = policy.HoursFor(priority);
            if (hours <= 0)
                throw new ArgumentException(
                    "مدة SLA يجب أن تكون موجبة بالساعات.", nameof(policy));
            return createdAt.AddHours(hours);
        }

        /// <summary>أمر مفتوح فات موعد استحقاقه في لحظة الفحص.</summary>
        public static bool IsOverdue(OwnersWorkOrder order, DateTime asOf)
        {
            ArgumentNullException.ThrowIfNull(order);
            return IsOpen(order.Status) && order.DueAt.HasValue &&
                   asOf > order.DueAt.Value;
        }

        /// <summary>
        /// مستوى تصعيد التأخر: 0 في الموعد، 1 فات الموعد،
        /// 2 فات بضعف مدة SLA، 3 فات بثلاثة أضعافها فأكثر.
        /// بلا موعد استحقاق أو أمر غير مفتوح = 0 بصراحة.
        /// </summary>
        public static int EscalationLevel(
            OwnersWorkOrder order, DateTime asOf, WorkOrderSlaPolicy policy)
        {
            ArgumentNullException.ThrowIfNull(order);
            ArgumentNullException.ThrowIfNull(policy);
            if (!IsOverdue(order, asOf))
                return 0;
            double slaHours = Math.Max(1, policy.HoursFor(order.Priority));
            double overdueHours =
                (asOf - order.DueAt!.Value).TotalHours;
            if (overdueHours >= slaHours * 2) return 3;
            if (overdueHours >= slaHours) return 2;
            return 1;
        }

        // ---------- إنشاء من مصادر الحوكمة ----------

        /// <summary>
        /// مسودة أمر شغل من استحقاق صيانة وقائية: العنوان
        /// والأصل والمسؤول والتكلفة التقديرية من الخطة،
        /// والاستحقاق نهاية يوم الموعد. المعرّف من المستدعي
        /// (قاعدة البيانات عند الربط) — لا معرّف مخترع هنا.
        /// </summary>
        public static OwnersWorkOrder DraftFromMaintenance(
            int newId,
            PreventiveMaintenancePlan plan,
            MaintenanceOccurrence occurrence,
            DateTime createdAt,
            WorkOrderPriority priority = WorkOrderPriority.Normal)
        {
            PreventiveMaintenanceLogic.ValidatePlan(plan);
            ArgumentNullException.ThrowIfNull(occurrence);
            if (occurrence.PlanId != plan.Id)
                throw new ArgumentException(
                    "الاستحقاق لا يخص خطة الصيانة الممررة.",
                    nameof(occurrence));
            return new OwnersWorkOrder(
                newId, plan.AssociationId,
                $"{plan.TaskTitle} — {plan.AssetName}",
                $"صيانة وقائية مستحقة بتاريخ {occurrence.DueOn:yyyy-MM-dd}.",
                WorkOrderSource.PreventiveMaintenance, plan.Id,
                priority, WorkOrderStatus.New, createdAt,
                occurrence.DueOn.ToDateTime(new TimeOnly(23, 59, 59)),
                plan.ResponsibleName, plan.EstimatedCost,
                null, null, null, null, null);
        }

        /// <summary>
        /// مسودة أمر شغل تنفيذًا لقرار معتمد فقط؛ قرار غير
        /// معتمد لا يولّد أمر تنفيذ.
        /// </summary>
        public static OwnersWorkOrder DraftFromResolution(
            int newId,
            int associationId,
            OwnersResolution resolution,
            DateTime createdAt,
            WorkOrderSlaPolicy policy,
            WorkOrderPriority priority = WorkOrderPriority.Normal,
            string? assignedTo = null,
            decimal? estimatedCost = null)
        {
            ArgumentNullException.ThrowIfNull(resolution);
            ArgumentNullException.ThrowIfNull(policy);
            if (resolution.Status != OwnersResolutionStatus.Adopted)
                throw new OwnersGovernanceException(
                    $"القرار «{resolution.Title}» غير معتمد؛ لا يُنشأ " +
                    "أمر شغل لتنفيذه.");
            if (estimatedCost is < 0m)
                throw new ArgumentException(
                    "التكلفة التقديرية لا تكون سالبة.",
                    nameof(estimatedCost));
            return new OwnersWorkOrder(
                newId, associationId, resolution.Title, resolution.Text,
                WorkOrderSource.Resolution, resolution.Id,
                priority,
                string.IsNullOrWhiteSpace(assignedTo)
                    ? WorkOrderStatus.New : WorkOrderStatus.Assigned,
                createdAt, ComputeDueAt(createdAt, priority, policy),
                assignedTo, estimatedCost,
                null, null, null, null, null);
        }

        // ---------- ملخص ----------

        /// <summary>
        /// ملخص أوامر اتحاد: مفتوح ومتأخر وعاجل ومنجز، وتكلفة
        /// المنجز تقديريًا وفعليًا (المسجل فقط)، والمتأخرة
        /// مرتبة بالأولوية ثم الأقدم استحقاقًا.
        /// </summary>
        public static WorkOrderSummary Summarize(
            IEnumerable<OwnersWorkOrder> orders, DateTime asOf)
        {
            ArgumentNullException.ThrowIfNull(orders);
            var list = orders.ToList();

            var byStatus = Enum.GetValues<WorkOrderStatus>()
                .ToDictionary(s => s, s => list.Count(o => o.Status == s));
            var open = list.Where(o => IsOpen(o.Status)).ToList();
            var overdue = open
                .Where(o => IsOverdue(o, asOf))
                .OrderByDescending(o => o.Priority)
                .ThenBy(o => o.DueAt)
                .ThenBy(o => o.Id)
                .ToList();
            var completedOrBeyond = list
                .Where(o => o.Status is WorkOrderStatus.Completed
                    or WorkOrderStatus.Verified or WorkOrderStatus.Closed)
                .ToList();

            return new WorkOrderSummary(
                list.Count, open.Count, overdue.Count,
                open.Count(o => o.Priority == WorkOrderPriority.Urgent),
                completedOrBeyond.Count,
                byStatus[WorkOrderStatus.Cancelled],
                completedOrBeyond.Sum(o => o.EstimatedCost ?? 0m),
                completedOrBeyond.Sum(o => o.ActualCost ?? 0m),
                byStatus, overdue);
        }
    }
}
