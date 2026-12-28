using System.IO;
using System.Text.Json;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// قالب تقرير مخصص محفوظ باسم (بند 21): فلاتر شاشة التقرير
    /// المخصص كما اختيرت تمامًا (نوع/فترة/حساب/تصنيف) لاستدعائها
    /// لاحقًا بنقرة، بدل إعادة ضبطها كل مرة. الفترة تُحفظ بتاريخيها
    /// الصريحين كما رآهما المستخدم عند الحفظ — لا إزاحة نسبية
    /// مخمّنة قد تغيّر معنى تقرير محفوظ.
    /// </summary>
    public sealed class CustomReportTemplate
    {
        public string Name { get; set; } = string.Empty;
        public string ReportType { get; set; } = string.Empty;
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string Account { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public DateTime SavedAt { get; set; }

        public string DisplayText =>
            $"{Name} — {ReportType}، {FromDate:yyyy-MM-dd} إلى {ToDate:yyyy-MM-dd}";

        public CustomReportTemplate Clone() => new()
        {
            Name = Name,
            ReportType = ReportType,
            FromDate = FromDate,
            ToDate = ToDate,
            Account = Account,
            Category = Category,
            SavedAt = SavedAt
        };
    }

    /// <summary>
    /// حفظ قوالب التقارير المخصصة في ملف JSON واحد بجوار دفتر
    /// الأسعار، بكتابة ذرية. ملف تالف يرمي برسالة عربية صريحة
    /// ولا يُستبدل بصمت بقائمة فارغة تمحو قوالب المستخدم.
    /// الصلاحيات: الحفظ/الاستبدال تعديل، والحذف حذف؛ الاستدعاء
    /// عرض فقط. غياب الجلسة يمر خدميًا كنمط PermissionService،
    /// والواجهة تحرس قبل الاستدعاء.
    /// </summary>
    public sealed class CustomReportTemplateService
    {
        public const int MaxNameLength = 80;

        private sealed class TemplateFile
        {
            public int Version { get; set; } = 1;
            public List<CustomReportTemplate> Templates { get; set; } = new();
        }

        private readonly object _gate = new();
        private readonly string _path;

        public string FilePath => _path;

        public static string DefaultFilePath => AppProfile.LocalPath("custom-report-templates.json");

        public CustomReportTemplateService(string? path = null)
        {
            _path = string.IsNullOrWhiteSpace(path) ? DefaultFilePath : path;
        }

        /// <summary>كل القوالب مرتبة بالاسم (نسخ — تعديلها لا يؤثر على الملف).</summary>
        public IReadOnlyList<CustomReportTemplate> GetAll()
        {
            lock (_gate)
                return LoadLocked()
                    .OrderBy(t => t.Name, StringComparer.CurrentCulture)
                    .Select(t => t.Clone())
                    .ToList();
        }

        public CustomReportTemplate? Get(string name)
        {
            string normalized = NormalizeName(name);
            lock (_gate)
                return LoadLocked()
                    .FirstOrDefault(t => string.Equals(
                        NormalizeName(t.Name), normalized, StringComparison.OrdinalIgnoreCase))
                    ?.Clone();
        }

        /// <summary>
        /// حفظ قالب باسم؛ اسم موجود يُستبدل. يرجع true إن استُبدل
        /// قالب قائم حتى تعلن الواجهة ذلك بدل الاستبدال الصامت.
        /// </summary>
        public bool Save(CustomReportTemplate template)
        {
            // خطة 4 مهمة 39: قالب التقرير سجل مديول
            // التقارير، يُفرض في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.CustomReport, "report-template",
                template?.Name ?? string.Empty, RecordAction.Edit);
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit))
                throw new PermissionDeniedException(AppPermission.Edit,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Edit));
            Validate(template);
            lock (_gate)
            {
                var templates = LoadLocked();
                string normalized = NormalizeName(template.Name);
                int index = templates.FindIndex(t => string.Equals(
                    NormalizeName(t.Name), normalized, StringComparison.OrdinalIgnoreCase));
                var stored = template.Clone();
                stored.Name = template.Name.Trim();
                stored.FromDate = template.FromDate.Date;
                stored.ToDate = template.ToDate.Date;
                stored.SavedAt = DateTime.Now;
                bool replaced = index >= 0;
                if (replaced)
                    templates[index] = stored;
                else
                    templates.Add(stored);
                SaveLocked(templates);
                return replaced;
            }
        }

        /// <summary>حذف قالب بالاسم. يرجع false إن لم يوجد.</summary>
        public bool Delete(string name)
        {
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.CustomReport, "report-template",
                name ?? string.Empty, RecordAction.Delete);
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Delete))
                throw new PermissionDeniedException(AppPermission.Delete,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Delete));
            string normalized = NormalizeName(name);
            lock (_gate)
            {
                var templates = LoadLocked();
                int removed = templates.RemoveAll(t => string.Equals(
                    NormalizeName(t.Name), normalized, StringComparison.OrdinalIgnoreCase));
                if (removed == 0)
                    return false;
                SaveLocked(templates);
                return true;
            }
        }

        private static string NormalizeName(string? name) =>
            string.Join(' ', (name ?? string.Empty).Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));

        private static void Validate(CustomReportTemplate template)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            if (string.IsNullOrWhiteSpace(template.Name))
                throw new InvalidOperationException(
                    "اكتب اسمًا للقالب أولًا حتى يمكن استدعاؤه به لاحقًا.");
            if (template.Name.Trim().Length > MaxNameLength)
                throw new InvalidOperationException(
                    $"اسم القالب أطول من {MaxNameLength} حرفًا — اختصر الاسم وحاول مجددًا.");
            if (template.FromDate.Date > template.ToDate.Date)
                throw new InvalidOperationException(
                    "فترة القالب معكوسة: تاريخ البداية بعد تاريخ النهاية. صحّح الفترة قبل الحفظ.");
            if (string.IsNullOrWhiteSpace(template.ReportType)
                || string.IsNullOrWhiteSpace(template.Account)
                || string.IsNullOrWhiteSpace(template.Category))
                throw new InvalidOperationException(
                    "فلاتر القالب ناقصة (النوع/الحساب/التصنيف) — أكملها قبل الحفظ.");
        }

        private List<CustomReportTemplate> LoadLocked()
        {
            if (!File.Exists(_path))
                return new List<CustomReportTemplate>();
            try
            {
                string json = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(json))
                    return new List<CustomReportTemplate>();
                var file = JsonSerializer.Deserialize<TemplateFile>(json);
                return file?.Templates ?? new List<CustomReportTemplate>();
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                throw new InvalidOperationException(
                    "ملف قوالب التقارير المخصصة تالف أو غير قابل للقراءة، ولم يُستبدل أي قالب. " +
                    $"الملف: {_path}", ex);
            }
        }

        private void SaveLocked(List<CustomReportTemplate> templates)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(_path))!;
            Directory.CreateDirectory(directory);
            string tempPath = Path.Combine(directory,
                "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                var file = new TemplateFile { Version = 1, Templates = templates };
                File.WriteAllText(tempPath, JsonSerializer.Serialize(file,
                    new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tempPath, _path, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* مؤقت يتيم لا يضر */ }
            }
        }
    }
}
