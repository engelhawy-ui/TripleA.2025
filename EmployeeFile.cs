// EmployeeFile.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// نوع مرفق الموظف. القيم ثابتة لأنها تُخزن في القاعدة —
    /// لا يعاد ترقيمها أبدًا، وتضاف أنواع جديدة في النهاية فقط.
    /// </summary>
    public enum EmployeeAttachmentType
    {
        PersonalPhoto = 0,            // صورة شخصية
        QualificationCertificate = 1, // شهادة مؤهل
        IdCard = 2,                   // بطاقة
        EmploymentContract = 3,       // عقد عمل
        Other = 4                     // أخرى
    }

    /// <summary>
    /// مرفق موظف مخزن داخل قاعدة البيانات نفسها (Content = BLOB)
    /// حتى ينتقل مع المزامنة والنسخ الاحتياطي كوحدة واحدة بدل
    /// مسارات ملفات على جهاز واحد. الصفوف القديمة (قبل v02.15.02)
    /// قد تحمل FilePath فقط بلا Content؛ تُستورد محتوياتها تلقائيًا
    /// أول تشغيل إن وُجد الملف (EmployeeAttachmentService)، ويبقى
    /// المسار بعدها احتياطًا موثقًا لا مصدرًا أساسيًا.
    /// </summary>
    public class EmployeeFile
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        public int EmployeeId { get; set; }

        /// <summary>نوع المرفق (الافتراضي للصفوف القديمة: أخرى، ثم يُصحح من Category عند الاستيراد).</summary>
        public EmployeeAttachmentType AttachmentType { get; set; } = EmployeeAttachmentType.Other;

        [Required]
        [MaxLength(255)]
        public string FileName { get; set; } = string.Empty;

        /// <summary>
        /// مسار الملف القديم على القرص (احتياط فقط). المرفقات
        /// الجديدة داخل القاعدة بلا مسار (null).
        /// </summary>
        [MaxLength(500)]
        public string? FilePath { get; set; }

        /// <summary>التصنيف النصي القديم — يُزامَن من نوع المرفق للتوافق مع أي قراءة سابقة.</summary>
        [MaxLength(50)]
        public string? Category { get; set; } // البطاقة، المؤهل، عقد العمل، ملف آخر

        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>محتوى الملف نفسه داخل القاعدة (بعد ضغط الصور). null للصفوف القديمة قبل الاستيراد.</summary>
        public byte[]? Content { get; set; }

        /// <summary>نوع المحتوى (MIME) مثل image/jpeg أو application/pdf.</summary>
        [MaxLength(100)]
        public string? ContentType { get; set; }

        /// <summary>بصمة SHA-256 للمحتوى المخزن (hex صغير، 64 حرفًا) للتحقق من السلامة.</summary>
        [MaxLength(64)]
        public string? Sha256 { get; set; }

        /// <summary>حجم المحتوى المخزن فعليًا بالبايت (بعد الضغط).</summary>
        public long FileSizeBytes { get; set; }

        /// <summary>حجم الملف الأصلي قبل الضغط بالبايت (0 للصفوف القديمة).</summary>
        public long OriginalSizeBytes { get; set; }

        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

        // العلاقة
        public virtual Employee Employee { get; set; } = null!;

        [NotMapped]
        public bool HasContent => Content is { Length: > 0 };

        [NotMapped]
        public string TypeDisplay => DisplayName(AttachmentType);

        public static string DisplayName(EmployeeAttachmentType type) => type switch
        {
            EmployeeAttachmentType.PersonalPhoto => "صورة شخصية",
            EmployeeAttachmentType.QualificationCertificate => "شهادة مؤهل",
            EmployeeAttachmentType.IdCard => "بطاقة",
            EmployeeAttachmentType.EmploymentContract => "عقد عمل",
            _ => "أخرى"
        };

        /// <summary>استنتاج النوع من التصنيف النصي القديم (لاستيراد الصفوف السابقة).</summary>
        public static EmployeeAttachmentType TypeFromLegacyCategory(string? category) =>
            category?.Trim() switch
            {
                "صورة شخصية" => EmployeeAttachmentType.PersonalPhoto,
                "المؤهل" or "شهادة مؤهل" or "المؤهل الدراسي" =>
                    EmployeeAttachmentType.QualificationCertificate,
                "البطاقة" or "بطاقة" or "بطاقة الرقم القومي" =>
                    EmployeeAttachmentType.IdCard,
                "عقد العمل" or "عقد عمل" => EmployeeAttachmentType.EmploymentContract,
                _ => EmployeeAttachmentType.Other
            };
    }
}
