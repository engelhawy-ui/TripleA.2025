using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>مدخلات إنشاء/تعديل سجل مستند من الواجهة.</summary>
    public sealed record DocumentExpiryInput(
        string Title,
        string Kind,
        string? OwnerLabel,
        int? EmployeeId,
        int? EngineerId,
        string? DocumentNumber,
        DateTime? IssueDate,
        DateTime? ExpiryDate,
        int AlertLeadDays,
        string? ResponsibleUsername,
        string? Notes);

    /// <summary>
    /// خدمة سجل انتهاء المستندات (بند 11): بوابات صلاحية في
    /// الخدمة لا إخفاء زر — مستندات الموظفين عرضًا بصلاحية
    /// مرفقات الموظفين وإدارةً بصلاحية إدارتها (قرار 6) فلا
    /// يتسرب عنوانها عبر صفحة أو تنبيه، ومستندات المكتب/
    /// المهندس بالعرض والإنشاء/التعديل. كل فعل حدث إلحاقي؛
    /// التجديد سجل جديد والقديم «جُدّد»؛ الإغلاق بسبب؛
    /// التأجيل بسبب وسقف؛ لا حذف.
    /// </summary>
    public sealed class DocumentExpiryService
    {
        private readonly AppDbContext _context;

        public DocumentExpiryService(AppDbContext context) =>
            _context = context;

        public static bool CanView(OfficeActor actor, DocumentExpiry document) =>
            DocumentExpiryKinds.IsEmployeeDocument(document.Kind)
            || document.EmployeeId.HasValue
                ? PermissionService.Can(
                    actor.Role, AppPermission.ViewEmployeeAttachments)
                : PermissionService.Can(actor.Role, AppPermission.View);

        /// <summary>السجلات الظاهرة للدور مرتبة بالأقرب انتهاءً (بلا تاريخ أخيرًا).</summary>
        public List<DocumentExpiry> ListVisible(OfficeActor actor)
        {
            RequireSession(actor);
            // خطة 4 مهمة 39: قراءة سجلات مديول الإدارة
            // بسياسة السجل؛ ترشيح الظهور للدور باقٍ كما هو.
            RecordAccessGate.RequireForActor(
                ShellRoutes.DocumentExpiries, "document-expiry",
                "all", AppPermission.View, actor.UserKey,
                actor.Username, actor.Role);
            return _context.DocumentExpiries.AsNoTracking()
                .ToList()
                .Where(d => CanView(actor, d))
                .OrderBy(d => d.State != DocumentExpiryStates.Active)
                .ThenBy(d => d.ExpiryDate ?? DateTime.MaxValue)
                .ThenBy(d => d.Title)
                .ToList();
        }

        public DocumentExpiry Create(
            OfficeActor actor, DocumentExpiryInput input)
        {
            RequireSession(actor);
            ValidateInput(input);
            RequireManage(actor, input.Kind, input.EmployeeId,
                AppPermission.Create);
            var document = new DocumentExpiry
            {
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username,
                State = DocumentExpiryStates.Active
            };
            Apply(document, input);
            document.LastModifiedByUsername = actor.Username;
            _context.DocumentExpiries.Add(document);
            _context.SaveChanges();
            AddEvent(document, DocumentExpiryEventTypes.Created,
                actor, null, DetailOf(document));
            _context.SaveChanges();
            return document;
        }

        public DocumentExpiry Edit(
            OfficeActor actor, int id, DocumentExpiryInput input)
        {
            RequireSession(actor);
            ValidateInput(input);
            var document = Load(id);
            if (document.State != DocumentExpiryStates.Active)
                throw new InvalidOperationException(
                    "المستند مجدَّد أو مغلق فلا يُعدَّل؛ أنشئ سجلًا جديدًا أو جدّد الساري.");
            RequireManage(actor, document.Kind, document.EmployeeId,
                AppPermission.Edit);
            RequireManage(actor, input.Kind, input.EmployeeId,
                AppPermission.Edit);
            string before = DetailOf(document);
            Apply(document, input);
            document.LastModifiedByUsername = actor.Username;
            document.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(document, DocumentExpiryEventTypes.Edited,
                actor, null, $"{before} ← {DetailOf(document)}");
            _context.SaveChanges();
            return document;
        }

        /// <summary>
        /// تجديد: سجل جديد بانتهاء جديد يشير لسابقه، والقديم
        /// ينتقل «جُدّد» في الحفظ نفسه؛ تأجيل الدورة الجديدة
        /// يبدأ من صفر. الانتهاء الجديد إلزامي وأبعد من اليوم
        /// أو مساوٍ له حتى لا يُجدَّد لمنتهٍ صامتًا.
        /// </summary>
        public DocumentExpiry Renew(
            OfficeActor actor, int id, DateTime newExpiryDate,
            DateTime? newIssueDate, string? newDocumentNumber,
            string? reason, DateTime today)
        {
            RequireSession(actor);
            var old = Load(id);
            if (old.State != DocumentExpiryStates.Active)
                throw new InvalidOperationException(
                    "لا يُجدَّد إلا مستند سارٍ؛ هذا السجل مجدَّد أو مغلق أصلًا.");
            RequireManage(actor, old.Kind, old.EmployeeId,
                AppPermission.Edit);
            if (newExpiryDate.Date < today.Date)
                throw new InvalidOperationException(
                    "تاريخ الانتهاء الجديد قبل اليوم؛ راجع تاريخ التجديد كما في المستند الجديد.");

            var renewed = new DocumentExpiry
            {
                Title = old.Title,
                Kind = old.Kind,
                OwnerLabel = old.OwnerLabel,
                EmployeeId = old.EmployeeId,
                EngineerId = old.EngineerId,
                DocumentNumber = string.IsNullOrWhiteSpace(newDocumentNumber)
                    ? old.DocumentNumber
                    : newDocumentNumber.Trim(),
                IssueDate = newIssueDate?.Date ?? today.Date,
                ExpiryDate = newExpiryDate.Date,
                AlertLeadDays = old.AlertLeadDays,
                ResponsibleUsername = old.ResponsibleUsername,
                Notes = old.Notes,
                State = DocumentExpiryStates.Active,
                RenewedFromId = old.Id,
                SnoozedTotalDays = 0,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username,
                LastModifiedByUsername = actor.Username
            };
            old.State = DocumentExpiryStates.Renewed;
            old.SnoozedUntil = null;
            old.SnoozeReason = null;
            old.LastModifiedByUsername = actor.Username;
            old.UpdatedAtUtc = DateTime.UtcNow;
            _context.DocumentExpiries.Add(renewed);
            _context.SaveChanges();
            AddEvent(old, DocumentExpiryEventTypes.Renewed, actor,
                reason, $"جُدّد إلى {newExpiryDate:yyyy-MM-dd} بسجل #{renewed.Id}");
            AddEvent(renewed, DocumentExpiryEventTypes.Created, actor,
                reason, $"تجديد للسجل #{old.Id}؛ {DetailOf(renewed)}");
            _context.SaveChanges();
            return renewed;
        }

        public DocumentExpiry Close(
            OfficeActor actor, int id, string? reason)
        {
            RequireSession(actor);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(
                    "سبب الإغلاق إلزامي — اكتب لماذا لا ينطبق المستند أو أُلغي.");
            var document = Load(id);
            if (document.State != DocumentExpiryStates.Active)
                throw new InvalidOperationException(
                    "المستند مجدَّد أو مغلق أصلًا.");
            RequireManage(actor, document.Kind, document.EmployeeId,
                AppPermission.Edit);
            document.State = DocumentExpiryStates.Closed;
            document.ClosedReason = reason.Trim();
            document.SnoozedUntil = null;
            document.SnoozeReason = null;
            document.LastModifiedByUsername = actor.Username;
            document.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(document, DocumentExpiryEventTypes.Closed,
                actor, reason.Trim(), DetailOf(document));
            _context.SaveChanges();
            return document;
        }

        /// <summary>تأجيل التنبيه بسبب وتاريخ داخل السقفين (قرار 5).</summary>
        public DocumentExpiry Snooze(
            OfficeActor actor, int id, DateTime snoozedUntil,
            string? reason, DateTime today)
        {
            RequireSession(actor);
            var document = Load(id);
            RequireManage(actor, document.Kind, document.EmployeeId,
                AppPermission.Edit);
            string? error = DocumentExpiryLogic.ValidateSnooze(
                document, snoozedUntil, reason, today, out int days);
            if (error != null)
                throw new InvalidOperationException(error);
            document.SnoozedUntil = snoozedUntil.Date;
            document.SnoozeReason = reason!.Trim();
            document.SnoozedByUsername = actor.Username;
            document.SnoozedTotalDays += days;
            document.LastModifiedByUsername = actor.Username;
            document.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(document, DocumentExpiryEventTypes.Snoozed,
                actor, reason.Trim(),
                $"مؤجل حتى {snoozedUntil:yyyy-MM-dd} ({days} يوم؛ " +
                $"المجموع {document.SnoozedTotalDays}/" +
                $"{DocumentExpiryLogic.MaxSnoozeTotalDays})");
            _context.SaveChanges();
            return document;
        }

        public DocumentExpiry ClearSnooze(OfficeActor actor, int id)
        {
            RequireSession(actor);
            var document = Load(id);
            RequireManage(actor, document.Kind, document.EmployeeId,
                AppPermission.Edit);
            document.SnoozedUntil = null;
            document.SnoozeReason = null;
            document.SnoozedByUsername = null;
            document.LastModifiedByUsername = actor.Username;
            document.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(document, DocumentExpiryEventTypes.SnoozeCleared,
                actor, null, DetailOf(document));
            _context.SaveChanges();
            return document;
        }

        public List<DocumentExpiryEvent> History(
            OfficeActor actor, int id)
        {
            RequireSession(actor);
            RecordAccessGate.RequireForActor(
                ShellRoutes.DocumentExpiries, "document-expiry",
                id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                AppPermission.View, actor.UserKey,
                actor.Username, actor.Role);
            var document = Load(id);
            if (!CanView(actor, document))
                throw new PermissionDeniedException(
                    AppPermission.ViewEmployeeAttachments,
                    PermissionService.DeniedMessage(
                        actor.Role,
                        AppPermission.ViewEmployeeAttachments));
            return _context.DocumentExpiryEvents.AsNoTracking()
                .Where(e => e.DocumentExpiryId == id)
                .OrderBy(e => e.OccurredAtUtc)
                .ToList();
        }

        private DocumentExpiry Load(int id) =>
            _context.DocumentExpiries.FirstOrDefault(d => d.Id == id)
            ?? throw new InvalidOperationException(
                "سجل المستند غير موجود؛ حدّث القائمة وحاول ثانية.");

        private void AddEvent(DocumentExpiry document, string type,
            OfficeActor actor, string? reason, string? detail) =>
            _context.DocumentExpiryEvents.Add(new DocumentExpiryEvent
            {
                DocumentExpiryId = document.Id,
                EventType = type,
                OccurredAtUtc = DateTime.UtcNow,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = string.IsNullOrWhiteSpace(reason)
                    ? null : reason.Trim(),
                Detail = detail
            });

        private static string DetailOf(DocumentExpiry d) =>
            $"{d.Kind}: {d.Title}؛ الانتهاء " +
            (d.ExpiryDate.HasValue
                ? d.ExpiryDate.Value.ToString("yyyy-MM-dd")
                : "بلا تاريخ") +
            $"؛ مدة التنبيه {d.AlertLeadDays} يوم";

        private static void Apply(
            DocumentExpiry document, DocumentExpiryInput input)
        {
            document.Title = input.Title.Trim();
            document.Kind = input.Kind;
            document.OwnerLabel = TrimOrNull(input.OwnerLabel);
            document.EmployeeId = input.EmployeeId;
            document.EngineerId = input.EngineerId;
            document.DocumentNumber = TrimOrNull(input.DocumentNumber);
            document.IssueDate = input.IssueDate?.Date;
            document.ExpiryDate = input.ExpiryDate?.Date;
            document.AlertLeadDays = DocumentExpiryLogic.NormalizeLeadDays(
                input.AlertLeadDays,
                DocumentExpiryLogic.DefaultLeadDaysFor(input.Kind));
            document.ResponsibleUsername =
                TrimOrNull(input.ResponsibleUsername);
            document.Notes = TrimOrNull(input.Notes);
            document.UpdatedAtUtc = DateTime.UtcNow;
        }

        private static void ValidateInput(DocumentExpiryInput input)
        {
            if (string.IsNullOrWhiteSpace(input.Title))
                throw new InvalidOperationException(
                    "عنوان المستند مطلوب.");
            if (!DocumentExpiryKinds.All.Contains(input.Kind))
                throw new InvalidOperationException(
                    "نوع المستند غير معروف؛ اختر من القائمة.");
            if (DocumentExpiryKinds.IsEmployeeDocument(input.Kind)
                && !input.EmployeeId.HasValue)
                throw new InvalidOperationException(
                    "بطاقة الموظف تحتاج اختيار الموظف صاحبها.");
            if (input.EmployeeId.HasValue && input.EngineerId.HasValue)
                throw new InvalidOperationException(
                    "ارتباط واحد فقط: موظف أو مهندس، لا الاثنان.");
            if (input.IssueDate.HasValue && input.ExpiryDate.HasValue
                && input.ExpiryDate.Value.Date < input.IssueDate.Value.Date)
                throw new InvalidOperationException(
                    "تاريخ الانتهاء قبل تاريخ الإصدار؛ راجع التاريخين كما في المستند.");
        }

        private static void RequireSession(OfficeActor actor)
        {
            if (!actor.HasSession)
                throw new InvalidOperationException(
                    "يلزم تسجيل الدخول أولًا قبل إدارة مستندات الانتهاء.");
        }

        private static void RequireManage(OfficeActor actor, string? kind,
            int? employeeId, AppPermission general)
        {
            bool employee = DocumentExpiryKinds.IsEmployeeDocument(kind)
                || employeeId.HasValue;
            var needed = employee
                ? AppPermission.ManageEmployeeAttachments
                : general;
            // الإنشاء العام يحتاج Create والتعديل Edit؛ إدارة
            // مرفقات الموظفين وحدها تكفي لموظفها كما في صفحته.
            bool allowed = employee
                ? PermissionService.Can(actor.Role, needed)
                : PermissionService.Can(actor.Role, needed)
                  && PermissionService.Can(actor.Role, AppPermission.Edit);
            if (!allowed)
                throw new PermissionDeniedException(
                    needed,
                    PermissionService.DeniedMessage(actor.Role, needed));
            // خطة 4 مهمة 39: سجل المستند مديول الإدارة
            // بسياسة صلاحية السجل (تعطيل المديول يرفضه).
            RecordAccessGate.RequireForActor(
                ShellRoutes.DocumentExpiries, "document-expiry",
                "record", needed, actor.UserKey,
                actor.Username, actor.Role);
        }

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
