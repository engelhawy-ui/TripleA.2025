using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.Workflow;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// اشتقاق «الخطوة الحالية» الوحيد لسير العمل: أول خطوة نشطة
    /// (قيد التنفيذ/تم التقديم/قيد المراجعة/مطلوب استيفاء) بترتيب
    /// المرحلة ثم الخطوة داخلها، وإلا لا شيء. لا يُعتمد على
    /// Workflow.CurrentStepId المخزّن (فارغ عمليًا ولا يُحدَّث)،
    /// ولا على «آخر خطوة بدأت» — خطوة مكتملة أخيرة لا تعني أنها
    /// الحالية، وخطوة لم تبدأ ليست حالية بعد.
    /// تستعمله لوحة سير العمل وتنبيه «ترخيص واقف» معًا حتى لا
    /// تختلف الخطوة المعروضة عن خطوة التنبيه.
    /// </summary>
    public static class WorkflowCurrentStepLogic
    {
        public static bool IsActiveStatus(string? status) =>
            status is "قيد التنفيذ" or "تم التقديم"
                or "قيد المراجعة" or "مطلوب استيفاء";

        /// <summary>
        /// أول خطوة نشطة بترتيب (مرحلة، خطوة) — SortOrder ثم Id
        /// كسرًا للتعادل حتى يكون الاشتقاق ثابتًا. الملغاة ليست
        /// نشطة ولو بقيت حالتها النصية قديمة. تُربط Stage
        /// بالمرحلة الحاوية حتى يظهر اسمها في العرض/التنبيه
        /// ولو لم يملأها EF.
        /// </summary>
        public static WorkflowStep? DeriveCurrentStep(
            IEnumerable<WorkflowStage>? stages)
        {
            if (stages == null)
                return null;

            foreach (var stage in stages
                         .OrderBy(s => s.SortOrder).ThenBy(s => s.Id))
            {
                var step = (stage.Steps ?? Enumerable.Empty<WorkflowStep>())
                    .Where(s => !s.IsCancelled && IsActiveStatus(s.Status))
                    .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                    .FirstOrDefault();
                if (step != null)
                {
                    step.Stage = stage;
                    return step;
                }
            }

            return null;
        }

        public static WorkflowStep? DeriveCurrentStep(Workflow workflow) =>
            DeriveCurrentStep(workflow?.Stages);
    }
}
