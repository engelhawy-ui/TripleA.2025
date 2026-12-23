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
        /// دور المرفق في بند تسليم (بند 10): قبل/بعد/مستند/عام.
        /// فارغ للمرفقات القائمة وغير التسليمية — لا تصنيف تخميني.
        /// </summary>
        [MaxLength(20)]
        public string? SnagPhotoRole { get; set; }

        /// <summary>بصمة SHA-256 للمحتوى عند ربطه دليلَ تسليم.</summary>
        [MaxLength(64)]
        public string? ContentHash { get; set; }

        /// <summary>
        /// صورة قابلة للمعاينة فعلًا في البطاقة؟ الحاكم هو مسار
        /// المعاينة نفسه (المصغرة إن وُجدت وإلا الأصل) وامتداده
        /// ضمن ما يفكّه WPF (ImagePreviewSupport — نفس قائمة
        /// المحوّل). FileType وحده لا يكفي: «image/webp» كان
        /// يعدّها صورة فيُخفى رمز المرفق ويعرض المحوّل فراغًا
        /// (مرمّز WebP اختياري)، فتبقى بطاقة فارغة بلا أيقونة؛
        /// الآن تظهر الأيقونة، وإن وُجدت مصغرة JPG لملف WebP
        /// عُرضت المصغرة. آمن مع FileName/FilePath null من
        /// قاعدة قديمة/مزامنة.
        /// </summary>
        [NotMapped]
        public bool IsImage =>
            ImagePreviewSupport.IsPreviewableImage(PreviewPath) ||
            (string.IsNullOrWhiteSpace(PreviewPath) &&
             ImagePreviewSupport.IsPreviewableImage(FileName));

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
