using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>نوع عملية الإخراج المسجلة في سجل التدقيق.</summary>
    public enum ExportAuditAction
    {
        /// <summary>تصدير/حفظ ملف (Excel/HTML/PDF/CSV/Word...).</summary>
        Export,

        /// <summary>طباعة على الطابعة الافتراضية.</summary>
        Print,

        /// <summary>حفظ إيصال قبض/دفع ملفًا.</summary>
        ReceiptSave,

        /// <summary>طباعة إيصال قبض/دفع.</summary>
        ReceiptPrint
    }

    /// <summary>نتيجة عملية الإخراج كما سُجلت.</summary>
    public enum ExportAuditOutcome
    {
        Success,
        Failure,
        Cancelled
    }

    /// <summary>
    /// سياق مستند يُمرَّر من نقطة الإخراج إلى التسجيل: نوع المستند
    /// والطرف والفترة إن توفرت من سياق المستند نفسه. لا يُخترع أي
    /// حقل؛ ما لا يتوفر يبقى فارغًا في السجل.
    /// </summary>
    public sealed class ExportAuditContext
    {
        public ExportAuditAction Action { get; set; } = ExportAuditAction.Export;
        public string DocumentType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? EntityName { get; set; }
        public string? EntityCode { get; set; }
        public string? PeriodText { get; set; }

        /// <summary>مرجع إضافي إن وُجد: رقم إيصال/عقد/فاتورة.</summary>
        public string? Reference { get; set; }

        public ExportAuditContext() { }

        public ExportAuditContext(ExportAuditAction action, string documentType, string title,
            string? entityName = null, string? entityCode = null,
            string? periodText = null, string? reference = null)
        {
            Action = action;
            DocumentType = documentType ?? string.Empty;
            Title = title ?? string.Empty;
            EntityName = entityName;
            EntityCode = entityCode;
            PeriodText = periodText;
            Reference = reference;
        }

        /// <summary>هل هذه طباعة (يُؤجَّل تسجيل نجاح التوليد حتى نتيجة الطباعة)؟</summary>
        public bool IsPrint => Action is ExportAuditAction.Print or ExportAuditAction.ReceiptPrint;
    }

    /// <summary>
    /// سطر واحد في سجل تدقيق التصدير والطباعة والإيصالات.
    /// Hash/PrevHash سلسلة بصمات: كل سطر يوقّع سابقه، فأي تعديل أو
    /// حذف لاحق في الملف يكسر السلسلة ويظهر عند التحقق.
    /// </summary>
    public sealed class ExportAuditEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>وقت العملية بتوقيت الجهاز مع إزاحته.</summary>
        public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

        /// <summary>اسم مستخدم الجلسة إن وُجدت؛ فارغ = لا جلسة معروفة.</summary>
        public string? Username { get; set; }

        /// <summary>دور مستخدم الجلسة (Admin/Viewer...) إن وُجد.</summary>
        public string? UserRole { get; set; }

        public ExportAuditAction Action { get; set; }
        public ExportAuditOutcome Outcome { get; set; }
        public string DocumentType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? EntityName { get; set; }
        public string? EntityCode { get; set; }
        public string? PeriodText { get; set; }
        public string? Reference { get; set; }

        /// <summary>الصيغة: Excel/Html/Pdf/Csv/Word أو وصف طباعة.</summary>
        public string Format { get; set; } = string.Empty;

        /// <summary>اسم الملف وحده إن وُجد.</summary>
        public string? FileName { get; set; }

        /// <summary>الوجهة: مسار الملف الكامل، أو الطابعة الافتراضية.</summary>
        public string Destination { get; set; } = string.Empty;

        /// <summary>عدد النسخ في الطباعة؛ null في التصدير.</summary>
        public int? Copies { get; set; }

        /// <summary>سبب الفشل/الإلغاء إن وُجد.</summary>
        public string? Error { get; set; }

        public string MachineName { get; set; } = Environment.MachineName;
        public string PrevHash { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;

        // ----- عرض عربي للشاشة والتقرير -----
        [JsonIgnore]
        public string TimestampText => Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        [JsonIgnore]
        public string ActionText => ExportAuditLabels.Action(Action);
        [JsonIgnore]
        public string OutcomeText => ExportAuditLabels.Outcome(Outcome);
        [JsonIgnore]
        public string UserText => string.IsNullOrWhiteSpace(Username)
            ? "—"
            : string.IsNullOrWhiteSpace(UserRole) ? Username : $"{Username} ({UserRole})";
        [JsonIgnore]
        public string EntityText => string.IsNullOrWhiteSpace(EntityName)
            ? "—"
            : string.IsNullOrWhiteSpace(EntityCode) ? EntityName : $"{EntityName} ({EntityCode})";
    }

    /// <summary>تسميات عربية موحدة لأفعال/نتائج السجل.</summary>
    public static class ExportAuditLabels
    {
        public static string Action(ExportAuditAction action) => action switch
        {
            ExportAuditAction.Export => "تصدير",
            ExportAuditAction.Print => "طباعة",
            ExportAuditAction.ReceiptSave => "حفظ إيصال",
            ExportAuditAction.ReceiptPrint => "طباعة إيصال",
            _ => action.ToString()
        };

        public static string Outcome(ExportAuditOutcome outcome) => outcome switch
        {
            ExportAuditOutcome.Success => "ناجح",
            ExportAuditOutcome.Failure => "فاشل",
            ExportAuditOutcome.Cancelled => "ملغي",
            _ => outcome.ToString()
        };
    }

    /// <summary>
    /// وجهة تسجيل قابلة للحقن: الإنتاج يكتب في ملف السجل، والاختبارات
    /// تحقن بديلًا (منه ما يرمي عمدًا لإثبات أن فشل التسجيل لا يعطّل
    /// التصدير). Record قد ترمي؛ المستدعي يبتلع ويوثّق.
    /// </summary>
    public interface IExportAuditSink
    {
        void Record(ExportAuditEntry entry);
    }

    /// <summary>مصرف صامت: عند تعطيل السجل صراحة بمتغير بيئة.</summary>
    public sealed class NullExportAuditSink : IExportAuditSink
    {
        public static readonly NullExportAuditSink Instance = new();
        public void Record(ExportAuditEntry entry) { /* معطّل صراحة */ }
    }

    /// <summary>
    /// سجل تدقيق التصدير والطباعة والإيصالات: ملف JSONL محلي دائم
    /// (سطر JSON لكل عملية) في مجلد بيانات المستخدم:
    /// %LocalAppData%\TripleA_UserData\Audit\export-audit.jsonl
    ///
    /// لماذا ملف محلي لا جدول في قاعدة البيانات؟ قاعدة البيانات
    /// تتزامن عبر Drive ملفًا كاملًا: سجل داخلها كان سيسافر معها
    /// (يظهر على كل جهاز ويُستبدل عند التعارض)، وكل عملية تصدير
    /// كانت ستوسّخ القاعدة وتغيّر بصمتها فتستدعي مزامنة/تعارضًا،
    /// واستعادة نسخة احتياطية كانت ستمحو السجل أو تعيده للخلف.
    /// الملف المحلي يتجنب ذلك كله، وثمنه: السجل لكل جهاز على حدة
    /// ولا يشمله النسخ الاحتياطي للقاعدة — أثر موثق يحتاج قرار
    /// المستخدم إن أراد سجلًا موحدًا عبر الأجهزة.
    ///
    /// سلامة: إلحاق فقط (append) + سلسلة بصمات SHA-256، فالتعديل
    /// أو الحذف اللاحق قابل للكشف بالتحقق، لا ممنوع فيزيائيًا ممن
    /// يملك صلاحية الملف في نظام التشغيل.
    /// </summary>
    public sealed class ExportAuditLog : IExportAuditSink
    {
        /// <summary>متغير بيئة لتجاوز مسار السجل (اختبارات/تشخيص).</summary>
        public const string PathEnvironmentVariable = "TRIPLEA_AUDIT_LOG_PATH";

        /// <summary>متغير بيئة لتعطيل التسجيل صراحة (1 = معطّل).</summary>
        public const string DisableEnvironmentVariable = "TRIPLEA_DISABLE_AUDIT";

        private const string GenesisHash = "GENESIS";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            // عربي مقروء في الملف نفسه لا \uXXXX، حتى يصلح للفحص اليدوي.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly object _gate = new();

        public string FilePath { get; }

        public ExportAuditLog(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("مسار ملف سجل التدقيق مفقود.", nameof(filePath));
            FilePath = filePath;
        }

        /// <summary>المسار الافتراضي في مجلد بيانات المستخدم (أو تجاوز البيئة).</summary>
        public static string DefaultFilePath
        {
            get
            {
                var overridePath = AppProfile.IsTrial ? null : Environment.GetEnvironmentVariable(PathEnvironmentVariable);
                if (!string.IsNullOrWhiteSpace(overridePath))
                    return overridePath;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppProfile.LocalRootName, "Audit", "export-audit.jsonl");
            }
        }

        private static IExportAuditSink? _defaultSink;

        /// <summary>
        /// مصرف الإنتاج الافتراضي: ملف السجل المحلي، أو صامت إن عُطّل
        /// صراحة بمتغير البيئة. يُبنى مرة واحدة.
        /// </summary>
        public static IExportAuditSink DefaultSink => _defaultSink ??=
            Environment.GetEnvironmentVariable(DisableEnvironmentVariable) == "1"
                ? NullExportAuditSink.Instance
                : new ExportAuditLog(DefaultFilePath);

        /// <summary>سجل القراءة الافتراضي لشاشة العرض (نفس ملف الإنتاج).</summary>
        public static ExportAuditLog Default => new(DefaultFilePath);

        // ---------- الكتابة ----------

        /// <summary>
        /// إلحاق سطر بسلسلة البصمات. قد يرمي عند تعذر الكتابة —
        /// المستدعي مسؤول عن الابتلاع الموثق حتى لا يتعطل الإخراج.
        /// </summary>
        public void Record(ExportAuditEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            lock (_gate)
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                entry.PrevHash = ReadLastHash();
                entry.Hash = ComputeHash(entry);
                var line = JsonSerializer.Serialize(entry, JsonOptions);

                // FileShare.Read: قارئ الشاشة لا يُحبس، وكاتب ثانٍ من
                // عملية أخرى يفشل بصوت عالٍ بدل تشابك السطور.
                using var stream = new FileStream(FilePath, FileMode.Append,
                    FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(line);
                writer.Flush();
            }
        }

        private string ReadLastHash()
        {
            if (!File.Exists(FilePath))
                return GenesisHash;
            // آخر سطر فقط: نقرأ ذيل الملف لا كله، فلا يبطأ التسجيل
            // مهما كبر السجل.
            using var stream = new FileStream(FilePath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == 0)
                return GenesisHash;
            var tailLength = (int)Math.Min(stream.Length, 64 * 1024);
            stream.Seek(-tailLength, SeekOrigin.End);
            var buffer = new byte[tailLength];
            var read = stream.Read(buffer, 0, tailLength);
            var tail = Encoding.UTF8.GetString(buffer, 0, read);
            var lines = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                var last = TryParse(lines[i].Trim());
                if (last != null && !string.IsNullOrEmpty(last.Hash))
                    return last.Hash;
            }
            return GenesisHash;
        }

        internal static string ComputeHash(ExportAuditEntry entry)
        {
            // حقول ثابتة الترتيب بفاصل لا يظهر في النصوص عادة؛ أي
            // تغيير في أي حقل موقّع يغيّر البصمة.
            var canonical = string.Join("\u001f",
                entry.PrevHash, entry.Id,
                entry.Timestamp.ToString("o", CultureInfo.InvariantCulture),
                entry.Username ?? string.Empty,
                entry.UserRole ?? string.Empty,
                entry.Action.ToString(), entry.Outcome.ToString(),
                entry.DocumentType, entry.Title,
                entry.EntityName ?? string.Empty,
                entry.EntityCode ?? string.Empty,
                entry.PeriodText ?? string.Empty,
                entry.Reference ?? string.Empty,
                entry.Format, entry.FileName ?? string.Empty,
                entry.Destination,
                entry.Copies?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                entry.Error ?? string.Empty,
                entry.MachineName);
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        // ---------- القراءة والاستعلام ----------

        /// <summary>
        /// كل السطور بترتيب الملف (الأقدم أولًا). السطور التالفة
        /// تُتخطى وتُعدّ ولا تُسقط القراءة كلها.
        /// </summary>
        public IReadOnlyList<ExportAuditEntry> ReadAll(out int corruptLines)
        {
            corruptLines = 0;
            var entries = new List<ExportAuditEntry>();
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
        /// استعلام الشاشة: الأحدث أولًا، بحث نصي حر (مستخدم/طرف/
        /// مستند/ملف/وجهة/مرجع) وفلترة فعل/نتيجة وفترة، بسقف عدد.
        /// </summary>
        public IReadOnlyList<ExportAuditEntry> Query(
            string? search = null,
            ExportAuditAction? action = null,
            ExportAuditOutcome? outcome = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int limit = 1000)
        {
            var all = ReadAll(out _);
            IEnumerable<ExportAuditEntry> query = all;
            if (action.HasValue)
                query = query.Where(e => e.Action == action.Value);
            if (outcome.HasValue)
                query = query.Where(e => e.Outcome == outcome.Value);
            if (from.HasValue)
                query = query.Where(e => e.Timestamp >= from.Value);
            if (to.HasValue)
                query = query.Where(e => e.Timestamp <= to.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(e => Matches(e, term));
            }
            return query
                .OrderByDescending(e => e.Timestamp)
                .ThenByDescending(e => e.Id, StringComparer.Ordinal)
                .Take(Math.Max(1, limit))
                .ToList();
        }

        private static bool Matches(ExportAuditEntry e, string term) =>
            // مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين)
            GlobalSearchService.MatchesListQuery(
                new[]
                {
                    e.Username, e.DocumentType, e.Title, e.EntityName,
                    e.EntityCode, e.PeriodText, e.Reference, e.FileName,
                    e.Destination, e.Format, e.Error
                },
                term);

        /// <summary>
        /// التحقق من سلسلة البصمات بترتيب الملف: كل سطر يوقّع سابقه
        /// وبصمته تطابق محتواه. يكشف التعديل/الحذف/إعادة الترتيب.
        /// </summary>
        public (bool Ok, int Checked, string? Problem) VerifyChain()
        {
            var entries = ReadAll(out var corrupt);
            if (corrupt > 0)
                return (false, entries.Count,
                    $"يوجد {corrupt} سطر تالف لا يُقرأ في ملف السجل.");
            var expectedPrev = GenesisHash;
            foreach (var entry in entries)
            {
                if (!string.Equals(entry.PrevHash, expectedPrev, StringComparison.Ordinal))
                    return (false, entries.Count,
                        $"انكسرت السلسلة عند سطر {entry.TimestampText} ({entry.Title}): " +
                        "بصمة السابق لا تطابق — حُذف أو عُدّل أو أُعيد ترتيب سطر قبله.");
                if (!string.Equals(entry.Hash, ComputeHash(entry), StringComparison.Ordinal))
                    return (false, entries.Count,
                        $"بصمة سطر {entry.TimestampText} ({entry.Title}) لا تطابق محتواه — عُدّل بعد تسجيله.");
                expectedPrev = entry.Hash;
            }
            return (true, entries.Count, null);
        }

        private static ExportAuditEntry? TryParse(string line)
        {
            try
            {
                return JsonSerializer.Deserialize<ExportAuditEntry>(line, JsonOptions);
            }
            catch
            {
                return null;
            }
        }
    }
}
