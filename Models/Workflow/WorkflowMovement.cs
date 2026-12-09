using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowMovements")]
    public class WorkflowMovement
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int WorkflowId { get; set; }

        public int? StepId { get; set; }

        public int? AuthorityId { get; set; }

        [MaxLength(100)]
        public string? AuthorityName { get; set; }

        [Required]
        [MaxLength(50)]
        public string MovementType { get; set; } = string.Empty;

        [Required]
        public DateTime OccurredAt { get; set; }

        public DateTime RecordedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(50)]
        public string? ReferenceNumber { get; set; }

        [MaxLength(100)]
        public string? ResponsiblePerson { get; set; }

        public decimal? Fee { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        // العلاقات
        public virtual Workflow Workflow { get; set; } = null!;
        public virtual WorkflowStep? Step { get; set; }
        public virtual Authority? Authority { get; set; }
    }
}
