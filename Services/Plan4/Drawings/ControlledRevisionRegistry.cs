
namespace SimpleAccountingAppNew.Services.Plan4.Drawings
{
    /// <summary>
    /// سجل ضبط إصدارات الرسومات والمستندات (خطة 4، مسار 7).
    ///
    /// الثوابت التي يفرضها السجل ولا يتركها لانضباط المستدعي:
    /// 1) لكل مستند إصدار حالي واحد على الأكثر، وهو المعتمد وحده.
    /// 2) الاعتماد بعد التقديم للمراجعة، وبغير مُنشئ الإصدار
    ///    (قابل للتعطيل صراحة عند الإنشاء إن لزم مكتب صغير).
    /// 3) اعتماد إصدار جديد يستبدل الحالي السابق ذرّيًا في
    ///    العملية نفسها، فلا لحظة فيها حاليان ولا لحظة بلا حالي
    ///    أثناء الاستبدال.
    /// 4) الملغي والمستبدَل لا يُنفَّذان أبدًا، وإلغاء الحالي لا
    ///    يُحيي المستبدَل قبله؛ يبقى المستند بلا إصدار للتنفيذ
    ///    حتى يُعتمد إصدار جديد.
    /// 5) لكل إصدار بصمة SHA-256، ولا يتكرر محتوى بعينه ولا
    ///    وسم إصدار بعينه داخل المستند نفسه.
    ///
    /// السجل في الذاكرة وبلا قاعدة ولا واجهة ولا ملفات؛ الحفظ
    /// لاحقًا بلقطات <see cref="ControlledRevisionSnapshot"/>
    /// واسترجاعها عبر <see cref="TryRestore"/> الذي يرفض أي
    /// مجموعة تكسر الثوابت أعلاه. كل العمليات مقفلة داخليًا،
    /// فاعتمادان متزامنان لا ينتجان حاليين.
    /// </summary>
    public sealed class ControlledRevisionRegistry
    {
        private readonly object _gate = new();
        private readonly List<Entry> _entries = new();
        private readonly bool _requireDistinctApprover;

        public ControlledRevisionRegistry(bool requireDistinctApprover = true) =>
            _requireDistinctApprover = requireDistinctApprover;

        public bool RequireDistinctApprover => _requireDistinctApprover;

        // ------------------------------------------------ تسجيل

        /// <summary>تسجيل إصدار جديد مسودة من محتواه الفعلي.</summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> RegisterRevision(
            string documentCode, string documentTitle,
            ControlledDocumentKind kind, string revisionLabel,
            byte[] content, string createdBy, DateTimeOffset createdAt)
        {
            if (content is null || content.Length == 0)
                return Fail(ControlledRevisionError.Validation,
                    "محتوى الإصدار مطلوب؛ لا يُسجَّل إصدار فارغ.");
            return RegisterCore(documentCode, documentTitle, kind,
                revisionLabel,
                RevisionFingerprint.ComputeSha256Hex(content),
                content.LongLength, createdBy, createdAt);
        }

        /// <summary>
        /// تسجيل إصدار ببصمة محسوبة سلفًا (ملف كبير لا يُحمَّل
        /// كله)، مع طوله بالبايت.
        /// </summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot>
            RegisterRevisionWithFingerprint(
                string documentCode, string documentTitle,
                ControlledDocumentKind kind, string revisionLabel,
                string sha256Hex, long contentLength,
                string createdBy, DateTimeOffset createdAt)
        {
            string? sha = RevisionFingerprint.NormalizeSha256Hex(sha256Hex);
            if (sha is null)
                return Fail(ControlledRevisionError.Validation,
                    "بصمة SHA-256 غير صالحة؛ يلزم 64 حرفًا ست عشريًا.");
            if (contentLength <= 0)
                return Fail(ControlledRevisionError.Validation,
                    "حجم محتوى الإصدار يجب أن يكون أكبر من صفر.");
            return RegisterCore(documentCode, documentTitle, kind,
                revisionLabel, sha, contentLength, createdBy, createdAt);
        }

