using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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
            movement.RecordedAt = DateTime.UtcNow;
            _context.WorkflowMovements.Add(movement);
            await _context.SaveChangesAsync();
            return movement;
        }

        public async Task<List<WorkflowMovement>> GetWorkflowMovementsAsync(int workflowId)
        {
            return await _context.WorkflowMovements
                .Include(m => m.Authority)
                .Include(m => m.Step)
                    .ThenInclude(s => s.Stage)
                .Where(m => m.WorkflowId == workflowId)
                .OrderBy(m => m.OccurredAt)
                .ThenBy(m => m.Id)
                .ToListAsync();
        }

        public async Task<WorkflowMovement?> GetLastMovementAsync(int workflowId)
        {
            return await _context.WorkflowMovements
                .Include(m => m.Authority)
                .Where(m => m.WorkflowId == workflowId)
                .OrderByDescending(m => m.OccurredAt)
                .ThenByDescending(m => m.Id)
                .FirstOrDefaultAsync();
        }

        public async Task<string?> GetCurrentLocationAsync(int workflowId)
        {
            var lastMovement = await GetLastMovementAsync(workflowId);
            
            if (lastMovement == null)
                return "مكتب المهندس";

            // إذا كان آخر حركة "استلام" من جهة، فالملف عند المكتب
            if (lastMovement.MovementType == MovementType.Receipt && lastMovement.AuthorityId != null)
                return "مكتب المهندس";

            return lastMovement.AuthorityName ?? lastMovement.Authority?.Name ?? "غير محدد";
        }

        public async Task<int> GetCorrectionCountAsync(int workflowId, int? stepId = null)
        {
            var query = _context.WorkflowMovements
                .Where(m => m.WorkflowId == workflowId && m.MovementType == MovementType.Correction);

            if (stepId.HasValue)
                query = query.Where(m => m.StepId == stepId);

            return await query.CountAsync();
        }
    }
}
