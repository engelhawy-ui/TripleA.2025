using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>فئات أحداث الجهاز في سجل التدقيق الموحد (بند 6).</summary>
    public enum DeviceAuditCategory
    {
        Login,
        Backup,
        Restore,
        RestoreTrial,
        Sync,
        Settings,
        Segment,
        Other
    }

    /// <summary>
    /// حدث جهاز واحد: دخول/خروج/قفل، نسخ، استعادة، تجربة
    /// استعادة، مزامنة وحسم تعارض، تغيير إعدادات حساسة.
    /// يعيش خارج القاعدة (JSONL محلي بسلسلة بصمات) حتى لا
    /// يرجع باستعادة نسخة ولا يوسّخ بصمة مزامنة القاعدة —
    /// الشق الثاني من السجل الهجين الذي أوصى به سند، بواجهة
    /// واحدة <see cref="IAuditEventSink"/> لكل نقاط التسجيل.
    /// </summary>
    public sealed class DeviceAuditEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
        public string DeviceId { get; set; } = string.Empty;
        public string SegmentId { get; set; } = string.Empty;
        /// <summary>تسلسل داخل المقطع يبدأ من 1.</summary>
        public long Sequence { get; set; }
        public DeviceAuditCategory Category { get; set; }
        /// <summary>اسم الحدث التقني: LoginSucceeded/BackupCreated...</summary>
        public string EventType { get; set; } = string.Empty;
        /// <summary>وصف عربي مقروء بلا أسرار.</summary>
        public string Summary { get; set; } = string.Empty;
        public string? Username { get; set; }
        public string? UserRole { get; set; }
        /// <summary>Success / Failure / Cancelled / Info.</summary>
        public string Outcome { get; set; } = "Success";
        /// <summary>مرجع: اسم ملف نسخة/بصمتها/حالة مزامنة...</summary>
        public string? Reference { get; set; }
        public string MachineName { get; set; } = Environment.MachineName;
        public string PrevHash { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;

        [JsonIgnore]
        public string TimestampText =>
            Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        [JsonIgnore]
        public string CategoryText => Category switch
        {
            DeviceAuditCategory.Login => "دخول وصلاحيات",
            DeviceAuditCategory.Backup => "نسخ احتياطي",
            DeviceAuditCategory.Restore => "استعادة",
            DeviceAuditCategory.RestoreTrial => "تجربة استعادة",
            DeviceAuditCategory.Sync => "مزامنة",
            DeviceAuditCategory.Settings => "إعدادات",
            DeviceAuditCategory.Segment => "مقطع سجل",
            _ => "أخرى"
        };
    }

    /// <summary>
    /// الواجهة الواحدة لتسجيل أحداث الجهاز. Record قد ترمي عند
    /// تعذر الكتابة؛ <see cref="DeviceAudit.TryRecord"/> يبتلع
    /// مع إعلان (لا فشل صامت ولا تعطيل لعملية نسخ/دخول تمت).
    /// </summary>
    public interface IAuditEventSink
    {
        void Record(DeviceAuditEntry entry);
    }

    /// <summary>
    /// هوية الجهاز ومقطع السجل الحاليان، محفوظان محليًا في
    /// مجلد Audit بجانب سجلات الجهاز. معرّف الجهاز يولَّد مرة
    /// واحدة ويبقى؛ المقطع يبدأ جديدًا بعد كل استعادة حتى لا
    /// تُقرأ أحداث ما بعدها كفجوة/كسر في مقطع ما قبلها.
    ///
    /// إصلاح مراجعة سند (6): هنا أيضًا مرجع مخزّن خارج
    /// القاعدة لرأس سلسلة تدقيق البيانات لكل جهاز/مقطع
    /// (أعلى تسلسل وبصمته شوهدا على هذا الجهاز). استعادة
    /// نسخة قديمة تُرجع جدول AuditEntries للخلف، وبلا هذا
    /// المرجع كان التحقق يقول «سليم» عن سجل مقصوص؛ الآن
    /// يقارن التحقق الرأس المخزّن بما في القاعدة فيكشف
    /// الرجوع للخلف أو غياب المقطع كله. المرجع يتقدم فقط
    /// (ratchet) ولا يتراجع أبدًا، ويبقى عبر تدوير المقاطع.
    /// حدوده الصادقة: مرجع هذا الجهاز؛ حذف ملف الحالة نفسه
    /// أو نقل القاعدة لجهاز بلا مرجع يعيدنا لفحص السلسلة
    /// الداخلية وحدها — يكشف العبث ولا يمنعه.
    /// </summary>
    public static class DeviceAuditIdentity
    {
        public const string DeviceIdEnvironmentVariable = "TRIPLEA_DEVICE_ID";
        public const string AuditDirectoryEnvironmentVariable = "TRIPLEA_AUDIT_DIR";

        private static readonly object Gate = new();
        private static string? _deviceId;
        private static string? _segmentId;

        public static string AuditDirectory
        {
            get
            {
                var overrideDir = AppProfile.IsTrial ? null
                    : Environment.GetEnvironmentVariable(
                        AuditDirectoryEnvironmentVariable);
                if (!string.IsNullOrWhiteSpace(overrideDir))
                    return overrideDir;
                return Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    AppProfile.LocalRootName, "Audit");
            }
        }

        private static string StatePath =>
            Path.Combine(AuditDirectory, "device-audit-state.json");

        /// <summary>رأس سلسلة تدقيق بيانات مخزّن خارج القاعدة.</summary>
        public sealed class DataAuditHead
        {
            public string DeviceId { get; set; } = string.Empty;
            public string SegmentId { get; set; } = string.Empty;
            public long Sequence { get; set; }
            public string Hash { get; set; } = string.Empty;
            public DateTime UpdatedAtUtc { get; set; }
        }

        private sealed class State
        {
            public string DeviceId { get; set; } = string.Empty;
            public string SegmentId { get; set; } = string.Empty;
            /// <summary>رؤوس سلاسل تدقيق البيانات بمفتاح «جهاز/مقطع».</summary>
            public Dictionary<string, DataAuditHead> DataAuditHeads
            { get; set; } = new();
            /// <summary>
            /// مشكلة ملف الحالة نفسها (ضاع/تلف) محفوظة داخل
            /// الحالة البديلة حتى لا تختفي بإعادة التشغيل:
            /// تظهر صراحة في تقرير التحقق وتُفشل حكمه حتى
            /// إعادة ضبط موثقة بحدث مسجل (مراجعة سند الثانية 1).
            /// </summary>
            public string? StateProblem { get; set; }
            public DateTime? StateProblemAtUtc { get; set; }
        }

        private static string HeadKey(string deviceId, string segmentId) =>
            deviceId + "/" + segmentId;

        private static void SaveState(State state)
        {
            Directory.CreateDirectory(AuditDirectory);
            string temp = StatePath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp,
                JsonSerializer.Serialize(state,
                    new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, StatePath, overwrite: true);
        }

        private static State LoadOrCreate()
        {
            var envDevice = Environment.GetEnvironmentVariable(
                DeviceIdEnvironmentVariable);
            State? state = null;
            string? problem = null;
            bool stateFileExists = File.Exists(StatePath);
            try
            {
                if (stateFileExists)
                    state = JsonSerializer.Deserialize<State>(
                        File.ReadAllText(StatePath));
            }
            catch
            {
                state = null;
            }
            if (stateFileExists && state == null)
            {
                // ملف حالة تالف: لا انهيار، لكن لا صمت أيضًا —
                // المشكلة تُحفظ في الحالة البديلة وتظهر في
                // تقرير التحقق حتى إعادة ضبط موثقة
                problem = "ملف حالة رأس سلسلة التدقيق " +
                          "(device-audit-state.json) تالف لا يُقرأ؛ " +
                          "فُقد مرجع الرأس المخزّن فتعذّر كشف رجوع " +
                          "سجل تدقيق البيانات للخلف بهذا المرجع.";
            }
            else if (!stateFileExists)
            {
                // غياب الملف مع سجل جهاز قائم = ضياع لا أول
                // تشغيل: أول تشغيل لا سجل له أصلًا
                string logPath = Path.Combine(
                    AuditDirectory, "device-audit.jsonl");
                try
                {
                    if (File.Exists(logPath)
                        && new FileInfo(logPath).Length > 0)
                        problem =
                            "ملف حالة رأس سلسلة التدقيق " +
                            "(device-audit-state.json) مفقود رغم " +
                            "وجود سجل أحداث جهاز سابق؛ فُقد مرجع " +
                            "الرأس المخزّن فتعذّر كشف رجوع سجل " +
                            "تدقيق البيانات للخلف بهذا المرجع.";
                }
                catch
                {
                    // تعذّر فحص السجل لا يصنع مشكلة من عدم
                }
            }
            state ??= new State();
            bool changed = false;
            if (problem != null
                && string.IsNullOrWhiteSpace(state.StateProblem))
            {
                state.StateProblem = problem;
                state.StateProblemAtUtc = DateTime.UtcNow;
                changed = true;
            }
            if (state.DataAuditHeads == null)
            {
                if (string.IsNullOrWhiteSpace(state.StateProblem))
                {
                    state.StateProblem =
                        "حقل رؤوس سلاسل التدقيق مفقود/تالف في ملف " +
                        "حالة رأس السلسلة؛ فُقد مرجع الرأس المخزّن.";
                    state.StateProblemAtUtc = DateTime.UtcNow;
                }
                state.DataAuditHeads =
                    new Dictionary<string, DataAuditHead>();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(envDevice))
            {
                if (state.DeviceId != envDevice)
                {
                    state.DeviceId = envDevice;
                    changed = true;
                }
            }
            else if (string.IsNullOrWhiteSpace(state.DeviceId))
            {
                state.DeviceId = Guid.NewGuid().ToString();
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(state.SegmentId))
            {
                state.SegmentId = Guid.NewGuid().ToString();
                changed = true;
            }
            if (changed)
                SaveState(state);
            return state;
        }

        public static string DeviceId
        {
            get
            {
                lock (Gate)
                {
                    if (_deviceId == null)
                    {
                        var state = LoadOrCreate();
                        _deviceId = state.DeviceId;
                        _segmentId = state.SegmentId;
                    }
                    return _deviceId;
                }
            }
        }

        public static string SegmentId
        {
            get
            {
                lock (Gate)
                {
                    if (_segmentId == null)
                    {
                        var state = LoadOrCreate();
                        _deviceId = state.DeviceId;
                        _segmentId = state.SegmentId;
                    }
                    return _segmentId;
                }
            }
        }

        /// <summary>
        /// بدء مقطع جديد (بعد استعادة): يعيد المقطع السابق
        /// ليربطه حدث SegmentStarted بمرجع رأسه، فلا يضيع
        /// تسلسل المقاطع ولا يُدّعى اتصال لم يحدث.
        /// </summary>
        public static string StartNewSegment()
        {
            lock (Gate)
            {
                var state = LoadOrCreate();
                string previous = state.SegmentId;
                state.SegmentId = Guid.NewGuid().ToString();
                // رؤوس السلاسل المخزّنة تبقى عبر التدوير: هي
                // مرجع كشف رجوع السجل للخلف بعد الاستعادة
                SaveState(state);
                _deviceId = state.DeviceId;
                _segmentId = state.SegmentId;
                return previous;
            }
        }

        /// <summary>
        /// تسجيل رأس سلسلة تدقيق بيانات شوهد ملتزمًا في
        /// القاعدة. يتقدم فقط: تسلسل أقل لا يرجع بالمرجع،
        /// وتسلسل مساوٍ ببصمة مختلفة لا يستبدله (تفرّع يجب
        /// أن يكشفه التحقق لا أن يُخفى بتحديث المرجع).
        /// </summary>
        public static void RecordDataAuditHead(
            string deviceId, string segmentId, long sequence, string hash)
        {
            if (string.IsNullOrWhiteSpace(deviceId)
                || string.IsNullOrWhiteSpace(segmentId)
                || sequence <= 0
                || string.IsNullOrWhiteSpace(hash))
                return;
            lock (Gate)
            {
                var state = LoadOrCreate();
                string key = HeadKey(deviceId, segmentId);
                if (state.DataAuditHeads.TryGetValue(key, out var existing)
                    && existing.Sequence >= sequence)
                    return;
                state.DataAuditHeads[key] = new DataAuditHead
                {
                    DeviceId = deviceId,
                    SegmentId = segmentId,
                    Sequence = sequence,
                    Hash = hash,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                SaveState(state);
                _deviceId = state.DeviceId;
                _segmentId = state.SegmentId;
            }
        }

        /// <summary>كل رؤوس سلاسل تدقيق البيانات المخزّنة على هذا الجهاز.</summary>
        public static IReadOnlyDictionary<string, DataAuditHead>
            GetDataAuditHeads()
        {
            lock (Gate)
            {
                var state = LoadOrCreate();
                return new Dictionary<string, DataAuditHead>(
                    state.DataAuditHeads);
            }
        }

        /// <summary>
        /// مشكلة ملف حالة الرأس (ضاع/تلف) إن وجدت، لتظهر
        /// صراحة في تقرير التحقق لا بصمت. null = لا مشكلة
        /// معروفة (أول تشغيل بلا سجل سابق ليس مشكلة).
        /// </summary>
        public static string? GetHeadStateProblem()
        {
            lock (Gate)
            {
                var state = LoadOrCreate();
                _deviceId = state.DeviceId;
                _segmentId = state.SegmentId;
                return string.IsNullOrWhiteSpace(state.StateProblem)
                    ? null
                    : state.StateProblem
                      + (state.StateProblemAtUtc.HasValue
                          ? $" (رُصدت {state.StateProblemAtUtc.Value:yyyy-MM-dd HH:mm} UTC)"
                          : string.Empty);
            }
        }

        /// <summary>
        /// إعادة ضبط خط أساس رؤوس السلاسل باعتراف موثق
        /// (مراجعة سند الثانية 1): رجوع مشروع بعد استعادة
        /// نسخة أقدم لا يبقى «رجع للخلف» للأبد، لكن الضبط
        /// لا يحدث صامتًا — المستدعي يسجل حدثًا في سجل
        /// الجهاز يذكر الرؤوس السابقة المعادة هنا ومشكلة
        /// ملف الحالة إن وجدت، ثم يستدعي هذا. التحقق
        /// التالي يقدّم المرجع من القاعدة المستعادة نفسها.
        /// يعيد (الرؤوس السابقة، مشكلة الحالة السابقة).
        /// </summary>
        public static (IReadOnlyDictionary<string, DataAuditHead> PreviousHeads,
            string? PreviousProblem) ResetDataAuditHeadBaseline()
        {
            lock (Gate)
            {
                var state = LoadOrCreate();
                var previousHeads =
                    new Dictionary<string, DataAuditHead>(
                        state.DataAuditHeads);
                string? previousProblem = state.StateProblem;
                state.DataAuditHeads =
                    new Dictionary<string, DataAuditHead>();
                state.StateProblem = null;
                state.StateProblemAtUtc = null;
                SaveState(state);
                _deviceId = state.DeviceId;
                _segmentId = state.SegmentId;
                return (previousHeads, previousProblem);
            }
        }

        /// <summary>للاختبارات: نسيان الهوية المحملة في الذاكرة.</summary>
        internal static void ResetCacheForTests()
        {
            lock (Gate)
            {
                _deviceId = null;
                _segmentId = null;
            }
        }
    }

    /// <summary>
    /// سجل أحداث الجهاز: JSONL محلي إلحاقي بسلسلة بصمات لكل
    /// مقطع، على نمط سجل تصدير قائم أثبت نفسه. التسلسل داخل
    /// المقطع متصل بلا فجوات؛ التحقق يميز:
    /// - مقطع لم تصل أحداثه بعد (غير موجود أصلًا) = ليس كسرًا.
    /// - فجوة تسلسل داخل مقطع موجود = حذف/عبث مكشوف بمكانه.
    /// - بدء مقطع جديد بعد استعادة = حدث SegmentStarted يربط
    ///   بالمقطع السابق ورأس سلسلته، لا فجوة.
    /// </summary>
    public sealed class DeviceAuditLog : IAuditEventSink
    {
        public const string PathEnvironmentVariable = "TRIPLEA_DEVICE_AUDIT_LOG_PATH";
        public const string DisableEnvironmentVariable = "TRIPLEA_DISABLE_AUDIT";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                .UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly object _gate = new();

        public string FilePath { get; }

        public DeviceAuditLog(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException(
                    "مسار ملف سجل أحداث الجهاز مفقود.", nameof(filePath));
            FilePath = filePath;
        }

        public static string DefaultFilePath
        {
            get
            {
                var overridePath = Environment.GetEnvironmentVariable(
                    PathEnvironmentVariable);
                if (!string.IsNullOrWhiteSpace(overridePath))
                    return overridePath;
                return Path.Combine(
                    DeviceAuditIdentity.AuditDirectory, "device-audit.jsonl");
            }
        }

        private static DeviceAuditLog? _default;

        public static DeviceAuditLog Default =>
            _default ??= new DeviceAuditLog(DefaultFilePath);

        internal static void ResetDefaultForTests() => _default = null;

        public void Record(DeviceAuditEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            lock (_gate)
            {
                string? directory = Path.GetDirectoryName(
                    Path.GetFullPath(FilePath));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                if (string.IsNullOrWhiteSpace(entry.DeviceId))
                    entry.DeviceId = DeviceAuditIdentity.DeviceId;
                if (string.IsNullOrWhiteSpace(entry.SegmentId))
                    entry.SegmentId = DeviceAuditIdentity.SegmentId;

                var last = ReadLastInSegment(entry.SegmentId);
                entry.Sequence = (last?.Sequence ?? 0) + 1;
                entry.PrevHash = last?.Hash
                    ?? GenesisHash(entry.DeviceId, entry.SegmentId);
                entry.Hash = ComputeHash(entry);
                var line = JsonSerializer.Serialize(entry, JsonOptions);
                using var stream = new FileStream(FilePath, FileMode.Append,
                    FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(
                    stream, new UTF8Encoding(false));
                writer.WriteLine(line);
                writer.Flush();
            }
        }

        internal static string GenesisHash(string deviceId, string segmentId) =>
            $"GENESIS:{deviceId}:{segmentId}";

        internal static string ComputeHash(DeviceAuditEntry entry)
        {
            var canonical = string.Join("\u001f",
                entry.PrevHash, entry.Id,
                entry.Timestamp.UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
                entry.DeviceId, entry.SegmentId,
                entry.Sequence.ToString(CultureInfo.InvariantCulture),
                entry.Category.ToString(), entry.EventType, entry.Summary,
                entry.Username ?? string.Empty,
                entry.UserRole ?? string.Empty,
                entry.Outcome, entry.Reference ?? string.Empty,
                entry.MachineName);
            return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
                .ToLowerInvariant();
        }

        private DeviceAuditEntry? ReadLastInSegment(string segmentId)
        {
            // آخر سطر من المقطع نفسه: نقرأ الملف كله عند الحاجة
            // فقط إن وُجد؛ سجل جهاز مكتب صغير الحجم عادة، وصحة
            // التسلسل أهم من توفير قراءة ذيل قد يفوّت المقطع
            var all = ReadAll(out _);
            return all.LastOrDefault(e => e.SegmentId == segmentId);
        }

        public IReadOnlyList<DeviceAuditEntry> ReadAll(out int corruptLines)
        {
            corruptLines = 0;
            var entries = new List<DeviceAuditEntry>();
            if (!File.Exists(FilePath))
                return entries;
            lock (_gate)
            {
                using var stream = new FileStream(FilePath, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    var entry = TryParse(line);
                    if (entry == null)
                        corruptLines++;
                    else
                        entries.Add(entry);
                }
            }
            return entries;
        }

        /// <summary>
        /// التحقق من سلاسل كل المقاطع الموجودة: تسلسل متصل من
        /// 1، PrevHash يربط السابق، وبصمة كل سطر تطابق محتواه.
        /// أول مشكلة تُسمى بمكانها (مقطع/تسلسل/وقت).
        /// </summary>
        public (bool Ok, int Checked, string? Problem) VerifyChains()
        {
            var entries = ReadAll(out int corrupt);
            if (corrupt > 0)
                return (false, entries.Count,
                    $"يوجد {corrupt} سطر تالف لا يُقرأ في سجل أحداث الجهاز.");
            foreach (var segment in entries.GroupBy(e => e.SegmentId))
            {
                long expectedSequence = 1;
                string? expectedPrev = null;
                foreach (var entry in segment.OrderBy(e => e.Sequence))
                {
                    expectedPrev ??= GenesisHash(entry.DeviceId, entry.SegmentId);
                    if (entry.Sequence != expectedSequence)
                        return (false, entries.Count,
                            $"فجوة في مقطع سجل الجهاز عند التسلسل المتوقع " +
                            $"{expectedSequence} وُجد {entry.Sequence} " +
                            $"({entry.TimestampText}) — حُذف سطر أو عُبث بالسجل.");
                    if (!string.Equals(entry.PrevHash, expectedPrev,
                            StringComparison.Ordinal))
                        return (false, entries.Count,
                            $"انكسرت سلسلة مقطع سجل الجهاز عند التسلسل " +
                            $"{entry.Sequence} ({entry.TimestampText}).");
                    if (!string.Equals(entry.Hash, ComputeHash(entry),
                            StringComparison.Ordinal))
                        return (false, entries.Count,
                            $"بصمة سطر سجل الجهاز {entry.Sequence} " +
                            $"({entry.TimestampText}) لا تطابق محتواه — عُدّل بعد تسجيله.");
                    expectedPrev = entry.Hash;
                    expectedSequence++;
                }
            }
            return (true, entries.Count, null);
        }

        private static DeviceAuditEntry? TryParse(string line)
        {
            try
            {
                return JsonSerializer.Deserialize<DeviceAuditEntry>(
                    line, JsonOptions);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// نقطة التسجيل الموحدة لأحداث الجهاز من كل المسارات:
    /// دخول/نسخ/استعادة/تجربة/مزامنة/إعدادات. فشل الكتابة
    /// لا يعطّل عملية تمت ولا يمر صامتًا: يعيد false ويحفظ
    /// الخطأ في <see cref="LastError"/> ليعرضه المستدعي،
    /// ويُكتب في السجل التشخيصي. تعطيل صريح بمتغير البيئة
    /// القائم نفسه (TRIPLEA_DISABLE_AUDIT=1) — قرار تشغيلي
    /// موثق لا زر واجهة.
    /// </summary>
    public static class DeviceAudit
    {
        public static string? LastError { get; private set; }

        /// <summary>مصرف قابل للحقن للاختبار؛ null = الافتراضي.</summary>
        internal static IAuditEventSink? SinkOverride { get; set; }

        public static bool TryRecord(
            DeviceAuditCategory category,
            string eventType,
            string summary,
            string outcome = "Success",
            string? reference = null,
            string? username = null,
            string? userRole = null)
        {
            if (Environment.GetEnvironmentVariable(
                    DeviceAuditLog.DisableEnvironmentVariable) == "1"
                && SinkOverride == null)
                return true;
            try
            {
                var entry = new DeviceAuditEntry
                {
                    Category = category,
                    EventType = eventType,
                    Summary = summary,
                    Outcome = outcome,
                    Reference = reference,
                    Username = username ?? CurrentUser.LoggedInUser?.Username,
                    UserRole = userRole
                        ?? CurrentUser.LoggedInUser?.Role.ToString()
                };
                (SinkOverride ?? DeviceAuditLog.Default).Record(entry);
                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                try
                {
                    RotatingLogService.WriteInfo("DeviceAudit",
                        $"فشل تسجيل حدث جهاز {eventType}: {ex.Message}");
                }
                catch
                {
                    // السجل التشخيصي نفسه متعذر: LastError باقٍ
                }
                return false;
            }
        }

        private static string DescribeHeads(
            IReadOnlyDictionary<string, DeviceAuditIdentity.DataAuditHead>
                heads)
        {
            if (heads.Count == 0)
                return "لا رؤوس مخزّنة سابقة";
            return string.Join("؛ ", heads.Values
                .OrderBy(h => h.DeviceId, StringComparer.Ordinal)
                .ThenBy(h => h.SegmentId, StringComparer.Ordinal)
                .Select(h =>
                    $"جهاز {(h.DeviceId.Length > 8 ? h.DeviceId[..8] : h.DeviceId)}" +
                    $"/مقطع {(h.SegmentId.Length > 8 ? h.SegmentId[..8] : h.SegmentId)}" +
                    $" عند التسلسل {h.Sequence} بصمة " +
                    (h.Hash.Length > 12 ? h.Hash[..12] : h.Hash)));
        }

        /// <summary>
        /// اعتراف موثق برجوع مشروع وإعادة ضبط خط أساس رأس
        /// السلسلة بحدث مسجل (مراجعة سند الثانية 1): الحدث
        /// يُكتب أولًا في سجل الجهاز المسلّسل ويذكر الرؤوس
        /// السابقة ومشكلة ملف الحالة إن وجدت، ولا يُضبط
        /// خط الأساس إلا بعد نجاح تسجيله — ضبط بلا حدث
        /// كان سيخفي رجوعًا غير مشروع بنفس آلية المشروع.
        /// يعيد نجاح الاعتراف والضبط معًا.
        /// </summary>
        public static bool AcknowledgeHeadBaselineReset(
            string summary,
            string eventType = "AuditHeadBaselineReset",
            string? extraReference = null)
        {
            try
            {
                var previousHeads =
                    DeviceAuditIdentity.GetDataAuditHeads();
                string? previousProblem =
                    DeviceAuditIdentity.GetHeadStateProblem();
                string reference =
                    (string.IsNullOrWhiteSpace(extraReference)
                        ? string.Empty
                        : extraReference + " | ")
                    + "اعتراف موثق: أُعيد ضبط خط أساس رأس سلسلة " +
                    "تدقيق البيانات. الرؤوس السابقة: " +
                    DescribeHeads(previousHeads) + "." +
                    (previousProblem == null
                        ? string.Empty
                        : " مشكلة ملف الحالة السابقة: "
                          + previousProblem);
                if (!TryRecord(DeviceAuditCategory.Segment,
                        eventType, summary, reference: reference))
                    return false;
                DeviceAuditIdentity.ResetDataAuditHeadBaseline();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// بدء مقطع سجل جديد بعد استعادة ناجحة، مع حدث يربط
        /// المقطعين واعتراف موثق يعيد ضبط خط أساس رأس
        /// السلسلة (الرجوع بعد استعادة مشروعة لا يبقى
        /// «رجع للخلف» للأبد، ولا يُخفى بصمت). يُستدعى من
        /// مسارات الاستعادة وحدها. إن فشل تسجيل الحدث لم
        /// يُضبط خط الأساس وبقي التحقق معلنًا الرجوع.
        /// </summary>
        public static void StartNewSegmentAfterRestore(string summary)
        {
            try
            {
                string previousSegment =
                    DeviceAuditIdentity.StartNewSegment();
                AcknowledgeHeadBaselineReset(
                    summary,
                    eventType: "SegmentStarted",
                    extraReference:
                        "المقطع السابق: " + previousSegment);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
    }
}
