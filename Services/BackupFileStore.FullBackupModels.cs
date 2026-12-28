// ثوابت وأنواع النسخ الشامل وبيانه.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services
{
    public static partial class BackupFileStore
    {
        // ================================================================
        // النسخ الشامل بالمرفقات (.zip صادق الامتداد)
        //
        // بنية الأرشيف:
        //   manifest.json            بيان: تاريخ ونسخة وجذور وملفات
        //                            (اسم وحجم وبصمة SHA-256 لكل ملف)
        //   database/database.db     لقطة SQLite موثّقة integrity_check
        //   attachments/<root>/...   ملفات كل جذر مرفقات بمسارها النسبي
        //
        // قواعد الاستعادة: تحقق كامل (بيان + بصمات + سلامة قاعدة +
        // مسارات آمنة) قبل لمس الحالي، نسخة أمان شاملة من الحالي قبل
        // الاستبدال، تراجع عند أي فشل أثناء التبديل. أرشيف تالف أو
        // ناقص أو بمسارات هاربة (zip slip) يُرفض دون أي مساس.
        // التنظيف التلقائي لا يمس .zip أبدًا (أنماطه .db فقط).
        // ================================================================

        public const string FullBackupFormat = "triplea-full-backup";
        public const int FullBackupFormatVersion = 1;
        private const string ManifestEntryName = "manifest.json";
        private const string DatabaseEntryName = "database/database.db";
        private const string AttachmentsPrefix = "attachments/";

        // سقوف استخراج أرشيف شامل قبل أي كتابة (قنبلة zip):
        // بيان لا يتجاوز 64MB، مداخل/ملفات/مجلدات بعدد محدود،
        // وحجم مفكوك معلن في البيان يطابق طول كل مدخل في
        // الأرشيف نفسه ولا يتجاوز مساحة قرص المرحّلة الحرة —
        // كل ذلك يُفحص من الدليل والبيان قبل كتابة أول بايت،
        // وأثناء البث يُوقف أي مدخل يتجاوز حجمه المعلن.
        internal const long MaxManifestBytes = 64L * 1024 * 1024;
        internal const int MaxArchiveEntries = 200_000;

        /// <summary>
        /// جذر مرفقات: اسم ثابت داخل الأرشيف ومساره الفعلي على القرص.
        /// IsFile=true يعني الجذر ملف واحد بعينه لا مجلد (دفتر
        /// الأسعار price-book.json داخل مجلد بيانات مزدحم لا يصح
        /// ضمّه كله)؛ يُحفظ داخل الأرشيف باسمه تحت attachments/&lt;Name&gt;/.
        /// </summary>
        public sealed record AttachmentRoot(string Name, string Path)
        {
            public bool IsFile { get; init; }
        }

        public enum BackupKind
        {
            DatabaseOnly,
            FullWithAttachments,
            UnknownArchive
        }

        /// <summary>عنصر قائمة نسخ مع نوعه مميزًا للعرض والاستعادة.</summary>
        public sealed class BackupListEntry
        {
            public string Name { get; init; } = string.Empty;
            public string FullPath { get; init; } = string.Empty;
            public BackupKind Kind { get; init; }
            /// <summary>نسخة مشفرة بكلمة سر (.enc) — الاستعادة تطلبها.</summary>
            public bool IsEncrypted { get; init; }
            public long SizeBytes { get; init; }
            public DateTime LastWriteTime { get; init; }

            public string KindLabel => (Kind switch
            {
                BackupKind.FullWithAttachments => "شامل بالمرفقات",
                BackupKind.DatabaseOnly => "قاعدة بيانات فقط",
                _ => "أرشيف غير معروف"
            }) + (IsEncrypted ? " — مشفرة 🔒" : string.Empty);

            public override string ToString() => $"{Name}  —  {KindLabel}";
        }

        public sealed class FullBackupInfo
        {
            public string ArchivePath { get; init; } = string.Empty;
            public int AttachmentFileCount { get; init; }
            public long AttachmentBytes { get; init; }
            public long ArchiveBytes { get; init; }
            public IReadOnlyList<string> Skipped { get; init; } = Array.Empty<string>();
            public DateTime CreatedUtc { get; init; }

            /// <summary>
            /// عناصر تُخطيت فجعلت الأرشيف ناقصًا فعلًا: رابط رمزي،
            /// ملف مرجعي مفقود/مسار غير صالح. الاستثناء المقصود
            /// «(مستثنى)» (مجلد النسخ/الوجهة/القاعدة نفسها) ليس
            /// نقصًا. نسخة ناقصة لا تُعامل نجاحًا: لا تُسجَّل آخر
            /// نسخة شاملة ولا تدور فوق نسخ أقدم كاملة.
            /// </summary>
            public IReadOnlyList<string> IncompleteSkipped =>
                Skipped.Where(e => !IsIntentionalExclusion(e)).ToList();

            public bool IsComplete => IncompleteSkipped.Count == 0;

            internal static bool IsIntentionalExclusion(string skippedEntry) =>
                skippedEntry.EndsWith(" (مستثنى)", StringComparison.Ordinal);
        }

        public sealed class FullRestoreInfo
        {
            public string? SafetyArchivePath { get; init; }
            public int AttachmentFileCount { get; init; }
            public int RewrittenDbPaths { get; init; }
            public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
        }

        private sealed class ManifestRoot
        {
            public string Name { get; set; } = string.Empty;
            public string SourcePath { get; set; } = string.Empty;
            public bool Existed { get; set; }
            public bool IsFile { get; set; }
        }

        /// <summary>
        /// ملف مرجعي خارجي: مسار خام في القاعدة لا ينسخه البرنامج
        /// لمجلد يملكه (مرفق سير عمل/صورة غلاف مشروع). يُجمع عند
        /// النسخ تحت جذر اصطناعي يملكه البرنامج، وعند الاستعادة
        /// تُكتب قيمة العمود من جديد لمساره المستعاد مطابقةً تامة.
        /// </summary>
        private sealed class ManifestReferencedFile
        {
            public string ArchivePath { get; set; } = string.Empty;
            public string Table { get; set; } = string.Empty;
            public string Column { get; set; } = string.Empty;
            public string OriginalValue { get; set; } = string.Empty;
        }

        private sealed class ManifestFile
        {
            public string Path { get; set; } = string.Empty;
            public long Size { get; set; }
            public string Sha256 { get; set; } = string.Empty;
        }

        private sealed class FullBackupManifest
        {
            public string Format { get; set; } = string.Empty;
            public int FormatVersion { get; set; }
            public string AppVersion { get; set; } = string.Empty;
            public DateTime CreatedUtc { get; set; }
            public ManifestFile? Database { get; set; }
            public List<ManifestRoot> Roots { get; set; } = new();
            public List<string> Directories { get; set; } = new();
            public List<ManifestFile> Files { get; set; } = new();
            public List<ManifestReferencedFile> ReferencedFiles { get; set; } = new();
            public List<string> Skipped { get; set; } = new();
        }

        private static readonly JsonSerializerOptions ManifestJsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>
        /// أعمدة المسارات الخارجية الخام التي تُجمع ملفاتها في النسخ
        /// الشامل رغم أنها خارج أي مجلد يملكه البرنامج: مرفقات سير
        /// العمل (WorkflowService.AddAttachmentAsync يحفظ المسار كما
        /// هو دون نسخ) وصورة غلاف المشروع (منتقي الملفات في
        /// CreateSiteProjectWindow يحفظ مسار المستخدم الخام). الجذر
        /// الاصطناعي لكل عمود مجلد يملكه البرنامج تُستعاد الملفات
        /// إليه وتُعاد كتابة قيم العمود لمساراتها الجديدة.
        /// </summary>
        private static readonly (string Table, string Column, string RootName)[]
            ReferencedPathColumns =
            {
                ("WorkflowAttachments", "FilePath", "WorkflowAttachments"),
                ("SiteProjects", "CoverImagePath", "ProjectCovers")
            };

        /// <summary>أسماء الجذور الاصطناعية للملفات المرجعية الخارجية.</summary>
        public static IReadOnlyList<string> ReferencedRootNames =>
            ReferencedPathColumns.Select(c => c.RootName).Distinct().ToList();
    }
}
