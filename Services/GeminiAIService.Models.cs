// أنواع مرفقات وتدقيق ونتيجة كتابة الذكاء الاصطناعي.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>مرفق يُرسل مع رسالة المستخدم: صورة أو PDF (inline_data) أو مستند نصي مستخرج.</summary>
    public class AiAttachment
    {
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string MimeType { get; set; } = string.Empty;
        public bool IsImage { get; set; }
        public bool IsPdf { get; set; }
    }

    /// <summary>سطر واحد في سجل تدقيق كتابة الذكاء الاصطناعي (JSON Lines محلي).</summary>
    public sealed class AiWriteAuditEntry
    {
        /// <summary>هوية السطر وتسلسله وربطه بسابقه (سلسلة تجزئة؛ فارغة في سطور ما قبل الربط).</summary>
        public string Id { get; set; } = string.Empty;
        public long Sequence { get; set; }
        public string PrevHash { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        /// <summary>INSERT/UPDATE/DELETE أو ADD_CLIENT لكتابة EF من استخراج صورة.</summary>
        public string Operation { get; set; } = string.Empty;
        public string Sql { get; set; } = string.Empty;
        /// <summary>Started/Committed/RolledBack/Rejected/BackupFailed/Failed.</summary>
        public string Outcome { get; set; } = string.Empty;
        public int? RowsAffected { get; set; }
        public string? SafetyBackupPath { get; set; }
        public string? Detail { get; set; }
    }

    /// <summary>نتيجة تنفيذ كتابة AI بعد كل الحراس (صلاحية/شرط/نسخة أمان/معاملة).</summary>
    public sealed class AiWriteResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int RowsAffected { get; set; }
        public string? SafetyBackupPath { get; set; }
    }
}
