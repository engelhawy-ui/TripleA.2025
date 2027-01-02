using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>رفض قاعدة عمل في بند تسليم برسالة عربية جاهزة للعرض.</summary>
    public class SnagException : InvalidOperationException
    {
        public SnagException(string message) : base(message) { }
    }

    /// <summary>
    /// توليد تقرير تسليم بوجود مانع مفتوح بلا سبب تجاوز: الواجهة
    /// تعرض التحذير وتطلب السبب ثم تعيد المحاولة به موثقًا.
    /// </summary>
    public sealed class SnagBlockerOverrideRequiredException : SnagException
    {
        public int BlockersOpen { get; }
        public SnagBlockerOverrideRequiredException(int blockersOpen)
            : base(SnagLogic.BlockerWarning(blockersOpen) ?? string.Empty)
            => BlockersOpen = blockersOpen;
    }

    /// <summary>فاعل إجراء التسليم من جلسة المستخدم — بالمفتاح لا بالاسم.</summary>
    public sealed record SnagActor(int? UserKey, string? Username, UserRole? Role)
    {
        public static SnagActor FromSession()
        {
            var user = CurrentUser.LoggedInUser;
            return new SnagActor(user?.Id, user?.Username, user?.Role);
        }
    }

    /// <summary>مدخلات إنشاء/تعديل بند تسليم.</summary>
    public sealed class SnagInput
    {
        public int ProjectId { get; set; }
        public int? StageId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public string? RequiredRepair { get; set; }
        public string Location { get; set; } = string.Empty;
        public string Trade { get; set; } = string.Empty;
        public string Kind { get; set; } = SnagKinds.Defect;
        public string Severity { get; set; } = SnagSeverities.Major;
        public string RoundType { get; set; } = SnagRoundTypes.Internal;
        public DateTime? RoundDate { get; set; }
        public int? ResponsibleContractorId { get; set; }
        public string? AssignedTo { get; set; }
        /// <summary>موعد يدوي دائمًا — لا افتراضي مخترع.</summary>
        public DateTime? DueDate { get; set; }
        /// <summary>الظهور للعميل قرار صريح إلزامي، لا افتراضي صامت.</summary>
        public bool IsClientVisible { get; set; }
        public bool VisibilityConfirmed { get; set; }
    }

    /// <summary>بند تسليم بحالته المشتقة ومرفقاته للعرض والتقرير.</summary>
    public sealed class SnagListItem
    {
        public required SiteNote Note { get; init; }
        public required DerivedSnagState Derived { get; init; }
        public string? ContractorName { get; init; }
        public IReadOnlyList<SiteAttachment> Attachments { get; init; } =
            Array.Empty<SiteAttachment>();

        /// <summary>
        /// رقم العرض: لاحقة عند تكرار الرقم بعد مزامنة جهازين
        /// رصدا معًا (S-001 ثم S-001/2) — بلا قيد فريد وبلا
        /// رفض مزامنة، والهوية الحاكمة تبقى صف البند وأحداثه.
        /// </summary>
        public string DisplayNumber { get; init; } = string.Empty;
        public bool IsDuplicateNumber { get; init; }
        public string NumberText => DisplayNumber.Length > 0
            ? DisplayNumber
            : Note.SnagNumber.HasValue
                ? $"S-{Note.SnagNumber.Value:000}" : "S-؟";
        public string State => Derived.State;
        public bool IsOverdue => SnagLogic.IsOverdue(
            Derived.State, Note.DueDate, DateTime.Today);
        public string ResponsibleText =>
            ContractorName ?? Note.AssignedTo ?? "غير محدد";
        public string VisibilityText => Note.IsClientVisible
            ? "ظاهر للعميل" : "داخلي";
        public string SummaryLine =>
            $"{NumberText} — {Note.Title} | {Note.SnagLocation} | " +
            $"{Note.SnagTrade} | {Note.SnagSeverity} | {State}" +
            (IsOverdue ? " | متأخر" : string.Empty) +
            (IsDuplicateNumber
                ? " | ⚠ رقم مكرر بعد المزامنة" : string.Empty) +
            (Derived.ClosureWasExceptional
                ? " | اعتماد إغلاق استثنائي" : string.Empty);
    }

    /// <summary>
    /// خدمة ملاحظات التسليم (بند 10): إنشاء وانتقالات حالة
    /// بأحداث GUID إلحاقية، صلاحية اعتماد إغلاق ومنع اعتماد
    /// ذات بالمفتاح مع استثناء موثق لمكتب الشخص الواحد، دليل
    /// صورة بعد/مستند بحسب الخطورة والنوع، فصل للعميل/داخلي
    /// بفلتر خدمة، وتقرير PDF مكتمل يُحفظ داخل القاعدة فيسافر
    /// مع المزامنة بينما الصور ملفات محلية (قرار المستخدم).
    /// لا أثر مالي: لا خصم ولا إفراج تلقائي من هنا.
    /// </summary>
    public sealed class SnagService
    {
        private readonly AppDbContext _context;

        public SnagService(AppDbContext context) => _context = context;

        // ---------- إنشاء وتعديل ----------

        public async Task<SiteNote> CreateAsync(SnagInput input, SnagActor actor)
        {
            Require(actor, AppPermission.Create);
            ValidateInput(input);
            await ValidateReferencesAsync(input);

            int floor = (await _context.SiteNotes
                .Where(n => n.ProjectId == input.ProjectId && n.IsSnag)
                .Select(n => n.SnagNumber)
                .ToListAsync())
                .Where(n => n.HasValue)
                .Select(n => n!.Value)
                .DefaultIfEmpty(0)
                .Max() + 1;
            int nextNumber = checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, 0,
                    $"legacy:snag:project:{input.ProjectId}",
                    0, floor));

            var note = new SiteNote
            {
                ProjectId = input.ProjectId,
                StageId = input.StageId,
                Title = input.Title.Trim(),
                Details = input.Details.Trim(),
                RequiredRepair = TrimOrNull(input.RequiredRepair),
                // التصنيف العام يبقى كما هو — علامة التسليم منفصلة
                Category = SiteNoteCategories.General,
                Status = "مفتوحة",
                Priority = input.Severity == SnagSeverities.Blocker
                    ? "عاجلة" : input.Severity == SnagSeverities.Major
                        ? "عالية" : "عادية",
                IsClientVisible = input.IsClientVisible,
                AssignedTo = TrimOrNull(input.AssignedTo),
                DueDate = input.DueDate,
                CreatedAt = DateTime.UtcNow,
                CreatedByUser = actor.Username,
                CreatedByUserKey = actor.UserKey,
                IsSnag = true,
                SnagNumber = nextNumber,
                SnagState = SnagStates.Open,
                SnagKind = input.Kind,
                SnagSeverity = input.Severity,
                SnagLocation = input.Location.Trim(),
                SnagTrade = input.Trade.Trim(),
                SnagRoundType = input.RoundType,
                SnagRoundDate = input.RoundDate
            };
            _context.SiteNotes.Add(note);
            _context.SiteNoteEvents.Add(new SiteNoteEvent
            {
                Note = note,
                ProjectId = input.ProjectId,
                EventType = SiteNoteEventTypes.Created,
                FromState = null,
                ToState = SnagStates.Open,
                OccurredAtUtc = DateTime.UtcNow,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = $"رصد في جولة {input.RoundType}" +
                         (input.IsClientVisible
                             ? " — ظاهر للعميل" : " — داخلي لا يظهر للعميل"),
                MachineName = Environment.MachineName
            });
            await _context.SaveChangesAsync();
            return note;
        }

        /// <summary>
        /// تعديل بيانات البند الوصفية فقط — الحالة والظهور لهما
        /// مساراهما الموثقان، فلا يتسلل تغيير حالة من نموذج تعديل.
        /// </summary>
        public async Task EditFieldsAsync(
            int noteId, SnagInput input, SnagActor actor)
        {
            Require(actor, AppPermission.Edit);
            ValidateInput(input, visibilityRequired: false);
            var note = await LoadSnagAsync(noteId);
            await ValidateReferencesAsync(input);
            var derived = await DeriveAsync(note);
            if (derived.State is SnagStates.ClosedApproved
                    or SnagStates.NotDefect
                && (note.SnagSeverity != input.Severity
                    || note.SnagKind != input.Kind))
                throw new SnagException(
                    "لا تتغير خطورة أو نوع بند مغلق؛ أعد فتحه أولًا بسبب موثق إن لزم التصحيح.");

            var changed = new List<string>();
            void Set<T>(string label, T current, T next, Action<T> apply)
            {
                if (!EqualityComparer<T>.Default.Equals(current, next))
                {
                    changed.Add(label);
                    apply(next);
                }
            }
            Set("العنوان", note.Title, input.Title.Trim(), v => note.Title = v);
            Set("الوصف", note.Details, input.Details.Trim(), v => note.Details = v);
            Set("الإصلاح المطلوب", note.RequiredRepair,
                TrimOrNull(input.RequiredRepair), v => note.RequiredRepair = v);
            Set("الموقع", note.SnagLocation, input.Location.Trim(),
                v => note.SnagLocation = v);
            Set("الحرفة", note.SnagTrade, input.Trade.Trim(), v => note.SnagTrade = v);
            Set("النوع", note.SnagKind, input.Kind, v => note.SnagKind = v);
            Set("الخطورة", note.SnagSeverity, input.Severity,
                v => note.SnagSeverity = v);
            Set("الجولة", note.SnagRoundType, input.RoundType,
                v => note.SnagRoundType = v);
            Set("تاريخ الجولة", note.SnagRoundDate, input.RoundDate,
                v => note.SnagRoundDate = v);
            Set("المسؤول المقاول", note.ResponsibleContractorId,
                input.ResponsibleContractorId,
                v => note.ResponsibleContractorId = v);
            Set("المسؤول النصي", note.AssignedTo, TrimOrNull(input.AssignedTo),
                v => note.AssignedTo = v);
            Set("الموعد", note.DueDate, input.DueDate, v => note.DueDate = v);
            Set("المرحلة", note.StageId, input.StageId, v => note.StageId = v);
            if (changed.Count == 0)
                return;
            _context.SiteNoteEvents.Add(NewEvent(note, actor,
                SiteNoteEventTypes.FieldsEdited, derived.State, derived.State,
                "تعديل: " + string.Join("، ", changed)));
            await _context.SaveChangesAsync();
        }

        // ---------- انتقالات الحالة ----------

        public async Task<SiteNoteEvent> TransitionAsync(
            int noteId, string toState, SnagActor actor,
            string? reason = null, int? evidenceAttachmentId = null,
            bool exceptionalApproval = false,
            string? exceptionalReason = null,
            DateTime? deferredUntil = null,
            int? changeOrderId = null)
        {
            var note = await LoadSnagAsync(noteId);
            var derived = await DeriveAsync(note);
            string from = derived.State;
            if (!SnagLogic.IsTransitionAllowed(from, toState))
                throw new SnagException(
                    $"لا ينتقل بند التسليم من «{from}» إلى «{toState}» مباشرة.");
            if (SnagLogic.RequiresReason(from, toState)
                && string.IsNullOrWhiteSpace(reason))
                throw new SnagException(
                    $"الانتقال إلى «{toState}» يحتاج سببًا صريحًا موثقًا.");

            bool isExceptional = false;
            string? effectiveReason = TrimOrNull(reason);

            switch (toState)
            {
                case SnagStates.ClosedApproved:
                    Require(actor, AppPermission.ApproveSnagClosure);
                    if (!actor.UserKey.HasValue)
                        throw new SnagException(
                            "اعتماد الإغلاق يحتاج مستخدم جلسة معروفًا بمفتاحه.");
                    // مساعد منع الذات المشترك (بندا 10 و7):
                    // الاستثناء مرفوض إن وُجد معتمد آخر نشط
                    bool hasOtherApprover =
                        await SelfApprovalGuard.HasOtherApproverAsync(
                            _context.Users, actor.UserKey);
                    if (SelfApprovalGuard.Resolve(
                            derived.VerificationRequestedByUserKey,
                            actor.UserKey,
                            exceptionalApproval, exceptionalReason,
                            hasOtherApprover,
                            "من سجّل الإصلاح وطلب التحقق لا يعتمد إغلاقه بنفسه. " +
                            "يعتمده مسؤول أو مدير آخر، أو اعتماد استثنائي بسبب " +
                            "إلزامي يُطبع «استثنائي» في التقرير والتدقيق.",
                            "من سجّل الإصلاح وطلب التحقق لا يعتمد إغلاقه بنفسه: " +
                            "يوجد مسؤول أو مدير آخر نشط في حسابات البرنامج، " +
                            "فليعتمد هو الإغلاق. الاعتماد الاستثنائي عند " +
                            "غياب معتمد آخر فقط.",
                            m => new SnagException(m)))
                    {
                        isExceptional = true;
                        effectiveReason = "اعتماد إغلاق استثنائي (اعتماد ذات): "
                            + exceptionalReason.Trim()
                            + (effectiveReason == null
                                ? string.Empty : " — " + effectiveReason);
                    }
                    break;
                case SnagStates.Deferred:
                    Require(actor, AppPermission.Edit);
                    if (note.SnagSeverity == SnagSeverities.Blocker)
                        Require(actor, AppPermission.ApproveSnagClosure);
                    if (!deferredUntil.HasValue)
                        throw new SnagException(
                            "التأجيل باتفاق يحتاج تاريخ موعد صريحًا يظهر في تقرير التسليم.");
                    break;
                case SnagStates.NotDefect:
                    Require(actor, AppPermission.Edit);
                    if (note.SnagSeverity == SnagSeverities.Blocker)
                        Require(actor, AppPermission.ApproveSnagClosure);
                    break;
                default:
                    Require(actor, AppPermission.Edit);
                    break;
            }

            // دليل التحقق/الإغلاق بحسب الخطورة والنوع
            SiteAttachment? evidence = null;
            string? evidenceHash = null;
            if (toState is SnagStates.AwaitingVerification
                    or SnagStates.ClosedApproved)
            {
                evidence = await ResolveEvidenceAsync(
                    note, evidenceAttachmentId, toState);
                if (evidence != null)
                {
                    evidenceHash = HashEvidenceFile(evidence);
                    if (!string.IsNullOrWhiteSpace(evidence.ContentHash)
                        && !string.Equals(evidence.ContentHash, evidenceHash,
                            StringComparison.OrdinalIgnoreCase))
                        throw new SnagException(
                            "ملف دليل الإغلاق تغيّر عن بصمته المسجلة عند ربطه، " +
                            "فلا يُعتمد حتى يُراجع الملف الصحيح.");
                }
                else if (SnagLogic.EvidenceRequired(
                             note.SnagKind, note.SnagSeverity))
                {
                    string role = SnagLogic.RequiredEvidenceRole(note.SnagKind);
                    throw new SnagException(
                        note.SnagKind == SnagKinds.Documentary
                            ? "البند المستندي لا يُغلق إلا بمرفق مستند مستلم مربوط به بدور «مستند»."
                            : $"بند «{note.SnagSeverity}» يحتاج صورة «{role}» مربوطة به قبل التحقق والإغلاق.");
                }
                else if (toState == SnagStates.AwaitingVerification
                         && string.IsNullOrWhiteSpace(reason))
                {
                    throw new SnagException(
                        "البند البسيط بلا صورة بعد يُطلب تحققه بتعليق موثق يصف الإصلاح.");
                }
            }

            var ev = NewEvent(note, actor,
                SnagLogic.EventTypeFor(from, toState), from, toState,
                effectiveReason);
            ev.EvidenceAttachmentId = evidence?.Id;
            ev.EvidenceHash = evidenceHash;
            ev.EvidenceFileName = evidence?.FileName;
            ev.IsExceptionalApproval = isExceptional;
            _context.SiteNoteEvents.Add(ev);

            // ذاكرة العرض تُصالَح من الحدث الجديد فورًا
            note.SnagState = toState;
            note.Status = SnagLogic.GeneralStatusFor(toState);
            if (toState == SnagStates.AwaitingVerification)
                note.LastVerificationRequestedByUserKey = actor.UserKey;
            if (toState == SnagStates.ClosedApproved)
            {
                note.ClosedAt = ev.OccurredAtUtc;
                note.ClosureApprovedByUserKey = actor.UserKey;
                note.ClosureWasExceptional = isExceptional;
            }
            if (toState == SnagStates.Reopened)
            {
                note.ClosedAt = null;
                note.SnagReopenCount = derived.ReopenCount + 1;
                note.ClosureWasExceptional = false;
            }
            if (toState == SnagStates.Deferred)
                note.DeferredUntil = deferredUntil;
            if (toState == SnagStates.NotDefect && changeOrderId.HasValue)
            {
                bool orderOk = await _context.ChangeOrders.AnyAsync(
                    o => o.Id == changeOrderId.Value
                         && o.ProjectId == note.ProjectId);
                if (!orderOk)
                    throw new SnagException(
                        "أمر التغيير المختار ليس تابعًا لمشروع هذا البند.");
                note.ChangeOrderId = changeOrderId;
            }
            await _context.SaveChangesAsync();
            return ev;
        }

        /// <summary>
        /// تغيير الظهور للعميل بحدث موثق؛ التحويل من ظاهر إلى
        /// داخلي بعد إظهاره يحتاج سببًا صريحًا ولا يمحو تاريخ
        /// تقارير طُبعت قبله (لقطتها محفوظة فيها).
        /// </summary>
        public async Task ChangeVisibilityAsync(
            int noteId, bool visible, SnagActor actor, string? reason)
        {
            Require(actor, AppPermission.Edit);
            var note = await LoadSnagAsync(noteId);
            if (note.IsClientVisible == visible)
                return;
            if (!visible && string.IsNullOrWhiteSpace(reason))
                throw new SnagException(
                    "تحويل بند ظاهر للعميل إلى داخلي يحتاج سببًا موثقًا.");
            var derived = await DeriveAsync(note);
            note.IsClientVisible = visible;
            _context.SiteNoteEvents.Add(NewEvent(note, actor,
                SiteNoteEventTypes.VisibilityChanged,
                derived.State, derived.State,
                (visible
                    ? "أصبح ظاهرًا للعميل"
                    : "حُوّل إلى داخلي لا يظهر للعميل")
                + (string.IsNullOrWhiteSpace(reason)
                    ? string.Empty : ": " + reason.Trim())));
            await _context.SaveChangesAsync();
        }

        // ---------- قراءة ومصالحة ----------

        public async Task<List<SnagListItem>> ListAsync(
            int projectId, bool? clientVisibleOnly = null,
            string? roundType = null)
        {
            var allNotes = await _context.SiteNotes
                .Where(n => n.ProjectId == projectId && n.IsSnag)
                .OrderBy(n => n.SnagNumber)
                .ThenBy(n => n.CreatedAt).ThenBy(n => n.Id)
                .ToListAsync();
            var display = DisplayNumbers(allNotes);
            var notes = allNotes;
            if (clientVisibleOnly.HasValue)
                notes = notes
                    .Where(n => n.IsClientVisible == clientVisibleOnly.Value)
                    .ToList();
            if (!string.IsNullOrWhiteSpace(roundType))
                notes = notes
                    .Where(n => n.SnagRoundType == roundType).ToList();
            return await BuildItemsAsync(notes, display);
        }

        /// <summary>كل بنود المشروع الظاهرة للعميل فقط — فلتر خدمة لا إخفاء عرض.</summary>
        public Task<List<SnagListItem>> ListClientVisibleAsync(int projectId) =>
            ListAsync(projectId, clientVisibleOnly: true);

        public async Task<List<SiteNoteEvent>> EventsAsync(int noteId) =>
            await _context.SiteNoteEvents
                .Where(e => e.NoteId == noteId)
                .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id)
                .ToListAsync();

        /// <summary>حرف مقترحة: الأساسية ثم ما استُعمل فعلًا من قبل.</summary>
        public async Task<List<string>> TradeSuggestionsAsync()
        {
            var used = await _context.SiteNotes
                .Where(n => n.IsSnag && n.SnagTrade != null)
                .Select(n => n.SnagTrade!)
                .Distinct()
                .ToListAsync();
            return SnagLogic.BaseTrades
                .Concat(used.OrderBy(t => t))
                .Distinct()
                .ToList();
        }

        /// <summary>عدد الموانع المفتوحة وتحذيرها لختامي/إفراج لاحقًا.</summary>
        public async Task<(int BlockersOpen, string? Warning)>
            BlockerCheckAsync(int projectId)
        {
            var items = await ListAsync(projectId);
            int blockers = items.Count(i =>
                i.Note.SnagSeverity == SnagSeverities.Blocker
                && SnagStates.IsStillOpen(i.Derived.State));
            return (blockers, SnagLogic.BlockerWarning(blockers));
        }

        /// <summary>
        /// أرقام عرض المشروع كلها: الأول بلا لاحقة، والمكرر
        /// بلاحقة /2 /3 بترتيب ثابت (الإنشاء ثم الرقم)، حتى لا
        /// يظهر الرقم نفسه مرتين في تقرير العميل.
        /// </summary>
        // تعميم سند (بند 7): منطق الترقيم في DisplayNumbers
        // المشترك يستخدمه بندا 10 و7، لا نسخة ثانية هنا.
        internal static Dictionary<int, (string Display, bool Duplicate)>
            DisplayNumbers(IReadOnlyList<SiteNote> projectSnags) =>
            SiteManagement.DisplayNumbers.For(
                projectSnags, n => n.Id, n => n.SnagNumber,
                n => n.CreatedAt, "S");

        private async Task<List<SnagListItem>> BuildItemsAsync(
            List<SiteNote> notes,
            Dictionary<int, (string Display, bool Duplicate)>? display = null)
        {
            if (notes.Count == 0)
                return new List<SnagListItem>();
            var noteIds = notes.Select(n => n.Id).ToList();
            var events = await _context.SiteNoteEvents
                .Where(e => noteIds.Contains(e.NoteId))
                .ToListAsync();
            var attachments = await _context.SiteAttachments
                .Where(a => a.NoteId.HasValue && noteIds.Contains(a.NoteId.Value))
                .OrderBy(a => a.UploadedAt)
                .ToListAsync();
            var contractorIds = notes
                .Where(n => n.ResponsibleContractorId.HasValue)
                .Select(n => n.ResponsibleContractorId!.Value)
                .Distinct().ToList();
            var contractors = contractorIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.SuppliersOrContractors
                    .Where(s => contractorIds.Contains(s.ID))
                    .ToDictionaryAsync(s => s.ID, s => s.Name);

            var items = new List<SnagListItem>();
            bool cacheDirty = false;
            foreach (var note in notes)
            {
                var derived = SnagLogic.Derive(
                    events.Where(e => e.NoteId == note.Id), note.SnagState);
                // مصالحة ذاكرة العرض من الأحداث بعد دمج جهازين:
                // الحالة المشتقة تحكم، والعمود يلحق بها متى أمكن
                // الكتابة (عارض بلا تعديل يقرأ المشتقة في الذاكرة).
                if (note.SnagState != derived.State
                    || note.SnagReopenCount != derived.ReopenCount
                    || note.Status != SnagLogic.GeneralStatusFor(derived.State))
                {
                    note.SnagState = derived.State;
                    note.SnagReopenCount = derived.ReopenCount;
                    note.Status = SnagLogic.GeneralStatusFor(derived.State);
                    note.ClosedAt = derived.ClosedAtUtc;
                    note.LastVerificationRequestedByUserKey =
                        derived.VerificationRequestedByUserKey;
                    note.ClosureApprovedByUserKey =
                        derived.ClosureApprovedByUserKey;
                    note.ClosureWasExceptional = derived.ClosureWasExceptional;
                    cacheDirty = true;
                }
                items.Add(new SnagListItem
                {
                    Note = note,
                    Derived = derived,
                    ContractorName = note.ResponsibleContractorId.HasValue
                        && contractors.TryGetValue(
                            note.ResponsibleContractorId.Value, out var name)
                        ? name : null,
                    Attachments = attachments
                        .Where(a => a.NoteId == note.Id).ToList(),
                    DisplayNumber = display != null
                        && display.TryGetValue(note.Id, out var d)
                        ? d.Display : string.Empty,
                    IsDuplicateNumber = display != null
                        && display.TryGetValue(note.Id, out var d2)
                        && d2.Duplicate
                });
            }
            if (cacheDirty
                && (!PermissionService.CurrentRole.HasValue
                    || PermissionService.CanCurrentUser(AppPermission.Edit)))
            {
                try { await _context.SaveChangesAsync(); }
                catch { /* القراءة لا تفشل لمصالحة ذاكرة؛ المشتقة معروضة */ }
            }
            return items;
        }

        // ---------- مرفقات الدليل ----------

        /// <summary>ربط ملف جديد بالبند بدور قبل/بعد/مستند وبصمته.</summary>
        public async Task<SiteAttachment> AttachFileAsync(
            int noteId, string filePath, string role, SnagActor actor)
        {
            Require(actor, AppPermission.Edit);
            var note = await LoadSnagAsync(noteId);
            if (!File.Exists(filePath))
                throw new SnagException("الملف المختار غير موجود على القرص.");
            byte[] bytes = await File.ReadAllBytesAsync(filePath);
            var attachment = new SiteAttachment
            {
                ProjectId = note.ProjectId,
                StageId = note.StageId,
                NoteId = note.Id,
                FileName = Path.GetFileName(filePath),
                SnagPhotoRole = role,
                ContentHash = Sha256Hex(bytes),
                // صور التسليم لا تدخل تقرير المتابعة الدوري؛ مكانها
                // تقرير قائمة التسليم بحسب ظهور البند للعميل
                ShowInClientReport = false,
                UploadedByUser = actor.Username,
                Description = $"بند تسليم S-{note.SnagNumber:000} — {role}"
            };
            var service = new SiteAttachmentService(_context);
            return await service.AddAttachmentAsync(attachment, bytes);
        }

        /// <summary>ربط مرفق مشروع قائم بالبند دون نسخ أو حذف أصل.</summary>
         // ---------- تقرير التسليم المحفوظ ----------

        /// <summary>
        /// توليد تقرير قائمة تسليم PDF مكتمل بصوره وحفظه داخل
        /// القاعدة فيسافر مع المزامنة. نسخة العميل تُبنى من
        /// الظاهرة له فقط بفلتر هنا، والداخلي لا يدخلها أصلًا.
        /// مانع مفتوح في نسخة العميل: تحذير لا يمر إلا بسبب
        /// تجاوز موثق يُحفظ في التقرير ويدخل التدقيق.
        /// </summary>
        public async Task<SnagReport> GenerateReportAsync(
            int projectId, bool forClient, string? roundType,
            bool includePhotos, string? blockerOverrideReason,
            SnagActor actor, string? officeName = null)
        {
            Require(actor, AppPermission.Export);
            var project = await _context.SiteProjects
                .Include(p => p.Client)
                .FirstOrDefaultAsync(p => p.Id == projectId)
                ?? throw new SnagException("المشروع غير موجود.");
            var items = await ListAsync(projectId,
                clientVisibleOnly: forClient ? true : null,
                roundType: roundType);
            var summary = SnagLogic.Summarize(
                items.Select(i => (i.Derived.State, i.Note.SnagSeverity,
                    i.Note.DueDate)).ToList(),
                DateTime.Today);
            var snapshot = items.Select(i => new
            {
                i.Note.Id,
                Number = i.NumberText,
                i.Note.Title,
                i.Note.SnagLocation,
                i.Note.SnagTrade,
                i.Note.SnagKind,
                i.Note.SnagSeverity,
                State = i.Derived.State,
                i.Note.IsClientVisible,
                Responsible = i.ResponsibleText,
                DueDate = i.Note.DueDate?.ToString("yyyy-MM-dd"),
                ExceptionalClosure = i.Derived.ClosureWasExceptional,
                ReopenCount = i.Derived.ReopenCount,
                // مرفقات البند في اللقطة: إضافة أو استبدال صورة
                // «بعد» بعد التوليد يغيّر اللقطة فيولّد تقريرًا
                // جديدًا يدخلها، بدل رجوع القديم بلا الصورة أبدًا
                AttachmentCount = i.Attachments.Count,
                Attachments = i.Attachments
                    .OrderBy(a => a.Id)
                    .Select(a => new
                    {
                        a.Id,
                        Role = a.SnagPhotoRole,
                        a.FileName,
                        ContentHash = a.ContentHash
                            ?? (File.Exists(a.FilePath)
                                ? Sha256Hex(File.ReadAllBytes(a.FilePath))
                                : null)
                    }).ToList()
            }).ToList();
            string snapshotJson = JsonSerializer.Serialize(
                new { IncludePhotos = includePhotos, Items = snapshot },
                new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web
                        .JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });

            // لا تقرير جديد للقطة مطابقة لآخر تقرير نفس الجمهور
            // والجولة: يُرجَع الموجود حتى لا تتضخم القاعدة
            // والمزامنة بنسخ مكررة من التقرير نفسه.
            string audience = forClient ? "عميل" : "داخلي";
            string? round = TrimOrNull(roundType);
            var latest = await _context.SnagReports
                .Where(r => r.ProjectId == projectId
                            && r.Audience == audience
                            && r.RoundType == round)
                .OrderByDescending(r => r.GeneratedAtUtc)
                .FirstOrDefaultAsync();
            if (latest != null && latest.SnapshotJson == snapshotJson
                && (string.IsNullOrWhiteSpace(blockerOverrideReason)
                    || latest.BlockerOverrideReason
                        == TrimOrNull(blockerOverrideReason)))
                return latest;

            if (forClient && summary.BlockersOpen > 0
                && string.IsNullOrWhiteSpace(blockerOverrideReason))
                throw new SnagBlockerOverrideRequiredException(
                    summary.BlockersOpen);

            var document = BuildReportDocument(
                project, items, summary, forClient, roundType,
                includePhotos, blockerOverrideReason, actor, officeName);
            byte[] pdf;
            using (var stream = new MemoryStream())
            {
                new PdfReportWriter().Write(document, stream);
                pdf = stream.ToArray();
            }
            EnsureReportSize(pdf);

            var report = new SnagReport
            {
                ProjectId = projectId,
                Audience = forClient ? "عميل" : "داخلي",
                RoundType = TrimOrNull(roundType),
                GeneratedAtUtc = DateTime.UtcNow,
                GeneratedByUserKey = actor.UserKey,
                GeneratedByUsername = actor.Username,
                FileName = $"قائمة-تسليم-{(forClient ? "عميل" : "داخلي")}-" +
                           $"{DateTime.Now:yyyyMMdd-HHmm}.pdf",
                PdfBytes = pdf,
                PdfSha256 = Sha256Hex(pdf),
                SnapshotJson = snapshotJson,
                ItemCount = summary.Total,
                OpenCount = summary.Open,
                BlockerOpenCount = summary.BlockersOpen,
                ClosedCount = summary.ClosedApproved,
                BlockerOverrideReason = summary.BlockersOpen > 0
                    ? TrimOrNull(blockerOverrideReason) : null,
                MachineName = Environment.MachineName
            };
            _context.SnagReports.Add(report);
            await _context.SaveChangesAsync();
            return report;
        }

        public async Task<List<SnagReport>> ReportsAsync(int projectId) =>
            await _context.SnagReports
                .Where(r => r.ProjectId == projectId)
                .OrderByDescending(r => r.GeneratedAtUtc)
                .ToListAsync();

        /// <summary>كتابة تقرير محفوظ لملف بعد التحقق من بصمته.</summary>
        public async Task<string> ExportReportToFileAsync(
            string reportId, string destinationPath, SnagActor actor)
        {
            Require(actor, AppPermission.Export);
            var report = await _context.SnagReports
                .FirstOrDefaultAsync(r => r.Id == reportId)
                ?? throw new SnagException("التقرير غير موجود.");
            if (!string.Equals(Sha256Hex(report.PdfBytes), report.PdfSha256,
                    StringComparison.OrdinalIgnoreCase))
                throw new SnagException(
                    "بصمة التقرير المحفوظ لا تطابق محتواه — لم يُصدَّر.");
            await File.WriteAllBytesAsync(destinationPath, report.PdfBytes);
            return destinationPath;
        }

        /// <summary>حفظ مسح توقيع العميل على التقرير المطبوع داخل القاعدة.</summary>
        public async Task<SnagReportSignature> AttachSignedScanAsync(
            string reportId, string filePath, SnagActor actor, string? note = null)
        {
            Require(actor, AppPermission.Edit);
            var report = await _context.SnagReports
                .FirstOrDefaultAsync(r => r.Id == reportId)
                ?? throw new SnagException("التقرير غير موجود.");
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png"))
                throw new SnagException(
                    "مسح التوقيع يقبل PDF أو صورة JPG/PNG فقط.");
            if (!File.Exists(filePath))
                throw new SnagException("ملف المسح غير موجود على القرص.");
            byte[] bytes = await File.ReadAllBytesAsync(filePath);
            if (ext == ".pdf")
            {
                if (bytes.Length > MaxReportPdfBytes)
                    throw new SnagException(
                        "مسح التوقيع PDF أكبر من 5 ميجابايت؛ " +
                        "صغّره قبل الحفظ داخل القاعدة حتى لا تتضخم المزامنة.");
            }
            else
            {
                // صورة المسح تُصغَّر لأكبر بُعد 1600 بكسل بدل
                // سقف حجم خام: توقيع مقروء وحجم قاعدة محتمل
                byte[]? shrunk = EmployeeAttachmentService
                    .CreateThumbnailBytes(bytes, 1600);
                if (shrunk == null || shrunk.Length == 0)
                    throw new SnagException(
                        "تعذر قراءة صورة مسح التوقيع؛ اختر JPG أو PNG صحيحة.");
                if (shrunk.Length < bytes.Length)
                {
                    bytes = shrunk;
                    ext = ".jpg";
                }
            }
            var signature = new SnagReportSignature
            {
                ReportId = report.Id,
                ProjectId = report.ProjectId,
                FileName = Path.ChangeExtension(
                    Path.GetFileName(filePath), ext),
                FileBytes = bytes,
                FileSha256 = Sha256Hex(bytes),
                UploadedAtUtc = DateTime.UtcNow,
                UploadedByUserKey = actor.UserKey,
                UploadedByUsername = actor.Username,
                Note = TrimOrNull(note)
            };
            _context.SnagReportSignatures.Add(signature);
            await _context.SaveChangesAsync();
            return signature;
        }

        // ---------- بناء مستند التقرير ----------

        private ReportDocument BuildReportDocument(
            SiteProject project, List<SnagListItem> items,
            SnagSummary summary, bool forClient, string? roundType,
            bool includePhotos, string? blockerOverrideReason,
            SnagActor actor, string? officeName)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    Title = forClient
                        ? "قائمة ملاحظات التسليم"
                        : "قائمة ملاحظات التسليم — نسخة داخلية",
                    EntityName = project.ProjectName,
                    PeriodText = string.IsNullOrWhiteSpace(roundType)
                        ? "كل الجولات" : $"جولة {roundType}",
                    AppliedFilters = new List<string>
                    {
                        forClient
                            ? "بنود ظاهرة للعميل فقط — الداخلية لا تدخل هذه النسخة أصلًا"
                            : "نسخة داخلية تشمل البنود الداخلية والظاهرة للعميل",
                        includePhotos
                            ? "الصور المصغرة قبل/بعد مضمّنة، والصورة الناقصة معلّمة صراحة"
                            : "بلا صور باختيار المستخدم"
                    },
                    IssuedAt = DateTime.Now,
                    UserName = actor.Username
                }
            };

            document.Sections.Add(new SummarySection
            {
                Title = "ملخص القائمة لحظة التوليد",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي البنود", ReportValue.FromNumber(summary.Total)),
                    new("مفتوحة", ReportValue.FromNumber(summary.Open)),
                    new("منها مانعة للتسليم",
                        ReportValue.FromNumber(summary.BlockersOpen),
                        summary.BlockersOpen > 0
                            ? SummaryEmphasis.Expense : SummaryEmphasis.Neutral),
                    new("متأخرة عن موعدها",
                        ReportValue.FromNumber(summary.Overdue)),
                    new("بانتظار التحقق",
                        ReportValue.FromNumber(summary.AwaitingVerification)),
                    new("مؤجلة باتفاق", ReportValue.FromNumber(summary.Deferred)),
                    new("مغلقة معتمدة",
                        ReportValue.FromNumber(summary.ClosedApproved)),
                    new("نسبة الإغلاق",
                        ReportValue.FromPercent((decimal)(summary.ClosurePercent / 100d)))
                }
            });

            if (summary.BlockersOpen > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "تحذير بنود مانعة مفتوحة",
                    Paragraphs = new List<string>
                    {
                        SnagLogic.BlockerWarning(summary.BlockersOpen)!,
                        string.IsNullOrWhiteSpace(blockerOverrideReason)
                            ? "لم يُسجَّل سبب تجاوز لهذا التحذير."
                            : "سبب التجاوز الموثق: " + blockerOverrideReason.Trim()
                    }
                });
            }

            var table = new TableSection
            {
                Title = "بنود التسليم مجمعة بالموقع والحرفة",
                EmptyText = "لا بنود تسليم في هذه النسخة.",
                Columns = new List<ReportColumn>
                {
                    new("number", "رقم", ReportValueKind.Text, 9,
                        ReportAlignment.Center),
                    new("location", "الموقع", ReportValueKind.Text, 20),
                    new("trade", "الحرفة", ReportValueKind.Text, 15),
                    new("desc", "الوصف والإصلاح المطلوب", ReportValueKind.Text, 42),
                    new("severity", "الخطورة", ReportValueKind.Text, 11,
                        ReportAlignment.Center),
                    new("responsible", "المسؤول", ReportValueKind.Text, 18),
                    new("due", "الموعد", ReportValueKind.Date, 13,
                        ReportAlignment.Center),
                    new("state", "الحالة", ReportValueKind.Text, 17,
                        ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 26)
                }
            };
            foreach (var item in items
                         .OrderBy(i => i.Note.SnagLocation)
                         .ThenBy(i => i.Note.SnagTrade)
                         .ThenBy(i => i.Note.SnagNumber))
            {
                var notes = new List<string>();
                if (!forClient)
                    notes.Add(item.Note.IsClientVisible
                        ? "ظاهر للعميل" : "داخلي");
                if (item.Derived.ClosureWasExceptional)
                    notes.Add("اعتماد إغلاق استثنائي");
                if (item.Derived.ReopenCount > 0)
                    notes.Add($"أُعيد فتحه {item.Derived.ReopenCount} مرة");
                if (item.Derived.State == SnagStates.Deferred
                    && item.Note.DeferredUntil.HasValue)
                    notes.Add("مؤجل باتفاق حتى " +
                              item.Note.DeferredUntil.Value.ToString("yyyy-MM-dd"));
                if (item.Derived.State == SnagStates.NotDefect)
                {
                    // الرابط العكسي يُكتب عند الإنشاء؛ ولأمر وصل
                    // بالدمج بلا رابط عكسي يُقرأ الارتباط من
                    // مصدر الأمر نفسه بلا أي كتابة أثناء العرض
                    int? linkedNumber = _context.ChangeOrders
                        .Where(o => (item.Note.ChangeOrderId.HasValue
                                && o.Id == item.Note.ChangeOrderId.Value)
                            || o.SourceSnagNoteId == item.Note.Id)
                        .OrderBy(o => o.CreatedAtUtc).ThenBy(o => o.Id)
                        .Select(o => (int?)o.Number)
                        .FirstOrDefault();
                    if (linkedNumber.HasValue)
                        notes.Add("أمر تغيير مرتبط: CO-" +
                            linkedNumber.Value.ToString("000"));
                }
                if (item.IsOverdue)
                    notes.Add("متأخر");
                string? missing = MissingPhotoMarker(item, includePhotos);
                if (missing != null)
                    notes.Add(missing);
                string desc = item.Note.Title;
                if (!string.IsNullOrWhiteSpace(item.Note.Details))
                    desc += " — " + item.Note.Details;
                if (!string.IsNullOrWhiteSpace(item.Note.RequiredRepair))
                    desc += " | الإصلاح المطلوب: " + item.Note.RequiredRepair;
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(item.NumberText),
                    ReportValue.FromText(item.Note.SnagLocation),
                    ReportValue.FromText(item.Note.SnagTrade),
                    ReportValue.FromText(desc),
                    ReportValue.FromText(
                        (item.Note.SnagKind == SnagKinds.Documentary
                            ? "مستندي — " : string.Empty)
                        + item.Note.SnagSeverity),
                    ReportValue.FromText(item.ResponsibleText),
                    item.Note.DueDate.HasValue
                        ? ReportValue.FromDate(item.Note.DueDate.Value)
                        : ReportValue.Empty,
                    ReportValue.FromText(item.Derived.State),
                    ReportValue.FromText(string.Join("؛ ", notes))));
            }
            document.Sections.Add(table);

            if (includePhotos)
            {
                foreach (var item in items)
                {
                    foreach (string role in new[]
                             {
                                 SnagAttachmentRoles.Before,
                                 SnagAttachmentRoles.After,
                                 SnagAttachmentRoles.Document
                             })
                    {
                        var files = item.Attachments
                            .Where(a => a.SnagPhotoRole == role).ToList();
                        foreach (var file in files)
                        {
                            var (bytes, tooLarge) =
                                ReadReportImageBytes(file);
                            if (bytes == null)
                            {
                                document.Sections.Add(new TextSection
                                {
                                    Title = $"{item.NumberText} — {role}",
                                    Paragraphs = new List<string>
                                    {
                                        tooLarge
                                            ? $"⚠ صورة كبيرة: ملف «{file.FileName}» " +
                                              "تجاوز 60 كيلوبايت حتى بعد التصغير، " +
                                              "فلم يُضمَّن في التقرير المحفوظ داخل " +
                                              "القاعدة؛ الأصل باقٍ على هذا الجهاز."
                                            : $"⚠ صورة ناقصة: ملف «{file.FileName}» " +
                                              "غير موجود على قرص هذا الجهاز، فلم يدخل التقرير. " +
                                              "التقرير المحفوظ داخل القاعدة يبقى كما وُلّد."
                                    }
                                });
                            }
                            else
                            {
                                document.Sections.Add(new ImageSection
                                {
                                    Title = $"{item.NumberText} — {role}: {item.Note.Title}",
                                    PngBytes = bytes,
                                    Caption = $"{item.Note.SnagLocation} | {file.FileName}",
                                    MaxHeightPt = 220,
                                    KeepWithNext = false
                                });
                            }
                        }
                    }
                    string? missing = MissingPhotoMarker(item, includePhotos);
                    if (missing != null)
                    {
                        document.Sections.Add(new TextSection
                        {
                            Title = $"{item.NumberText} — تنبيه صورة",
                            Paragraphs = new List<string> { "⚠ " + missing }
                        });
                    }
                }
            }

            document.Sections.Add(new TextSection
            {
                Title = "التوقيعات",
                Paragraphs = new List<string>
                {
                    "توقيع المكتب: ______________________    التاريخ: ____________",
                    "توقيع المقاول/المسؤول: ______________________    التاريخ: ____________",
                    "توقيع العميل: ______________________    التاريخ: ____________",
                    "بعد التوقيع الورقي يُمسح التقرير ويُحفظ مسحه داخل البرنامج مربوطًا بهذا التقرير."
                }
            });
            return document;
        }

        /// <summary>
        /// علامة صورة ناقصة ظاهرة لا فراغ صامت: قبل مفقودة، أو
        /// دليل إلزامي مفقود لبند بانتظار تحقق/مغلق، أو ملف على
        /// القرص غائب من هذا الجهاز.
        /// </summary>
        private static string? MissingPhotoMarker(
            SnagListItem item, bool includePhotos)
        {
            if (!includePhotos)
                return null;
            var missing = new List<string>();
            bool hasBefore = item.Attachments.Any(
                a => a.SnagPhotoRole == SnagAttachmentRoles.Before);
            if (item.Note.SnagKind != SnagKinds.Documentary && !hasBefore)
                missing.Add("صورة «قبل» ناقصة");
            string role = SnagLogic.RequiredEvidenceRole(item.Note.SnagKind);
            if (SnagLogic.EvidenceRequired(item.Note.SnagKind, item.Note.SnagSeverity)
                && item.Derived.State is SnagStates.AwaitingVerification
                    or SnagStates.ClosedApproved
                && !item.Attachments.Any(a => a.SnagPhotoRole == role))
                missing.Add(item.Note.SnagKind == SnagKinds.Documentary
                    ? "مستند الإغلاق ناقص"
                    : "صورة «بعد» ناقصة");
            if (item.Attachments.Any(a => !File.Exists(a.FilePath)))
                missing.Add("ملف صورة غير موجود على هذا الجهاز");
            return missing.Count == 0
                ? null
                : "صورة ناقصة: " + string.Join("، ", missing);
        }

        /// <summary>سقف صورة التقرير الواحدة: 60 كيلوبايت.</summary>
        internal const int MaxReportImageBytes = 60 * 1024;
        /// <summary>سقف التقرير المحفوظ كله: 5 ميجابايت.</summary>
        internal const int MaxReportPdfBytes = 5 * 1024 * 1024;

        internal static void EnsureReportSize(byte[] pdf)
        {
            if (pdf.Length > MaxReportPdfBytes)
                throw new SnagException(
                    $"حجم تقرير قائمة التسليم ({pdf.Length / 1024.0 / 1024.0:0.0} " +
                    "ميجابايت) أكبر من سقف 5 ميجابايت للحفظ داخل " +
                    "القاعدة والمزامنة — لم يُحفظ. ولّد التقرير لجولة " +
                    "واحدة أو بلا صور، أو قسّم القائمة.");
        }

        /// <summary>
        /// تصغير صورة التقرير لسقف 60 كيلوبايت: أبعاد متناقصة
        /// حتى تدخل السقف، وإلا تُعلَّم كبيرة ولا تُضمَّن أصلًا
        /// حتى لا يبتلع أصل كاميرا القاعدة والمزامنة.
        /// </summary>
        internal static byte[]? CapReportImageBytes(byte[] bytes)
        {
            if (bytes.Length <= MaxReportImageBytes)
                return bytes;
            foreach (int dimension in new[] { 640, 480, 360, 260, 180 })
            {
                byte[]? shrunk = EmployeeAttachmentService
                    .CreateThumbnailBytes(bytes, dimension);
                if (shrunk is { Length: > 0 }
                    && shrunk.Length <= MaxReportImageBytes)
                    return shrunk;
            }
            return null;
        }

        private static (byte[]? Bytes, bool TooLarge)
            ReadReportImageBytes(SiteAttachment file)
        {
            // المصغرة أولًا حتى لا يتضخم التقرير المحفوظ داخل
            // القاعدة؛ الأصل إن غابت المصغرة، وبسقف 60 كيلوبايت
            // بعد التصغير في الحالتين.
            string? path = !string.IsNullOrWhiteSpace(file.ThumbnailPath)
                           && File.Exists(file.ThumbnailPath)
                ? file.ThumbnailPath
                : File.Exists(file.FilePath) ? file.FilePath : null;
            if (path == null)
                return (null, false);
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                // مستند PDF لا يُضمَّن صورةً؛ يظهر اسمه في الجدول
                // وعلامة النقص لا تدّعي غيابه وهو موجود.
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".pdf" or ".dwg" or ".dxf")
                    return (null, false);
                byte[]? capped = CapReportImageBytes(bytes);
                return (capped, capped == null);
            }
            catch
            {
                return (null, false);
            }
        }

        // ---------- مساعدات ----------

        private async Task<SiteNote> LoadSnagAsync(int noteId)
        {
            var note = await _context.SiteNotes
                .FirstOrDefaultAsync(n => n.Id == noteId)
                ?? throw new SnagException("بند التسليم غير موجود.");
            if (!note.IsSnag)
                throw new SnagException("هذه ملاحظة عامة ليست بند تسليم.");
            return note;
        }

        private async Task<DerivedSnagState> DeriveAsync(SiteNote note)
        {
            var events = await _context.SiteNoteEvents
                .Where(e => e.NoteId == note.Id).ToListAsync();
            return SnagLogic.Derive(events, note.SnagState);
        }

        private async Task<SiteAttachment?> ResolveEvidenceAsync(
            SiteNote note, int? evidenceAttachmentId, string toState)
        {
            string role = SnagLogic.RequiredEvidenceRole(note.SnagKind);
            if (evidenceAttachmentId.HasValue)
            {
                var chosen = await _context.SiteAttachments
                    .FirstOrDefaultAsync(a => a.Id == evidenceAttachmentId.Value);
                if (chosen == null || chosen.NoteId != note.Id)
                    throw new SnagException("مرفق الدليل المختار ليس مربوطًا بهذا البند.");
                if (chosen.SnagPhotoRole != role)
                    throw new SnagException(
                        $"دليل هذا البند دوره «{role}» لا «{chosen.SnagPhotoRole ?? "عام"}».");
                return chosen;
            }
            // عند الاعتماد يكفي دليل طلب التحقق المسجل في حدثه
            if (toState == SnagStates.ClosedApproved)
            {
                var lastRequest = await _context.SiteNoteEvents
                    .Where(e => e.NoteId == note.Id
                                && e.EventType ==
                                    SiteNoteEventTypes.VerificationRequested
                                && e.EvidenceAttachmentId.HasValue)
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .FirstOrDefaultAsync();
                if (lastRequest?.EvidenceAttachmentId != null)
                {
                    var fromRequest = await _context.SiteAttachments
                        .FirstOrDefaultAsync(a =>
                            a.Id == lastRequest.EvidenceAttachmentId.Value);
                    if (fromRequest != null && fromRequest.NoteId == note.Id)
                    {
                        if (!string.IsNullOrWhiteSpace(lastRequest.EvidenceHash)
                            && File.Exists(fromRequest.FilePath)
                            && !string.Equals(
                                HashEvidenceFile(fromRequest),
                                lastRequest.EvidenceHash,
                                StringComparison.OrdinalIgnoreCase))
                            throw new SnagException(
                                "ملف صورة التحقق تغيّر منذ طلب التحقق، فلا يُعتمد الإغلاق عليه.");
                        return fromRequest;
                    }
                }
            }
            // أحدث مرفق بالدور المطلوب مربوط بالبند
            return await _context.SiteAttachments
                .Where(a => a.NoteId == note.Id && a.SnagPhotoRole == role)
                .OrderByDescending(a => a.UploadedAt)
                .FirstOrDefaultAsync();
        }

        private static string HashEvidenceFile(SiteAttachment evidence)
        {
            if (!File.Exists(evidence.FilePath))
                throw new SnagException(
                    $"ملف الدليل «{evidence.FileName}» غير موجود على قرص هذا الجهاز، " +
                    "فلا يُبنى تحقق أو إغلاق على صورة غائبة.");
            return Sha256Hex(File.ReadAllBytes(evidence.FilePath));
        }

        private static SiteNoteEvent NewEvent(
            SiteNote note, SnagActor actor, string type,
            string? from, string? to, string? reason) => new()
            {
                NoteId = note.Id,
                ProjectId = note.ProjectId,
                EventType = type,
                FromState = from,
                ToState = to,
                OccurredAtUtc = DateTime.UtcNow,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = reason,
                MachineName = Environment.MachineName
            };

        private static void Require(SnagActor actor, AppPermission permission)
        {
            if (actor.Role.HasValue
                && !PermissionService.Can(actor.Role, permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(actor.Role, permission));
            if (!actor.Role.HasValue
                && permission == AppPermission.ApproveSnagClosure)
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(null, permission));
            // خطة 4 مهمة 39: بند التسليم سجل مديول المواقع
            // بسياسة صلاحية السجل فوق صلاحية الفاعل.
            RecordAccessGate.RequireForActor(
                ShellRoutes.Sites, "snag", "record",
                permission, actor.UserKey, actor.Username,
                actor.Role);
        }

        private static void ValidateInput(
            SnagInput input, bool visibilityRequired = true)
        {
            if (string.IsNullOrWhiteSpace(input.Title))
                throw new SnagException("عنوان بند التسليم مطلوب.");
            if (string.IsNullOrWhiteSpace(input.Location))
                throw new SnagException(
                    "موقع البند مطلوب (دور/غرفة/عنصر) حتى يصل إليه من ينفذه.");
            if (string.IsNullOrWhiteSpace(input.Trade))
                throw new SnagException("حرفة البند مطلوبة.");
            if (!SnagKinds.All.Contains(input.Kind))
                throw new SnagException("نوع البند غير معروف.");
            if (!SnagSeverities.All.Contains(input.Severity))
                throw new SnagException("خطورة البند غير معروفة.");
            if (!SnagRoundTypes.All.Contains(input.RoundType))
                throw new SnagException("جولة الرصد غير معروفة.");
            if (visibilityRequired && !input.VisibilityConfirmed)
                throw new SnagException(
                    "ظهور البند للعميل قرار صريح: اختر «ظاهر للعميل» أو «داخلي» قبل الحفظ.");
            if (!input.ResponsibleContractorId.HasValue
                && string.IsNullOrWhiteSpace(input.AssignedTo))
                throw new SnagException(
                    "مسؤول البند مطلوب: مقاول من القائمة أو اسم صريح.");
        }

        private async Task ValidateReferencesAsync(SnagInput input)
        {
            bool projectExists = await _context.SiteProjects
                .AnyAsync(p => p.Id == input.ProjectId);
            if (!projectExists)
                throw new SnagException("المشروع غير موجود.");
            if (input.StageId.HasValue
                && !await _context.SiteProjectStages.AnyAsync(
                    s => s.Id == input.StageId.Value
                         && s.ProjectId == input.ProjectId))
                throw new SnagException("المرحلة المختارة ليست تابعة لهذا المشروع.");
            if (input.ResponsibleContractorId.HasValue
                && !await _context.SuppliersOrContractors.AnyAsync(
                    s => s.ID == input.ResponsibleContractorId.Value))
                throw new SnagException("المقاول المسؤول غير موجود في السجلات.");
        }

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        internal static string Sha256Hex(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
