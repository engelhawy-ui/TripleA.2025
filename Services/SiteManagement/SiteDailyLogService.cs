using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteDailyLogService
    {
        private readonly AppDbContext _context;

        public SiteDailyLogService(AppDbContext context)
        {
            _context = context;
        }

        // إضافة يومية جديدة
        public async Task<SiteDailyLog> AddDailyLogAsync(SiteDailyLog log)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-daily-log",
                (log.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            // مراجعة النص المفرّغ قبل الحفظ إلزامية (بند 12):
            // خام بلا مراجع مؤكد لا يدخل القاعدة يوميةً.
            VoiceDailyLogLogic.RequireReviewedBeforeSave(
                log.RawTranscript, log.ReviewedTranscript,
                reviewConfirmed: log.ReviewedAtUtc.HasValue);
            log.CreatedAt = DateTime.UtcNow;
            log.UpdatedAtUtc = log.CreatedAt;
            log.SyncId ??= Guid.NewGuid().ToString();
            // المسجِّل الحقيقي دائمًا (كان يبقى فارغًا في التقارير)
            log.RecordedByUser ??= CurrentUser.LoggedInUser?.Username;
            log.LogStatus = "مسودة";

            _context.SiteDailyLogs.Add(log);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(log.ProjectId, "DailyLogAdded", $"إضافة يومية: {log.LogDate:yyyy-MM-dd}", null, null);

            return log;
        }

        // تحديث يومية
         // حذف يومية
         // الحصول على يوميات المشروع
        public async Task<List<SiteDailyLog>> GetProjectDailyLogsAsync(int projectId, DateTime? startDate = null, DateTime? endDate = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-daily-log",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            var query = _context.SiteDailyLogs
                .Include(l => l.Stage)
                .Where(l => l.ProjectId == projectId);

            if (startDate.HasValue)
                query = query.Where(l => l.LogDate >= startDate.Value);

            if (endDate.HasValue)
                query = query.Where(l => l.LogDate <= endDate.Value);

            return await query.OrderByDescending(l => l.LogDate).ToListAsync();
        }

        // البحث في اليوميات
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
    }
}
