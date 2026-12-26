using System;
using System.Collections.Generic;
using System.Linq;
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

        // ---------- اليومية الصوتية (بند 12) ----------
        // النص الخام كما خرج من التفريغ المحلي، لا يُعرض للعميل
        // أبدًا ولا يدخل تقريره؛ المعتمد للعميل هو حقول اليومية
        // بعد مراجعة إنسان. الصوت نفسه مرفق SiteAttachment
        // بـDailyLogId ونوع audio، لا BLOB في القاعدة.
        [MaxLength(20000)]
        public string? RawTranscript { get; set; }

        /// <summary>النص بعد مراجعة الإنسان وتصحيحه قبل الحفظ.</summary>
        [MaxLength(20000)]
        public string? ReviewedTranscript { get; set; }

        [MaxLength(100)]
        public string? TranscriptEngine { get; set; }

        [MaxLength(100)]
        public string? TranscriptModel { get; set; }

        public DateTime? TranscribedAtUtc { get; set; }

        [MaxLength(100)]
        public string? ReviewedByUser { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }

        // ---------- اعتماد اليومية ----------
        // مسودة ← معتمدة بصلاحية أدمن/مدير ومنع اعتماد الذات،
        // والاستثناء الوحيد غياب معتمِد آخر يتحقق منه النظام
        // مع سبب مكتوب ويظهر «اعتماد ذاتي» في السجل (2026-12-26).
        [MaxLength(100)]
        public string? ApprovedByUser { get; set; }

        public DateTime? ApprovedAtUtc { get; set; }

        public bool IsSelfApproval { get; set; }

        [MaxLength(500)]
        public string? SelfApprovalReason { get; set; }

        /// <summary>
        /// موعد حذف التسجيل الصوتي: 90 يومًا بعد اعتماد النص
        /// (قابل للضبط عند الاعتماد) — النص المعتمد هو السجل،
        /// والصوت دليل لنافذة نزاع فقط (سند 2026-12-26).
        /// </summary>
        public DateTime? AudioDeleteAfterUtc { get; set; }

        public DateTime? AudioDeletedAtUtc { get; set; }

        /// <summary>هوية مزامنة ثابتة وآخر تعديل (كانت غائبة).</summary>
        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime? UpdatedAtUtc { get; set; }

        /// <summary>يومية صوتية؟ لها نص مفرّغ أو تسجيل مرتبط.</summary>
        [NotMapped]
        public bool IsVoiceLog =>
            !string.IsNullOrWhiteSpace(RawTranscript)
            || Attachments.Any(a =>
                string.Equals(a.FileType, "audio",
                    StringComparison.OrdinalIgnoreCase));

        // العلاقات
        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
    }
}
