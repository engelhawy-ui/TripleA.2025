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

        public async Task<List<Workflow>> GetDelayedWorkflowsAsync()
        {
            // المعاملات المتأخرة: لم يتم تحديثها منذ 7 أيام
            var thresholdDate = DateTime.UtcNow.AddDays(-7);

            return await _context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.AssignedEngineer)
                .Where(w => w.Status == "نشطة" && w.CreatedAt < thresholdDate && w.ProgressPercentage < 100)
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

        public async Task<Dictionary<string, int>> GetWorkflowStatisticsAsync()
        {
            var workflows = await _context.Workflows.ToListAsync();

            return new Dictionary<string, int>
            {
                ["الإجمالي"] = workflows.Count,
                ["نشطة"] = workflows.Count(w => w.Status == "نشطة"),
                ["مكتملة"] = workflows.Count(w => w.Status == "مكتملة"),
                ["متوقفة"] = workflows.Count(w => w.Status == "متوقفة"),
                ["ملغاة"] = workflows.Count(w => w.Status == "ملغاة")
            };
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
            var settings = SimpleAccountingAppNew.Settings.SettingsManager.LoadSettings();
            var dbPath = settings.DatabasePath;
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
