using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    public class WorkflowService
    {
        private readonly AppDbContext _context;
        private readonly WorkflowProgressService _workflowProgressService;

        public WorkflowService(AppDbContext context)
        {
            _context = context;
            _workflowProgressService = new WorkflowProgressService(context);
        }

        public async Task<List<Workflow>> GetAllWorkflowsAsync()
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            var workflows = await _context.Workflows
                .AsNoTracking()
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Include(w => w.Stages)
                    .ThenInclude(s => s.Steps)
                .OrderByDescending(w => w.CreatedAt)
                .ToListAsync();

            // الخطوة الحالية للعرض بالاشتقاق المشترك وحده: أول
            // خطوة نشطة بترتيب مرحلة ثم خطوة، وإلا لا شيء —
            // لا «آخر خطوة بدأت/اكتملت» ولا أول خطوة لم تبدأ،
            // وCurrentStepId المخزّن فارغ عمليًا فلا يُعتمد عليه.
            foreach (var workflow in workflows)
                workflow.CurrentStep =
                    WorkflowCurrentStepLogic.DeriveCurrentStep(workflow);

            return workflows;
        }

        public async Task<Workflow?> GetWorkflowByIdAsync(int id)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.Template)
                .Include(w => w.AssignedEngineer)
                .Include(w => w.CurrentStep)
                .Include(w => w.Stages)
                    .ThenInclude(s => s.Steps)
                .Include(w => w.Steps)
                .Include(w => w.History)
                    .ThenInclude(h => h.User)
                .Include(w => w.Attachments)
                .Include(w => w.LicenseDetail)
                .FirstOrDefaultAsync(w => w.Id == id);
        }

        public async Task CancelStepAsync(int stepId, string reason)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (stepId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var step = await _context.WorkflowSteps
                .Include(s => s.Workflow)
                .Include(s => s.Movements)
                .Include(s => s.History)
                .Include(s => s.Attachments)
                .FirstOrDefaultAsync(s => s.Id == stepId);

            if (step == null)
                throw new Exception("الخطوة غير موجودة");

            int workflowId = step.WorkflowId;

            // التحقق من وجود حركات أو بيانات (تجاهل سجل الإنشاء فقط)
            var hasMovements = step.Movements.Any();
            var hasAttachments = step.Attachments.Any();
            var hasStarted = step.StartDate.HasValue;
            var hasNonCreateHistory = step.History.Any(h => h.Action != "إضافة خطوة");

            if (hasMovements || hasAttachments || hasStarted || hasNonCreateHistory)
            {
                // إلغاء ناعم مع رسالة واضحة
                step.IsCancelled = true;
                step.CancelReason = reason;
                step.Status = "ملغاة";
                await AddHistoryAsync(step.WorkflowId, step.Id, "إلغاء خطوة", $"تم إلغاء الخطوة {step.Name}: {reason}", null);
                await _context.SaveChangesAsync();
            }
            else
            {
                // يمكن الحذف الفعلي فقط إذا لم يكن هناك أي بيانات
                _context.WorkflowSteps.Remove(step);
                await _context.SaveChangesAsync();
            }

            // إلغاء/حذف خطوة يغيّر مقام النسبة: تحديثها من
            // مصدرها الوحيد وإلا بقيت النسبة القديمة معروضة.
            await _workflowProgressService
                .UpdateWorkflowProgressAsync(workflowId);
        }

        public async Task<Workflow> CreateWorkflowAsync(Workflow workflow)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflow.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            // نسخ القالب إلى المعاملة
            var template = await _context.WorkflowTemplates
                .Include(t => t.Stages)
                    .ThenInclude(s => s.Steps)
                .FirstOrDefaultAsync(t => t.Id == workflow.TemplateId);

            if (template == null)
                throw new Exception("القالب غير موجود");

            workflow.TemplateVersion = template.Version;
            workflow.ProgressPercentage = 0;
            workflow.CreatedAt = DateTime.UtcNow;
            workflow.Status = "نشطة";

            _context.Workflows.Add(workflow);
            await _context.SaveChangesAsync();

            // نسخ المراحل
            foreach (var templateStage in template.Stages.OrderBy(s => s.SortOrder))
            {
                var workflowStage = new WorkflowStage
                {
                    WorkflowId = workflow.Id,
                    ParentStageId = templateStage.ParentStageId,
                    Name = templateStage.Name,
                    SortOrder = templateStage.SortOrder,
                    IsRequired = templateStage.IsRequired,
                    Weight = templateStage.Weight
                };
                _context.WorkflowStages.Add(workflowStage);
                await _context.SaveChangesAsync();

                // نسخ الخطوات
                foreach (var templateStep in templateStage.Steps.OrderBy(s => s.SortOrder))
                {
                    var workflowStep = new WorkflowStep
                    {
                        WorkflowId = workflow.Id,
                        StageId = workflowStage.Id,
                        Name = templateStep.Name,
                        SortOrder = templateStep.SortOrder,
                        IsRequired = templateStep.IsRequired,
                        Status = "لم تبدأ",
                        Weight = templateStep.Weight,
                        ExpectedDays = templateStep.ExpectedDays,
                        SourceTemplateStepId = templateStep.Id
                    };
                    _context.WorkflowSteps.Add(workflowStep);
                }
            }

            await _context.SaveChangesAsync();

            // تسجيل في السجل
            await AddHistoryAsync(workflow.Id, null, "إنشاء معاملة", $"تم إنشاء معاملة {workflow.Title}", null);

            return workflow;
        }

        public async Task UpdateStepStatusAsync(int stepId, string status, string? notes = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (stepId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            // التحقق من صحة الحالة
            var validStatuses = new[] { "لم تبدأ", "قيد التنفيذ", "تم التقديم", "قيد المراجعة", "مطلوب استيفاء", "مكتملة", "متوقفة", "ملغاة", "متخطاة" };
            if (!validStatuses.Contains(status))
                throw new Exception($"الحالة '{status}' غير صحيحة. الحالات المسموحة: {string.Join(", ", validStatuses)}");

            var step = await _context.WorkflowSteps
                .Include(s => s.Workflow)
                .FirstOrDefaultAsync(s => s.Id == stepId);

            if (step == null)
                throw new Exception("الخطوة غير موجودة");

            var oldStatus = step.Status;
            step.Status = status;

            // توحيد مصدر الحقيقة: IsCancelled هو الأساس
            if (status == "ملغاة")
            {
                step.IsCancelled = true;
                step.CancelReason = notes; // Store the reason
            }
            else if (status == "متخطاة")
            {
                step.IsCancelled = true;
                step.CancelReason = notes; // Store the reason
            }
            else if (oldStatus == "ملغاة" || oldStatus == "متخطاة")
            {
                // إعادة فتح خطوة ملغاة/متخطاة
                step.IsCancelled = false;
                step.CancelReason = null;
            }

            if (status == "قيد التنفيذ" && step.StartDate == null)
            {
                step.StartDate = DateTime.UtcNow;
                // حساب DueDate إذا لم يُحدد يدوياً
                if (step.DueDate == null && step.ExpectedDays.HasValue)
                {
                    step.DueDate = step.StartDate.Value.AddDays(step.ExpectedDays.Value);
                }
            }

            if (status == "مكتملة" && step.EndDate == null)
                step.EndDate = DateTime.UtcNow;

            // إعادة فتح خطوة مكتملة: تفريغ EndDate
            if (oldStatus == "مكتملة" && status != "مكتملة")
            {
                step.EndDate = null;
                // تسجيل في History
                await AddHistoryAsync(step.WorkflowId, step.Id, "إعادة فتح خطوة", $"تم إعادة فتح الخطوة {step.Name} من {oldStatus} إلى {status}", null);
            }

            if (!string.IsNullOrEmpty(notes))
                step.Notes = notes;

            await _context.SaveChangesAsync();

            // نسبة الإنجاز من مصدرها الوحيد WorkflowProgressService
            // (الموزونة بحالة كل خطوة) — لا دهس خاص هنا بنسبة
            // «مكتملة/إلزامية» مختلفة كان يطغى عليها فور حسابها.
            await _workflowProgressService
                .UpdateWorkflowProgressAsync(step.WorkflowId);

            // تسجيل في السجل
            await AddHistoryAsync(step.WorkflowId, stepId, "تحديث حالة الخطوة", $"تغيير الحالة من {oldStatus} إلى {status}", null);

            await _context.SaveChangesAsync();
        }

        public async Task CloseWorkflowAsync(int workflowId, string reason)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var workflow = await _context.Workflows.FindAsync(workflowId);
            if (workflow == null)
                throw new Exception("المعاملة غير موجودة");

            workflow.Status = "مكتملة";
            workflow.ClosedAt = DateTime.UtcNow;

            await AddHistoryAsync(workflowId, null, "إغلاق المعاملة", $"تم إغلاق المعاملة: {reason}", null);

            await _context.SaveChangesAsync();
        }

        public async Task ReopenWorkflowAsync(int workflowId, string reason)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var workflow = await _context.Workflows.FindAsync(workflowId);
            if (workflow == null)
                throw new Exception("المعاملة غير موجودة");

            workflow.Status = "نشطة";
            workflow.ClosedAt = null;

            await AddHistoryAsync(workflowId, null, "إعادة فتح المعاملة", $"تم إعادة فتح المعاملة: {reason}", null);

            await _context.SaveChangesAsync();
        }

        public async Task AddHistoryAsync(int workflowId, int? stepId, string action, string description, int? userId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            var history = new WorkflowHistory
            {
                WorkflowId = workflowId,
                StepId = stepId,
                Action = action,
                Description = description,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            };

            _context.WorkflowHistory.Add(history);
            await _context.SaveChangesAsync();
        }

        public async Task AddAttachmentAsync(int workflowId, int? stepId, string fileName, string filePath)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            var attachment = new WorkflowAttachment
            {
                WorkflowId = workflowId,
                StepId = stepId,
                FileName = fileName,
                FilePath = filePath,
                CreatedAt = DateTime.UtcNow
            };

            _context.WorkflowAttachments.Add(attachment);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteStageAsync(int stageId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (stageId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var stage = await _context.WorkflowStages
                .Include(s => s.Steps)
                .FirstOrDefaultAsync(s => s.Id == stageId);

            if (stage == null)
                throw new Exception("المرحلة غير موجودة");

            int workflowId = stage.WorkflowId;

            // حذف جميع الخطوات المرتبطة بالمرحلة
            if (stage.Steps.Any())
            {
                _context.WorkflowSteps.RemoveRange(stage.Steps);
            }

            // حذف المرحلة
            _context.WorkflowStages.Remove(stage);
            await _context.SaveChangesAsync();

            // حذف مرحلة بخطواتها يغيّر مقام النسبة: تحديثها من
            // مصدرها الوحيد وإلا بقيت النسبة القديمة معروضة.
            await _workflowProgressService
                .UpdateWorkflowProgressAsync(workflowId);
        }
    }
}
