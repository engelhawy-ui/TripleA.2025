using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowHistory")]
    public class WorkflowHistory
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int WorkflowId { get; set; }

        public int? StepId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Action { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? OldValue { get; set; }

        [MaxLength(500)]
        public string? NewValue { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public int? UserId { get; set; }

        // العلاقات
        public virtual Workflow Workflow { get; set; } = null!;
        public virtual WorkflowStep? Step { get; set; }
        public virtual User? User { get; set; }
    }
}