        private ControlledRevisionResult<ControlledRevisionSnapshot> RegisterCore(
            string documentCode, string documentTitle,
            ControlledDocumentKind kind, string revisionLabel,
            string sha256, long contentLength,
            string createdBy, DateTimeOffset createdAt)
        {
            lock (_gate)
            {
                var invalid = ValidateNewRevision(documentCode, documentTitle,
                    kind, revisionLabel, sha256, createdBy, createdAt,
                    requireExistingDocument: false);
                if (invalid is not null) return invalid;

                var entry = new Entry
                {
                    Id = Guid.NewGuid(),
                    DocumentCode = Clean(documentCode),
                    DocumentTitle = Clean(documentTitle),
                    Kind = kind,
                    RevisionNumber = NextRevisionNumber(documentCode),
                    RevisionLabel = Clean(revisionLabel),
                    Status = ControlledRevisionStatus.Draft,
                    IsCurrent = false,
                    Sha256 = sha256,
                    ContentLength = contentLength,
                    CreatedBy = Clean(createdBy),
                    CreatedAt = createdAt,
                    LastEventAt = createdAt
                };
                _entries.Add(entry);
                return Ok(entry, "سُجّل الإصدار مسودة؛ لا يُنفَّذ قبل اعتماده.");
            }
        }

        // ------------------------------------------------ دورة الاعتماد

