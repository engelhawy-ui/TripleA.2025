
namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>
    /// سجلّ RFI وملاحظات الموقع المصغّر في الذاكرة: إنشاء وانتقالات
    /// حالة محروسة بالفاعل، إغلاق بدليل مؤهّل فقط، وتصعيد متأخر لا
    /// يكرّر إشعار المستوى نفسه. آمن للخيوط بقفل واحد، وكل عملية
    /// تأخذ وقتها صراحة فلا اعتماد على ساعة الجهاز. الحفظ الدائم
    /// والواجهة والإرسال طبقات لاحقة خارج هذا المسار.
    ///
    /// قواعد ثابتة:
    /// - المسؤول مختلف عن الرافع، والمحقّق مختلف عن المسؤول.
    /// - لا إغلاق إلا من «بانتظار التحقق» وبيد المحقّق وبدليل مؤهّل.
    /// - تمديد الاستحقاق وإعادة الإسناد بسبب وبيد غير المسؤول،
    ///   فلا يمدّد أحد مهلته بنفسه ولا تختفي المهل القديمة من السجلّ.
    /// - رفض التحقق وإعادة الفتح يرفعان حدّ الأدلة: يلزم دليل جديد.
    /// - وقت أي عملية لا يسبق آخر قيد في سجلّ البند.
    /// </summary>
    public sealed class SiteControlRegister
    {
        private readonly object _gate = new();
        private readonly Dictionary<Guid, SiteControlItem> _items = new();
        private readonly Dictionary<Guid, SiteEscalationLevel> _notified = new();
        private int _rfiSequence;
        private int _punchSequence;

        // ---------- إنشاء ----------

        public SiteControlResult<SiteControlItem> Create(
            SiteControlCreateRequest request, DateTimeOffset now)
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));

            var projectRef = Clean(request.ProjectRef);
            var title = Clean(request.Title);
            var raisedBy = Clean(request.RaisedBy);
            var responsible = Clean(request.Responsible);
            var verifier = Clean(request.Verifier);
            var escalationTo = Clean(request.EscalationTo);
            var location = Clean(request.Location);

            if (projectRef is null)
                return Fail(SiteControlError.Validation, "مرجع المشروع مطلوب.");
            if (title is null)
                return Fail(SiteControlError.Validation, "عنوان البند مطلوب.");
            if (raisedBy is null || responsible is null || verifier is null)
                return Fail(SiteControlError.Validation,
                    "الرافع والمسؤول والمحقّق مطلوبون جميعًا.");
            if (request.Kind == SiteItemKind.Punch && location is null)
                return Fail(SiteControlError.Validation,
                    "موقع الملاحظة في الموقع مطلوب.");
            if (SamePerson(responsible, raisedBy))
                return Fail(SiteControlError.Validation,
                    "المسؤول لا يكون هو من رفع البند.");
            if (SamePerson(verifier, responsible))
                return Fail(SiteControlError.Validation,
                    "المحقّق لا يكون هو المسؤول نفسه.");
            if (escalationTo is not null && SamePerson(escalationTo, responsible))
                return Fail(SiteControlError.Validation,
                    "جهة التصعيد الإداري لا تكون هي المسؤول نفسه.");
            if (request.DueDate < DateOnly.FromDateTime(now.DateTime))
                return Fail(SiteControlError.Validation,
                    "تاريخ الاستحقاق لا يسبق يوم الإنشاء.");

            lock (_gate)
            {
                var sequence = request.Kind == SiteItemKind.Rfi
                    ? ++_rfiSequence
                    : ++_punchSequence;
                var code = (request.Kind == SiteItemKind.Rfi ? "RFI-" : "PCH-")
                    + sequence.ToString("0000");

                var item = new SiteControlItem
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    Kind = request.Kind,
                    ProjectRef = projectRef,
                    Title = title,
                    Description = Clean(request.Description),
                    Location = location,
                    RaisedBy = raisedBy,
                    Responsible = responsible,
                    Verifier = verifier,
                    EscalationTo = escalationTo,
                    DueDate = request.DueDate,
                    Priority = request.Priority,
                    Status = SiteItemStatus.Draft,
                    CreatedAt = now,
                    History = new[]
                    {
                        new SiteControlHistoryEntry(
                            now, raisedBy, SiteControlAction.Created,
                            SiteItemStatus.Draft, SiteItemStatus.Draft, null)
                    }
                };
                _items[item.Id] = item;
                return SiteControlResult<SiteControlItem>.Ok(item);
            }
        }

        // ---------- انتقالات ----------

        /// <summary>مسودة ← مفتوح، بيد الرافع وحده.</summary>
        public SiteControlResult<SiteControlItem> Submit(
            Guid id, string actor, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.Draft)
                    return InvalidFrom(item, "الإرسال");
                if (!SamePerson(actor, item.RaisedBy))
                    return ActorFail("الرافع وحده يرسل المسودة.");
                return Store(WithHistory(
                    item, now, actor, SiteControlAction.Submitted,
                    SiteItemStatus.Open, null));
            });

        /// <summary>مفتوح ← قيد التنفيذ، بيد المسؤول وحده.</summary>
        public SiteControlResult<SiteControlItem> Start(
            Guid id, string actor, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.Open)
                    return InvalidFrom(item, "بدء التنفيذ");
                if (!SamePerson(actor, item.Responsible))
                    return ActorFail("المسؤول وحده يبدأ التنفيذ.");
                return Store(WithHistory(
                    item, now, actor, SiteControlAction.Started,
                    SiteItemStatus.InProgress, null));
            });

        /// <summary>
        /// إعادة إسناد لمسؤول آخر بسبب، بيد الرافع أو المحقّق،
        /// والاستحقاق لا يتغيّر معها.
        /// </summary>
        public SiteControlResult<SiteControlItem> Reassign(
            Guid id, string actor, string newResponsible,
            string reason, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status is not (SiteItemStatus.Open
                        or SiteItemStatus.InProgress))
                    return InvalidFrom(item, "إعادة الإسناد");
                if (!IsRaiserOrVerifier(item, actor))
                    return ActorFail("إعادة الإسناد بيد الرافع أو المحقّق.");
                var target = Clean(newResponsible);
                var why = Clean(reason);
                if (target is null || why is null)
                    return Fail(SiteControlError.Validation,
                        "المسؤول الجديد وسبب إعادة الإسناد مطلوبان.");
                if (SamePerson(target, item.Responsible))
                    return Fail(SiteControlError.Validation,
                        "المسؤول الجديد هو الحالي نفسه.");
                if (SamePerson(target, item.RaisedBy)
                    || SamePerson(target, item.Verifier))
                    return Fail(SiteControlError.Validation,
                        "المسؤول الجديد لا يكون الرافع ولا المحقّق.");
                return Store(WithHistory(
                    item with { Responsible = target }, now, actor,
                    SiteControlAction.Reassigned, item.Status,
                    $"{why} (من {item.Responsible} إلى {target})"));
            });

        /// <summary>
        /// تمديد الاستحقاق لتاريخ لاحق بسبب، بيد الرافع أو المحقّق
        /// لا المسؤول؛ ويُصفَّر مستوى الإشعار حتى يُعاد التصعيد من
        /// أوله إن تأخر البند عن مهلته الجديدة.
        /// </summary>
        public SiteControlResult<SiteControlItem> ExtendDueDate(
            Guid id, string actor, DateOnly newDueDate,
            string reason, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (!item.IsOpenWork)
                    return InvalidFrom(item, "تمديد الاستحقاق");
                if (!IsRaiserOrVerifier(item, actor))
                    return ActorFail(
                        "تمديد الاستحقاق بيد الرافع أو المحقّق، لا المسؤول.");
                var why = Clean(reason);
                if (why is null)
                    return Fail(SiteControlError.Validation,
                        "سبب تمديد الاستحقاق مطلوب.");
                if (newDueDate <= item.DueDate)
                    return Fail(SiteControlError.Validation,
                        "الاستحقاق الجديد يجب أن يكون بعد الحالي.");
                _notified.Remove(item.Id);
                return Store(WithHistory(
                    item with { DueDate = newDueDate }, now, actor,
                    SiteControlAction.DueDateExtended, item.Status,
                    $"{why} (من {item.DueDate:yyyy-MM-dd} " +
                    $"إلى {newDueDate:yyyy-MM-dd})"));
            });

        /// <summary>
        /// إضافة دليل بيد المسؤول أو المحقّق أثناء العمل المفتوح؛
        /// المرجع نص معتم لا يُفتح هنا.
        /// </summary>
        public SiteControlResult<SiteControlItem> AddEvidence(
            Guid id, string actor, SiteEvidenceKind kind,
            string reference, string? description, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (!item.IsOpenWork)
                    return InvalidFrom(item, "إضافة دليل");
                if (!SamePerson(actor, item.Responsible)
                    && !SamePerson(actor, item.Verifier))
                    return ActorFail("الدليل يضيفه المسؤول أو المحقّق.");
                var cleanReference = Clean(reference);
                if (cleanReference is null)
                    return Fail(SiteControlError.Validation,
                        "مرجع الدليل مطلوب.");
                var evidence = new SiteEvidence(
                    Guid.NewGuid(), kind, cleanReference,
                    Clean(description), actor.Trim(), now);
                var updated = item with
                {
                    Evidence = item.Evidence.Concat(new[] { evidence }).ToArray()
                };
                return Store(WithHistory(
                    updated, now, actor, SiteControlAction.EvidenceAdded,
                    item.Status, $"{kind}: {cleanReference}"));
            });

        /// <summary>
        /// قيد التنفيذ ← بانتظار التحقق، بيد المسؤول، وبملاحظة ودليل
        /// مؤهّل أُضيف بعد آخر رفض/إعادة فتح.
        /// </summary>
        public SiteControlResult<SiteControlItem> SubmitForVerification(
            Guid id, string actor, string note, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.InProgress)
                    return InvalidFrom(item, "التقديم للتحقق");
                if (!SamePerson(actor, item.Responsible))
                    return ActorFail("المسؤول وحده يقدّم للتحقق.");
                var cleanNote = Clean(note);
                if (cleanNote is null)
                    return Fail(SiteControlError.Validation,
                        "ملاحظة التقديم للتحقق مطلوبة.");
                if (!item.HasQualifyingEvidence)
                    return Fail(SiteControlError.EvidenceRequired,
                        item.Kind == SiteItemKind.Rfi
                            ? "يلزم رد مكتوب أو مستند أو رسم قبل التقديم للتحقق."
                            : "يلزم صورة أو تقرير معاينة أو مستند قبل التقديم للتحقق.");
                return Store(WithHistory(
                    item, now, actor,
                    SiteControlAction.SubmittedForVerification,
                    SiteItemStatus.AwaitingVerification, cleanNote));
            });

        /// <summary>
        /// بانتظار التحقق ← مغلق، بيد المحقّق وحده، وبملاحظة إغلاق
        /// ودليل مؤهّل قائم (يُعاد فحصه لحظة الإغلاق).
        /// </summary>
        public SiteControlResult<SiteControlItem> Close(
            Guid id, string actor, string closureNote, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.AwaitingVerification)
                    return InvalidFrom(item, "الإغلاق");
                if (!SamePerson(actor, item.Verifier))
                    return ActorFail("المحقّق وحده يغلق البند.");
                var cleanNote = Clean(closureNote);
                if (cleanNote is null)
                    return Fail(SiteControlError.Validation,
                        "ملاحظة الإغلاق مطلوبة.");
                if (!item.HasQualifyingEvidence)
                    return Fail(SiteControlError.EvidenceRequired,
                        "لا إغلاق بلا دليل مؤهّل.");
                _notified.Remove(item.Id);
                return Store(WithHistory(
                    item with
                    {
                        ClosedAt = now,
                        ClosedBy = actor.Trim(),
                        ClosureNote = cleanNote
                    },
                    now, actor, SiteControlAction.Closed,
                    SiteItemStatus.Closed, cleanNote));
            });

        /// <summary>
        /// بانتظار التحقق ← قيد التنفيذ برفض المحقّق وسببه؛ الاستحقاق
        /// لا يمتد بالرفض، ويلزم دليل جديد قبل إعادة التقديم.
        /// </summary>
        public SiteControlResult<SiteControlItem> RejectVerification(
            Guid id, string actor, string reason, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.AwaitingVerification)
                    return InvalidFrom(item, "رفض التحقق");
                if (!SamePerson(actor, item.Verifier))
                    return ActorFail("المحقّق وحده يرفض التحقق.");
                var why = Clean(reason);
                if (why is null)
                    return Fail(SiteControlError.Validation,
                        "سبب رفض التحقق مطلوب.");
                return Store(WithHistory(
                    item with
                    {
                        EvidenceBaseline = item.Evidence.Count,
                        RejectionCount = item.RejectionCount + 1
                    },
                    now, actor, SiteControlAction.VerificationRejected,
                    SiteItemStatus.InProgress, why));
            });

        /// <summary>
        /// إلغاء بسبب بيد الرافع أو المحقّق من مسودة/مفتوح/قيد التنفيذ؛
        /// ما ينتظر التحقق يُرفض أولًا حتى لا يختفي عمل مقدَّم بالإلغاء.
        /// </summary>
        public SiteControlResult<SiteControlItem> Cancel(
            Guid id, string actor, string reason, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status is not (SiteItemStatus.Draft
                        or SiteItemStatus.Open
                        or SiteItemStatus.InProgress))
                    return InvalidFrom(item, "الإلغاء");
                if (!IsRaiserOrVerifier(item, actor))
                    return ActorFail("الإلغاء بيد الرافع أو المحقّق.");
                var why = Clean(reason);
                if (why is null)
                    return Fail(SiteControlError.Validation,
                        "سبب الإلغاء مطلوب.");
                _notified.Remove(item.Id);
                return Store(WithHistory(
                    item with { CancelReason = why }, now, actor,
                    SiteControlAction.Cancelled,
                    SiteItemStatus.Cancelled, why));
            });

        /// <summary>
        /// مغلق ← مفتوح بيد المحقّق وبسبب واستحقاق جديد لا يسبق اليوم؛
        /// يبقى الدليل والسجلّ، ويلزم دليل جديد قبل أي إغلاق لاحق.
        /// </summary>
        public SiteControlResult<SiteControlItem> Reopen(
            Guid id, string actor, string reason,
            DateOnly newDueDate, DateTimeOffset now) =>
            Transition(id, actor, now, item =>
            {
                if (item.Status != SiteItemStatus.Closed)
                    return InvalidFrom(item, "إعادة الفتح");
                if (!SamePerson(actor, item.Verifier))
                    return ActorFail("المحقّق وحده يعيد فتح المغلق.");
                var why = Clean(reason);
                if (why is null)
                    return Fail(SiteControlError.Validation,
                        "سبب إعادة الفتح مطلوب.");
                if (newDueDate < DateOnly.FromDateTime(now.DateTime))
                    return Fail(SiteControlError.Validation,
                        "استحقاق إعادة الفتح لا يسبق اليوم.");
                _notified.Remove(item.Id);
                return Store(WithHistory(
                    item with
                    {
                        DueDate = newDueDate,
                        EvidenceBaseline = item.Evidence.Count,
                        ReopenCount = item.ReopenCount + 1,
                        ClosedAt = null,
                        ClosedBy = null,
                        ClosureNote = null
                    },
                    now, actor, SiteControlAction.Reopened,
                    SiteItemStatus.Open,
                    $"{why} (استحقاق جديد {newDueDate:yyyy-MM-dd})"));
            });

        // ---------- استعلامات ----------

        public SiteControlItem? Get(Guid id)
        {
            lock (_gate)
                return _items.TryGetValue(id, out var item) ? item : null;
        }

        /// <summary>قائمة مرشّحة مرتّبة بالاستحقاق ثم الأولوية الأعلى ثم الرقم.</summary>
        public IReadOnlyList<SiteControlItem> List(
            SiteItemKind? kind = null,
            SiteItemStatus? status = null,
            string? responsible = null,
            string? projectRef = null,
            DateOnly? overdueOn = null)
        {
            lock (_gate)
            {
                return _items.Values
                    .Where(i => kind is null || i.Kind == kind.Value)
                    .Where(i => status is null || i.Status == status.Value)
                    .Where(i => responsible is null
                        || SamePerson(i.Responsible, responsible))
                    .Where(i => projectRef is null
                        || string.Equals(i.ProjectRef, projectRef.Trim(),
                            StringComparison.OrdinalIgnoreCase))
                    .Where(i => overdueOn is null || i.IsOverdue(overdueOn.Value))
                    .OrderBy(i => i.DueDate)
                    .ThenByDescending(i => i.Priority)
                    .ThenBy(i => i.Code, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        /// <summary>المتأخر الآن، الأشد تأخيرًا أولًا ثم الأعلى أولوية.</summary>
        public IReadOnlyList<SiteControlItem> Overdue(DateOnly today)
        {
            lock (_gate)
            {
                return _items.Values
                    .Where(i => i.IsOverdue(today))
                    .OrderByDescending(i => i.DaysOverdue(today))
                    .ThenByDescending(i => i.Priority)
                    .ThenBy(i => i.Code, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        /// <summary>عمل مفتوح يستحق اليوم أو خلال عدد الأيام المعطى.</summary>
        public IReadOnlyList<SiteControlItem> DueSoon(
            DateOnly today, int withinDays)
        {
            if (withinDays < 0)
                throw new ArgumentOutOfRangeException(nameof(withinDays));
            var limit = today.AddDays(withinDays);
            lock (_gate)
            {
                return _items.Values
                    .Where(i => i.IsOpenWork
                        && i.DueDate >= today && i.DueDate <= limit)
                    .OrderBy(i => i.DueDate)
                    .ThenByDescending(i => i.Priority)
                    .ThenBy(i => i.Code, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        public SiteControlSummary Summary(DateOnly today)
        {
            lock (_gate)
            {
                var all = _items.Values.ToArray();
                return new SiteControlSummary(
                    Total: all.Length,
                    Draft: all.Count(i => i.Status == SiteItemStatus.Draft),
                    Open: all.Count(i => i.Status == SiteItemStatus.Open),
                    InProgress: all.Count(
                        i => i.Status == SiteItemStatus.InProgress),
                    AwaitingVerification: all.Count(
                        i => i.Status == SiteItemStatus.AwaitingVerification),
                    Closed: all.Count(i => i.Status == SiteItemStatus.Closed),
                    Cancelled: all.Count(
                        i => i.Status == SiteItemStatus.Cancelled),
                    Overdue: all.Count(i => i.IsOverdue(today)),
                    RfiOpenWork: all.Count(
                        i => i.Kind == SiteItemKind.Rfi && i.IsOpenWork),
                    PunchOpenWork: all.Count(
                        i => i.Kind == SiteItemKind.Punch && i.IsOpenWork));
            }
        }

        // ---------- تصعيد ----------

        /// <summary>إشعارات المستوى الحالي لكل متأخر، بلا تسجيل ولا إرسال.</summary>
        public IReadOnlyList<SiteEscalationNotice> PeekEscalations(
            DateOnly today)
        {
            lock (_gate)
            {
                return _items.Values
                    .Select(i => SiteEscalationPolicy.NoticeFor(i, today))
                    .Where(n => n is not null)
                    .Select(n => n!)
                    .OrderByDescending(n => n.Level)
                    .ThenByDescending(n => n.DaysOverdue)
                    .ThenBy(n => n.Code, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        /// <summary>
        /// إشعارات جديدة فقط: مستوى أعلى مما أُشعر به البند من قبل،
        /// وتُسجَّل حتى لا تتكرر في الاستدعاء التالي بالمستوى نفسه.
        /// تمديد الاستحقاق أو الإغلاق أو الإلغاء أو إعادة الفتح
        /// يصفّر التسجيل.
        /// </summary>
        public IReadOnlyList<SiteEscalationNotice> CollectEscalations(
            DateTimeOffset now)
        {
            var today = DateOnly.FromDateTime(now.DateTime);
            lock (_gate)
            {
                var notices = new List<SiteEscalationNotice>();
                foreach (var item in _items.Values
                             .OrderBy(i => i.Code, StringComparer.Ordinal))
                {
                    var level = SiteEscalationPolicy.LevelFor(item, today);
                    if (level == SiteEscalationLevel.None)
                    {
                        _notified.Remove(item.Id);
                        continue;
                    }
                    var already = _notified.TryGetValue(item.Id, out var seen)
                        ? seen
                        : SiteEscalationLevel.None;
                    if (level <= already) continue;

                    var notice = SiteEscalationPolicy.NoticeFor(item, today);
                    if (notice is null) continue;
                    _notified[item.Id] = level;
                    notices.Add(notice);
                }
                return notices
                    .OrderByDescending(n => n.Level)
                    .ThenByDescending(n => n.DaysOverdue)
                    .ThenBy(n => n.Code, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        // ---------- مساعدات داخلية ----------

        private SiteControlResult<SiteControlItem> Transition(
            Guid id, string actor, DateTimeOffset now,
            Func<SiteControlItem, SiteControlResult<SiteControlItem>> body)
        {
            if (Clean(actor) is null)
                return Fail(SiteControlError.Validation, "الفاعل مطلوب.");
            lock (_gate)
            {
                if (!_items.TryGetValue(id, out var item))
                    return Fail(SiteControlError.NotFound, "البند غير موجود.");
                var last = item.History[item.History.Count - 1];
                if (now < last.At)
                    return Fail(SiteControlError.Validation,
                        "وقت العملية يسبق آخر قيد في سجلّ البند.");
                return body(item);
            }
        }

        private SiteControlResult<SiteControlItem> Store(SiteControlItem item)
        {
            _items[item.Id] = item;
            return SiteControlResult<SiteControlItem>.Ok(item);
        }

        private static SiteControlItem WithHistory(
            SiteControlItem item, DateTimeOffset now, string actor,
            SiteControlAction action, SiteItemStatus toStatus, string? note) =>
            item with
            {
                Status = toStatus,
                History = item.History.Concat(new[]
                {
                    new SiteControlHistoryEntry(
                        now, actor.Trim(), action,
                        item.Status, toStatus, note)
                }).ToArray()
            };

        private static bool IsRaiserOrVerifier(
            SiteControlItem item, string actor) =>
            SamePerson(actor, item.RaisedBy)
            || SamePerson(actor, item.Verifier);

        private static bool SamePerson(string? a, string? b) =>
            a is not null && b is not null
            && string.Equals(a.Trim(), b.Trim(),
                StringComparison.OrdinalIgnoreCase);

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static SiteControlResult<SiteControlItem> Fail(
            SiteControlError error, string message) =>
            SiteControlResult<SiteControlItem>.Fail(error, message);

        private static SiteControlResult<SiteControlItem> ActorFail(
            string message) => Fail(SiteControlError.ActorNotAllowed, message);

        private static SiteControlResult<SiteControlItem> InvalidFrom(
            SiteControlItem item, string operation) =>
            Fail(SiteControlError.InvalidTransition,
                $"{operation} غير متاح من حالة " +
                $"{SiteControlLabels.StatusArabic(item.Status)}.");
    }
}
