using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteAuditLogs")]
    public class SiteAuditLog
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        [Required]
        [MaxLength(100)]
        public string EventType { get; set; } = string.Empty; // ProjectCreated, ProjectUpdated, StageAdded, StageStarted, etc.

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(5000)]
        public string? OldValue { get; set; }

        [MaxLength(5000)]
        public string? NewValue { get; set; }

        [MaxLength(100)]
        public string? PerformedByUser { get; set; }

        public DateTime PerformedAt { get; set; } = DateTime.UtcNow;

        public int? RelatedStageId { get; set; }

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
    }
}
