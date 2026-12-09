using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteDailyLogs")]
    public class SiteDailyLog
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        [Required]
        public DateTime LogDate { get; set; }

        public DateTime? LogTime { get; set; }

        [MaxLength(100)]
        public string? RecordedByUser { get; set; }

        [MaxLength(2000)]
        public string? WorksCompleted { get; set; }

        [MaxLength(2000)]
        public string? WorksInProgress { get; set; }

        [MaxLength(500)]
        public string? LaborTeams { get; set; }

        [MaxLength(500)]
        public string? Equipment { get; set; }

        [MaxLength(500)]
        public string? Materials { get; set; }

        [MaxLength(2000)]
        public string? TechnicalNotes { get; set; }

        [MaxLength(2000)]
        public string? Problems { get; set; }

        [MaxLength(2000)]
        public string? RequiredActions { get; set; }

        [Required]
        [MaxLength(50)]
        public string LogStatus { get; set; } = "مسودة"; // مسودة, معتمدة

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
    }
}
