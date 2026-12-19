using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    public class WorkflowProgressService
    {
        private readonly AppDbContext _context;

        public WorkflowProgressService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<decimal> CalculateProgressAsync(int workflowId)
        {
            var workflow = await _context.Workflows
                .Include(w => w.Steps)
                .FirstOrDefaultAsync(w => w.Id == workflowId);

            if (workflow == null)
                return 0;

            // استبعاد الملغاة والمتخطاة فقط
            var activeSteps = workflow.Steps
                .Where(s => !s.IsCancelled && s.Status != "متخطاة")
                .ToList();

            if (!activeSteps.Any())
                return 0;

            // حساب مجموع الأوزان الفعالة
            var totalWeight = activeSteps.Sum(s => s.Weight > 0 ? s.Weight : 1.0m);

            if (totalWeight == 0)
                totalWeight = activeSteps.Count; // إذا كانت جميع الأوزان صفرية، اعتبرها 1

            // حساب المجموع الموزون
            var weightedProgress = activeSteps.Sum(s =>
            {
                var stepWeight = s.Weight > 0 ? s.Weight : 1.0m;
                var stepProgress = GetStepProgressPercentage(s.Status);
                return stepWeight * stepProgress;
            });

            var progress = (weightedProgress / totalWeight) * 100m;

            return Math.Min(progress, 100m);
        }

        private decimal GetStepProgressPercentage(string status)
        {
            return status switch
            {
                "مكتملة" => 1.0m,
                "قيد التنفيذ" => 0.5m,
                "تم التقديم" => 0.3m,
                "قيد المراجعة" => 0.4m,
                "مطلوب استيفاء" => 0.4m,
                "متوقفة" => 0.0m,
                "ملغاة" => 0.0m,
                "متخطاة" => 0.0m,
                _ => 0.0m
            };
        }

        public async Task UpdateWorkflowProgressAsync(int workflowId)
        {
            var workflow = await _context.Workflows.FindAsync(workflowId);
            if (workflow == null)
                return;

            workflow.ProgressPercentage = await CalculateProgressAsync(workflowId);
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// تعريف «متأخرة» الوحيد: نشطة أُنشئت منذ أكثر من 7 أيام
        /// ولم تكتمل. بطاقة المتأخرة والاستعلام أدناه يستعملانه
        /// حتى لا يختلف الرقم عن الصفوف المعروضة.
        /// </summary>
        public static bool IsDelayed(Workflow workflow, DateTime utcNow) =>
            workflow.Status == "نشطة"
            && workflow.CreatedAt < utcNow.AddDays(-7)
            && workflow.ProgressPercentage < 100;

        /// <summary>عدد المتأخرة داخل مجموعة صفوف معروضة بعينها.</summary>
        public static int CountDelayed(
            IEnumerable<Workflow> workflows, DateTime? utcNow = null)
        {
            var now = utcNow ?? DateTime.UtcNow;
            return workflows.Count(w => IsDelayed(w, now));
        }

        // archived يطابق وضع الجدول: false = النشطة المعروضة
        // افتراضيًا، true = المؤرشفة عند اختيار «عرض المؤرشفة».
        public async Task<List<Workflow>> GetDelayedWorkflowsAsync(bool archived = false)
        {
            var thresholdDate = DateTime.UtcNow.AddDays(-7);

            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Where(w => w.IsArchived == archived
                            && w.Status == "نشطة" && w.CreatedAt < thresholdDate && w.ProgressPercentage < 100)
                .OrderBy(w => w.CreatedAt)
                .ToListAsync();
        }

        public async Task<List<Workflow>> GetCompletedWorkflowsAsync()
        {
            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Where(w => w.Status == "مكتملة")
                .OrderByDescending(w => w.ClosedAt)
                .ToListAsync();
        }

        /// <summary>
        /// إحصاء بطاقات لوحة سير العمل من مجموعة صفوف بعينها —
        /// اللوحة تمرر صفوف الجدول المعروضة نفسها (بعد الأرشفة
        /// وكل الفلاتر) فتطابق الأرقام ما يراه المستخدم.
        /// </summary>
        public static Dictionary<string, int> ComputeStatistics(
            IEnumerable<Workflow> workflows)
        {
            var list = workflows as ICollection<Workflow>
                       ?? workflows.ToList();
            return new Dictionary<string, int>
            {
                ["الإجمالي"] = list.Count,
                ["نشطة"] = list.Count(w => w.Status == "نشطة"),
                ["مكتملة"] = list.Count(w => w.Status == "مكتملة"),
                ["متوقفة"] = list.Count(w => w.Status == "متوقفة"),
                ["ملغاة"] = list.Count(w => w.Status == "ملغاة")
            };
        }

        // archived يطابق وضع الجدول كما في GetDelayedWorkflowsAsync:
        // الافتراضي يستبعد المؤرشفة بدل شمولها في البطاقات وحدها.
        public async Task<Dictionary<string, int>> GetWorkflowStatisticsAsync(bool archived = false)
        {
            var workflows = await _context.Workflows
                .Where(w => w.IsArchived == archived)
                .ToListAsync();

            return ComputeStatistics(workflows);
        }

        public async Task<List<Workflow>> GetWorkflowsByClientAsync(int clientId)
        {
            return await _context.Workflows
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Include(w => w.CurrentStep)
                .Where(w => w.ClientId == clientId)
                .OrderByDescending(w => w.CreatedAt)
                .ToListAsync();
        }

        public async Task<List<Workflow>> GetWorkflowsByEngineerAsync(int engineerId)
        {
            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.CurrentStep)
                .Where(w => w.AssignedTo == engineerId)
                .OrderByDescending(w => w.CreatedAt)
                .ToListAsync();
        }

        public async Task<List<Workflow>> GetTopProgressWorkflowsAsync(int count = 10)
        {
            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Where(w => w.Status == "نشطة")
                .OrderByDescending(w => w.ProgressPercentage)
                .Take(count)
                .ToListAsync();
        }

        public async Task RecalculateAllWorkflowsProgressAsync()
        {
            var workflows = await _context.Workflows
                .Include(w => w.Steps)
                .ToListAsync();

            foreach (var workflow in workflows)
            {
                workflow.ProgressPercentage = await CalculateProgressAsync(workflow.Id);
            }

            await _context.SaveChangesAsync();
        }

        public async Task RecalculateAllWorkflowsProgressAsyncOnceAsync()
        {
            // Check if recalculation was already done
            var dbPath = DataMigration.GetDatabasePath();
            var dbDirectory = System.IO.Path.GetDirectoryName(dbPath);
            var flagFile = System.IO.Path.Combine(dbDirectory ?? "", ".progress_recalculated");

            if (System.IO.File.Exists(flagFile))
                return;

            // Perform recalculation
            await RecalculateAllWorkflowsProgressAsync();

            // Create flag file
            System.IO.File.WriteAllText(flagFile, DateTime.UtcNow.ToString("o"));
        }
    }
}
