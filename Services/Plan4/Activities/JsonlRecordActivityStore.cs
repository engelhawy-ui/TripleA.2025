using System.IO;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.Plan4.Activities
{
    /// <summary>نتيجة قراءة ملف الأنشطة: الأسطر السليمة وأرقام التالفة.</summary>
    public sealed record RecordActivityLoadResult(
        IReadOnlyList<RecordActivityEntry> Entries,
        IReadOnlyList<int> CorruptLineNumbers);

    /// <summary>
    /// خطة 4 — مهمة 38: سجل أنشطة نواة محفوظ في ملف JSONL
    /// إلحاقي (سطر لكل نشاط) بمسار يمرره المستدعي — لا مسار
    /// افتراضي مخترع ولا لمس لقاعدة البيانات الحالية. الإضافة
    /// بمعرّف موجود لا تكتب سطرًا ثانيًا، والسطر التالف عند
    /// القراءة يُبلَّغ برقمه ولا يُبتلع صامتًا ولا يوقف الباقي.
    /// لا أسرار في الأسطر: المستدعي مسؤول عن نص الملخص كما
    /// في سجل التدقيق القائم (DataAuditService يحجب قبل الكتابة).
    /// </summary>
    public sealed class JsonlRecordActivityStore : IRecordActivityStore
    {
        private readonly object _gate = new();
        private readonly string _path;
        private HashSet<string>? _knownIds;

        public JsonlRecordActivityStore(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException(
                    "مسار ملف سجل الأنشطة مطلوب.", nameof(path));
            _path = path.Trim();
        }

        public string FilePath => _path;

        public bool Append(RecordActivityEntry entry)
        {
            if (entry is null)
                throw new ArgumentNullException(nameof(entry));
            lock (_gate)
            {
                var ids = KnownIdsLocked();
                if (ids.Contains(entry.Id)) return false;
                var directory = Path.GetDirectoryName(
                    Path.GetFullPath(_path));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                var line = JsonSerializer.Serialize(
                    ActivityLine.From(entry), JsonOptions);
                File.AppendAllText(_path, line + "\n", Encoding.UTF8);
                ids.Add(entry.Id);
                return true;
            }
        }

        public IReadOnlyList<RecordActivityEntry> ForRecord(
            RecordRef record, int limit = 200)
        {
            if (record is null)
                throw new ArgumentNullException(nameof(record));
            return RecordActivityTimeline.SortNewestFirst(
                Load().Entries.Where(e => e.Record.Equals(record)),
                limit);
        }

        public IReadOnlyList<RecordActivityEntry> ForPeriod(
            DateTime fromUtc, DateTime toUtc, int limit = 500)
        {
            RecordActivityTimeline.RequirePeriod(fromUtc, toUtc);
            return RecordActivityTimeline.SortNewestFirst(
                Load().Entries.Where(e => e.OccurredAtUtc >= fromUtc
                    && e.OccurredAtUtc < toUtc),
                limit);
        }

        /// <summary>قراءة الملف كله؛ غيابه = سجل فارغ لا خطأ.</summary>
        public RecordActivityLoadResult Load()
        {
            lock (_gate)
            {
                if (!File.Exists(_path))
                    return new RecordActivityLoadResult(
                        Array.Empty<RecordActivityEntry>(),
                        Array.Empty<int>());
                var entries = new List<RecordActivityEntry>();
                var corrupt = new List<int>();
                var lines = File.ReadAllLines(_path, Encoding.UTF8);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    try
                    {
                        var line = JsonSerializer.Deserialize<ActivityLine>(
                            lines[i], JsonOptions);
                        if (line is null)
                        {
                            corrupt.Add(i + 1);
                            continue;
                        }
                        entries.Add(line.ToEntry());
                    }
                    catch (Exception ex) when (
                        ex is JsonException or ArgumentException
                            or FormatException)
                    {
                        corrupt.Add(i + 1);
                    }
                }
                return new RecordActivityLoadResult(entries, corrupt);
            }
        }

        private HashSet<string> KnownIdsLocked()
        {
            if (_knownIds is not null) return _knownIds;
            _knownIds = new HashSet<string>(StringComparer.Ordinal);
            if (File.Exists(_path))
            {
                foreach (var entry in LoadLockedEntries())
                    _knownIds.Add(entry.Id);
            }
            return _knownIds;
        }

        // Load() يقفل _gate نفسه؛ هنا قراءة بلا قفل مكرر.
        private IReadOnlyList<RecordActivityEntry> LoadLockedEntries()
        {
            var entries = new List<RecordActivityEntry>();
            foreach (var raw in File.ReadAllLines(_path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                try
                {
                    var line = JsonSerializer.Deserialize<ActivityLine>(
                        raw, JsonOptions);
                    if (line is not null) entries.Add(line.ToEntry());
                }
                catch (Exception ex) when (
                    ex is JsonException or ArgumentException
                        or FormatException)
                {
                    // سطر تالف لا يمنع الإضافة؛ Load() يبلّغ عنه.
                }
            }
            return entries;
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private sealed class ActivityLine
        {
            public string Id { get; set; } = string.Empty;
            public string EntityType { get; set; } = string.Empty;
            public string EntityKey { get; set; } = string.Empty;
            public string Kind { get; set; } = string.Empty;
            public DateTime OccurredAtUtc { get; set; }
            public string Actor { get; set; } = string.Empty;
            public string Summary { get; set; } = string.Empty;
            public string? Details { get; set; }
            public string Source { get; set; } = string.Empty;
            public string? CorrelationId { get; set; }

            public static ActivityLine From(RecordActivityEntry entry) =>
                new()
                {
                    Id = entry.Id,
                    EntityType = entry.Record.EntityType,
                    EntityKey = entry.Record.EntityKey,
                    Kind = entry.Kind.ToString(),
                    OccurredAtUtc = entry.OccurredAtUtc,
                    Actor = entry.Actor,
                    Summary = entry.Summary,
                    Details = entry.Details,
                    Source = entry.Source.ToString(),
                    CorrelationId = entry.CorrelationId
                };

            public RecordActivityEntry ToEntry()
            {
                if (!Enum.TryParse<RecordActivityKind>(Kind, out var kind))
                    throw new FormatException(
                        "نوع نشاط غير معروف: " + Kind);
                if (!Enum.TryParse<RecordActivitySource>(
                        Source, out var source))
                    source = RecordActivitySource.Core;
                return new RecordActivityEntry(
                    Id, new RecordRef(EntityType, EntityKey), kind,
                    OccurredAtUtc, Actor, Summary, Details, source,
                    CorrelationId);
            }
        }
    }
}
