using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowSteps")]
    public class WorkflowStep
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int WorkflowId { get; set; }

        [Required]
        public int StageId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        public bool IsRequired { get; set; } = true;

        [MaxLength(50)]
        public string Status { get; set; } = "لم تبدأ";

        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public int? AssignedTo { get; set; }

        public decimal Weight { get; set; } = 1.0m;

        public int? ExpectedDays { get; set; }

        public DateTime? DueDate { get; set; }

        public bool IsCustom { get; set; } = false;

        public int? SourceTemplateStepId { get; set; }

        public bool IsCancelled { get; set; } = false;

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        public decimal? Fee { get; set; }

        public bool IsFeePaid { get; set; } = false;

        // العلاقات
        public virtual Workflow Workflow { get; set; } = null!;
        public virtual WorkflowStage Stage { get; set; } = null!;
        public virtual Engineer? AssignedEngineer { get; set; }
        public virtual ICollection<WorkflowHistory> History { get; set; } = new List<WorkflowHistory>();
        public virtual ICollection<WorkflowAttachment> Attachments { get; set; } = new List<WorkflowAttachment>();
        public virtual ICollection<WorkflowMovement> Movements { get; set; } = new List<WorkflowMovement>();
    }
}
