// MobileSiteUpdateContracts.cs — عقد «تحديث موقع» من الويب/الموبايل
// (2026-12-26).
//
// ما كان موجودًا قبل هذا الملف ولا يُكرَّر هنا:
// - عقود طبقة الويب وعدم التكرار والتزامن والصلاحية بالفاعل
//   الصريح في Services/WebApi/ (OfficeActorContext وOfficeCommand
//   وIdempotentCommandExecutor وOfficeCommandPipeline).
// - يومية الموقع واعتمادها ومرفقاتها وصورها على سطح المكتب
//   (SiteDailyLog وSiteDailyLogService وSiteAttachmentService).
// الناقص الذي يضيفه هذا الملف وحده: شكل أمر إرسال تحديث موقع
// من عميل ويب/موبايل (نص يومية + بيانات صور وصفية) وحارس قبوله
// النقي، حتى يبني المضيف المستقبلي فوق عقد ثابت لا فوق شاشة WPF.
//
// حدود صارمة:
// - لا مضيف شبكي ولا مصادقة ولا رفع ملفات هنا؛ الصور تمر
//   ببياناتها الوصفية وبصمتها فقط، وبايتاتها قناة المضيف لاحقًا.
// - لا حقول موقع جغرافي (GPS) في العقد أصلًا: تحديث الموقع
//   يُعرَّف بالمشروع والمرحلة، فلا تتسرب إحداثيات من هاتف
//   المهندس عبر هذا المسار حتى لو أخطأ العميل.
// - التحديث المقبول يولد «مسودة» يومية دائمًا؛ الاعتماد يبقى
//   بصلاحية ApproveDailyLogs القائمة ومنع اعتماد الذات، فلا
//   يعتمد المرسل تحديثه بنفسه عبر الموبايل.
// - الصلاحية من مصفوفة PermissionService نفسها (Create — نفس
//   صلاحية مسارَي المواقع في ShellRouteRegistry)، لا مصفوفة ثانية.
using SimpleAccountingAppNew.Services.WebApi;

namespace SimpleAccountingAppNew.Services.PlatformReliability
{
    /// <summary>
    /// بيانات صورة موقع وصفية كما يعلنها عميل الموبايل قبل رفع
    /// بايتاتها: اسم وحجم وبصمة SHA-256 للمحتوى ووقت الالتقاط.
    /// البصمة هي هوية الصورة لعدم التكرار؛ الاسم للعرض فقط ولا
    /// يُستخدم مسارًا على قرص الخادم أبدًا.
    /// </summary>
    public sealed record SiteUpdatePhotoMetadata(
        string FileName,
        string ContentType,
        long SizeBytes,
        string Sha256Hex,
        DateTime? CapturedAtUtc);

    /// <summary>
    /// أمر إرسال تحديث موقع واحد (يومية مسودة + صورها). مفتاح
    /// عدم التكرار من العميل: إعادة إرسال بعد انقطاع شبكة في
    /// الموقع تعيد نتيجة القبول الأولى عبر IdempotentCommandExecutor
    /// القائم، لا يومية ثانية. ProgressPercent نسبة إنجاز المرحلة
    /// كما يقدّرها المرسل (decimal، منزلتان كحد أقصى) — تقدير
    /// يُعرض للمراجع، لا يكتب نسبة المشروع المعتمدة بنفسه.
    /// </summary>
    public sealed record SubmitSiteUpdateCommand(
        string IdempotencyKey,
        int ProjectId,
        int? StageId,
        DateTime LogDate,
        string? WorksCompleted,
        string? WorksInProgress,
        string? LaborTeams,
        string? Equipment,
        string? Materials,
        string? Problems,
        string? RequiredActions,
        decimal? ProgressPercent,
        IReadOnlyList<SiteUpdatePhotoMetadata> Photos,
        DateTime ClientSentAtUtc) : OfficeCommand(IdempotencyKey);

    /// <summary>نتيجة قبول تحديث موقع: مسودة بانتظار الاعتماد.</summary>
    public sealed record SiteUpdateAcceptedDto(
        int ProjectId,
        int? StageId,
        DateTime LogDate,
        int PhotoCount,
        string StatusArabic);

