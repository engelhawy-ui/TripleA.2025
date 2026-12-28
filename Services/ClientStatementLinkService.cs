using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// كشف حساب عميل برابط آمن للواتساب: صفحة HTML ثابتة تُرفع إلى
    /// Google Drive الخاص بالمستخدم نفسه (نفس حساب مزامنة البرنامج،
    /// بلا أي خدمة جديدة) باسم عشوائي غير قابل للتخمين، وتُشارك
    /// «أي شخص لديه الرابط — للعرض فقط». حدود الخصوصية بصراحة:
    /// من يصله الرابط يستطيع فتح الكشف حتى انتهاء الصلاحية أو
    /// الإلغاء، لذلك الصلاحية قصيرة (7 أيام) والإلغاء يحذف الملف
    /// من Drive نهائيًا، والمنتهية تُحذف عند أول استخدام تالٍ
    /// للخدمة. لا يُرسل شيء تلقائيًا لأي عميل.
    /// </summary>
    public sealed class ClientStatementLinkService
    {
        public static readonly TimeSpan DefaultValidity = TimeSpan.FromDays(7);

        private readonly GoogleDriveSyncService _drive;
        private readonly string _registryPath;

        public ClientStatementLinkService(GoogleDriveSyncService? drive = null, string? registryPath = null)
        {
            _drive = drive ?? new GoogleDriveSyncService();
            _registryPath = registryPath ?? AppProfile.RoamingPath("TripleA", "statement-links.json");
        }

        public sealed class StatementLink
        {
            public string FileId { get; set; } = string.Empty;
            public int ClientId { get; set; }
            public string Url { get; set; } = string.Empty;
            public DateTime CreatedAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
        }

        /// <summary>اسم ملف عشوائي 128 بت — لا يحمل اسم العميل ولا رقمه.</summary>
        public static string NewStatementFileName()
        {
            byte[] bytes = RandomNumberGenerator.GetBytes(16);
            return "statement-" + Convert.ToHexString(bytes).ToLowerInvariant() + ".html";
        }

        /// <summary>أقصى صلاحية لرابط كشف: سقف صريح لا يتجاوزه أي مستدعٍ.</summary>
        public static readonly TimeSpan MaxValidity = TimeSpan.FromDays(30);

        public async Task<StatementLink> CreateLinkAsync(
            int clientId, string html, TimeSpan? validity = null,
            CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("CreateLinkAsync");
            // مدخلات صريحة قبل أي رفع: عميل غير صالح أو صفحة
            // فارغة أو صلاحية صفر/سالبة/مفرطة لا تُرفع أصلًا،
            // فلا ملف مشارك بلا معنى أو بلا انتهاء عملي.
            if (clientId <= 0)
                throw new ArgumentOutOfRangeException(nameof(clientId),
                    "رابط الكشف يحتاج عميلًا محددًا.");
            if (string.IsNullOrWhiteSpace(html))
                throw new ArgumentException(
                    "صفحة كشف الحساب فارغة؛ لن يُرفع شيء.", nameof(html));
            TimeSpan effectiveValidity = validity ?? DefaultValidity;
            if (effectiveValidity <= TimeSpan.Zero
                || effectiveValidity > MaxValidity)
                throw new ArgumentOutOfRangeException(nameof(validity),
                    $"صلاحية رابط الكشف بين يوم و{MaxValidity.TotalDays:0} يومًا كحد أقصى.");
            // صلاحية التصدير في طبقة الخدمة لا الواجهة وحدها:
            // رفع كشف ومشاركته «أي شخص لديه الرابط» تصدير
            // كامل لبيانات عميل، فمستخدم مسجل بلا Export
            // (مشاهد/موظف) يُرفض هنا قبل أي رفع ولو وصل
            // للخدمة من مسار لم يفحص. نفس نمط
            // BackupEncryptionPolicy.SavePassword: غياب
            // الجلسة لا يُرفض خدميًا (مسارات داخلية/اختبارات)،
            // وحراس الواجهة يرفضون غيابها. المستدعيان
            // الحاليان يفحصان Export أصلًا فلا يتغير سلوك
            // أي مستخدم مأذون.
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Export))
                throw new PermissionDeniedException(AppPermission.Export,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Export));
            // سجل فاسد يوقف الإنشاء قبل الرفع (LoadRegistry
            // يرمي) حتى لا يُكتب فوقه وتضيع روابط قائمة حية.
            _ = LoadRegistry();
            await CleanupExpiredAsync(cancellationToken);
            var (fileId, url) = await _drive.UploadSharedHtmlAsync(
                NewStatementFileName(), html, cancellationToken);
            var now = DateTime.UtcNow;
            var link = new StatementLink
            {
                FileId = fileId,
                ClientId = clientId,
                Url = url,
                CreatedAtUtc = now,
                ExpiresAtUtc = now + effectiveValidity
            };
            try
            {
                var links = LoadRegistry();
                links.Add(link);
                SaveRegistry(links);
            }
            catch (Exception saveEx)
            {
                // ملف مشارك «أي شخص لديه الرابط» بلا سجل لا
                // ينتهي ولا يُلغى أبدًا: التراجع بحذفه شرط،
                // وفشل الحذف نفسه يُعلن بمعرّفه لا يُبتلع.
                try
                {
                    await _drive.DeleteSharedFileAsync(
                        fileId, cancellationToken);
                }
                catch (Exception deleteEx)
                {
                    throw new InvalidOperationException(
                        "رُفع كشف الحساب لكن تعذّر تسجيل رابطه وتعذّر حذف الملف المشارك، "
                        + $"فحذفه يدويًا من Google Drive (معرّف الملف: {fileId}). "
                        + $"التسجيل: {saveEx.Message} | الحذف: {deleteEx.Message}",
                        saveEx);
                }
                throw;
            }
            return link;
        }

        /// <summary>إلغاء كل روابط عميل: حذف الملفات من Drive ثم من السجل.</summary>
        public async Task<int> RevokeClientLinksAsync(
            int clientId, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("RevokeClientLinksAsync");
            var links = LoadRegistry();
            var mine = links.Where(l => l.ClientId == clientId).ToList();
            foreach (var link in mine)
                await _drive.DeleteSharedFileAsync(link.FileId, cancellationToken);
            if (mine.Count > 0)
                SaveRegistry(links.Except(mine).ToList());
            return mine.Count;
        }

        /// <summary>حذف الروابط المنتهية من Drive والسجل.</summary>
        public async Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("CleanupExpiredAsync");
            var links = LoadRegistry();
            var expired = links.Where(l => l.ExpiresAtUtc <= DateTime.UtcNow).ToList();
            var deleted = new List<StatementLink>();
            foreach (var link in expired)
            {
                try
                {
                    await _drive.DeleteSharedFileAsync(link.FileId, cancellationToken);
                    deleted.Add(link);
                }
                catch
                {
                    // فشل حذف (شبكة/صلاحية) لا يعني أن الملف
                    // اختفى: يبقى في السجل ليُعاد حذفه في
                    // الاستخدام التالي، ولا يتحول رابط منتهٍ
                    // حي إلى ملف مشارك يتيم بلا تتبع. المحذوف
                    // يدويًا أصلًا يعيده DeleteSharedFileAsync
                    // نجاحًا (404 = الغاية تحققت).
                }
            }
            if (deleted.Count > 0)
                SaveRegistry(links.Except(deleted).ToList());
            return deleted.Count;
        }

        public IReadOnlyList<StatementLink> ActiveLinksFor(int clientId)
            => LoadRegistry()
                .Where(l => l.ClientId == clientId && l.ExpiresAtUtc > DateTime.UtcNow)
                .ToList();

        private List<StatementLink> LoadRegistry()
        {
            if (!File.Exists(_registryPath)) return new List<StatementLink>();
            try
            {
                return JsonSerializer.Deserialize<List<StatementLink>>(
                    File.ReadAllText(_registryPath))
                    ?? throw new InvalidOperationException(
                        "سجل روابط الكشف فارغ المحتوى.");
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                // سجل فاسد ≠ لا روابط: إرجاع قائمة فارغة كان
                // يجعل الإنشاء التالي يكتب فوقه فتضيع كل
                // الروابط الحية المشاركة بلا انتهاء ولا إلغاء،
                // والإلغاء يعلن «لا روابط» كذبًا. فشل مغلق:
                // لا إنشاء ولا إلغاء ولا تنظيف حتى يُصلح
                // الملف أو يُحذف يدويًا بعد حذف ملفاته من Drive.
                throw new InvalidOperationException(
                    "سجل روابط كشف الحساب تالف ولا يمكن قراءته، فأُوقفت روابط الكشف "
                    + "حتى لا تضيع روابط مشاركة قائمة بلا تتبع:\n" + _registryPath
                    + "\nاحذف ملفات الكشف المشاركة من Google Drive أولًا ثم احذف هذا الملف، "
                    + "أو أصلحه من نسخة احتياطية.", ex);
            }
        }

        private void SaveRegistry(List<StatementLink> links)
        {
            string directory = Path.GetDirectoryName(_registryPath)!;
            Directory.CreateDirectory(directory);
            // كتابة ذرية: مؤقت بجانب السجل ثم استبدال، فانقطاع
            // أثناء الكتابة لا يترك سجلًا نصف مكتوب يوقف
            // الخدمة أو يضيع الروابط الحية.
            string tempPath = Path.Combine(directory,
                ".statement-links-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tempPath,
                    JsonSerializer.Serialize(links,
                        new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tempPath, _registryPath, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* مؤقت يتيم لا يفسد السجل المعتمد */ }
            }
        }
    }
}
