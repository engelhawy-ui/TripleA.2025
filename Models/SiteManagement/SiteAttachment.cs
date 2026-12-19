using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteAttachments")]
    public class SiteAttachment
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        public int? DailyLogId { get; set; }

        public int? NoteId { get; set; }

        [Required]
        [MaxLength(255)]
        public string FileName { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string FilePath { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? ThumbnailPath { get; set; }

        [MaxLength(50)]
        public string? FileType { get; set; }

        [MaxLength(500)]
        public string? Description { get; set; }

        public long FileSizeBytes { get; set; }

        [MaxLength(100)]
        public string? UploadedByUser { get; set; }

        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// تظهر في تقرير العميل؟ null = تلقائي (صور المراحل المنتهية
        /// والجارية تظهر، وغيرها لا)، true/false = اختيار صريح.
        /// </summary>
        public bool? ShowInClientReport { get; set; }

        /// <summary>
        /// صورة قابلة للمعاينة؟ FileType المخزن تصنيف («image»)
        /// لا امتداد، فالفحص بالتصنيف أو بامتداد الاسم الفعلي
        /// (مرفقات قديمة بلا تصنيف) — كان قالب البطاقة يقارن
        /// FileType بـ«.jpg» فلا يطابق أبدًا.
        /// </summary>
        [NotMapped]
        public bool IsImage =>
            (FileType?.Contains("image", StringComparison.OrdinalIgnoreCase) ?? false) ||
            Path.GetExtension(FileName).ToLowerInvariant()
                is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp";

        /// <summary>
        /// مسار المعاينة في البطاقة: المصغرة إن وُجدت على القرص
        /// فعلًا، وإلا الأصل. يُحمَّل عبر
        /// FilePathToImageSourceConverter (CacheOption.OnLoad
        /// وبث مغلق فورًا) فلا يبقى مقبض يقفل الملف عن الحذف —
        /// الربط المباشر Source="{Binding FilePath}" كان يبقي
        /// الملف الأصلي مفتوحًا فيفشل حذفه «مستخدم من عملية أخرى».
        /// </summary>
        [NotMapped]
        public string? PreviewPath =>
            !string.IsNullOrWhiteSpace(ThumbnailPath) && File.Exists(ThumbnailPath)
                ? ThumbnailPath
                : FilePath;

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual SiteDailyLog? DailyLog { get; set; }
        public virtual SiteNote? Note { get; set; }
    }
}