    /// <summary>
    /// حارس قبول تحديث الموقع النقي: فاعل وصلاحية أولًا (بنفس
    /// ترتيب OfficeCommandPipeline)، ثم شكل الأمر وحدوده. حدود
    /// النصوص مطابقة لحدود SiteDailyLog المخزنة حتى لا يقبل
    /// العقد ما سيرفضه الحفظ لاحقًا، وحدود الصور مطابقة لقائمة
    /// مرفقات الموقع البيضاء (JPG/PNG) مع سقف حجم وعدد للطلب
    /// الواحد يحمي المضيف من إرسال هاتف واحد مفرط.
    /// </summary>
    public static class SiteUpdateGuard
    {
        public const int MaxPhotosPerUpdate = 20;
        public const long MaxPhotoSizeBytes = 15L * 1024 * 1024;
        public const int MaxWorksTextLength = 2000;
        public const int MaxShortTextLength = 500;

        /// <summary>
        /// أقدم تاريخ يومية يقبله الإرسال من الموبايل: تحديث
        /// موقع متأخر أسبوعين بلا شبكة مقبول، وأقدم من ذلك
        /// يُسجَّل من سطح المكتب بمراجعة حتى لا تُعاد كتابة
        /// تاريخ موقع قديم من هاتف بصمت.
        /// </summary>
        public const int MaxLogAgeDays = 14;

        /// <summary>سماحية انحراف ساعة هاتف عن تاريخ اليومية.</summary>
        public const int MaxFutureLogDays = 1;

        private static readonly HashSet<string> AllowedContentTypes =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "image/jpeg", "image/png"
            };

        /// <summary>
        /// فحص كامل: null عند القبول، أو نتيجة فشل مغلفة برمز
        /// ثابت ورسالة عربية. todayLocal تاريخ اليوم عند المكتب
        /// (Africa/Cairo عند المضيف) حتى لا يحكم تاريخ هاتف
        /// مسافر على قبول يومية.
        /// </summary>
        public static OfficeServiceResult<SiteUpdateAcceptedDto>? Check(
            OfficeActorContext actor,
            SubmitSiteUpdateCommand? command,
            DateTime todayLocal)
        {
            OfficeServiceResult<SiteUpdateAcceptedDto>? failure =
                OfficeServiceGuard.CheckCommand<SiteUpdateAcceptedDto>(
                    actor, command, AppPermission.Create);
            if (failure != null)
                return failure;

            IReadOnlyList<string> errors =
                Validate(command!, todayLocal);
            if (errors.Count > 0)
                return OfficeServiceResult<SiteUpdateAcceptedDto>.Fail(
                    OfficeServiceErrorCode.Validation, errors[0]);
            return null;
        }

