using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("Workflows")]
    public class Workflow
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ClientId { get; set; }

        public int? PropertyId { get; set; }

        [Required]
        public int WorkflowTypeId { get; set; }

        [Required]
        public int TemplateId { get; set; }

        public int TemplateVersion { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Status { get; set; } = "نشطة";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ClosedAt { get; set; }

        public int? AssignedTo { get; set; }

        public int? CurrentStepId { get; set; }

        public decimal ProgressPercentage { get; set; } = 0m;

        public bool IsArchived { get; set; } = false;

        // العلاقات
        public virtual Client Client { get; set; } = null!;
        public virtual WorkflowType WorkflowType { get; set; } = null!;
        public virtual WorkflowTemplate Template { get; set; } = null!;
        public virtual Engineer? AssignedEngineer { get; set; }
        public virtual WorkflowStep? CurrentStep { get; set; }
        public virtual ICollection<WorkflowStage> Stages { get; set; } = new List<WorkflowStage>();
        public virtual ICollection<WorkflowStep> Steps { get; set; } = new List<WorkflowStep>();
        public virtual ICollection<WorkflowHistory> History { get; set; } = new List<WorkflowHistory>();
        public virtual ICollection<WorkflowAttachment> Attachments { get; set; } = new List<WorkflowAttachment>();
        public virtual ICollection<WorkflowMovement> Movements { get; set; } = new List<WorkflowMovement>();
        public virtual LicenseDetail? LicenseDetail { get; set; }
    }
}
