using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowStages")]
    public class WorkflowStage
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int WorkflowId { get; set; }

        public int? ParentStageId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        public bool IsRequired { get; set; } = true;

        public decimal Weight { get; set; } = 1.0m;

        // العلاقات
        public virtual Workflow Workflow { get; set; } = null!;
        public virtual WorkflowStage? ParentStage { get; set; }
        public virtual ICollection<WorkflowStage> SubStages { get; set; } = new List<WorkflowStage>();
        public virtual ICollection<WorkflowStep> Steps { get; set; } = new List<WorkflowStep>();
    }
}
