using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    public class WorkflowTemplateService
    {
        private readonly AppDbContext _context;

        public WorkflowTemplateService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<List<WorkflowType>> GetWorkflowTypesAsync()
        {
            return await _context.WorkflowTypes
                .Where(wt => wt.IsActive)
                .OrderBy(wt => wt.Name)
                .ToListAsync();
        }

        public async Task<List<WorkflowTemplate>> GetTemplatesByTypeAsync(int typeId)
        {
            return await _context.WorkflowTemplates
                .Include(t => t.WorkflowType)
                .Include(t => t.Stages)
                    .ThenInclude(s => s.Steps)
                .Where(t => t.WorkflowTypeId == typeId && t.IsActive)
                .OrderByDescending(t => t.Version)
                .ToListAsync();
        }

        public async Task<WorkflowTemplate?> GetTemplateByIdAsync(int id)
        {
            return await _context.WorkflowTemplates
                .Include(t => t.WorkflowType)
                .Include(t => t.Stages)
                    .ThenInclude(s => s.Steps)
                .Include(t => t.Workflows)
                .FirstOrDefaultAsync(t => t.Id == id);
        }

        public async Task<WorkflowTemplate> CreateTemplateAsync(WorkflowTemplate template)
        {
            template.CreatedAt = DateTime.UtcNow;
            template.IsActive = true;
            template.Version = 1;

            _context.WorkflowTemplates.Add(template);
            await _context.SaveChangesAsync();

            return template;
        }

        public async Task<WorkflowTemplate> UpdateTemplateAsync(WorkflowTemplate template)
        {
            _context.WorkflowTemplates.Update(template);
            await _context.SaveChangesAsync();

            return template;
        }

        public async Task<WorkflowTemplateStage> AddStageAsync(WorkflowTemplateStage stage)
        {
            _context.WorkflowTemplateStages.Add(stage);
            await _context.SaveChangesAsync();

            return stage;
        }

        public async Task<WorkflowTemplateStage> UpdateStageAsync(WorkflowTemplateStage stage)
        {
            _context.WorkflowTemplateStages.Update(stage);
            await _context.SaveChangesAsync();

            return stage;
        }

        public async Task DeleteStageAsync(int stageId)
        {
            var stage = await _context.WorkflowTemplateStages.FindAsync(stageId);
            if (stage != null)
            {
                _context.WorkflowTemplateStages.Remove(stage);
                await _context.SaveChangesAsync();
            }
        }

        public async Task<WorkflowTemplateStep> AddStepAsync(WorkflowTemplateStep step)
        {
            _context.WorkflowTemplateSteps.Add(step);
            await _context.SaveChangesAsync();

            return step;
        }

        public async Task<WorkflowTemplateStep> UpdateStepAsync(WorkflowTemplateStep step)
        {
            _context.WorkflowTemplateSteps.Update(step);
            await _context.SaveChangesAsync();

            return step;
        }

        public async Task DeleteStepAsync(int stepId)
        {
            var step = await _context.WorkflowTemplateSteps.FindAsync(stepId);
            if (step != null)
            {
                _context.WorkflowTemplateSteps.Remove(step);
                await _context.SaveChangesAsync();
            }
        }

        public async Task<WorkflowTemplate> CreateNewVersionAsync(int templateId)
        {
            var oldTemplate = await _context.WorkflowTemplates
                .Include(t => t.Stages)
                    .ThenInclude(s => s.Steps)
                .FirstOrDefaultAsync(t => t.Id == templateId);

            if (oldTemplate == null)
                throw new Exception("القالب غير موجود");

            var newTemplate = new WorkflowTemplate
            {
                Name = oldTemplate.Name,
                Description = oldTemplate.Description,
                WorkflowTypeId = oldTemplate.WorkflowTypeId,
                Version = oldTemplate.Version + 1,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.WorkflowTemplates.Add(newTemplate);
            await _context.SaveChangesAsync();

            // نسخ المراحل والخطوات
            foreach (var oldStage in oldTemplate.Stages.OrderBy(s => s.SortOrder))
            {
                var newStage = new WorkflowTemplateStage
                {
                    TemplateId = newTemplate.Id,
                    ParentStageId = oldStage.ParentStageId,
                    Name = oldStage.Name,
                    SortOrder = oldStage.SortOrder,
                    IsRequired = oldStage.IsRequired,
                    Weight = oldStage.Weight
                };

                _context.WorkflowTemplateStages.Add(newStage);
                await _context.SaveChangesAsync();

                foreach (var oldStep in oldStage.Steps.OrderBy(s => s.SortOrder))
                {
                    var newStep = new WorkflowTemplateStep
                    {
                        StageId = newStage.Id,
                        Name = oldStep.Name,
                        SortOrder = oldStep.SortOrder,
                        IsRequired = oldStep.IsRequired,
                        Weight = oldStep.Weight
                    };

                    _context.WorkflowTemplateSteps.Add(newStep);
                }
            }

            await _context.SaveChangesAsync();

            return newTemplate;
        }

        public async Task DeactivateTemplateAsync(int templateId)
        {
            var template = await _context.WorkflowTemplates.FindAsync(templateId);
            if (template != null)
            {
                template.IsActive = false;
                await _context.SaveChangesAsync();
            }
        }
    }
}
