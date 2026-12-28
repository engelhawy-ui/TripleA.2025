using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>خطأ مرفقات برسالة عربية جاهزة للعرض على المستخدم.</summary>
    public sealed class EmployeeAttachmentException : InvalidOperationException
    {
        public EmployeeAttachmentException(string message) : base(message) { }
    }

    /// <summary>بيانات مرفق للعرض في القائمة — بلا المحتوى حتى لا تُسحب الـBLOBs عند كل فتح.</summary>
    public sealed record EmployeeAttachmentInfo(
        int Id,
        int EmployeeId,
        EmployeeAttachmentType Type,
        string FileName,
        string? ContentType,
        long SizeBytes,
        long OriginalSizeBytes,
        DateTime UploadedAt,
        bool HasContent,
        string? LegacyPath)
    {
        public string TypeDisplay => EmployeeFile.DisplayName(Type);
        public string SizeDisplay => EmployeeAttachmentService.FormatSize(SizeBytes);
        public string DateDisplay => UploadedAt.ToLocalTime().ToString("yyyy-MM-dd");
        public string Icon => EmployeeAttachmentService.IconFor(FileName, Type);
        /// <summary>حذف المرفق للمدير فقط — الزر معطل لغيره (والخدمة ترفض أيضًا).</summary>
        public bool CanDelete =>
            PermissionService.CanCurrentUser(AppPermission.Delete);
        /// <summary>سطر ثانٍ في القائمة: النوع • الحجم • التاريخ (+ تنبيه إن كان قديمًا بلا محتوى).</summary>
        public string DetailsDisplay =>
            $"{TypeDisplay} • {SizeDisplay} • {DateDisplay}" +
            (HasContent ? string.Empty : " • ملف قديم على القرص فقط");
    }

    /// <summary>محتوى مرفق جاهز للفتح/التنزيل بعد التحقق من البصمة.</summary>
    public sealed record EmployeeAttachmentContent(
        string FileName, string? ContentType, byte[] Bytes, bool FromLegacyPath);

    /// <summary>نتيجة استيراد المرفقات القديمة من القرص إلى القاعدة.</summary>
    public sealed record LegacyAttachmentMigrationResult(
        int PhotosImported, int FilesImported, int MissingFiles, int Failed)
    {
        public int TotalImported => PhotosImported + FilesImported;
    }

    /// <summary>
    /// مرفقات الموظفين داخل قاعدة البيانات (v02.15.02): الصورة
    /// الشخصية وشهادة المؤهل والبطاقة وعقد العمل تُخزن BLOB في
    /// جدول EmployeeFiles القائم نفسه (كان مسارات فقط) حتى تنتقل
    /// مع مزامنة القاعدة والنسخ الاحتياطي بدل البقاء على جهاز
    /// واحد. الصور تُضغط عند الإضافة (أبعاد معقولة + JPEG) حتى
    /// لا تتضخم القاعدة والمزامنة، ولكل مرفق بصمة SHA-256.
    ///
    /// الصلاحيات (قرار v02.15.02 فوق مصفوفة v02.15.01): العرض
    /// والإضافة والتنزيل للمدير والمحاسب، الحذف للمدير فقط
    /// (AppPermission.Delete)، والعارض والموظف لا يريان المرفقات.
    /// تغيير الصورة الشخصية نفسه إدارة بيانات موظف
    /// (ManageEmployees) لأن استبدالها يحذف الصورة السابقة.
    /// الفحص هنا خدمي (يرفض مستخدمًا مسجلًا بلا صلاحية ويسمح
    /// بغياب الجلسة لمسارات بدء التشغيل والاختبارات، كنمط
    /// PermissionService) والواجهة تحرس قبل الاستدعاء.
    ///
    /// خطوة تالية موثقة (لم تُنفذ هنا تجنبًا للتضخم والتعارض مع
    /// شغل الجدول الزمني المتوازي): نفس النمط لمرفقات المشروعات
    /// (SiteAttachments مسارات فقط حاليًا) والعملاء (لا جدول
    /// مرفقات لهم أصلًا) — أعمدة Content/ContentType/Sha256/
    /// OriginalSizeBytes + ضغط وحد حجم وبصمة عبر Prepare هنا.
    /// </summary>
    public static class EmployeeAttachmentService
    {
        /// <summary>أقصى حجم يُخزن فعليًا للمرفق الواحد بعد ضغط الصور.</summary>
        public const long MaxStoredBytes = 10L * 1024 * 1024;
        /// <summary>أقصى حجم ملف يُقبل أصلًا قبل الضغط (حماية ذاكرة).</summary>
        public const long MaxInputBytes = 25L * 1024 * 1024;

        private const int PhotoMaxDimension = 1024;
        private const int PhotoJpegQuality = 82;
        private const int ImageMaxDimension = 1920;
        private const int ImageJpegQuality = 85;

        /// <summary>أقصى بعد للصورة المصغرة الحقيقية (عرض قوائم المرفقات).</summary>
        public const int ThumbnailMaxDimension = 320;
        private const int ThumbnailJpegQuality = 75;

        /// <summary>
        /// مجلد النسخ المؤقتة لفتح المرفقات بالبرنامج الافتراضي
        /// داخل %TEMP% — نفس الاسم الذي تكتبه EmployeesPage عند
        /// الفتح، ويُنظَّف عند بدء التشغيل حتى لا تتراكم نسخ من
        /// مستندات الموظفين خارج القاعدة.
        /// </summary>
        public const string TempFolderName = "TripleA_EmployeeAttachments";

        /// <summary>
        /// قائمة بيضاء لامتدادات مرفقات الموظفين رفعًا وفتحًا: صور
        /// وPDF ومستندات مكتبية آمنة فقط. التنفيذيات والسكربتات
        /// وملفات الماكرو والروابط والأرشيفات (exe/bat/ps1/js/vbs/
        /// hta/lnk/url/docm/xlsm/zip/html/svg...) ليست مرفق موظف
        /// مشروعًا، وفتحها بـUseShellExecute كان يشغّلها فعليًا.
        /// مرفق قديم خارج القائمة يبقى قابلًا للتنزيل فقط بتحذير
        /// صريح، ولا يُفتح/يُشغَّل من البرنامج أبدًا.
        /// </summary>
        public static readonly IReadOnlyCollection<string> AllowedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp",
                ".pdf", ".doc", ".docx", ".xls", ".xlsx",
                ".ppt", ".pptx", ".odt", ".ods", ".odp",
                ".txt", ".csv", ".rtf"
            };

        /// <summary>فلتر نافذة اختيار الملف من القائمة البيضاء نفسها.</summary>
        public const string OpenFileDialogFilter =
            "مرفقات آمنة (صور/PDF/مستندات)|" +
            "*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.pdf;" +
            "*.doc;*.docx;*.xls;*.xlsx;*.ppt;*.pptx;" +
            "*.odt;*.ods;*.odp;*.txt;*.csv;*.rtf";

        // امتداد فعلي بعد تجريد النقاط والمسافات الأخيرة التي
        // يجردها ويندوز عند الفتح (حيلة «عقد.exe.» أو «عقد.exe »)،
        // والامتداد الأخير وحده هو الحاكم («عقد.pdf.exe» تنفيذي).
        private static string EffectiveExtension(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return string.Empty;
            string name = Path.GetFileName(fileName.Trim())
                .TrimEnd('.', ' ');
            return Path.GetExtension(name).ToLowerInvariant();
        }

        /// <summary>هل الامتداد في القائمة البيضاء للرفع والفتح؟</summary>
        public static bool IsAllowedAttachment(string? fileName) =>
            AllowedExtensions.Contains(EffectiveExtension(fileName));

        /// <summary>
        /// هل يجوز فتح المرفق بالبرنامج الافتراضي؟ نفس القائمة
        /// البيضاء: خارجها لا UseShellExecute أبدًا، تنزيل فقط.
        /// </summary>
        public static bool IsSafeToOpen(string? fileName) =>
            IsAllowedAttachment(fileName);

        /// <summary>رسالة رفض عربية لملف خارج القائمة البيضاء.</summary>
        public static string DisallowedAttachmentMessage(string? fileName) =>
            $"الملف «{Path.GetFileName(fileName ?? string.Empty)}» غير مسموح كمرفق موظف. " +
            "المسموح: صور (JPG/PNG) وPDF ومستندات مكتبية آمنة " +
            "(Word/Excel/PowerPoint/نصي) فقط — الملفات التنفيذية " +
            "والسكربتات والأرشيفات مرفوضة حمايةً للجهاز.";

        // ---------- تجهيز المحتوى (ضغط + بصمة + حد حجم) ----------

        public sealed record PreparedAttachment(
            string FileName, byte[] Content, string ContentType,
            long OriginalSizeBytes, string Sha256, bool WasCompressed);

        /// <summary>
        /// يجهز ملفًا للتخزين: يرفض الفارغ والمتجاوز للحد برسالة
        /// عربية، يضغط الصور القابلة لفك الترميز، ويحسب البصمة
        /// على المحتوى المخزن فعليًا.
        /// </summary>
        public static PreparedAttachment Prepare(
            string fileName, byte[] bytes, EmployeeAttachmentType type)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new EmployeeAttachmentException("اسم الملف فارغ، اختر ملفًا صحيحًا.");
            if (bytes is null || bytes.Length == 0)
                throw new EmployeeAttachmentException(
                    $"الملف «{Path.GetFileName(fileName)}» فارغ، اختر ملفًا فيه محتوى.");
            if (bytes.Length > MaxInputBytes)
                throw new EmployeeAttachmentException(
                    $"حجم الملف «{Path.GetFileName(fileName)}» ({FormatSize(bytes.Length)}) " +
                    $"أكبر من الحد الأقصى المقبول {FormatSize(MaxInputBytes)}. " +
                    "صغّر الملف أو امسحه ضوئيًا بجودة أقل ثم حاول مرة أخرى.");

            string safeName = Path.GetFileName(fileName.Trim());
            if (!IsAllowedAttachment(safeName))
                throw new EmployeeAttachmentException(
                    DisallowedAttachmentMessage(safeName));
            safeName = TruncateFileName(safeName);

            byte[] content = bytes;
            string contentType = ContentTypeFor(safeName);
            bool compressed = false;

            if (IsCompressibleImage(safeName))
            {
                bool isPhoto = type == EmployeeAttachmentType.PersonalPhoto;
                byte[]? shrunk = TryCompressImage(
                    bytes,
                    isPhoto ? PhotoMaxDimension : ImageMaxDimension,
                    isPhoto ? PhotoJpegQuality : ImageJpegQuality);
                if (shrunk is { Length: > 0 } && shrunk.Length < bytes.Length)
                {
                    content = shrunk;
                    compressed = true;
                    contentType = "image/jpeg";
                    if (!safeName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
                        !safeName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                        safeName = Path.ChangeExtension(safeName, ".jpg");
                }
                else if (isPhoto && shrunk is null)
                {
                    throw new EmployeeAttachmentException(
                        "تعذر قراءة الصورة الشخصية المختارة. اختر صورة JPG أو PNG صحيحة.");
                }
            }
            else if (type == EmployeeAttachmentType.PersonalPhoto)
            {
                throw new EmployeeAttachmentException(
                    "الصورة الشخصية يجب أن تكون ملف صورة (JPG أو PNG).");
            }

            // تغيير الامتداد إلى .jpg قد يطيل الاسم فوق الحد
            safeName = TruncateFileName(safeName);

            if (content.Length > MaxStoredBytes)
                throw new EmployeeAttachmentException(
                    $"حجم الملف «{safeName}» بعد الضغط ({FormatSize(content.Length)}) " +
                    $"أكبر من الحد الأقصى للمرفق الواحد {FormatSize(MaxStoredBytes)} " +
                    "حتى لا تتضخم قاعدة البيانات والمزامنة. " +
                    "صغّر الملف أو قسّمه ثم حاول مرة أخرى.");

            return new PreparedAttachment(
                safeName, content, contentType, bytes.Length,
                ComputeSha256(content), compressed);
        }

        /// <summary>
        /// قص اسم ملف طويل لحد 255 حرفًا مع حفظ الامتداد كاملًا
        /// (القص الأعمى كان يقطع الامتداد فيصبح المرفق بلا نوع
        /// معروف عند الفتح/التنزيل).
        /// </summary>
        public static string TruncateFileName(string fileName, int maxLength = 255)
        {
            if (fileName.Length <= maxLength)
                return fileName;
            string ext = Path.GetExtension(fileName);
            if (ext.Length >= maxLength)
                return fileName[..maxLength];
            string stem = Path.GetFileNameWithoutExtension(fileName);
            return stem[..(maxLength - ext.Length)] + ext;
        }

        /// <summary>
        /// رفض ملف أكبر من حد الإدخال من حجمه على القرص قبل
        /// قراءته في الذاكرة أصلًا (Prepare يفحص بعد القراءة،
        /// فملف ضخم كان يُسحب كاملًا قبل الرفض). يعيد الحجم.
        /// </summary>
        public static long EnsureInputFileSize(string path)
        {
            long length = new FileInfo(path).Length;
            if (length > MaxInputBytes)
                throw new EmployeeAttachmentException(
                    $"حجم الملف «{Path.GetFileName(path)}» ({FormatSize(length)}) " +
                    $"أكبر من الحد الأقصى المقبول {FormatSize(MaxInputBytes)}. " +
                    "صغّر الملف أو امسحه ضوئيًا بجودة أقل ثم حاول مرة أخرى.");
            return length;
        }

        /// <summary>قراءة ملف مرفق بعد فحص حجمه على القرص أولًا.</summary>
        public static byte[] ReadInputFile(string path)
        {
            EnsureInputFileSize(path);
            return File.ReadAllBytes(path);
        }

        public static string ComputeSha256(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        /// <summary>
        /// ضغط صورة بأدوات WPF المدمجة (بلا مكتبات خارجية): تصغير
        /// الأبعاد لحد أقصى، احترام اتجاه EXIF، تسطيح الشفافية على
        /// أبيض، وترميز JPEG. يعيد null إن تعذر فك الترميز.
        /// </summary>
        private static byte[]? TryCompressImage(byte[] bytes, int maxDimension, int quality)
        {
            try
            {
                var image = new BitmapImage();
                using (var stream = new MemoryStream(bytes))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                }
                image.Freeze();

                BitmapSource source = ApplyExifOrientation(image);
                double scale = Math.Min(1.0,
                    (double)maxDimension / Math.Max(source.PixelWidth, source.PixelHeight));
                int width = Math.Max(1, (int)Math.Round(source.PixelWidth * scale));
                int height = Math.Max(1, (int)Math.Round(source.PixelHeight * scale));

                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                    dc.DrawImage(source, new Rect(0, 0, width, height));
                }
                var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                rendered.Render(visual);
                rendered.Freeze();

                var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(rendered));
                using var output = new MemoryStream();
                encoder.Save(output);
                return output.ToArray();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// صورة مصغرة حقيقية: تصغير أبعاد فعلي لحد أقصى ثم JPEG،
        /// بدل نسخة كاملة الحجم باسم _thumb. يعيد null إن تعذر
        /// فك ترميز الصورة (لا مصغرة خير من مصغرة كاذبة الحجم).
        /// صورة أصغر من الحد أصلًا تُعاد ترميزها كما هي الأبعاد.
        /// </summary>
        public static byte[]? CreateThumbnailBytes(
            byte[] bytes, int maxDimension = ThumbnailMaxDimension)
        {
            if (bytes is null || bytes.Length == 0 || maxDimension <= 0)
                return null;
            return TryCompressImage(bytes, maxDimension, ThumbnailJpegQuality);
        }

        /// <summary>
        /// حذف نسخ المرفقات المؤقتة في %TEMP%\TripleA_EmployeeAttachments
        /// من جلسات سابقة. يُستدعى عند بدء التشغيل (البرنامج نسخة
        /// واحدة، فلا ملف مفتوح من جلسة حية أخرى). ملف ما زال
        /// مقفلًا بعارض خارجي يُترك للتشغيل التالي. يعيد عدد
        /// المحذوف، ولا يرمي أبدًا.
        /// </summary>
        public static int CleanupTempCopies(string? tempRootOverride = null)
        {
            int deleted = 0;
            try
            {
                string tempDir = Path.Combine(
                    tempRootOverride ?? AppProfile.TempRoot, TempFolderName);
                if (!Directory.Exists(tempDir))
                    return 0;
                foreach (string file in Directory.GetFiles(
                             tempDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.Delete(file);
                        deleted++;
                    }
                    catch
                    {
                        // مقفل بعارض خارجي: يُترك للتشغيل التالي
                    }
                }
                foreach (string dir in Directory.GetDirectories(
                             tempDir, "*", SearchOption.AllDirectories)
                             .OrderByDescending(d => d.Length))
                {
                    try { Directory.Delete(dir, recursive: false); }
                    catch { /* غير فارغ بسبب ملف مقفل */ }
                }
            }
            catch
            {
                // تنظيف مؤقت لا يمنع بدء التشغيل
            }
            return deleted;
        }

        /// <summary>
        /// تحويل تصحيح اتجاه EXIF (وسم 274): زاوية دوران مع
        /// انعكاس مرآتي للاتجاهات المرآتية 2/4/5/7 (صور كاميرا
        /// أمامية غالبًا) — الدوران وحده كان يتركها معكوسة
        /// يمينًا/يسارًا في المصغرة والصورة المضغوطة. الترتيب:
        /// الانعكاس أولًا ثم الدوران (5 = انعكاس أفقي + 270،
        /// 7 = انعكاس أفقي + 90). 1 أو قيمة غير معروفة = بلا تحويل.
        /// </summary>
        internal static (double Angle, double ScaleX, double ScaleY)
            ExifOrientationTransform(ushort orientation) => orientation switch
            {
                2 => (0, -1, 1),    // انعكاس أفقي
                3 => (180, 1, 1),   // دوران 180
                4 => (0, 1, -1),    // انعكاس رأسي
                5 => (270, -1, 1),  // انعكاس أفقي + دوران 270
                6 => (90, 1, 1),    // دوران 90 مع عقارب الساعة
                7 => (90, -1, 1),   // انعكاس أفقي + دوران 90
                8 => (270, 1, 1),   // دوران 270 مع عقارب الساعة
                _ => (0, 1, 1)
            };

        private static BitmapSource ApplyExifOrientation(BitmapImage image)
        {
            try
            {
                if (image.Metadata is BitmapMetadata metadata &&
                    metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort orientation)
                {
                    var (angle, scaleX, scaleY) =
                        ExifOrientationTransform(orientation);
                    if (angle != 0 || scaleX != 1 || scaleY != 1)
                    {
                        var transform = new TransformGroup();
                        if (scaleX != 1 || scaleY != 1)
                            transform.Children.Add(
                                new ScaleTransform(scaleX, scaleY));
                        if (angle != 0)
                            transform.Children.Add(
                                new RotateTransform(angle));
                        var corrected = new TransformedBitmap(
                            image, transform);
                        corrected.Freeze();
                        return corrected;
                    }
                }
            }
            catch
            {
                // اتجاه غير مقروء: الصورة كما هي أفضل من فشل الإضافة
            }
            return image;
        }

        private static bool IsCompressibleImage(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext is ".jpg" or ".jpeg" or ".png" or ".bmp";
        }

        public static string ContentTypeFor(string fileName) =>
            Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".bmp" => "image/bmp",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                ".pdf" => "application/pdf",
                ".doc" => "application/msword",
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ".xls" => "application/vnd.ms-excel",
                ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ".ppt" => "application/vnd.ms-powerpoint",
                ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
                ".odt" => "application/vnd.oasis.opendocument.text",
                ".ods" => "application/vnd.oasis.opendocument.spreadsheet",
                ".odp" => "application/vnd.oasis.opendocument.presentation",
                ".csv" => "text/csv",
                ".rtf" => "application/rtf",
                ".txt" => "text/plain",
                _ => "application/octet-stream"
            };

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} بايت";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} كيلوبايت";
            return $"{bytes / (1024.0 * 1024):0.##} ميجابايت";
        }

        public static string IconFor(string fileName, EmployeeAttachmentType type)
        {
            if (type == EmployeeAttachmentType.PersonalPhoto) return "🖼️";
            return Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".pdf" => "📄",
                ".doc" or ".docx" => "📝",
                ".xls" or ".xlsx" => "📊",
                ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".webp" => "🖼️",
                _ => "📎"
            };
        }

        // ---------- فحوص الصلاحية الخدمية ----------

        private static void RequireServicePermission(AppPermission permission)
        {
            if (PermissionService.IsDeniedForLoggedInUser(permission))
                throw new PermissionDeniedException(
                    permission,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, permission));
            // خطة 4 مهمة 39: مرفق الموظف سجل مديول الإدارة
            // بسياسة صلاحية السجل فوق صلاحيته الخاصة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Employees,
                "employee-attachment", "record",
                RecordAccessGate.ActionForPermission(permission),
                permission);
        }

        // ---------- عمليات القاعدة ----------

        /// <summary>قائمة مرفقات موظف (بيانات وصفية فقط، بلا سحب المحتوى).</summary>
        public static List<EmployeeAttachmentInfo> ListForEmployee(
            AppDbContext context, int employeeId)
        {
            RequireServicePermission(AppPermission.ViewEmployeeAttachments);
            return context.EmployeeFiles
                .AsNoTracking()
                .Where(f => f.EmployeeId == employeeId)
                .OrderBy(f => f.AttachmentType)
                .ThenByDescending(f => f.UploadedAt)
                .Select(f => new EmployeeAttachmentInfo(
                    f.Id, f.EmployeeId, f.AttachmentType, f.FileName,
                    f.ContentType, f.FileSizeBytes, f.OriginalSizeBytes,
                    f.UploadedAt, f.Content != null, f.FilePath))
                .ToList();
        }

        /// <summary>إضافة مرفق (غير الصورة الشخصية) داخل القاعدة.</summary>
        public static EmployeeAttachmentInfo Add(
            AppDbContext context, int employeeId,
            EmployeeAttachmentType type, string fileName, byte[] bytes,
            string? description = null)
        {
            RequireServicePermission(AppPermission.ManageEmployeeAttachments);
            if (type == EmployeeAttachmentType.PersonalPhoto)
                throw new EmployeeAttachmentException(
                    "الصورة الشخصية تُضبط من زر «تغيير الصورة» حتى تحل محل السابقة.");
            if (!context.Employees.Any(e => e.Id == employeeId))
                throw new EmployeeAttachmentException(
                    "الموظف غير موجود. حدّد موظفًا محفوظًا أولًا ثم أضف المرفق.");

            var prepared = Prepare(fileName, bytes, type);
            var row = new EmployeeFile
            {
                EmployeeId = employeeId,
                AttachmentType = type,
                FileName = prepared.FileName,
                FilePath = null,
                Category = EmployeeFile.DisplayName(type),
                Description = description,
                Content = prepared.Content,
                ContentType = prepared.ContentType,
                Sha256 = prepared.Sha256,
                FileSizeBytes = prepared.Content.Length,
                OriginalSizeBytes = prepared.OriginalSizeBytes,
                UploadedAt = DateTime.UtcNow
            };
            context.EmployeeFiles.Add(row);
            context.SaveChanges();
            return ToInfo(row);
        }

        /// <summary>
        /// ضبط الصورة الشخصية: تحل محل أي صورة سابقة داخل القاعدة،
        /// ويُلغى PhotoPath القديم لأنه صار احتياطًا لصورة مستبدلة
        /// (ملفه يبقى على القرص، لا يُحذف من هنا).
        /// </summary>
        public static EmployeeAttachmentInfo SetPersonalPhoto(
            AppDbContext context, int employeeId, string fileName, byte[] bytes)
        {
            RequireServicePermission(AppPermission.ManageEmployees);
            var employee = context.Employees.FirstOrDefault(e => e.Id == employeeId)
                ?? throw new EmployeeAttachmentException(
                    "الموظف غير موجود. احفظ بيانات الموظف أولًا ثم غيّر الصورة.");

            var prepared = Prepare(
                fileName, bytes, EmployeeAttachmentType.PersonalPhoto);
            var oldPhotos = context.EmployeeFiles
                .Where(f => f.EmployeeId == employeeId &&
                            f.AttachmentType == EmployeeAttachmentType.PersonalPhoto)
                .ToList();
            context.EmployeeFiles.RemoveRange(oldPhotos);

            var row = new EmployeeFile
            {
                EmployeeId = employeeId,
                AttachmentType = EmployeeAttachmentType.PersonalPhoto,
                FileName = prepared.FileName,
                FilePath = null,
                Category = EmployeeFile.DisplayName(EmployeeAttachmentType.PersonalPhoto),
                Content = prepared.Content,
                ContentType = prepared.ContentType,
                Sha256 = prepared.Sha256,
                FileSizeBytes = prepared.Content.Length,
                OriginalSizeBytes = prepared.OriginalSizeBytes,
                UploadedAt = DateTime.UtcNow
            };
            context.EmployeeFiles.Add(row);
            employee.PhotoPath = null;
            context.SaveChanges();
            return ToInfo(row);
        }

        /// <summary>حذف الصورة الشخصية من القاعدة وإلغاء مسارها القديم حتى لا تعود بالاستيراد التلقائي.</summary>
        public static void RemovePersonalPhoto(AppDbContext context, int employeeId)
        {
            RequireServicePermission(AppPermission.ManageEmployees);
            RequireServicePermission(AppPermission.Delete);
            var employee = context.Employees.FirstOrDefault(e => e.Id == employeeId);
            var photos = context.EmployeeFiles
                .Where(f => f.EmployeeId == employeeId &&
                            f.AttachmentType == EmployeeAttachmentType.PersonalPhoto)
                .ToList();
            context.EmployeeFiles.RemoveRange(photos);
            if (employee != null)
                employee.PhotoPath = null;
            context.SaveChanges();
        }

        /// <summary>
        /// بايتات الصورة الشخصية للعرض: من القاعدة أولًا، وإلا من
        /// PhotoPath القديم إن وُجد ملفه. من لا يملك صلاحية عرض
        /// المرفقات يحصل على null (لا صورة) دون خطأ.
        /// </summary>
        public static byte[]? GetPersonalPhotoBytes(
            AppDbContext context, int employeeId)
        {
            if (PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.ViewEmployeeAttachments))
                return null;

            byte[]? content = context.EmployeeFiles
                .AsNoTracking()
                .Where(f => f.EmployeeId == employeeId &&
                            f.AttachmentType == EmployeeAttachmentType.PersonalPhoto &&
                            f.Content != null)
                .OrderByDescending(f => f.UploadedAt)
                .Select(f => f.Content)
                .FirstOrDefault();
            if (content is { Length: > 0 })
                return content;

            string? photoPath = context.Employees
                .AsNoTracking()
                .Where(e => e.Id == employeeId)
                .Select(e => e.PhotoPath)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(photoPath) && File.Exists(photoPath))
            {
                try { return ReadInputFile(photoPath); }
                catch { return null; }
            }
            return null;
        }

        /// <summary>
        /// محتوى مرفق للفتح/التنزيل: من القاعدة مع التحقق من
        /// البصمة، وإلا من المسار القديم إن وُجد على هذا الجهاز.
        /// </summary>
        public static EmployeeAttachmentContent GetContent(
            AppDbContext context, int attachmentId)
        {
            RequireServicePermission(AppPermission.ManageEmployeeAttachments);
            var row = context.EmployeeFiles.AsNoTracking()
                .FirstOrDefault(f => f.Id == attachmentId)
                ?? throw new EmployeeAttachmentException("المرفق غير موجود.");

            if (row.Content is { Length: > 0 })
            {
                if (!string.IsNullOrEmpty(row.Sha256) &&
                    !string.Equals(ComputeSha256(row.Content), row.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                    throw new EmployeeAttachmentException(
                        $"بصمة المرفق «{row.FileName}» لا تطابق محتواه — " +
                        "الملف تالف أو عُدّل خارج البرنامج، ولم يُفتح.");
                return new EmployeeAttachmentContent(
                    row.FileName, row.ContentType, row.Content, false);
            }

            if (!string.IsNullOrEmpty(row.FilePath) && File.Exists(row.FilePath))
                return new EmployeeAttachmentContent(
                    row.FileName,
                    row.ContentType ?? ContentTypeFor(row.FileName),
                    ReadInputFile(row.FilePath), true);

            throw new EmployeeAttachmentException(
                $"المرفق «{row.FileName}» قديم ومحفوظ بمسار على جهاز آخر فقط، " +
                "وملفه غير موجود على هذا الجهاز. افتح البرنامج على الجهاز " +
                "الأصلي مرة واحدة ليُستورد داخل القاعدة ثم ينتقل بالمزامنة.");
        }

        /// <summary>
        /// حذف مرفق (للمدير فقط). إن كان له ملف قديم داخل مجلدات
        /// البرنامج يُحذف معه، ويُلغى PhotoPath إن كان يشير إليه،
        /// حتى لا يعود المرفق بالاستيراد التلقائي أول تشغيل.
        /// </summary>
        public static void Delete(AppDbContext context, int attachmentId)
        {
            RequireServicePermission(AppPermission.Delete);
            var row = context.EmployeeFiles.FirstOrDefault(f => f.Id == attachmentId)
                ?? throw new EmployeeAttachmentException("المرفق غير موجود.");

            string? legacyPath = row.FilePath;
            if (row.AttachmentType == EmployeeAttachmentType.PersonalPhoto)
            {
                var employee = context.Employees
                    .FirstOrDefault(e => e.Id == row.EmployeeId);
                if (employee != null &&
                    (string.IsNullOrEmpty(legacyPath) ||
                     string.Equals(employee.PhotoPath, legacyPath,
                         StringComparison.OrdinalIgnoreCase)))
                    employee.PhotoPath = null;
            }

            context.EmployeeFiles.Remove(row);
            context.SaveChanges();

            if (!AppProfile.IsTrial && !string.IsNullOrEmpty(legacyPath) &&
                legacyPath.Contains("SimpleAccountingApp",
                    StringComparison.OrdinalIgnoreCase) &&
                File.Exists(legacyPath))
            {
                try { File.Delete(legacyPath); }
                catch { /* بقاء الملف الاحتياطي لا يبطل حذف المرفق */ }
            }
        }

        private static EmployeeAttachmentInfo ToInfo(EmployeeFile row) =>
            new(row.Id, row.EmployeeId, row.AttachmentType, row.FileName,
                row.ContentType, row.FileSizeBytes, row.OriginalSizeBytes,
                row.UploadedAt, row.HasContent, row.FilePath);

        // ---------- استيراد القديم أول تشغيل ----------

        /// <summary>
        /// يستورد داخل القاعدة ما كان على القرص فقط: PhotoPath لكل
        /// موظف بلا صورة داخل القاعدة، وصفوف EmployeeFiles بلا
        /// محتوى — إن وُجدت ملفاتها على هذا الجهاز. المسارات تبقى
        /// احتياطًا موثقًا. العملية idempotent (المستورد لا يُعاد)
        /// وفشل ملف واحد لا يوقف الباقي ولا بدء التشغيل؛ ما فاته
        /// الاستيراد (ملف مفقود/أكبر من الحد) يبقى بمساره ويُعاد
        /// النظر فيه التشغيل التالي.
        /// </summary>
        public static LegacyAttachmentMigrationResult MigrateLegacyAttachments(
            AppDbContext context)
        {
            int photos = 0, files = 0, missing = 0, failed = 0;
            using (PermissionService.BeginSystemSaveScope("حذف مرفقات موظف تبعًا لحذف بياناته"))
            {
                var employeesWithPhotoPath = context.Employees
                    .Where(e => e.PhotoPath != null && e.PhotoPath != "")
                    .Select(e => new { e.Id, e.PhotoPath })
                    .ToList();
                foreach (var employee in employeesWithPhotoPath)
                {
                    bool alreadyImported = context.EmployeeFiles.Any(f =>
                        f.EmployeeId == employee.Id &&
                        f.AttachmentType == EmployeeAttachmentType.PersonalPhoto &&
                        f.Content != null);
                    if (alreadyImported)
                        continue;
                    if (!File.Exists(employee.PhotoPath))
                    {
                        missing++;
                        continue;
                    }
                    try
                    {
                        var prepared = Prepare(
                            Path.GetFileName(employee.PhotoPath!),
                            ReadInputFile(employee.PhotoPath!),
                            EmployeeAttachmentType.PersonalPhoto);
                        context.EmployeeFiles.Add(new EmployeeFile
                        {
                            EmployeeId = employee.Id,
                            AttachmentType = EmployeeAttachmentType.PersonalPhoto,
                            FileName = prepared.FileName,
                            // الاحتياط الموثق: المسار القديم يبقى كما هو
                            FilePath = employee.PhotoPath,
                            Category = EmployeeFile.DisplayName(
                                EmployeeAttachmentType.PersonalPhoto),
                            Content = prepared.Content,
                            ContentType = prepared.ContentType,
                            Sha256 = prepared.Sha256,
                            FileSizeBytes = prepared.Content.Length,
                            OriginalSizeBytes = prepared.OriginalSizeBytes,
                            UploadedAt = File.GetLastWriteTimeUtc(employee.PhotoPath!)
                        });
                        photos++;
                    }
                    catch
                    {
                        failed++;
                    }
                }

                var legacyRows = context.EmployeeFiles
                    .Where(f => f.Content == null &&
                                f.FilePath != null && f.FilePath != "")
                    .ToList();
                foreach (var row in legacyRows)
                {
                    if (!File.Exists(row.FilePath))
                    {
                        missing++;
                        continue;
                    }
                    try
                    {
                        var type = row.AttachmentType != EmployeeAttachmentType.Other
                            ? row.AttachmentType
                            : EmployeeFile.TypeFromLegacyCategory(row.Category);
                        var prepared = Prepare(
                            row.FileName, ReadInputFile(row.FilePath!), type);
                        row.AttachmentType = type;
                        row.FileName = prepared.FileName;
                        row.Category = EmployeeFile.DisplayName(type);
                        row.Content = prepared.Content;
                        row.ContentType = prepared.ContentType;
                        row.Sha256 = prepared.Sha256;
                        row.FileSizeBytes = prepared.Content.Length;
                        row.OriginalSizeBytes = prepared.OriginalSizeBytes;
                        // FilePath يبقى احتياطًا موثقًا
                        files++;
                    }
                    catch
                    {
                        failed++;
                    }
                }

                if (photos + files > 0)
                    context.SaveChanges();
            }
            return new LegacyAttachmentMigrationResult(photos, files, missing, failed);
        }
    }
}
