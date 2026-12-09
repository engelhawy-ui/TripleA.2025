using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowTemplateStages")]
    public class WorkflowTemplateStage
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int TemplateId { get; set; }

        public int? ParentStageId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        public bool IsRequired { get; set; } = true;

        public decimal Weight { get; set; } = 1.0m;

        // العلاقات
        public virtual WorkflowTemplate Template { get; set; } = null!;
        public virtual WorkflowTemplateStage? ParentStage { get; set; }
        public virtual ICollection<WorkflowTemplateStage> SubStages { get; set; } = new List<WorkflowTemplateStage>();
        public virtual ICollection<WorkflowTemplateStep> Steps { get; set; } = new List<WorkflowTemplateStep>();
    }
}
