using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    public class WorkflowMovementService
    {
        private readonly AppDbContext _context;

        public WorkflowMovementService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<WorkflowMovement> AddMovementAsync(WorkflowMovement movement)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (movement.WorkflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            movement.RecordedAt = DateTime.UtcNow;
            _context.WorkflowMovements.Add(movement);
            await _context.SaveChangesAsync();
            return movement;
        }

        public async Task<List<WorkflowMovement>> GetWorkflowMovementsAsync(int workflowId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Workflow, "workflow",
                (workflowId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            return await _context.WorkflowMovements
                .Include(m => m.Authority)
                .Include(m => m.Step)
                    .ThenInclude(s => s.Stage)
                .Where(m => m.WorkflowId == workflowId)
                .OrderBy(m => m.OccurredAt)
                .ThenBy(m => m.Id)
                .ToListAsync();
        }

    }
}
