using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteProjectService
    {
        private readonly AppDbContext _context;

        public SiteProjectService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// إسقاط قائمة المشروعات (بند 20): حقول البطاقة/البحث فقط،
        /// بلا مراحل أو مرفقات أو يوميات وبلا كيانات عميل/مهندس
        /// كاملة، وبلا تتبع حتى لا تُحفظ حالة عرض مشتقة بالصدفة.
        /// التفاصيل الكاملة تبقى في GetProjectByIdAsync لمشروع واحد.
        /// </summary>
        // archived: true = المؤرشفة فقط، false = غير المؤرشفة فقط،
        // null = الاثنان معًا (خيار «إظهار المؤرشفة» في القائمة)
        private IQueryable<SiteProject> ProjectListQuery(bool? archived)
        {
            var query = _context.SiteProjects.AsNoTracking();
            if (archived.HasValue)
                query = query.Where(p => p.IsArchived == archived.Value);
            return query.Select(p => new SiteProject
            {
                Id = p.Id,
                ProjectCode = p.ProjectCode,
                ProjectName = p.ProjectName,
                ClientId = p.ClientId,
                PhoneNumber = p.PhoneNumber,
                SiteAddress = p.SiteAddress,
                PieceNumber = p.PieceNumber,
                ProjectTypeId = p.ProjectTypeId,
                PlannedEndDate = p.PlannedEndDate,
                ResponsibleEngineerId = p.ResponsibleEngineerId,
                CoverImagePath = p.CoverImagePath,
                Status = p.Status,
                ProgressPercentage = p.ProgressPercentage,
                CreatedAt = p.CreatedAt,
                ArchivedAt = p.ArchivedAt,
                IsArchived = p.IsArchived,
                Client = new Client { ID = p.Client.ID, OwnerName = p.Client.OwnerName },
                ProjectType = new SiteProjectType
                {
                    Id = p.ProjectType.Id,
                    TypeName = p.ProjectType.TypeName
                },
                ResponsibleEngineer = p.ResponsibleEngineer == null
                    ? null
                    : new Engineer
                    {
                        Id = p.ResponsibleEngineer.Id,
                        Name = p.ResponsibleEngineer.Name
                    }
            });
        }

        // الحصول على جميع المواقع (إسقاط قائمة)
        public async Task<List<SiteProject>> GetAllProjectsAsync() =>
            await ProjectListQuery(archived: false)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

        /// <summary>المشروعات المؤرشفة بنفس إسقاط القائمة الخفيف.</summary>
        public async Task<List<SiteProject>> GetArchivedProjectsAsync() =>
            await ProjectListQuery(archived: true)
                .OrderByDescending(p => p.ArchivedAt)
                .ToListAsync();

        /// <summary>
        /// حالة العرض المشتقة من عدّادات حالات المراحل: قيد
        /// التنفيذ، ثم متوقفة، ثم كلها مكتملة، ثم بعضها مكتمل
        /// (بدأ العمل ولو بين مرحلتين — كان يظهر «لم تبدأ» رغم
        /// تقدم فعلي كـ92.8%)، وإلا لم تبدأ. بلا مراحل تبقى
        /// الحالة المخزنة كما هي. تُستخدم في القائمة ونافذة
        /// التفاصيل معًا فلا تتناقض الحالتان.
        /// </summary>
        public static string DeriveDisplayStatus(
            int stageCount, int inProgress, int stopped, int completed, string storedStatus)
        {
            if (stageCount <= 0) return storedStatus;
            if (inProgress > 0) return "قيد التنفيذ";
            if (stopped > 0) return "متوقفة";
            if (completed >= stageCount) return "مكتملة";
            if (completed > 0) return "قيد التنفيذ";
            return storedStatus == "متوقفة" ? "متوقفة" : "لم تبدأ";
        }

        // الحصول على موقع بالمعرف
        public async Task<SiteProject?> GetProjectByIdAsync(int id)
        {
            return await _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ProjectType)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.Stages)
                    .ThenInclude(s => s.ResponsibleEngineer)
                .Include(p => p.Stages)
                    .ThenInclude(s => s.Pauses)
                .Include(p => p.DailyLogs)
                .Include(p => p.Attachments)
                .Include(p => p.Notes)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        // إنشاء موقع جديد
        public async Task<SiteProject> CreateProjectAsync(SiteProject project)
        {
            // إنشاء كود المشروع
            project.ProjectCode = await GenerateProjectCodeAsync();
            project.CreatedAt = DateTime.UtcNow;
            project.Status = "لم تبدأ";
            project.ProgressPercentage = 0m;

            _context.SiteProjects.Add(project);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(project.Id, "ProjectCreated", "إنشاء مشروع جديد", null, null);

            return project;
        }

        // تحديث موقع
        public async Task<SiteProject> UpdateProjectAsync(SiteProject project)
        {
            var existing = await _context.SiteProjects.FindAsync(project.Id);
            if (existing == null)
                throw new Exception("الموقع غير موجود");

            project.UpdatedAt = DateTime.UtcNow;
            _context.Entry(existing).CurrentValues.SetValues(project);
            await _context.SaveChangesAsync();

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(project.Id, "ProjectUpdated", "تحديث بيانات المشروع", null, null);

            return project;
        }

        // أرشفة موقع
        public async Task ArchiveProjectAsync(int projectId)
        {
            var project = await _context.SiteProjects.FindAsync(projectId);
            if (project == null)
                throw new Exception("الموقع غير موجود");

            project.IsArchived = true;
            project.ArchivedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await AddAuditLogAsync(projectId, "ProjectArchived", "أرشفة المشروع", null, null);
        }

        // الحصول على إحصائيات المواقع: عدّادات SQL مجمعة (بند 20)
        // بدل تحميل كل المشروعات لحساب خمسة أرقام.
        public async Task<Dictionary<string, int>> GetProjectStatisticsAsync()
        {
            var byStatus = await _context.SiteProjects
                .AsNoTracking()
                .Where(p => !p.IsArchived)
                .GroupBy(p => p.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();
            int CountOf(string status) =>
                byStatus.FirstOrDefault(x => x.Status == status)?.Count ?? 0;
            var now = DateTime.UtcNow;
            int delayed = await _context.SiteProjects
                .AsNoTracking()
                .CountAsync(p => !p.IsArchived
                                 && p.PlannedEndDate.HasValue
                                 && p.PlannedEndDate.Value < now
                                 && p.Status != "مكتملة");

            return new Dictionary<string, int>
            {
                ["Total"] = byStatus.Sum(x => x.Count),
                ["InProgress"] = CountOf("قيد التنفيذ"),
                ["Stopped"] = CountOf("متوقفة"),
                ["Delayed"] = delayed,
                ["Completed"] = CountOf("مكتملة")
            };
        }

        // البحث في المواقع: فلاتر SQL + بحث نصي مطبّع على إسقاط
        // حقول البحث ثم إسقاط القائمة، وحالة
        // العرض من تجميع عدّادات المراحل لا من تحميلها كلها.
        // includeArchived (خيار «إظهار المؤرشفة»): المؤرشفة تدخل
        // بنفس فلاتر البحث/النوع/المهندس/العميل، لا تُلحق بلا فلتر.
        public async Task<List<SiteProject>> SearchProjectsAsync(string searchTerm, int? typeId = null, int? engineerId = null, int? clientId = null, bool includeArchived = false)
        {
            var idsQuery = _context.SiteProjects
                .AsNoTracking();
            if (!includeArchived)
                idsQuery = idsQuery.Where(p => !p.IsArchived);

            if (typeId.HasValue)
                idsQuery = idsQuery.Where(p => p.ProjectTypeId == typeId.Value);

            if (engineerId.HasValue)
                idsQuery = idsQuery.Where(p => p.ResponsibleEngineerId == engineerId.Value);

            if (clientId.HasValue)
                idsQuery = idsQuery.Where(p => p.ClientId == clientId.Value);

            // البحث النصي بمطابقة البحث الشامل الموحدة (تطبيع عربي
            // على الطرفين) على إسقاط حقول البحث فقط في الذاكرة؛
            // التطبيع لا يُترجم إلى SQL وعدد المواقع صغير.
            var candidates = await idsQuery
                .Select(p => new
                {
                    p.Id, p.ProjectName, p.ProjectCode,
                    ClientName = p.Client.OwnerName,
                    p.SiteAddress, p.PhoneNumber, p.PieceNumber
                })
                .ToListAsync();
            var ids = candidates
                .Where(p => GlobalSearchService.MatchesListQuery(
                    new[]
                    {
                        p.ProjectName, p.ProjectCode, p.ClientName,
                        p.SiteAddress, p.PhoneNumber, p.PieceNumber
                    },
                    searchTerm))
                .Select(p => p.Id)
                .ToList();
            if (ids.Count == 0)
                return new List<SiteProject>();

            var projects = await ProjectListQuery(
                    archived: includeArchived ? (bool?)null : false)
                .Where(p => ids.Contains(p.Id))
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            var stageCounts = await _context.SiteProjectStages
                .AsNoTracking()
                .Where(stage => ids.Contains(stage.ProjectId))
                .GroupBy(stage => stage.ProjectId)
                .Select(g => new
                {
                    ProjectId = g.Key,
                    Total = g.Count(),
                    InProgress = g.Count(stage => stage.Status == "قيد التنفيذ"),
                    Stopped = g.Count(stage => stage.Status == "متوقفة"),
                    Completed = g.Count(stage => stage.Status == "مكتملة")
                })
                .ToDictionaryAsync(x => x.ProjectId);

            foreach (var project in projects)
            {
                if (stageCounts.TryGetValue(project.Id, out var counts))
                    project.Status = DeriveDisplayStatus(
                        counts.Total, counts.InProgress, counts.Stopped,
                        counts.Completed, project.Status);
            }

            return projects;
        }

        // توليد كود المشروع
        private async Task<string> GenerateProjectCodeAsync()
        {
            var lastProject = await _context.SiteProjects
                .AsNoTracking()
                .OrderByDescending(p => p.Id)
                .Select(p => new { p.Id, p.ProjectCode })
                .FirstOrDefaultAsync();

            if (lastProject == null)
                return "PRJ001";

            var lastCode = lastProject.ProjectCode;
            var numberPart = lastCode.Substring(3);
            if (int.TryParse(numberPart, out int number))
            {
                return $"PRJ{number + 1:D3}";
            }

            return $"PRJ{lastProject.Id + 1:D3}";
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