        /// <summary>كل أخطاء شكل الأمر دفعة واحدة لعرضها على المرسل.</summary>
        public static IReadOnlyList<string> Validate(
            SubmitSiteUpdateCommand command, DateTime todayLocal)
        {
            var errors = new List<string>();
            if (command == null)
            {
                errors.Add("طلب تحديث الموقع فارغ.");
                return errors;
            }

            if (command.ProjectId <= 0)
                errors.Add("حدّد مشروع الموقع أولًا.");
            if (command.StageId is <= 0)
                errors.Add("المرحلة المختارة غير صالحة.");

            DateTime logDate = command.LogDate.Date;
            DateTime today = todayLocal.Date;
            if (logDate > today.AddDays(MaxFutureLogDays))
                errors.Add("تاريخ اليومية في المستقبل — راجع تاريخ الهاتف.");
            if (logDate < today.AddDays(-MaxLogAgeDays))
                errors.Add(
                    $"تاريخ اليومية أقدم من {MaxLogAgeDays} يومًا؛ " +
                    "سجّل التحديثات القديمة من سطح المكتب بمراجعة.");

            bool hasText =
                HasText(command.WorksCompleted)
                || HasText(command.WorksInProgress)
                || HasText(command.Problems)
                || HasText(command.RequiredActions);
            var photos = command.Photos
                ?? Array.Empty<SiteUpdatePhotoMetadata>();
            if (!hasText && photos.Count == 0)
                errors.Add(
                    "التحديث فارغ: اكتب ما تم أو ما يجري أو المشاكل، " +
                    "أو أرفق صورة موقع واحدة على الأقل.");

            CheckLength(errors, command.WorksCompleted,
                MaxWorksTextLength, "الأعمال المنتهية");
            CheckLength(errors, command.WorksInProgress,
                MaxWorksTextLength, "الأعمال الجارية");
            CheckLength(errors, command.Problems,
                MaxWorksTextLength, "المشاكل");
            CheckLength(errors, command.RequiredActions,
                MaxWorksTextLength, "الإجراءات المطلوبة");
            CheckLength(errors, command.LaborTeams,
                MaxShortTextLength, "فرق العمالة");
            CheckLength(errors, command.Equipment,
                MaxShortTextLength, "المعدات");
            CheckLength(errors, command.Materials,
                MaxShortTextLength, "الخامات");

            if (command.ProgressPercent.HasValue)
            {
                decimal progress = command.ProgressPercent.Value;
                if (progress < 0m || progress > 100m)
                    errors.Add("نسبة الإنجاز بين صفر و100 فقط.");
                else if (decimal.Round(progress, 2) != progress)
                    errors.Add(
                        "نسبة الإنجاز بمنزلتين عشريتين كحد أقصى.");
            }

            if (photos.Count > MaxPhotosPerUpdate)
                errors.Add(
                    $"عدد الصور في التحديث الواحد بحد أقصى " +
                    $"{MaxPhotosPerUpdate} صورة.");

            var seenHashes = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (SiteUpdatePhotoMetadata photo in photos)
            {
                if (photo == null)
                {
                    errors.Add("بيانات صورة مفقودة في التحديث.");
                    continue;
                }
                if (!IsSafePhotoName(photo.FileName))
                    errors.Add(
                        "اسم صورة غير صالح: صورة JPG أو PNG باسم " +
                        "ملف فقط بلا مسار.");
                if (photo.ContentType == null
                    || !AllowedContentTypes.Contains(
                        photo.ContentType.Trim()))
                    errors.Add(
                        "نوع الصورة غير مسموح: JPG أو PNG فقط.");
                if (photo.SizeBytes <= 0
                    || photo.SizeBytes > MaxPhotoSizeBytes)
                    errors.Add(
                        "حجم الصورة خارج الحد المسموح " +
                        $"({MaxPhotoSizeBytes / (1024 * 1024)} ميجا).");
                if (!IsSha256Hex(photo.Sha256Hex))
                    errors.Add("بصمة صورة غير صالحة (SHA-256).");
                else if (!seenHashes.Add(photo.Sha256Hex.Trim()))
                    errors.Add(
                        "نفس الصورة مكررة في التحديث بنفس البصمة.");
            }

            return errors;
        }

        /// <summary>DTO القبول بعد نجاح الحارس والتنفيذ عند المضيف.</summary>
        public static SiteUpdateAcceptedDto Accepted(
            SubmitSiteUpdateCommand command) =>
            new(command.ProjectId, command.StageId,
                command.LogDate.Date,
                command.Photos?.Count ?? 0,
                "مسودة بانتظار الاعتماد");

        private static bool HasText(string? text) =>
            !string.IsNullOrWhiteSpace(text);

        private static void CheckLength(
            List<string> errors, string? text, int max, string label)
        {
            if (text != null && text.Trim().Length > max)
                errors.Add($"{label} بحد أقصى {max} حرف.");
        }

        /// <summary>
        /// اسم صورة آمن: اسم ملف وحده بامتداد JPG/PNG فعلي أخير،
        /// بلا مسار ولا امتداد مزدوج تنفيذي («صورة.jpg.exe»).
        /// </summary>
        public static bool IsSafePhotoName(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return false;
            string name = fileName.Trim();
            if (name.Contains('/') || name.Contains('\\')
                || name.Contains(':') || name.Contains('\0'))
                return false;
            string lower = name.ToLowerInvariant();
            return lower.EndsWith(".jpg", StringComparison.Ordinal)
                   || lower.EndsWith(".jpeg", StringComparison.Ordinal)
                   || lower.EndsWith(".png", StringComparison.Ordinal);
        }

        /// <summary>بصمة SHA-256 سداسية عشرية كاملة (64 حرفًا).</summary>
        public static bool IsSha256Hex(string? hash)
        {
            if (string.IsNullOrWhiteSpace(hash))
                return false;
            string trimmed = hash.Trim();
            return trimmed.Length == 64
                   && trimmed.All(c =>
                       c is >= '0' and <= '9'
                       or >= 'a' and <= 'f'
                       or >= 'A' and <= 'F');
        }
    }
}
