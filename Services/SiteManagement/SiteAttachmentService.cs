using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using System.IO;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>خطأ مرفق موقع برسالة عربية جاهزة للعرض على المستخدم.</summary>
    public sealed class SiteAttachmentException : InvalidOperationException
    {
        public SiteAttachmentException(string message) : base(message) { }
    }

    /// <summary>ملف بقي على القرص بعد حذف سجل مرفقه، وسبب بقائه.</summary>
    public sealed record RemainingAttachmentFile(string Path, string Reason);

    /// <summary>
    /// نتيجة حذف مرفق بصدق: السجل حُذف، وهذه الملفات حُذفت
    /// فعلًا، وتلك بقيت (خارج مجلد المشروع فلم تُلمس، أو تعذر
    /// حذفها) — لا نجاح مُدّعى وملف يتيم صامت.
    /// </summary>
    public sealed class SiteAttachmentDeleteResult
    {
        public required string FileName { get; init; }
        public required IReadOnlyList<string> DeletedFiles { get; init; }
        public required IReadOnlyList<RemainingAttachmentFile> RemainingFiles { get; init; }
        public bool FullyDeleted => RemainingFiles.Count == 0;
    }

    public class SiteAttachmentService
    {
        // قائمة بيضاء واحدة للمرفقات كلها: نفس قائمة مرفقات
        // الموظفين (صور/PDF/مستندات مكتبية آمنة) يعاد استخدامها
        // هنا رفعًا وفتحًا لا تُنسخ، فلا تتباعد القائمتان مع الوقت.
        // التنفيذيات والسكربتات والماكرو والروابط والأرشيفات
        // وHTML/SVG مرفوضة رفعًا، ومرفق قديم خارج القائمة لا
        // يُفتح بـUseShellExecute أبدًا — تنزيل فقط بعد تحذير صريح
        // (انظر SiteProjectDetailsContent.OpenAttachmentButton_Click).
        // الامتداد الأخير الفعلي هو الحاكم بعد تجريد النقاط
        // والمسافات الأخيرة («عقد.pdf.exe» و«عقد.exe.» تنفيذيان).
        // صوت اليومية الصوتية (بند 12) مسموح في مرفقات الموقع
        // وحدها — قائمة مرفقات الموظفين لا تتسع به صامتًا.
        public static bool IsAllowedAttachment(string? fileName) =>
            EmployeeAttachmentService.IsAllowedAttachment(fileName)
            || VoiceDailyLogLogic.IsAudioFile(fileName);

        public static bool IsSafeToOpen(string? fileName) =>
            EmployeeAttachmentService.IsSafeToOpen(fileName)
            || VoiceDailyLogLogic.IsAudioFile(fileName);

        /// <summary>رسالة رفض عربية لملف موقع خارج القائمة البيضاء.</summary>
        public static string DisallowedAttachmentMessage(string? fileName) =>
            $"الملف «{Path.GetFileName(fileName ?? string.Empty)}» غير مسموح كمرفق موقع. " +
            "المسموح: صور (JPG/PNG) وPDF ومستندات مكتبية آمنة " +
            "(Word/Excel/PowerPoint/نصي) وتسجيلات صوتية " +
            "(WAV/MP3/M4A/OGG) فقط — الملفات التنفيذية " +
            "والسكربتات وملفات الماكرو والروابط والأرشيفات " +
            "وصفحات HTML وSVG مرفوضة حمايةً للجهاز.";

        // اسم آمن للتخزين والعرض: اسم الملف وحده بلا أي مسار،
        // بلا أحرف غير صالحة في أسماء ويندوز (منها «:» حتى لا
        // يتحول الاسم لتدفق NTFS بديل) وبلا أحرف تحكم باتجاه
        // النص تخدع العين في الامتداد، وبلا نقاط/مسافات أخيرة
        // يجردها ويندوز عند الفتح فيختلف الامتداد المفحوص عن
        // الامتداد المنفَّذ فعليًا.
        private static string NormalizeFileName(string? fileName)
        {
            string name = Path.GetFileName((fileName ?? string.Empty).Trim());
            var chars = name.Where(c =>
                c >= ' ' &&
                c is not ('<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*') &&
                c is not ('\u200E' or '\u200F' or '\u202A' or '\u202B' or
                          '\u202C' or '\u202D' or '\u202E' or
                          '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\uFEFF'))
                .ToArray();
            return new string(chars).Trim().TrimEnd('.', ' ');
        }

        private readonly AppDbContext _context;
        private readonly string _baseAttachmentsPath;
        // قاعدة صريحة من المنشئ الداخلي (اختبارات/توجيه مقصود):
        // تلغي المسار الموحد داخل ملف العميل كتابةً وحذفًا،
        // فلا تُكتب ملفات خارج القاعدة المعطاة ولا يُحذف منها
        // ما هو داخل ملف العميل. المنشئ العام وحده يستخدم
        // المسار الموحد ثم قاعدة البرنامج احتياطيًا.
        private readonly bool _hasExplicitBasePath;
        // منفذ اختبار فقط: محاكاة فشل حذف ملف بعد اجتياز فحص
        // القفل (سباق/مضاد فيروسات) دون قفل حقيقي.
        private readonly Func<string, bool>? _deleteFileOverride;

        public SiteAttachmentService(AppDbContext context)
            : this(context, AppProfile.RoamingPath("SimpleAccountingApp", "Attachments"), null, hasExplicitBasePath: false)
        {
        }

        // مسار المرفقات: AppData/Attachments/Site_{ProjectCode}/
        internal SiteAttachmentService(
            AppDbContext context,
            string baseAttachmentsPath,
            Func<string, bool>? deleteFileOverride = null)
            : this(context, baseAttachmentsPath, deleteFileOverride,
                hasExplicitBasePath: true)
        {
        }

        private SiteAttachmentService(
            AppDbContext context,
            string baseAttachmentsPath,
            Func<string, bool>? deleteFileOverride,
            bool hasExplicitBasePath)
        {
            _context = context;
            _baseAttachmentsPath = baseAttachmentsPath;
            _deleteFileOverride = deleteFileOverride;
            _hasExplicitBasePath = hasExplicitBasePath;
        }

        // إضافة مرفق
        public async Task<SiteAttachment> AddAttachmentAsync(SiteAttachment attachment, byte[] fileData)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-attachment", (attachment.ProjectId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Create);

            // القائمة البيضاء أولًا قبل أي أثر جانبي (قرص/قاعدة):
            // الاسم يُطبَّع ثم يُفحص امتداده الفعلي، فلا يُكتب ملف
            // تنفيذي/سكربت/أرشيف على القرص أصلًا مهما كان مصدر
            // الاستدعاء (نافذة الإضافة أو غيرها).
            attachment.FileName = NormalizeFileName(attachment.FileName);
            if (!IsAllowedAttachment(attachment.FileName))
                throw new SiteAttachmentException(
                    DisallowedAttachmentMessage(attachment.FileName));

            var project = await _context.SiteProjects
                .Include(p => p.Client)
                .FirstOrDefaultAsync(p => p.Id == attachment.ProjectId);
            if (project == null)
                throw new Exception("المشروع غير موجود");

            // منع تكرار نفس المحتوى داخل المشروع ببصمة SHA-256،
            // بمقارنة الملفات القائمة فعلًا (بلا عمود جديد/هجرة).
            string incomingHash = SitePhotoStorageService.Sha256Hex(fileData);
            var existing = await _context.SiteAttachments
                .Where(a => a.ProjectId == attachment.ProjectId)
                .Select(a => a.FilePath).ToListAsync();
            foreach (string existingPath in existing)
            {
                if (!string.IsNullOrWhiteSpace(existingPath) && File.Exists(existingPath) &&
                    string.Equals(SitePhotoStorageService.Sha256HexOfFile(existingPath),
                        incomingHash, StringComparison.OrdinalIgnoreCase))
                    throw new SiteAttachmentException(
                        "الصورة دي موجودة أصلًا في المشروع بنفس المحتوى، فلم تُضف مرة تانية.");
            }

            SiteProjectStage? stage = attachment.StageId == null ? null :
                await _context.SiteProjectStages.FirstOrDefaultAsync(
                    st => st.Id == attachment.StageId && st.ProjectId == attachment.ProjectId);
            if (attachment.StageId != null && stage == null)
                throw new SiteAttachmentException("المرحلة المختارة مش تابعة للمشروع ده.");

            // مسار موحد داخل ملف العميل؛ عند تعذر الوصول للجذر
            // نرجع لمجلد مرفقات البرنامج القديم بدل فقدان الصورة.
            // قاعدة صريحة بالمنشئ الداخلي تلغي الموحد أصلًا:
            // الكتابة داخلها وحدها (Site_{ProjectCode}).
            string projectFolder;
            string? unifiedPath = null;
            if (_hasExplicitBasePath)
            {
                if (!TryGetProjectFolder(project.ProjectCode, out projectFolder))
                    throw new SiteAttachmentException(
                        "كود المشروع غير صالح لحفظ المرفقات بأمان؛ صحّح كود المشروع أولًا.");
                Directory.CreateDirectory(projectFolder);
            }
            else try
            {
                string photosFolder = SitePhotoStorageService.ProjectPhotosFolder(
                    ClientContractFileService.BaseClientFilesPath,
                    project.Client?.OwnerName, project.Client?.ClientCode,
                    project.ProjectCode, project.ProjectName);
                projectFolder = Path.Combine(photosFolder,
                    SitePhotoStorageService.StageFolderName(stage));
                Directory.CreateDirectory(projectFolder);
                var photoDate = SitePhotoStorageService.PhotoDate(fileData, attachment.FileName)
                    ?? DateTime.Now;
                unifiedPath = SitePhotoStorageService.NextUnifiedPath(
                    projectFolder, stage, photoDate, Path.GetExtension(attachment.FileName));
            }
            catch
            {
                if (!TryGetProjectFolder(project.ProjectCode, out projectFolder))
                    throw new SiteAttachmentException(
                        "كود المشروع غير صالح لحفظ المرفقات بأمان؛ صحّح كود المشروع أولًا.");
                Directory.CreateDirectory(projectFolder);
            }

            // الملف يُكتب قبل الصف (المصغرة تُشتق منه)، فإن فشل
            // أي خطوة حتى حفظ الصف — كتابة أو مصغرة أو حفظ
            // قاعدة (مفتاح خارجي/قفل/حارس) — حُذف ما كُتب فعلًا
            // حتى لا يبقى ملف يتيم صامت بلا صف يشير إليه،
            // وفُصل الكيان عن السياق حتى لا يعيد حفظ لاحق في
            // مكان آخر إدخال صف لمرفق فشلت إضافته. الحذف داخل
            // مجلد المشروع فقط وبنفس حارس الحذف (مسار داخلي
            // بلا مقطع رابط/وصلة). سجل التدقيق بعد نجاح الحفظ
            // خارج هذا النطاق: فشله لا يحذف ملف صف قائم.
            var filePath = unifiedPath ?? Path.Combine(projectFolder,
                $"{Guid.NewGuid()}_{attachment.FileName}");
            string? thumbnailPath = null;
            try
            {
                await File.WriteAllBytesAsync(filePath, fileData);

                // تحديد نوع الملف
                attachment.FileType = GetFileType(attachment.FileName);

                // حفظ الصورة المصغرة إذا كانت صورة
                if (IsImageFile(attachment.FileName))
                {
                    thumbnailPath = await CreateThumbnailAsync(filePath, projectFolder);
                }

                attachment.FilePath = filePath;
                attachment.ThumbnailPath = thumbnailPath;
                attachment.FileSizeBytes = fileData.Length;
                // بصمة المحتوى وقت الرفع: لقطة تقرير التسليم
                // تقرأها جاهزة بدل حسابها من الملف كل توليد
                attachment.ContentHash = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(fileData))
                    .ToLowerInvariant();
                attachment.UploadedAt = DateTime.UtcNow;

                _context.SiteAttachments.Add(attachment);
                await _context.SaveChangesAsync();
            }
            catch
            {
                if (_context.Entry(attachment).State != EntityState.Detached)
                    _context.Entry(attachment).State = EntityState.Detached;
                await DeleteWrittenFileAsync(thumbnailPath, projectFolder);
                await DeleteWrittenFileAsync(filePath, projectFolder);
                throw;
            }

            // تسجيل سجل التدقيق
            await AddAuditLogAsync(attachment.ProjectId, "AttachmentAdded", $"إضافة مرفق: {attachment.FileName}", null, null);

            return attachment;
        }

        // الحصول على مرفق
         // الحصول على مرفقات المشروع
        public async Task<List<SiteAttachment>> GetProjectAttachmentsAsync(int projectId)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-attachment", (projectId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.View);
            return await _context.SiteAttachments
                .Where(a => a.ProjectId == projectId)
                .OrderByDescending(a => a.UploadedAt)
                .ToListAsync();
        }

        // الحصول على مرفقات المرحلة
         // حذف مرفق: فحص صلاحية الحذف قبل أي أثر جانبي إطلاقًا —
        // كان الملف ومصغرته يُحذفان من القرص أولًا ثم يرفض حارس
        // الحفظ المركزي حذف الصف لغير المدير، فيبقى صف يشير لملف
        // مفقود. الفحص الخدمي يرفض مستخدمًا مسجلًا بلا Delete
        // (محاسب/موظف/عارض) برسالة عربية قبل لمس القرص أو القاعدة.
        //
        // ترتيب الحذف بعد الصلاحية:
        // 1) فحص قفل مسبق لكل ملف داخل مجلد المشروع: إن كان
        //    مستخدمًا من عملية أخرى (عارض صور خارجي مثلًا) يُرفض
        //    الحذف كله قبل لمس أي شيء — السجل والملف والمصغرة
        //    كما هي، والمرفق باقٍ في القائمة لإعادة المحاولة بعد
        //    إغلاق العارض. (معاينة البرنامج نفسها لا تقفل الملف:
        //    FilePathToImageSourceConverter بـOnLoad.)
        // 2) حذف الصف وحفظه: إن فشل الحفظ بقيت الملفات سليمة
        //    مع صفها.
        // 3) حذف الملفات داخل مجلد مرفقات المشروع وحده
        //    (Site_{ProjectCode}) — ما خارجه لا يُلمس أبدًا مهما
        //    قال السجل. ما تعذر حذفه أو كان خارج المجلد يُعاد
        //    في النتيجة ويُوثَّق في سجل التدقيق بمساره وسببه،
        //    فلا يُدّعى نجاح كامل وملف يتيم صامت.
        public async Task<SiteAttachmentDeleteResult> DeleteAttachmentAsync(int attachmentId)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Delete))
                throw new PermissionDeniedException(
                    AppPermission.Delete,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Delete));
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-attachment", (attachmentId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Delete);

            var attachment = await _context.SiteAttachments.FindAsync(attachmentId);
            if (attachment == null)
                throw new Exception("المرفق غير موجود");

            var projectId = attachment.ProjectId;
            string fileName = attachment.FileName;
            var project = await _context.SiteProjects.FindAsync(projectId);
            string? projectFolder = project != null &&
                TryGetProjectFolder(project.ProjectCode, out string safeFolder)
                    ? safeFolder
                    : null;
            // الملفات الجديدة داخل ملف العميل بالمسار الموحد قابلة
            // للحذف أيضًا، والقديمة (ومنها 278 اليدوية) تبقى محمية
            // إن كانت خارج المجلدين المُدارين.
            string? unifiedRoot = null;
            if (project != null && !_hasExplicitBasePath)
            {
                try
                {
                    var client = await _context.Clients.FindAsync(project.ClientId);
                    unifiedRoot = SitePhotoStorageService.ProjectPhotosFolder(
                        ClientContractFileService.BaseClientFilesPath,
                        client?.OwnerName, client?.ClientCode,
                        project.ProjectCode, project.ProjectName);
                }
                catch { unifiedRoot = null; }
            }
            bool InsideManaged(string path) =>
                (projectFolder != null && IsPathInsideDirectory(path, projectFolder) &&
                    !HasReparsePointSegment(path, projectFolder)) ||
                (unifiedRoot != null && IsPathInsideDirectory(path, unifiedRoot) &&
                    !HasReparsePointSegment(path, unifiedRoot));

            // مسارات مميزة غير فارغة: الأصل ثم المصغرة. التمييز
            // والمقارنة بالمسار المطبَّع (GetFullPath) لا بالنص
            // المجرَّد وحده: «مجلد\sub\..\ملف» و«مجلد\.\ملف»
            // والفواصل البديلة هي الملف نفسه، فلا يُحذف من تحت
            // مرفق آخر يشير إليه بصياغة مختلفة، ولا يُعالج
            // الأصل والمصغرة مرتين إن اختلفت صياغتاهما.
            var paths = new[] { attachment.FilePath, attachment.ThumbnailPath }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!.Trim())
                .GroupBy(NormalizePathForComparison,
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            // ملف يشير إليه مرفق آخر لا يُحذف من تحت سجله؛ يبقى
            // ويُعلن سببه بدل كسر المرفق الآخر صامتًا.
            var otherPaths = await _context.SiteAttachments
                .Where(a => a.Id != attachmentId)
                .Select(a => new { a.FilePath, a.ThumbnailPath })
                .ToListAsync();
            var sharedPaths = new HashSet<string>(
                otherPaths
                    .SelectMany(a => new[] { a.FilePath, a.ThumbnailPath })
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => NormalizePathForComparison(p!)),
                StringComparer.OrdinalIgnoreCase);

            var deletable = new List<string>();
            var remaining = new List<RemainingAttachmentFile>();
            foreach (string path in paths)
            {
                // مسار مجلد لا ملف: File.Exists تعيد false له
                // فكان يُتجاوز صامتًا ويُعلن الحذف كاملًا والمجلد
                // باقٍ — يُعلن باقيًا بسببه ولا يُلمس.
                if (Directory.Exists(path))
                {
                    remaining.Add(new RemainingAttachmentFile(path,
                        "المسار مجلد لا ملف فلم يُحذف وبقي كما هو"));
                    continue;
                }
                if (!File.Exists(path))
                    continue; // غائب أصلًا: لا شيء يُحذف ولا يتيم يبقى
                if (sharedPaths.Contains(NormalizePathForComparison(path)))
                {
                    remaining.Add(new RemainingAttachmentFile(path,
                        "الملف مرتبط بمرفق آخر فلم يُحذف حتى لا ينكسر"));
                    continue;
                }
                if (!InsideManaged(path))
                {
                    remaining.Add(new RemainingAttachmentFile(path,
                        "خارج مجلد مرفقات المشروع فلم يُحذف حمايةً للمسارات"));
                    continue;
                }
                deletable.Add(path);
            }

            // فحص القفل قبل أي حذف: فتح حصري لحظي لكل ملف قابل
            // للحذف؛ فشل أيٍّ منها يوقف العملية كلها بلا أثر.
            var locked = deletable.Where(p => !CanOpenExclusively(p)).ToList();
            if (locked.Count > 0)
                throw new SiteAttachmentException(
                    "لم يُحذف المرفق: الملف مستخدم من عملية أخرى:\n" +
                    string.Join("\n", locked) +
                    "\nأغلق عارض الصور أو البرنامج الذي يفتحه ثم أعد المحاولة. " +
                    "بقي السجل والملف كما هما.");

            _context.SiteAttachments.Remove(attachment);
            await _context.SaveChangesAsync();

            var deleted = new List<string>();
            foreach (string path in deletable)
            {
                if (await TryDeleteFileAsync(path))
                    deleted.Add(path);
                else
                    remaining.Add(new RemainingAttachmentFile(path,
                        "تعذّر حذف الملف من القرص رغم حذف السجل"));
            }

            string audit = remaining.Count == 0
                ? $"حذف مرفق: {fileName}"
                : $"حذف مرفق: {fileName} — بقي على القرص: " +
                  string.Join("؛ ", remaining.Select(r => $"{r.Path} ({r.Reason})"));
            try
            {
                await AddAuditLogAsync(projectId, "AttachmentDeleted", audit, null, null);
            }
            catch (Exception ex)
            {
                // الحذف تم فعلًا؛ فشل التدقيق لا يحوّله لخطأ حذف
                // في الواجهة، لكنه يُسجَّل في سجل أخطاء البرنامج.
                App.LogException(ex, "SiteAttachmentDelete.Audit");
            }

            return new SiteAttachmentDeleteResult
            {
                FileName = fileName,
                DeletedFiles = deleted,
                RemainingFiles = remaining
            };
        }

        /// <summary>
        /// مجلد مرفقات المشروع ابنًا مباشرًا لقاعدة المرفقات فقط.
        /// كود مشروع فيه فاصل مسار أو «..» أو أحرف غير صالحة
        /// (قاعدة مزامنة/تالفة) لا يصنع مجلدًا خارج القاعدة.
        /// </summary>
        internal bool TryGetProjectFolder(string? projectCode, out string folder)
        {
            folder = string.Empty;
            string code = (projectCode ?? string.Empty).Trim();
            if (code.Length == 0 || code is "." or ".." ||
                code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                code.Contains('/') || code.Contains('\\'))
                return false;
            try
            {
                string baseFull = Path.GetFullPath(_baseAttachmentsPath)
                    .TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar);
                string candidate = Path.GetFullPath(
                    Path.Combine(baseFull, $"Site_{code}"));
                if (!string.Equals(Path.GetDirectoryName(candidate), baseFull,
                        StringComparison.OrdinalIgnoreCase))
                    return false;
                folder = candidate;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// صيغة مقارنة واحدة لمسار ملف: مطلقة مطبَّعة بـ
        /// GetFullPath (تحل «.» و«..» وتوحّد الفواصل) بلا فاصل
        /// أخير. مسار لا يقبله GetFullPath (أحرف غير صالحة
        /// مثلًا من قاعدة قديمة) يرجع مجرَّدًا كما هو بدل أن
        /// يرمي فيُفشل حذفًا لا علاقة له به — المقارنة عندها
        /// نصية كما كانت، والحذف نفسه محروس ببقية الفحوص.
        /// </summary>
        internal static string NormalizePathForComparison(string path)
        {
            string trimmed = (path ?? string.Empty).Trim();
            try
            {
                return Path.GetFullPath(trimmed).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return trimmed;
            }
        }

        /// <summary>
        /// المسار داخل المجلد فعلًا بعد تطبيع «..» والفواصل؟
        /// مقارنة بحدّ فاصل حتى لا يمر مجلد شقيق يشارك البادئة
        /// (Site_PRJ003-evil لا يقع داخل Site_PRJ003).
        /// </summary>
        internal static bool IsPathInsideDirectory(string path, string directory)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string dir = Path.GetFullPath(directory).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return full.StartsWith(
                    dir + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(
                    dir + Path.AltDirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        // رابط/وصلة (junction/symlink) في أي مقطع من مجلد
        // المشروع حتى الملف قد يقود الحذف خارج المجلد رغم أن
        // المسار النصي داخله — يُرفض حذف ما يمر بها.
        private static bool HasReparsePointSegment(string path, string projectFolder)
        {
            try
            {
                string dir = Path.GetFullPath(projectFolder).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string? current = Path.GetDirectoryName(Path.GetFullPath(path));
                // يشمل مجلد المشروع نفسه: junction عليه يقود
                // لخارج القاعدة ولو كان الملف داخله مباشرة.
                while (current != null &&
                       current.Length >= dir.Length &&
                       (string.Equals(current, dir,
                            StringComparison.OrdinalIgnoreCase) ||
                        IsPathInsideDirectory(current, dir)))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        return true;
                    if (string.Equals(current, dir,
                            StringComparison.OrdinalIgnoreCase))
                        break;
                    current = Path.GetDirectoryName(current);
                }
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch
            {
                return true; // تعذر الفحص = لا حذف
            }
        }

        private static bool CanOpenExclusively(string path)
        {
            try
            {
                using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.None);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        // حذف فعلي مع إعادة محاولة قصيرة لقفل عابر (مضاد
        // فيروسات/فهرسة) وفك صفة القراءة فقط داخل مجلدنا
        // المُدار. الفشل النهائي يُعاد false ليُوثَّق ويُعرض.
        private async Task<bool> TryDeleteFileAsync(string path)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (_deleteFileOverride != null)
                    {
                        if (!_deleteFileOverride(path))
                            return false;
                    }
                    else
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(path,
                                attributes & ~FileAttributes.ReadOnly);
                        File.Delete(path);
                    }
                    return !File.Exists(path);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt == 2)
                        return false;
                    await Task.Delay(150);
                }
            }
            return false;
        }

        // حذف ملف كتبته إضافة فاشلة: داخل مجلد المشروع فقط
        // وبنفس حارس حذف المرفقات (لا مقطع رابط/وصلة يقود
        // للخارج)، ولا يرمي أبدًا حتى لا يحجب خطأ الإضافة
        // الأصلي الذي سيُعاد رميه للمستدعي.
        private async Task DeleteWrittenFileAsync(
            string? path, string projectFolder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;
                if (!IsPathInsideDirectory(path, projectFolder) ||
                    HasReparsePointSegment(path, projectFolder))
                    return;
                await TryDeleteFileAsync(path);
            }
            catch
            {
                // التنظيف أفضل جهد: الخطأ الأصلي هو ما يصل للمستخدم
            }
        }

        // التحقق من أن الملف صورة
        private bool IsImageFile(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLower();
            return extension == ".jpg" || extension == ".jpeg" || extension == ".png" || extension == ".gif" || extension == ".bmp";
        }

        // تحديد نوع الملف (أنواع الأرشيف/الفيديو/الصوت تصنيف
        // لمرفقات قديمة فقط عبر UpdateExistingFileTypesAsync —
        // الرفع الجديد يرفضها بالقائمة البيضاء أعلاه)
        private string GetFileType(string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLower();
            
            // صور
            if (extension == ".jpg" || extension == ".jpeg" || extension == ".png" || extension == ".gif" || extension == ".bmp")
                return "image";
            
            // مستندات Word
            if (extension == ".doc" || extension == ".docx")
                return "document";
            
            // مستندات Excel
            if (extension == ".xls" || extension == ".xlsx")
                return "spreadsheet";
            
            // ملفات PDF
            if (extension == ".pdf")
                return "pdf";
            
            // ملفات نصية
            if (extension == ".txt")
                return "text";
            
            // ملفات مضغوطة
            if (extension == ".zip" || extension == ".rar" || extension == ".7z")
                return "archive";
            
            // ملفات فيديو
            if (extension == ".mp4" || extension == ".avi" || extension == ".mov" || extension == ".wmv")
                return "video";
            
            // ملفات صوتية
            if (extension == ".mp3" || extension == ".wav" || extension == ".ogg" || extension == ".m4a")
                return "audio";
            
            // افتراضي
            return "other";
        }

        // إنشاء صورة مصغرة حقيقية مصغّرة الأبعاد (كانت نسخة كاملة
        // الحجم من الأصل باسم _thumb فتضاعف حجم المرفقات والنسخ
        // الشامل). التصغير بأدوات WPF المدمجة عبر
        // EmployeeAttachmentService.CreateThumbnailBytes، والناتج
        // JPEG دائمًا فيحمل امتداد .jpg بصدق. تعذر فك الترميز =
        // لا مصغرة (null) بدل مصغرة كاذبة.
        private async Task<string?> CreateThumbnailAsync(string originalPath, string folderPath)
        {
            try
            {
                byte[] original = await File.ReadAllBytesAsync(originalPath);
                byte[]? thumbnail = await Task.Run(() =>
                    EmployeeAttachmentService.CreateThumbnailBytes(original));
                if (thumbnail is not { Length: > 0 })
                    return null;

                var originalFileName = Path.GetFileNameWithoutExtension(originalPath);
                var thumbnailPath = Path.Combine(folderPath, $"{originalFileName}_thumb.jpg");
                await File.WriteAllBytesAsync(thumbnailPath, thumbnail);
                return thumbnailPath;
            }
            catch
            {
                return null;
            }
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

        // تحديث أنواع الملفات الموجودة (للمرفقات التي تمت إضافتها قبل هذا التحديث)
        public async Task UpdateExistingFileTypesAsync()
        {
            var attachmentsWithoutType = await _context.SiteAttachments
                .Where(a => string.IsNullOrEmpty(a.FileType))
                .ToListAsync();

            foreach (var attachment in attachmentsWithoutType)
            {
                attachment.FileType = GetFileType(attachment.FileName);
            }

            await _context.SaveChangesAsync();
        }
    }
}
