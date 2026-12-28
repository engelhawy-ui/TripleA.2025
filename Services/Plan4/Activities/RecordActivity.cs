using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Activities
{
    /// <summary>
    /// خطة 4 — مهمة 38: أنشطة نواة على كل سجل. أي سجل في
    /// البرنامج (عميل/عقد/فاتورة/مشروع/موظف...) له مرجع واحد
    /// (نوع + مفتاح) وخط زمني واحد يجمع أنشطة النواة الجديدة
    /// مع سجل التدقيق القائم (AuditEntries) دون هجرة تاريخية
    /// ودون ازدواج: سطر التدقيق يتحول لنشاط بمعرّف حتمي
    /// «audit:{Id}» فدمجه مرتين لا يكرره.
    /// </summary>
    public sealed record RecordRef
    {
        public RecordRef(string entityType, string entityKey)
        {
            EntityType = Require(entityType, nameof(entityType));
            EntityKey = Require(entityKey, nameof(entityKey));
        }

        public string EntityType { get; }
        public string EntityKey { get; }

        public override string ToString() => EntityType + ":" + EntityKey;

        private static string Require(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "مرجع السجل يحتاج نوعًا ومفتاحًا.", paramName);
            return value.Trim();
        }
    }

    public enum RecordActivityKind
    {
        Created = 0,
        Updated = 1,
        Deleted = 2,
        StatusChanged = 3,
        Note = 4,
        Document = 5,
        Communication = 6,
        System = 7
    }

    /// <summary>من أين جاء سطر النشاط — يُعرض صراحة لا يُخفى.</summary>
    public enum RecordActivitySource
    {
        Core = 0,
        AuditTrail = 1
    }

    /// <summary>سطر نشاط واحد غير قابل للتعديل بعد إنشائه.</summary>
    public sealed record RecordActivityEntry
    {
        public RecordActivityEntry(string id, RecordRef record,
            RecordActivityKind kind, DateTime occurredAtUtc, string actor,
            string summary, string? details = null,
            RecordActivitySource source = RecordActivitySource.Core,
            string? correlationId = null)
        {
            Id = Require(id, nameof(id));
            Record = record ?? throw new ArgumentNullException(nameof(record));
            Kind = kind;
            OccurredAtUtc = occurredAtUtc.Kind == DateTimeKind.Utc
                ? occurredAtUtc
                : DateTime.SpecifyKind(occurredAtUtc, DateTimeKind.Utc);
            Actor = string.IsNullOrWhiteSpace(actor) ? "—" : actor.Trim();
            Summary = Require(summary, nameof(summary));
            Details = string.IsNullOrWhiteSpace(details)
                ? null : details.Trim();
            Source = source;
            CorrelationId = string.IsNullOrWhiteSpace(correlationId)
                ? null : correlationId.Trim();
        }

        public string Id { get; }
        public RecordRef Record { get; }
        public RecordActivityKind Kind { get; }
        public DateTime OccurredAtUtc { get; }
        public string Actor { get; }
        public string Summary { get; }
        public string? Details { get; }
        public RecordActivitySource Source { get; }
        public string? CorrelationId { get; }

        public string KindText => Kind switch
        {
            RecordActivityKind.Created => "إنشاء",
            RecordActivityKind.Updated => "تعديل",
            RecordActivityKind.Deleted => "حذف",
            RecordActivityKind.StatusChanged => "تغيير حالة",
            RecordActivityKind.Note => "ملاحظة",
            RecordActivityKind.Document => "مستند",
            RecordActivityKind.Communication => "تواصل",
            _ => "نظام"
        };

        /// <summary>نشاط نواة جديد بمعرّف مولّد.</summary>
        public static RecordActivityEntry New(RecordRef record,
            RecordActivityKind kind, string actor, string summary,
            DateTime? occurredAtUtc = null, string? details = null,
            string? correlationId = null) =>
            new(Guid.NewGuid().ToString(), record, kind,
                occurredAtUtc ?? DateTime.UtcNow, actor, summary,
                details, RecordActivitySource.Core, correlationId);

        private static string Require(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "قيمة مطلوبة في سطر النشاط.", paramName);
            return value.Trim();
        }
    }

    /// <summary>
    /// مخزن أنشطة نواة إلحاقي فقط: لا تعديل ولا حذف، والإضافة
    /// بمعرّف موجود لا تكرر السطر (idempotent) وترجع false.
    /// </summary>
    public interface IRecordActivityStore
    {
        bool Append(RecordActivityEntry entry);

        /// <summary>أحدث أنشطة سجل واحد، الأحدث أولًا.</summary>
        IReadOnlyList<RecordActivityEntry> ForRecord(
            RecordRef record, int limit = 200);

        /// <summary>أنشطة فترة UTC [from, to) الأحدث أولًا.</summary>
        IReadOnlyList<RecordActivityEntry> ForPeriod(
            DateTime fromUtc, DateTime toUtc, int limit = 500);
    }

    /// <summary>مخزن ذاكرة آمن للخيوط — للاختبار والتشغيل المؤقت.</summary>
    public sealed class InMemoryRecordActivityStore : IRecordActivityStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, RecordActivityEntry> _byId =
            new(StringComparer.Ordinal);
        private readonly List<RecordActivityEntry> _entries = new();

        public bool Append(RecordActivityEntry entry)
        {
            if (entry is null)
                throw new ArgumentNullException(nameof(entry));
            lock (_gate)
            {
                if (_byId.ContainsKey(entry.Id)) return false;
                _byId.Add(entry.Id, entry);
                _entries.Add(entry);
                return true;
            }
        }

        public IReadOnlyList<RecordActivityEntry> ForRecord(
            RecordRef record, int limit = 200)
        {
            if (record is null)
                throw new ArgumentNullException(nameof(record));
            lock (_gate)
                return RecordActivityTimeline.SortNewestFirst(
                    _entries.Where(e => e.Record.Equals(record)),
                    limit);
        }

        public IReadOnlyList<RecordActivityEntry> ForPeriod(
            DateTime fromUtc, DateTime toUtc, int limit = 500)
        {
            RecordActivityTimeline.RequirePeriod(fromUtc, toUtc);
            lock (_gate)
                return RecordActivityTimeline.SortNewestFirst(
                    _entries.Where(e => e.OccurredAtUtc >= fromUtc
                        && e.OccurredAtUtc < toUtc),
                    limit);
        }
    }

    /// <summary>تحويل ودمج خطوط الأنشطة الزمنية.</summary>
    public static class RecordActivityTimeline
    {
        /// <summary>
        /// سطر تدقيق قائم كنشاط نواة بمعرّف حتمي، فكل سجل له
        /// تاريخه القديم في الخط الزمني نفسه بلا نسخ بيانات.
        /// </summary>
        public static RecordActivityEntry FromAuditEntry(AuditEntry audit)
        {
            if (audit is null)
                throw new ArgumentNullException(nameof(audit));
            var kind = audit.Action switch
            {
                "Created" => RecordActivityKind.Created,
                "Deleted" => RecordActivityKind.Deleted,
                _ => RecordActivityKind.Updated
            };
            return new RecordActivityEntry(
                "audit:" + audit.Id,
                new RecordRef(audit.EntityType, audit.EntityKey),
                kind,
                audit.OccurredAtUtc,
                audit.ActorText,
                audit.Summary,
                details: null,
                source: RecordActivitySource.AuditTrail,
                correlationId: audit.CorrelationId);
        }

        /// <summary>
        /// دمج أنشطة نواة مع أنشطة مشتقة من التدقيق: منع تكرار
        /// بالمعرّف (النواة تكسب عند التعادل)، الأحدث أولًا،
        /// وعند تساوي الوقت المعرّف ترتيبًا ثابتًا.
        /// </summary>
        public static IReadOnlyList<RecordActivityEntry> Merge(
            IEnumerable<RecordActivityEntry> core,
            IEnumerable<RecordActivityEntry> fromAudit,
            int limit = 200)
        {
            if (core is null) throw new ArgumentNullException(nameof(core));
            if (fromAudit is null)
                throw new ArgumentNullException(nameof(fromAudit));
            var byId = new Dictionary<string, RecordActivityEntry>(
                StringComparer.Ordinal);
            foreach (var entry in fromAudit) byId[entry.Id] = entry;
            foreach (var entry in core) byId[entry.Id] = entry;
            return SortNewestFirst(byId.Values, limit);
        }

        internal static IReadOnlyList<RecordActivityEntry> SortNewestFirst(
            IEnumerable<RecordActivityEntry> entries, int limit)
        {
            if (limit < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(limit), limit, "حد النتائج واحد على الأقل.");
            return entries
                .OrderByDescending(e => e.OccurredAtUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Take(limit)
                .ToList();
        }

        internal static void RequirePeriod(DateTime fromUtc, DateTime toUtc)
        {
            if (toUtc <= fromUtc)
                throw new ArgumentException(
                    "نهاية الفترة قبل بدايتها أو تساويها؛ صحّح الفترة.");
        }
    }
}
