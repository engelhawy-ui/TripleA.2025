using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteStagePauses")]
    public class SiteStagePause
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        [Required]
        public int StageId { get; set; }

        [Required]
        public DateTime PauseStartTime { get; set; }

        public DateTime? ResumeTime { get; set; }

        [Required]
        [MaxLength(200)]
        public string PauseReason { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? AdditionalDescription { get; set; }

        [MaxLength(100)]
        public string? RecordedByUser { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool IsExcludedFromDuration { get; set; } = false;

        /// <summary>إظهار سبب التوقف بوصفه الكامل للعميل — لا يظهر افتراضيًا، بل بعلم رؤية صريح فقط.</summary>
        public bool ShowReasonToClient { get; set; }

        [MaxLength(500)]
        public string? ExclusionReason { get; set; }

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage Stage { get; set; } = null!;
    }
}
