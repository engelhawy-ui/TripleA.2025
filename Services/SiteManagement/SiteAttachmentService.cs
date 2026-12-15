using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>خطأ مرفق موقع برسالة عربية جاهزة للعرض على المستخدم.</summary>
    public sealed class SiteAttachmentException : InvalidOperationException
    {
        public SiteAttachmentException(string message) : base(message) { }
    }

    public class SiteAttachmentService
    {
        // قائمة بيضاء واحدة للمرفقات كلها: نفس قائمة مرفقات
        // الموظفين (صور/PDF/مستندات مكتبية آمنة) يعاد استخدامها
        // هنا رفعًا وفتحًا لا تُنسخ، فلا تتباعد القائمتان مع الوقت.
        // التنفيذيات والسكربتات والماكرو والروابط والأرشيفات
        // وHTML/SVG مرفوضة رفعًا، ومرفق قديم خارج القائمة لا
        // يُفتح بـUseShellExecute أبدًا — تنزيل فقط بعد تحذير صريح
        // (انظر SiteProjectDetailsWindow.OpenAttachmentButton_Click).
        // الامتداد الأخير الفعلي هو الحاكم بعد تجريد النقاط
        // والمسافات الأخيرة («عقد.pdf.exe» و«عقد.exe.» تنفيذيان).
        public static bool IsAllowedAttachment(string? fileName) =>
            EmployeeAttachmentService.IsAllowedAttachment(fileName);

        public static bool IsSafeToOpen(string? fileName) =>
            EmployeeAttachmentService.IsSafeToOpen(fileName);

        /// <summary>رسالة رفض عربية لملف موقع خارج القائمة البيضاء.</summary>
        public static string DisallowedAttachmentMessage(string? fileName) =>
            $"الملف «{Path.GetFileName(fileName ?? string.Empty)}» غير مسموح كمرفق موقع. " +
            "المسموح: صور (JPG/PNG) وPDF ومستندات مكتبية آمنة " +
            "(Word/Excel/PowerPoint/نصي) فقط — الملفات التنفيذية " +
            "والسكربتات وملفات الماكرو والروابط والأرشيفات " +
            "وصفحات HTML وSVG مرفوضة حمايةً للجهاز.";

        // اسم آمن للتخزين والعرض: اسم الملف وحده بلا أي مسار،
        // بلا أحرف غير صالحة في أسماء ويندوز (منها «:» حتى لا
        // يتحول الاسم لتدفق NTFS بديل) وبلا أحرف تحكم باتجاه
        // النص تخدع العين في الامتداد، وبلا نقاط/مسافات أخيرة
        // يجردها ويندوز عند الفتح فيختلف الامتداد المفحوص عن
        // الامتداد المنفَّذ فعليًا.
        private static string NormalizeFileName(string? fileName)
        {
            string name = Path.GetFileName((fileName ?? string.Empty).Trim());
            var chars = name.Where(c =>
                c >= ' ' &&
                c is not ('<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*') &&
                c is not ('\u200E' or '\u200F' or '\u202A' or '\u202B' or
                          '\u202C' or '\u202D' or '\u202E' or
                          '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\uFEFF'))
                .ToArray();
            return new string(chars).Trim().TrimEnd('.', ' ');
        }

        private readonly AppDbContext _context;
        private readonly string _baseAttachmentsPath;

        public SiteAttachmentService(AppDbContext context)
        {
            _context = context;
            // مسار المرفقات: AppData/Attachments/Site_{ProjectCode}/
            var appDataPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SimpleAccountingApp",
                "Attachments"
            );
            _baseAttachmentsPath = appDataPath;
        }

        // إضافة مرفق
        public async Task<SiteAttachment> AddAttachmentAsync(SiteAttachment attachment, byte[] fileData)
        {
            // القائمة البيضاء أولًا قبل أي أثر جانبي (قرص/قاعدة):
            // الاسم يُطبَّع ثم يُفحص امتداده الفعلي، فلا يُكتب ملف
            // تنفيذي/سكربت/أرشيف على القرص أصلًا مهما كان مصدر
            // الاستدعاء (نافذة الإضافة أو غيرها).
            attachment.FileName = NormalizeFileName(attachment.FileName);
            if (!IsAllowedAttachment(attachment.FileName))
                throw new SiteAttachmentException(
                    DisallowedAttachmentMessage(attachment.FileName));

            // إنشاء مسار المشروع
            var project = await _context.SiteProjects.FindAsync(attachment.ProjectId);
            if (project == null)
                throw new Exception("المشروع غير موجود");

            var projectFolder = Path.Combine(_baseAttachmentsPath, $"Site_{project.ProjectCode}");
            if (!Directory.Exists(projectFolder))
                Directory.CreateDirectory(projectFolder);

            // حفظ الملف
            var fileName = $"{Guid.NewGuid()}_{attachment.FileName}";
            var filePath = Path.Combine(projectFolder, fileName);
            await File.WriteAllBytesAsync(filePath, fileData);

            // تحديد نوع الملف
            attachment.FileType = GetFileType(attachment.FileName);

            // حفظ الصورة المصغرة إذا كانت صورة
            string? thumbnailPath = null;
            if (IsImageFile(attachment.FileName))
            {
                thumbnailPath = await CreateThumbnailAsync(filePath, projectFolder);
            }

            attachment.FilePath = filePath;
            attachment.ThumbnailPath = thumbnailPath;
            attachment.FileSizeBytes = fileData.Length;
            attachment.UploadedAt = DateTime.UtcNow;

            _context.SiteAttachments.Add(attachment);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(attachment.ProjectId, "AttachmentAdded", $"إضافة مرفق: {attachment.FileName}", null, null);

            return attachment;
        }

        // الحصول على مرفق
        public async Task<SiteAttachment?> GetAttachmentAsync(int attachmentId)
        {
            return await _context.SiteAttachments.FindAsync(attachmentId);
        }

        // الحصول على مرفقات المشروع
        public async Task<List<SiteAttachment>> GetProjectAttachmentsAsync(int projectId)
        {
            return await _context.SiteAttachments
                .Where(a => a.ProjectId == projectId)
                .OrderByDescending(a => a.UploadedAt)
                .ToListAsync();
        }

        // الحصول على مرفقات المرحلة
        public async Task<List<SiteAttachment>> GetStageAttachmentsAsync(int stageId)
        {
            return await _context.SiteAttachments
                .Where(a => a.StageId == stageId)
                .OrderByDescending(a => a.UploadedAt)
                .ToListAsync();
        }

        // حذف مرفق: فحص صلاحية الحذف قبل أي أثر جانبي إطلاقًا —
        // كان الملف ومصغرته يُحذفان من القرص أولًا ثم يرفض حارس
        // الحفظ المركزي حذف الصف لغير المدير، فيبقى صف يشير لملف
        // مفقود. الفحص الخدمي يرفض مستخدمًا مسجلًا بلا Delete
        // (محاسب/موظف/عارض) برسالة عربية قبل لمس القرص أو القاعدة.
        public async Task DeleteAttachmentAsync(int attachmentId)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Delete))
                throw new PermissionDeniedException(
                    AppPermission.Delete,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Delete));

            var attachment = await _context.SiteAttachments.FindAsync(attachmentId);
            if (attachment == null)
                throw new Exception("المرفق غير موجود");

            var projectId = attachment.ProjectId;
            string? filePath = attachment.FilePath;
            string? thumbnailPath = attachment.ThumbnailPath;

            // حذف الصف وحفظه أولًا: إن فشل الحفظ بقي الملف ومصغرته
            // سليمين مع صفهما، وإن نجح فبقاء ملف يتيم عند تعذر
            // حذفه أهون من صف يشير لملف محذوف.
            _context.SiteAttachments.Remove(attachment);
            await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                File.Delete(filePath);

            if (!string.IsNullOrEmpty(thumbnailPath) && File.Exists(thumbnailPath))
                File.Delete(thumbnailPath);

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(projectId, "AttachmentDeleted", $"حذف مرفق: {attachment.FileName}", null, null);
        }

        // التحقق من أن الملف صورة
        private bool IsImageFile(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLower();
            return extension == ".jpg" || extension == ".jpeg" || extension == ".png" || extension == ".gif" || extension == ".bmp";
        }

        // تحديد نوع الملف (أنواع الأرشيف/الفيديو/الصوت تصنيف
        // لمرفقات قديمة فقط عبر UpdateExistingFileTypesAsync —
        // الرفع الجديد يرفضها بالقائمة البيضاء أعلاه)
        private string GetFileType(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLower();
            
            // صور
            if (extension == ".jpg" || extension == ".jpeg" || extension == ".png" || extension == ".gif" || extension == ".bmp")
                return "image";
            
            // مستندات Word
            if (extension == ".doc" || extension == ".docx")
                return "document";
            
            // مستندات Excel
            if (extension == ".xls" || extension == ".xlsx")
                return "spreadsheet";
            
            // ملفات PDF
            if (extension == ".pdf")
                return "pdf";
            
            // ملفات نصية
            if (extension == ".txt")
                return "text";
            
            // ملفات مضغوطة
            if (extension == ".zip" || extension == ".rar" || extension == ".7z")
                return "archive";
            
            // ملفات فيديو
            if (extension == ".mp4" || extension == ".avi" || extension == ".mov" || extension == ".wmv")
                return "video";
            
            // ملفات صوتية
            if (extension == ".mp3" || extension == ".wav" || extension == ".ogg")
                return "audio";
            
            // افتراضي
            return "other";
        }

        // إنشاء صورة مصغرة حقيقية مصغّرة الأبعاد (كانت نسخة كاملة
        // الحجم من الأصل باسم _thumb فتضاعف حجم المرفقات والنسخ
        // الشامل). التصغير بأدوات WPF المدمجة عبر
        // EmployeeAttachmentService.CreateThumbnailBytes، والناتج
        // JPEG دائمًا فيحمل امتداد .jpg بصدق. تعذر فك الترميز =
        // لا مصغرة (null) بدل مصغرة كاذبة.
        private async Task<string?> CreateThumbnailAsync(string originalPath, string folderPath)
        {
            try
            {
                byte[] original = await File.ReadAllBytesAsync(originalPath);
                byte[]? thumbnail = await Task.Run(() =>
                    EmployeeAttachmentService.CreateThumbnailBytes(original));
                if (thumbnail is not { Length: > 0 })
                    return null;

                var originalFileName = Path.GetFileNameWithoutExtension(originalPath);
                var thumbnailPath = Path.Combine(folderPath, $"{originalFileName}_thumb.jpg");
                await File.WriteAllBytesAsync(thumbnailPath, thumbnail);
                return thumbnailPath;
            }
            catch
            {
                return null;
            }
        }

        // إضافة سجل تدقيق
        private async Task AddAuditLogAsync(int projectId, string eventType, string description, string? oldValue, string? newValue)
        {
            var log = new SiteAuditLog
            {
                ProjectId = projectId,
                EventType = eventType,
                Description = description,
                OldValue = oldValue,
                NewValue = newValue,
                PerformedAt = DateTime.UtcNow
            };

            _context.SiteAuditLogs.Add(log);
            await _context.SaveChangesAsync();
        }

        // تحديث أنواع الملفات الموجودة (للمرفقات التي تمت إضافتها قبل هذا التحديث)
        public async Task UpdateExistingFileTypesAsync()
        {
            var attachmentsWithoutType = await _context.SiteAttachments
                .Where(a => string.IsNullOrEmpty(a.FileType))
                .ToListAsync();

            foreach (var attachment in attachmentsWithoutType)
            {
                attachment.FileType = GetFileType(attachment.FileName);
            }

            await _context.SaveChangesAsync();
        }
    }
}