        /// <summary>تقديم مسودة أو مرفوض للمراجعة.</summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> SubmitForReview(
            Guid revisionId, string actor, DateTimeOffset at)
        {
            lock (_gate)
            {
                var (entry, error) = FindForTransition(revisionId, actor, at);
                if (error is not null) return error;
                if (entry!.Status is not (ControlledRevisionStatus.Draft
                        or ControlledRevisionStatus.Rejected))
                    return InvalidTransition(entry, "التقديم للمراجعة");

                entry.Status = ControlledRevisionStatus.UnderReview;
                entry.SubmittedBy = Clean(actor);
                entry.SubmittedAt = at;
                entry.RejectedBy = null;
                entry.RejectedAt = null;
                entry.RejectionReason = null;
                entry.LastEventAt = at;
                return Ok(entry, "قُدّم الإصدار للمراجعة.");
            }
        }

        /// <summary>
        /// اعتماد إصدار قيد المراجعة: يصير الحالي الوحيد،
        /// ويُستبدَل الحالي السابق في العملية نفسها.
        /// </summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> Approve(
            Guid revisionId, string approver, DateTimeOffset at)
        {
            lock (_gate)
            {
                var (entry, error) = FindForTransition(revisionId, approver, at);
                if (error is not null) return error;
                if (entry!.Status != ControlledRevisionStatus.UnderReview)
                    return InvalidTransition(entry, "الاعتماد");
                if (_requireDistinctApprover
                    && SamePerson(approver, entry.CreatedBy))
                    return Fail(ControlledRevisionError.SelfApproval,
                        "لا يعتمد مُنشئ الإصدار إصداره بنفسه؛ يلزم معتمِد آخر.");

                MakeCurrent(entry, Clean(approver), at);
                return Ok(entry,
                    "اعتُمد الإصدار وصار الحالي الوحيد للتنفيذ.");
            }
        }

        /// <summary>رفض إصدار قيد المراجعة بسبب مكتوب؛ يمكن إعادة تقديمه.</summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> Reject(
            Guid revisionId, string actor, string reason, DateTimeOffset at)
        {
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(reason))
                    return Fail(ControlledRevisionError.ReasonRequired,
                        "سبب الرفض مطلوب.");
                var (entry, error) = FindForTransition(revisionId, actor, at);
                if (error is not null) return error;
                if (entry!.Status != ControlledRevisionStatus.UnderReview)
                    return InvalidTransition(entry, "الرفض");

                entry.Status = ControlledRevisionStatus.Rejected;
                entry.RejectedBy = Clean(actor);
                entry.RejectedAt = at;
                entry.RejectionReason = Clean(reason);
                entry.LastEventAt = at;
                return Ok(entry, "رُفض الإصدار؛ لا يُنفَّذ.");
            }
        }

        /// <summary>
        /// إلغاء إصدار بسبب مكتوب. إلغاء الحالي يترك المستند
        /// بلا إصدار للتنفيذ ولا يُحيي أي مستبدَل سابق.
        /// المستبدَل والملغي أصلًا لا يُلغيان من جديد.
        /// </summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> Cancel(
            Guid revisionId, string actor, string reason, DateTimeOffset at)
        {
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(reason))
                    return Fail(ControlledRevisionError.ReasonRequired,
                        "سبب الإلغاء مطلوب.");
                var (entry, error) = FindForTransition(revisionId, actor, at);
                if (error is not null) return error;
                if (entry!.Status is ControlledRevisionStatus.Superseded
                        or ControlledRevisionStatus.Cancelled)
                    return InvalidTransition(entry, "الإلغاء");

                entry.Status = ControlledRevisionStatus.Cancelled;
                entry.IsCurrent = false;
                entry.CancelledBy = Clean(actor);
                entry.CancelledAt = at;
                entry.CancellationReason = Clean(reason);
                entry.LastEventAt = at;
                return Ok(entry,
                    "أُلغي الإصدار؛ ممنوع تنفيذه من الآن.");
            }
        }

        // ------------------------------------------------ استبدال ذرّي

        /// <summary>
        /// استبدال الحالي بإصدار جديد معتمد في خطوة واحدة
        /// ذرّية: تُفحص كل الشروط قبل أي تعديل، فإذا فشل
        /// الاستبدال بقي الحالي السابق كما هو قابلًا للتنفيذ
        /// ولم يُسجَّل الإصدار الجديد أصلًا.
        /// </summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot> ReplaceCurrent(
            string documentCode, string revisionLabel, byte[] content,
            string createdBy, string approvedBy, DateTimeOffset at)
        {
            if (content is null || content.Length == 0)
                return Fail(ControlledRevisionError.Validation,
                    "محتوى الإصدار البديل مطلوب؛ لا يُستبدَل بفراغ.");
            return ReplaceCurrentCore(documentCode, revisionLabel,
                RevisionFingerprint.ComputeSha256Hex(content),
                content.LongLength, createdBy, approvedBy, at);
        }

        /// <summary>استبدال ذرّي ببصمة محسوبة سلفًا لملف كبير.</summary>
        public ControlledRevisionResult<ControlledRevisionSnapshot>
            ReplaceCurrentWithFingerprint(
                string documentCode, string revisionLabel,
                string sha256Hex, long contentLength,
                string createdBy, string approvedBy, DateTimeOffset at)
        {
            string? sha = RevisionFingerprint.NormalizeSha256Hex(sha256Hex);
            if (sha is null)
                return Fail(ControlledRevisionError.Validation,
                    "بصمة SHA-256 غير صالحة؛ يلزم 64 حرفًا ست عشريًا.");
            if (contentLength <= 0)
                return Fail(ControlledRevisionError.Validation,
                    "حجم محتوى الإصدار يجب أن يكون أكبر من صفر.");
            return ReplaceCurrentCore(documentCode, revisionLabel, sha,
                contentLength, createdBy, approvedBy, at);
        }

        private ControlledRevisionResult<ControlledRevisionSnapshot>
            ReplaceCurrentCore(
                string documentCode, string revisionLabel,
                string sha256, long contentLength,
                string createdBy, string approvedBy, DateTimeOffset at)
        {
            lock (_gate)
            {
                var existing = DocumentEntries(documentCode);
                if (existing.Count == 0)
                    return Fail(ControlledRevisionError.DocumentNotFound,
                        "المستند غير مسجل؛ سجّل إصداره الأول ثم اعتمده.");
                if (string.IsNullOrWhiteSpace(approvedBy))
                    return Fail(ControlledRevisionError.Validation,
                        "المعتمِد مطلوب.");
                if (_requireDistinctApprover
                    && SamePerson(approvedBy, createdBy))
                    return Fail(ControlledRevisionError.SelfApproval,
                        "لا يعتمد مُنشئ الإصدار البديل إصداره بنفسه.");

                var first = existing[0];
                var invalid = ValidateNewRevision(documentCode,
                    first.DocumentTitle, first.Kind, revisionLabel,
                    sha256, createdBy, at, requireExistingDocument: true);
                if (invalid is not null) return invalid;

                var entry = new Entry
                {
                    Id = Guid.NewGuid(),
                    DocumentCode = first.DocumentCode,
                    DocumentTitle = first.DocumentTitle,
                    Kind = first.Kind,
                    RevisionNumber = NextRevisionNumber(documentCode),
                    RevisionLabel = Clean(revisionLabel),
                    Status = ControlledRevisionStatus.UnderReview,
                    IsCurrent = false,
                    Sha256 = sha256,
                    ContentLength = contentLength,
                    CreatedBy = Clean(createdBy),
                    CreatedAt = at,
                    SubmittedBy = Clean(createdBy),
                    SubmittedAt = at,
                    LastEventAt = at
                };
                _entries.Add(entry);
                MakeCurrent(entry, Clean(approvedBy), at);
                return Ok(entry,
                    "استُبدل الإصدار الحالي؛ البديل هو الحالي الوحيد للتنفيذ.");
            }
        }

        /// <summary>الاعتماد الفعلي واستبدال الحالي السابق، داخل القفل.</summary>
        private void MakeCurrent(Entry entry, string approver, DateTimeOffset at)
        {
            foreach (var other in _entries.Where(e =>
                         e.Id != entry.Id && e.IsCurrent
                         && SameCode(e.DocumentCode, entry.DocumentCode)))
            {
                other.Status = ControlledRevisionStatus.Superseded;
                other.IsCurrent = false;
                other.SupersededByRevisionId = entry.Id;
                other.SupersededAt = at;
                other.LastEventAt = at;
            }
            entry.Status = ControlledRevisionStatus.Approved;
            entry.IsCurrent = true;
            entry.ApprovedBy = approver;
            entry.ApprovedAt = at;
            entry.LastEventAt = at;
        }

        // ------------------------------------------------ استعلام وتنفيذ

        /// <summary>الإصدار الحالي الوحيد لمستند، أو null إن لا معتمد بعد.</summary>
        public ControlledRevisionSnapshot? GetCurrent(string documentCode)
        {
            lock (_gate)
                return _entries
                    .FirstOrDefault(e => e.IsCurrent
                        && SameCode(e.DocumentCode, documentCode))
                    ?.ToSnapshot();
        }

        public ControlledRevisionSnapshot? GetById(Guid revisionId)
        {
            lock (_gate)
                return _entries.FirstOrDefault(e => e.Id == revisionId)
                    ?.ToSnapshot();
        }

        /// <summary>كل إصدارات مستند مرتبة برقم الإصدار.</summary>
        public IReadOnlyList<ControlledRevisionSnapshot> History(
            string documentCode)
        {
            lock (_gate)
                return _entries
                    .Where(e => SameCode(e.DocumentCode, documentCode))
                    .OrderBy(e => e.RevisionNumber)
                    .Select(e => e.ToSnapshot())
                    .ToArray();
        }

        /// <summary>الإصدارات الحالية لكل المستندات، مرتبة بالكود.</summary>
        public IReadOnlyList<ControlledRevisionSnapshot> ListCurrent()
        {
            lock (_gate)
                return _entries.Where(e => e.IsCurrent)
                    .OrderBy(e => e.DocumentCode,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(e => e.ToSnapshot())
                    .ToArray();
        }

        /// <summary>كل اللقطات، للحفظ أو التدقيق.</summary>
        public IReadOnlyList<ControlledRevisionSnapshot> SnapshotAll()
        {
            lock (_gate)
                return _entries
                    .OrderBy(e => e.DocumentCode,
                        StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.RevisionNumber)
                    .Select(e => e.ToSnapshot())
                    .ToArray();
        }

        /// <summary>
        /// هل يجوز تنفيذ هذا الإصدار بعينه؟ لا إلا إن كان
        /// الحالي المعتمد، وإن قُدّم محتوى النسخة المزمع
        /// تنفيذها وجب أن تطابق بصمته البصمة المعتمدة.
        /// </summary>
        public ControlledExecutionDecision CheckExecutable(
            Guid revisionId, byte[]? presentedContent = null)
        {
            lock (_gate)
            {
                var entry = _entries.FirstOrDefault(e => e.Id == revisionId);
                return DecideExecutable(entry, presentedContent);
            }
        }

        /// <summary>
        /// فحص نسخة ورقية أو ملف متداول بكود المستند ووسم
        /// الإصدار المطبوع عليه، وهو موضع منع تنفيذ الملغي
        /// والمستبدَل عمليًا في الموقع.
        /// </summary>
        public ControlledExecutionDecision CheckExecutable(
            string documentCode, string revisionLabel,
            byte[]? presentedContent = null)
        {
            lock (_gate)
            {
                var entry = _entries.FirstOrDefault(e =>
                    SameCode(e.DocumentCode, documentCode)
                    && string.Equals(e.RevisionLabel, Clean(revisionLabel),
                        StringComparison.OrdinalIgnoreCase));
                return DecideExecutable(entry, presentedContent);
            }
        }

        private static ControlledExecutionDecision DecideExecutable(
            Entry? entry, byte[]? presentedContent)
        {
            if (entry is null)
                return new(false, ExecutionBlockReason.RevisionNotFound,
                    "الإصدار غير مسجل؛ لا يُنفَّذ ما لا يُعرف.", null);
            var snapshot = entry.ToSnapshot();
            if (entry.Status == ControlledRevisionStatus.Cancelled)
                return new(false, ExecutionBlockReason.Cancelled,
                    $"الإصدار {entry.RevisionLabel} ملغي"
                    + (string.IsNullOrWhiteSpace(entry.CancellationReason)
                        ? "؛ ممنوع تنفيذه."
                        : $" ({entry.CancellationReason})؛ ممنوع تنفيذه."),
                    snapshot);
            if (entry.Status == ControlledRevisionStatus.Superseded)
                return new(false, ExecutionBlockReason.Superseded,
                    $"الإصدار {entry.RevisionLabel} مستبدَل بإصدار أحدث؛ "
                    + "ممنوع تنفيذه، نفّذ الحالي فقط.", snapshot);
            if (entry.Status != ControlledRevisionStatus.Approved)
                return new(false, ExecutionBlockReason.NotApproved,
                    $"الإصدار {entry.RevisionLabel} غير معتمد "
                    + $"({StatusAr(entry.Status)})؛ لا يُنفَّذ.", snapshot);
            if (!entry.IsCurrent)
                return new(false, ExecutionBlockReason.NotCurrent,
                    $"الإصدار {entry.RevisionLabel} ليس الحالي؛ لا يُنفَّذ.",
                    snapshot);
            if (presentedContent is not null
                && !RevisionFingerprint.Matches(entry.Sha256, presentedContent))
                return new(false, ExecutionBlockReason.FingerprintMismatch,
                    "بصمة النسخة المقدَّمة لا تطابق بصمة الإصدار المعتمد؛ "
                    + "أوقف التنفيذ وتحقق من الملف.", snapshot);
            return new(true, ExecutionBlockReason.None,
                $"الإصدار {entry.RevisionLabel} هو الحالي المعتمد؛ "
                + "يجوز تنفيذه.", snapshot);
        }

        /// <summary>هل محتوى مقدَّم هو عين محتوى إصدار مسجل؟</summary>
        public bool VerifyContent(Guid revisionId, byte[] content)
        {
            if (content is null) return false;
            lock (_gate)
            {
                var entry = _entries.FirstOrDefault(e => e.Id == revisionId);
                return entry is not null
                    && RevisionFingerprint.Matches(entry.Sha256, content);
            }
        }

        public static string StatusAr(ControlledRevisionStatus status) =>
            status switch
            {
                ControlledRevisionStatus.Draft => "مسودة",
                ControlledRevisionStatus.UnderReview => "قيد المراجعة",
                ControlledRevisionStatus.Approved => "معتمد حالي",
                ControlledRevisionStatus.Rejected => "مرفوض",
                ControlledRevisionStatus.Superseded => "مستبدَل",
                ControlledRevisionStatus.Cancelled => "ملغي",
                _ => status.ToString()
            };

        // ------------------------------------------------ سلامة واسترجاع

        /// <summary>مخالفات الثوابت في الحالة الحالية؛ فارغة إن سليمة.</summary>
        public IReadOnlyList<string> ValidateInvariants()
        {
            lock (_gate)
                return ValidateSnapshots(
                    _entries.Select(e => e.ToSnapshot()).ToArray(),
                    _requireDistinctApprover);
        }

        /// <summary>
        /// استرجاع سجل من لقطات محفوظة. أي كسر للثوابت —
        /// حاليان لمستند، حالي ملغي أو مستبدَل أو غير معتمد،
        /// تكرار رقم أو وسم أو بصمة، بصمة فاسدة — يرفض
        /// الاسترجاع كله ولا يبني سجلًا نصف سليم.
        /// </summary>
        public static bool TryRestore(
            IEnumerable<ControlledRevisionSnapshot> snapshots,
            out ControlledRevisionRegistry? registry,
            out IReadOnlyList<string> errors,
            bool requireDistinctApprover = true)
        {
            registry = null;
            if (snapshots is null)
            {
                errors = new[] { "لا لقطات للاسترجاع." };
                return false;
            }
            var list = snapshots.ToArray();
            errors = ValidateSnapshots(list, requireDistinctApprover);
            if (errors.Count > 0) return false;

            var restored = new ControlledRevisionRegistry(
                requireDistinctApprover);
            foreach (var s in list)
                restored._entries.Add(Entry.FromSnapshot(s));
            registry = restored;
            return true;
        }

        private static IReadOnlyList<string> ValidateSnapshots(
            IReadOnlyList<ControlledRevisionSnapshot> list,
            bool requireDistinctApprover)
        {
            var errors = new List<string>();
            foreach (var s in list)
            {
                string who = $"{Clean(s.DocumentCode)}/{Clean(s.RevisionLabel)}";
                if (s.Id == Guid.Empty)
                    errors.Add($"{who}: معرّف الإصدار فارغ.");
                if (string.IsNullOrWhiteSpace(s.DocumentCode)
                    || string.IsNullOrWhiteSpace(s.DocumentTitle)
                    || string.IsNullOrWhiteSpace(s.RevisionLabel)
                    || string.IsNullOrWhiteSpace(s.CreatedBy))
                    errors.Add($"{who}: كود أو عنوان أو وسم أو مُنشئ مفقود.");
                if (!Enum.IsDefined(s.Kind) || !Enum.IsDefined(s.Status))
                    errors.Add($"{who}: نوع أو حالة غير معروفة.");
                if (s.RevisionNumber < 1)
                    errors.Add($"{who}: رقم الإصدار يجب أن يبدأ من 1.");
                if (!RevisionFingerprint.IsValidSha256Hex(s.Sha256))
                    errors.Add($"{who}: بصمة SHA-256 فاسدة.");
                if (s.ContentLength <= 0)
                    errors.Add($"{who}: حجم المحتوى غير صالح.");
                if (s.IsCurrent
                    && s.Status != ControlledRevisionStatus.Approved)
                    errors.Add($"{who}: الإصدار الحالي يجب أن يكون معتمدًا، "
                        + $"لا «{StatusAr(s.Status)}».");
                if (!s.IsCurrent
                    && s.Status == ControlledRevisionStatus.Approved)
                    errors.Add($"{who}: معتمد لكنه ليس الحالي؛ "
                        + "المستبدَل تُغيَّر حالته عند الاستبدال.");
                if (s.Status is ControlledRevisionStatus.Approved
                        or ControlledRevisionStatus.Superseded)
                {
                    if (string.IsNullOrWhiteSpace(s.ApprovedBy)
                        || s.ApprovedAt is null)
                        errors.Add($"{who}: اعتماد بلا معتمِد أو تاريخ.");
                    else if (requireDistinctApprover
                        && SamePerson(s.ApprovedBy, s.CreatedBy))
                        errors.Add($"{who}: المعتمِد هو المُنشئ نفسه.");
                }
                if (s.Status == ControlledRevisionStatus.UnderReview
                    && (string.IsNullOrWhiteSpace(s.SubmittedBy)
                        || s.SubmittedAt is null))
                    errors.Add($"{who}: قيد المراجعة بلا تقديم مسجل.");
                if (s.Status == ControlledRevisionStatus.Rejected
                    && string.IsNullOrWhiteSpace(s.RejectionReason))
                    errors.Add($"{who}: مرفوض بلا سبب.");
                if (s.Status == ControlledRevisionStatus.Superseded
                    && (s.SupersededByRevisionId is null
                        || s.SupersededAt is null))
                    errors.Add($"{who}: مستبدَل بلا بديل أو تاريخ استبدال.");
                if (s.Status == ControlledRevisionStatus.Cancelled
                    && (string.IsNullOrWhiteSpace(s.CancelledBy)
                        || s.CancelledAt is null
                        || string.IsNullOrWhiteSpace(s.CancellationReason)))
                    errors.Add($"{who}: ملغي بلا مُلغٍ أو تاريخ أو سبب.");
            }

            foreach (var dup in list.GroupBy(s => s.Id)
                         .Where(g => g.Count() > 1))
                errors.Add($"معرّف إصدار مكرر: {dup.Key}.");

            foreach (var doc in list.GroupBy(
                         s => Clean(s.DocumentCode),
                         StringComparer.OrdinalIgnoreCase))
            {
                if (doc.Count(s => s.IsCurrent) > 1)
                    errors.Add($"المستند {doc.Key}: أكثر من إصدار حالي واحد.");
                if (doc.Select(s => Clean(s.DocumentTitle))
                        .Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1
                    || doc.Select(s => s.Kind).Distinct().Count() > 1)
                    errors.Add($"المستند {doc.Key}: عنوان أو نوع متضارب "
                        + "بين إصداراته.");
                foreach (var dup in doc.GroupBy(s => s.RevisionNumber)
                             .Where(g => g.Count() > 1))
                    errors.Add($"المستند {doc.Key}: رقم الإصدار "
                        + $"{dup.Key} مكرر.");
                foreach (var dup in doc.GroupBy(
                             s => Clean(s.RevisionLabel),
                             StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                    errors.Add($"المستند {doc.Key}: وسم الإصدار "
                        + $"«{dup.Key}» مكرر.");
                foreach (var dup in doc.GroupBy(
                             s => RevisionFingerprint
                                 .NormalizeSha256Hex(s.Sha256) ?? s.Sha256,
                             StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                    errors.Add($"المستند {doc.Key}: محتوى مكرر بالبصمة "
                        + "نفسها في أكثر من إصدار.");
                foreach (var s in doc.Where(s =>
                             s.SupersededByRevisionId is not null))
                {
                    var replacement = list.FirstOrDefault(
                        x => x.Id == s.SupersededByRevisionId);
                    if (replacement is null
                        || !SameCode(replacement.DocumentCode, s.DocumentCode)
                        || replacement.RevisionNumber <= s.RevisionNumber)
                        errors.Add($"{doc.Key}/{Clean(s.RevisionLabel)}: "
                            + "بديل الاستبدال مفقود أو لمستند آخر "
                            + "أو برقم لا يعلو المستبدَل.");
                }
            }
            return errors;
        }

        // ------------------------------------------------ مساعدات داخلية

        private ControlledRevisionResult<ControlledRevisionSnapshot>?
            ValidateNewRevision(
                string documentCode, string documentTitle,
                ControlledDocumentKind kind, string revisionLabel,
                string sha256, string createdBy, DateTimeOffset createdAt,
                bool requireExistingDocument)
        {
            if (string.IsNullOrWhiteSpace(documentCode))
                return Fail(ControlledRevisionError.Validation,
                    "كود المستند أو رقم اللوحة مطلوب.");
            if (string.IsNullOrWhiteSpace(documentTitle))
                return Fail(ControlledRevisionError.Validation,
                    "عنوان المستند مطلوب.");
            if (!Enum.IsDefined(kind))
                return Fail(ControlledRevisionError.Validation,
                    "نوع المستند غير معروف.");
            if (string.IsNullOrWhiteSpace(revisionLabel))
                return Fail(ControlledRevisionError.Validation,
                    "وسم الإصدار مطلوب (مثل R01).");
            if (Clean(revisionLabel).Length > 32)
                return Fail(ControlledRevisionError.Validation,
                    "وسم الإصدار أطول من 32 حرفًا.");
            if (string.IsNullOrWhiteSpace(createdBy))
                return Fail(ControlledRevisionError.Validation,
                    "مُنشئ الإصدار مطلوب.");

            var existing = DocumentEntries(documentCode);
            if (requireExistingDocument && existing.Count == 0)
                return Fail(ControlledRevisionError.DocumentNotFound,
                    "المستند غير مسجل.");
            if (existing.Count > 0)
            {
                var first = existing[0];
                if (!string.Equals(first.DocumentTitle,
                        Clean(documentTitle),
                        StringComparison.OrdinalIgnoreCase)
                    || first.Kind != kind)
                    return Fail(ControlledRevisionError.DocumentMismatch,
                        $"الكود {Clean(documentCode)} مسجل لعنوان أو نوع "
                        + "آخر؛ لا يُعاد استخدام كود مستند لمستند مختلف.");
                if (existing.Any(e => string.Equals(e.RevisionLabel,
                        Clean(revisionLabel),
                        StringComparison.OrdinalIgnoreCase)))
                    return Fail(ControlledRevisionError.DuplicateLabel,
                        $"وسم الإصدار «{Clean(revisionLabel)}» مستخدم "
                        + "أصلًا في هذا المستند.");
                if (existing.Any(e => string.Equals(e.Sha256, sha256,
                        StringComparison.OrdinalIgnoreCase)))
                    return Fail(ControlledRevisionError.DuplicateContent,
                        "هذا المحتوى مسجل أصلًا بإصدار سابق للمستند نفسه "
                        + "(البصمة نفسها)؛ لا إصدار جديد بلا تغيير.");
                if (createdAt < existing.Max(e => e.LastEventAt))
                    return Fail(ControlledRevisionError.InvalidTimestamp,
                        "تاريخ الإصدار الجديد أسبق من آخر حدث على "
                        + "المستند؛ راجع التاريخ.");
            }
            return null;
        }

        private (Entry?, ControlledRevisionResult<ControlledRevisionSnapshot>?)
            FindForTransition(Guid revisionId, string actor, DateTimeOffset at)
        {
            if (string.IsNullOrWhiteSpace(actor))
                return (null, Fail(ControlledRevisionError.Validation,
                    "اسم منفّذ العملية مطلوب."));
            var entry = _entries.FirstOrDefault(e => e.Id == revisionId);
            if (entry is null)
                return (null, Fail(ControlledRevisionError.RevisionNotFound,
                    "الإصدار غير مسجل."));
            if (at < entry.LastEventAt)
                return (null, Fail(ControlledRevisionError.InvalidTimestamp,
                    "تاريخ العملية أسبق من آخر حدث على الإصدار؛ "
                    + "راجع التاريخ."));
            return (entry, null);
        }

        private List<Entry> DocumentEntries(string documentCode) =>
            _entries.Where(e => SameCode(e.DocumentCode, documentCode))
                .OrderBy(e => e.RevisionNumber).ToList();

        private int NextRevisionNumber(string documentCode)
        {
            var existing = DocumentEntries(documentCode);
            return existing.Count == 0
                ? 1
                : existing.Max(e => e.RevisionNumber) + 1;
        }

        private static ControlledRevisionResult<ControlledRevisionSnapshot>
            InvalidTransition(Entry entry, string operation) =>
            Fail(ControlledRevisionError.InvalidTransition,
                $"لا يصح {operation} وإصدار {entry.RevisionLabel} "
                + $"حالته «{StatusAr(entry.Status)}».");

        private static ControlledRevisionResult<ControlledRevisionSnapshot> Ok(
            Entry entry, string message) =>
            ControlledRevisionResult<ControlledRevisionSnapshot>
                .Ok(entry.ToSnapshot(), message);

        private static ControlledRevisionResult<ControlledRevisionSnapshot> Fail(
            ControlledRevisionError error, string message) =>
            ControlledRevisionResult<ControlledRevisionSnapshot>
                .Fail(error, message);

        private static string Clean(string? value) =>
            (value ?? string.Empty).Trim();

        private static bool SameCode(string? a, string? b) =>
            string.Equals(Clean(a), Clean(b),
                StringComparison.OrdinalIgnoreCase);

        private static bool SamePerson(string? a, string? b) =>
            string.Equals(Clean(a), Clean(b),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>حالة داخلية قابلة للتعديل؛ لا تخرج إلا لقطة.</summary>
        private sealed class Entry
        {
            public Guid Id;
            public string DocumentCode = string.Empty;
            public string DocumentTitle = string.Empty;
            public ControlledDocumentKind Kind;
            public int RevisionNumber;
            public string RevisionLabel = string.Empty;
            public ControlledRevisionStatus Status;
            public bool IsCurrent;
            public string Sha256 = string.Empty;
            public long ContentLength;
            public string CreatedBy = string.Empty;
            public DateTimeOffset CreatedAt;
            public string? SubmittedBy;
            public DateTimeOffset? SubmittedAt;
            public string? ApprovedBy;
            public DateTimeOffset? ApprovedAt;
            public string? RejectedBy;
            public DateTimeOffset? RejectedAt;
            public string? RejectionReason;
            public Guid? SupersededByRevisionId;
            public DateTimeOffset? SupersededAt;
            public string? CancelledBy;
            public DateTimeOffset? CancelledAt;
            public string? CancellationReason;
            public DateTimeOffset LastEventAt;

            public ControlledRevisionSnapshot ToSnapshot() => new(
                Id, DocumentCode, DocumentTitle, Kind, RevisionNumber,
                RevisionLabel, Status, IsCurrent, Sha256, ContentLength,
                CreatedBy, CreatedAt, SubmittedBy, SubmittedAt,
                ApprovedBy, ApprovedAt, RejectedBy, RejectedAt,
                RejectionReason, SupersededByRevisionId, SupersededAt,
                CancelledBy, CancelledAt, CancellationReason);

            public static Entry FromSnapshot(ControlledRevisionSnapshot s) =>
                new()
                {
                    Id = s.Id,
                    DocumentCode = Clean(s.DocumentCode),
                    DocumentTitle = Clean(s.DocumentTitle),
                    Kind = s.Kind,
                    RevisionNumber = s.RevisionNumber,
                    RevisionLabel = Clean(s.RevisionLabel),
                    Status = s.Status,
                    IsCurrent = s.IsCurrent,
                    Sha256 = RevisionFingerprint
                        .NormalizeSha256Hex(s.Sha256) ?? Clean(s.Sha256),
                    ContentLength = s.ContentLength,
                    CreatedBy = Clean(s.CreatedBy),
                    CreatedAt = s.CreatedAt,
                    SubmittedBy = s.SubmittedBy,
                    SubmittedAt = s.SubmittedAt,
                    ApprovedBy = s.ApprovedBy,
                    ApprovedAt = s.ApprovedAt,
                    RejectedBy = s.RejectedBy,
                    RejectedAt = s.RejectedAt,
                    RejectionReason = s.RejectionReason,
                    SupersededByRevisionId = s.SupersededByRevisionId,
                    SupersededAt = s.SupersededAt,
                    CancelledBy = s.CancelledBy,
                    CancelledAt = s.CancelledAt,
                    CancellationReason = s.CancellationReason,
                    LastEventAt = new[]
                    {
                        s.CreatedAt, s.SubmittedAt, s.ApprovedAt,
                        s.RejectedAt, s.SupersededAt, s.CancelledAt
                    }.Where(t => t is not null).Max()!.Value
                };
        }
    }
}
