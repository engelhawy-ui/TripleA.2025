using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteNotes")]
    public class SiteNote
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(5000)]
        public string Details { get; set; } = string.Empty;

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(100)]
        public string? CreatedByUser { get; set; }

        [MaxLength(100)]
        public string? AssignedTo { get; set; }

        public DateTime? DueDate { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "مفتوحة"; // مفتوحة, قيد المعالجة, مغلقة

        [MaxLength(50)]
        public string? Priority { get; set; } // عالية, متوسطة, منخفضة

        public DateTime? ClosedAt { get; set; }

        public bool IsClientVisible { get; set; } = false;

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
    }
}
