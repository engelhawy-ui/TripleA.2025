using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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
            log.CreatedAt = DateTime.UtcNow;
            log.LogStatus = "مسودة";

            _context.SiteDailyLogs.Add(log);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(log.ProjectId, "DailyLogAdded", $"إضافة يومية: {log.LogDate:yyyy-MM-dd}", null, null);

            return log;
        }

        // تحديث يومية
        public async Task<SiteDailyLog> UpdateDailyLogAsync(SiteDailyLog log)
        {
            var existing = await _context.SiteDailyLogs.FindAsync(log.Id);
            if (existing == null)
                throw new Exception("اليومية غير موجودة");

            _context.Entry(existing).CurrentValues.SetValues(log);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(log.ProjectId, "DailyLogUpdated", $"تحديث يومية: {log.LogDate:yyyy-MM-dd}", null, null);

            return log;
        }

        // حذف يومية
        public async Task DeleteDailyLogAsync(int logId)
        {
            var log = await _context.SiteDailyLogs.FindAsync(logId);
            if (log == null)
                throw new Exception("اليومية غير موجودة");

            var projectId = log.ProjectId;
            _context.SiteDailyLogs.Remove(log);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(projectId, "DailyLogDeleted", $"حذف يومية: {log.LogDate:yyyy-MM-dd}", null, null);
        }

        // الحصول على يوميات المشروع
        public async Task<List<SiteDailyLog>> GetProjectDailyLogsAsync(int projectId, DateTime? startDate = null, DateTime? endDate = null)
        {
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
        public async Task<List<SiteDailyLog>> SearchDailyLogsAsync(int projectId, string? searchTerm = null, int? stageId = null)
        {
            var query = _context.SiteDailyLogs
                .Include(l => l.Stage)
                .Where(l => l.ProjectId == projectId);

            if (!string.IsNullOrEmpty(searchTerm))
            {
                query = query.Where(l =>
                    (l.WorksCompleted != null && l.WorksCompleted.Contains(searchTerm)) ||
                    (l.WorksInProgress != null && l.WorksInProgress.Contains(searchTerm)) ||
                    (l.TechnicalNotes != null && l.TechnicalNotes.Contains(searchTerm)) ||
                    (l.Problems != null && l.Problems.Contains(searchTerm)));
            }

            if (stageId.HasValue)
                query = query.Where(l => l.StageId == stageId.Value);

            return await query.OrderByDescending(l => l.LogDate).ToListAsync();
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
    }
}
