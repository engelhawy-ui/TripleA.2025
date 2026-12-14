using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteAttachmentService
    {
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

        // حذف مرفق
        public async Task DeleteAttachmentAsync(int attachmentId)
        {
            var attachment = await _context.SiteAttachments.FindAsync(attachmentId);
            if (attachment == null)
                throw new Exception("المرفق غير موجود");

            var projectId = attachment.ProjectId;

            // حذف الملف من القرص
            if (File.Exists(attachment.FilePath))
                File.Delete(attachment.FilePath);

            // حذف الصورة المصغرة
            if (!string.IsNullOrEmpty(attachment.ThumbnailPath) && File.Exists(attachment.ThumbnailPath))
                File.Delete(attachment.ThumbnailPath);

            _context.SiteAttachments.Remove(attachment);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(projectId, "AttachmentDeleted", $"حذف مرفق: {attachment.FileName}", null, null);
        }

        // التحقق من أن الملف صورة
        private bool IsImageFile(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLower();
            return extension == ".jpg" || extension == ".jpeg" || extension == ".png" || extension == ".gif" || extension == ".bmp";
        }

        // تحديد نوع الملف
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
