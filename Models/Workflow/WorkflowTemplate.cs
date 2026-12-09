using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowTemplates")]
    public class WorkflowTemplate
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public int WorkflowTypeId { get; set; }

        public int Version { get; set; } = 1;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // العلاقات
        public virtual WorkflowType WorkflowType { get; set; } = null!;
        public virtual ICollection<WorkflowTemplateStage> Stages { get; set; } = new List<WorkflowTemplateStage>();
        public virtual ICollection<Workflow> Workflows { get; set; } = new List<Workflow>();
    }
}
