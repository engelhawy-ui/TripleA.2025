using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تحديث البرنامج من GitHub Releases مع تحقق سلامة إلزامي:
    /// كل إصدار ينشر بجانب المثبّت أصل بصمة مرافقًا
    /// (triplea.vX.Y.Z.exe.sha256 — ينتجه release.ps1). لا يُشغَّل
    /// المثبّت إلا بعد مطابقة بصمة SHA-256 للملف المنزَّل مع
    /// البصمة المنشورة؛ غياب أصل البصمة أو فساد صيغته أو عدم
    /// التطابق = رفض صريح برسالة ظاهرة للمستخدم، لا تثبيت صامت.
    ///
    /// ملاحظة انتقال: إصدار يُنشر يدويًا دون أصل .sha256 لن يقبل
    /// هذا العميل تثبيته (فشل مغلق مقصود) حتى يُرفع الأصل المرافق.
    ///
    /// التحديث الجزئي أولًا (v02.18.00، انظر DeltaUpdate): إن نشر
    /// الإصدار بيانًا وحزمة ملفات متغيرة وكانت الملفات اللازمة
    /// محليًا كلها داخلها، نُزّلت وحدها بدل ~253MB. أي غياب أو
    /// فشل تحقق في المسار الجزئي = رجوع تلقائي لهذا المسار
    /// الكامل برسالة عربية واضحة، لا صمت. من هم على نسخة قبل
    /// v02.18.00 يصلهم هذا الإصدار بالكاملة كالمعتاد.
    ///
    /// ضد الاستبدال بعد التحقق (TOCTOU): لا يُنزَّل المثبّت في
    /// %TEMP% باسم متوقع، بل في مجلد مرحلي فريد داخل ملف تعريف
    /// المستخدم (LocalAppData\TripleA_UserData\Updates\&lt;guid&gt;)،
    /// ولا يشغّله cmd مؤجلًا مباشرة؛ عملية البرنامج نفسها بوضع
    /// --launch-verified-update تنتظر إغلاق النسخة الحالية ثم
    /// تعيد حساب البصمة لحظة التشغيل وتمسك الملف بمشاركة قراءة
    /// فقط (لا كتابة/حذف/استبدال) حتى ينتهي المثبّت المرتفع
    /// الصلاحية. أي تبديل بين التحققين = رفض صريح ولا تنفيذ.
    /// </summary>
    public class UpdateService
    {
        /// <summary>لاحقة أصل البصمة المرافق للمثبّت في كل إصدار.</summary>
        public const string ChecksumAssetSuffix = ".sha256";

        /// <summary>
        /// مهلة بين إغلاق البرنامج رشيقًا وبدء المثبّت، حتى يكمل
        /// OnExit عمله (نسخة الخروج وتحرير قفل النسخة الواحدة) قبل
        /// أن يمسّ المثبّت ملفات البرنامج — بدل قتله قسريًا وهو يعمل.
        /// </summary>
        public const int InstallerStartDelaySeconds = 8;

        /// <summary>وضع عملية إطلاق المثبّت المتحقق منه (انظر أعلاه).</summary>
        public const string VerifiedInstallerArgument = "--launch-verified-update";

        /// <summary>جذر مجلدات التحديث المرحلية داخل ملف تعريف المستخدم.</summary>
        public static string UpdateStagingRoot => AppProfile.LocalPath("Updates");

        // سقوف تنزيل: أصل معلن الحجم لا يُبث فوق حجمه بايتًا
        // واحدًا، وبلا حجم معلن سقف مطلق، ونصوص البصمة/البيان
        // بسقف صغير — خادم/رابط مخترق لا يملأ القرص أو الذاكرة
        internal const long MaxDownloadBytes = 2L * 1024 * 1024 * 1024;
        internal const long MaxTextDownloadBytes = 16L * 1024 * 1024;

        private readonly HttpClient _httpClient;
        private readonly string _currentVersion;

        // بيان الإصدار الموقّع المتحقق منه لهذا التحديث (مرحلة أ):
        // عند التفعيل تكون بصماته هي المرجع لا ملفات .sha256
        // المرافقة، ويُنسخ مع توقيعه للمجلد المرحلي لتعيد عملية
        // التطبيق/الإطلاق فحصه لحظة التنفيذ.
        private UpdateSignature.DescriptorVerdict? _descriptorVerdict;
        private byte[]? _descriptorBytes;
        private string? _descriptorSignatureJson;
        private byte[]? _keyringBytes;
        private string? _keyringSignatureJson;

        /// <summary>آخر سبب فشل/رفض بصيغة عربية جاهزة للعرض (null عند النجاح).</summary>
        public string? LastError { get; private set; }

        public UpdateService()
        {
            _httpClient = new HttpClient();
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("TRIPLE.A-Updater/1.0");
            _httpClient.Timeout = TimeSpan.FromSeconds(30);
            _currentVersion = GetCurrentVersion();
        }

        private string GetCurrentVersion() => AppVersion.Numeric;

        /// <summary>نتيجة فحص تحديث بثلاث حالات لا تختلط: متاح/محدّث/فشل الفحص.</summary>
        public enum UpdateCheckOutcome { UpdateAvailable, UpToDate, Failed }

        public sealed record UpdateCheckResult(
            UpdateCheckOutcome Outcome, GitHubRelease? Release, string? Error);

        /// <summary>
        /// توافق للمستدعين القائمين (إشعار بدء التشغيل): يعيد
        /// الإصدار عند توفره فقط، وLastError يفرّق الفشل عن
        /// «محدّث» (null عندها). من يعرض نتيجة للمستخدم
        /// يستخدم CheckForUpdatesDetailedAsync صراحة.
        /// </summary>
        public async Task<GitHubRelease?> CheckForUpdatesAsync()
        {
            AppProfile.ThrowIfTrial("CheckForUpdatesAsync");
            UpdateCheckResult result = await CheckForUpdatesDetailedAsync();
            return result.Outcome == UpdateCheckOutcome.UpdateAvailable
                ? result.Release
                : null;
        }

        /// <summary>
        /// فحص تحديث صادق النتيجة: خطأ شبكة/HTTP/تحليل أو وسم
        /// نسخة غير مفهوم = Failed برسالة عربية، ولا يُعرض
        /// أبدًا كـ«البرنامج محدث» كما كان null الواحد يفعل.
        /// </summary>
        public async Task<UpdateCheckResult> CheckForUpdatesDetailedAsync()
        {
            AppProfile.ThrowIfTrial("CheckForUpdatesDetailedAsync");
            LastError = null;
            try
            {
                CleanupStaleUpdateArtifacts();
                Log("Checking for updates...");
                using var response = await _httpClient.GetAsync(
                    "https://api.github.com/repos/ahmedalhawy3/TripleA-Releases/releases/latest",
                    HttpCompletionOption.ResponseHeadersRead);

                if (!response.IsSuccessStatusCode)
                {
                    Log($"GitHub API error: {response.StatusCode}");
                    LastError = $"تعذر فحص التحديثات: رد خادم GitHub بـ{(int)response.StatusCode} " +
                                $"({response.StatusCode}). لم يتأكد البرنامج من وجود تحديث أو عدمه؛ " +
                                "تحقق من الاتصال وحاول مرة أخرى.";
                    return new UpdateCheckResult(
                        UpdateCheckOutcome.Failed, null, LastError);
                }

                string content = await ReadContentCappedAsync(
                    response.Content, MaxTextDownloadBytes);
                var release = JsonSerializer.Deserialize<GitHubRelease>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (release == null || string.IsNullOrWhiteSpace(release.TagName))
                {
                    Log("Failed to parse release data");
                    LastError = "تعذر فحص التحديثات: رد GitHub بلا بيانات إصدار مفهومة. " +
                                "لم يتأكد البرنامج من وجود تحديث أو عدمه؛ حاول مرة أخرى لاحقًا.";
                    return new UpdateCheckResult(
                        UpdateCheckOutcome.Failed, null, LastError);
                }

                Log($"Latest version: {release.TagName}, Current version: {_currentVersion}");

                bool? newer = IsNewerVersion(release.TagName, _currentVersion);
                if (newer == null)
                {
                    LastError = $"تعذر فحص التحديثات: وسم أحدث إصدار منشور ({release.TagName}) " +
                                "غير مفهوم كرقم نسخة، فلم يتأكد البرنامج إن كان أحدث من نسختك.";
                    return new UpdateCheckResult(
                        UpdateCheckOutcome.Failed, null, LastError);
                }
                if (newer.Value)
                {
                    Log($"Update available: {release.TagName}");
                    return new UpdateCheckResult(
                        UpdateCheckOutcome.UpdateAvailable, release, null);
                }

                Log("No updates available");
                return new UpdateCheckResult(
                    UpdateCheckOutcome.UpToDate, null, null);
            }
            catch (Exception ex)
            {
                Log($"Update check failed: {ex.Message}");
                LastError = "تعذر فحص التحديثات: " + ex.Message +
                            "\nلم يتأكد البرنامج من وجود تحديث أو عدمه؛ " +
                            "تحقق من الاتصال بالإنترنت وحاول مرة أخرى.";
                return new UpdateCheckResult(
                    UpdateCheckOutcome.Failed, null, LastError);
            }
        }

        /// <summary>أحدث؟ null إن تعذّر فهم أيٍّ من النسختين (فشل لا «محدّث»).</summary>
        internal static bool? IsNewerVersion(string latest, string current)
        {
            try
            {
                var latestClean = latest.Trim().TrimStart('v', 'V');
                var currentClean = current.Trim().TrimStart('v', 'V');
                var latestVer = new Version(latestClean);
                var currentVer = new Version(currentClean);
                return latestVer > currentVer;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>قراءة محتوى HTTP بثًا بسقف بايتات صارم.</summary>
        internal static async Task<string> ReadContentCappedAsync(
            HttpContent content, long maxBytes)
        {
            if (content.Headers.ContentLength is long declared
                && declared > maxBytes)
                throw new InvalidDataException(
                    $"حجم الرد المعلن ({declared:N0} بايت) يتجاوز الحد المسموح ({maxBytes:N0} بايت).");
            using var stream = await content.ReadAsStreamAsync();
            using var memory = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw new InvalidDataException(
                        $"حجم الرد تجاوز الحد المسموح ({maxBytes:N0} بايت) أثناء القراءة.");
                memory.Write(buffer, 0, read);
            }
            return System.Text.Encoding.UTF8.GetString(memory.ToArray());
        }

        // ---------- اختيار الأصول والتحقق من البصمة (منطق نقي للاختبار) ----------

        /// <summary>أصل المثبّت في الإصدار (triplea.v*.exe) أو null.</summary>
        internal static GitHubAsset? FindSetupAsset(GitHubRelease? release)
            => release?.Assets?.FirstOrDefault(a =>
                a.Name.StartsWith("triplea.v", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                // اسم أصل بفواصل مسار لا يخرج بالمثبّت من مجلده المرحلي
                && string.Equals(a.Name, Path.GetFileName(a.Name),
                    StringComparison.Ordinal));

        /// <summary>أصل البصمة المرافق لمثبّت بعينه (نفس الاسم + .sha256) أو null.</summary>
        internal static GitHubAsset? FindChecksumAsset(GitHubRelease? release, string setupAssetName)
            => release?.Assets?.FirstOrDefault(a =>
                string.Equals(a.Name, setupAssetName + ChecksumAssetSuffix,
                    StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// قراءة ملف بصمة منشور بصيغة sha256sum القياسية:
        /// «&lt;64 خانة سداسية&gt;  &lt;اسم الملف&gt;» أو «… *&lt;الاسم&gt;»
        /// أو البصمة وحدها. إن وُجد اسم ملف وجب أن يطابق اسم
        /// المثبّت المنزَّل، وإلا رُفضت البصمة كلها.
        /// </summary>
        internal static bool TryParseSha256File(
            string? content, string expectedFileName,
            out string sha256Hex, out string error)
        {
            sha256Hex = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(content))
            {
                error = "ملف بصمة التحديث فارغ.";
                return false;
            }

            // أول سطر غير فارغ هو الحكم؛ ما بعده لا يُقبل بديلًا عنه
            string line = content
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.Length > 0) ?? string.Empty;

            var match = Regex.Match(line,
                @"^([0-9a-fA-F]{64})(?:[ \t]+\*?(.+))?$");
            if (!match.Success)
            {
                error = "صيغة ملف بصمة التحديث غير صالحة.";
                return false;
            }

            if (match.Groups[2].Success)
            {
                string namedFile = Path.GetFileName(match.Groups[2].Value.Trim());
                if (!string.Equals(namedFile, expectedFileName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    error = $"بصمة التحديث المنشورة تخص ملفًا آخر ({namedFile}) لا المثبّت المنزَّل ({expectedFileName}).";
                    return false;
                }
            }

            sha256Hex = match.Groups[1].Value.ToLowerInvariant();
            return true;
        }

        /// <summary>بصمة SHA-256 لملف، سداسية صغيرة.</summary>
        internal static string ComputeSha256Hex(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        /// <summary>مطابقة بصمة ملف مع بصمة منشورة بمقارنة ثابتة الزمن.</summary>
        internal static bool VerifySha256(string filePath, string expectedSha256Hex)
        {
            if (string.IsNullOrWhiteSpace(expectedSha256Hex)
                || !Regex.IsMatch(expectedSha256Hex.Trim(), "^[0-9a-fA-F]{64}$"))
                return false;

            byte[] expected = Convert.FromHexString(expectedSha256Hex.Trim());
            using var stream = File.OpenRead(filePath);
            byte[] actual = SHA256.HashData(stream);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        /// <summary>
        /// إنشاء مجلد مرحلي فريد لمثبّت تحديث واحد تحت جذر التحديثات
        /// في ملف تعريف المستخدم — لا اسم متوقع في %TEMP% المشترك
        /// يمكن زرعه أو استبداله قبل/بعد التحقق.
        /// </summary>
        internal static string CreateUpdateStagingDirectory(string? rootOverride = null)
        {
            string root = rootOverride ?? UpdateStagingRoot;
            Directory.CreateDirectory(root);
            string staging = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            return staging;
        }

        internal static bool IsPathUnderDirectory(string path, string directory)
        {
            string fullPath = Path.GetFullPath(path);
            string fullDir = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// صلاحية طلب إطلاق مثبّت متحقق: داخل جذر التحديثات المرحلي،
        /// اسم مثبّت إصدار، وبصمة سداسية كاملة. منطق نقي للاختبار.
        /// </summary>
        internal static bool TryValidateVerifiedInstallerLaunch(
            string? installerPath, string? expectedSha256, string stagingRoot,
            out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(installerPath)
                || !IsPathUnderDirectory(installerPath, stagingRoot))
            {
                error = "مسار مثبّت التحديث خارج مجلد التحديثات المرحلي المحمي، فلن يُشغَّل.";
                return false;
            }
            string name = Path.GetFileName(installerPath);
            if (!name.StartsWith("triplea.v", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                error = "اسم ملف مثبّت التحديث غير متوقع، فلن يُشغَّل: " + name;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedSha256)
                || !Regex.IsMatch(expectedSha256.Trim(), "^[0-9a-fA-F]{64}$"))
            {
                error = "بصمة مثبّت التحديث الممررة للتشغيل غير صالحة، فلن يُشغَّل.";
                return false;
            }
            if (!File.Exists(installerPath))
            {
                error = "ملف مثبّت التحديث غير موجود، فلن يُشغَّل:\n" + installerPath;
                return false;
            }
            return true;
        }

        /// <summary>
        /// إعادة التحقق لحظة التشغيل ثم الإطلاق والمثبّت ممسوك
        /// بمشاركة قراءة فقط: بين حساب البصمة هنا وبدء المثبّت
        /// (بما فيه انتظار موافقة UAC) وانتهائه لا يستطيع أي
        /// عملية أخرى كتابة الملف أو حذفه أو استبداله. تبديل حدث
        /// قبل هذه اللحظة يظهر عدم تطابق فيُرفض ولا يُطلَق شيء.
        /// </summary>
        internal static bool TryLaunchVerifiedInstaller(
            string installerPath, string expectedSha256, string stagingRoot,
            Action<string> launch, out string error)
        {
            if (!TryValidateVerifiedInstallerLaunch(
                    installerPath, expectedSha256, stagingRoot, out error))
                return false;

            using var held = new FileStream(
                installerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] actual = SHA256.HashData(held);
            byte[] expected = Convert.FromHexString(expectedSha256.Trim());
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                error = "بصمة SHA-256 لمثبّت التحديث عند لحظة التشغيل لا تطابق " +
                        "البصمة المنشورة التي تُحقق منها عند التنزيل، فلم يُشغَّل المثبّت. " +
                        "قد يكون الملف استُبدل أو تلف؛ أعد تنزيل التحديث من داخل البرنامج.";
                return false;
            }

            // عند التفعيل: إعادة فحص بيان الإصدار الموقّع المرحلي
            // لحظة الإطلاق، وبصمة المثبّت يجب أن تكون فيه — لا
            // ثقة بفحص حدث قبل إغلاق البرنامج وحده
            string installerName = Path.GetFileName(installerPath);
            string installerTag = installerName.Length > "triplea.".Length + 4
                ? installerName["triplea.".Length..^".exe".Length]
                : string.Empty;
            if (!UpdateSignature.VerifyStagedDescriptor(
                    Path.GetDirectoryName(installerPath)!, installerTag,
                    installerName, expectedSha256, out string descriptorError))
            {
                error = descriptorError;
                return false;
            }

            launch(installerPath); // والمقبض ممسوك حتى يعود الإطلاق/الانتهاء
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// أمر عملية الإطلاق المتحقق: البرنامج نفسه بوضع خاص ينتظر
        /// المهلة (إغلاق النسخة الحالية رشيقًا ونسخة خروجها) ثم
        /// يعيد التحقق ويشغّل المثبّت. لا cmd ولا start مباشر لملف
        /// تُحقق منه قبل ثوانٍ في مسار قابل للاستبدال.
        /// </summary>
        internal static ProcessStartInfo BuildVerifiedInstallerLauncherStartInfo(
            string installerPath, string expectedSha256,
            int delaySeconds = InstallerStartDelaySeconds,
            string? launcherExePath = null)
        {
            if (delaySeconds < 0) delaySeconds = 0;
            string exe = launcherExePath
                ?? Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? throw new InvalidOperationException(
                    "تعذر تحديد مسار البرنامج الحالي لإطلاق مثبّت التحديث المتحقق منه.");
            return new ProcessStartInfo
            {
                FileName = exe,
                Arguments =
                    $"{VerifiedInstallerArgument} \"{installerPath}\" " +
                    $"{expectedSha256.Trim().ToLowerInvariant()} {delaySeconds}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
        }

        /// <summary>
        /// تنفيذ وضع --launch-verified-update في عملية مستقلة:
        /// انتظار، إعادة تحقق وإمساك، تشغيل المثبّت (يطلب صلاحية
        /// المسؤول ببيانه فتظهر UAC) وانتظار انتهائه والمقبض
        /// ممسوك، ثم تنظيف المجلد المرحلي. الرفض رسالة عربية
        /// صريحة وحذف الملف المبدَّل حتى لا يُشغَّل يدويًا بالخطأ.
        /// </summary>
        public static void RunVerifiedInstallerLauncher(string[] args)
        {
            // args[0] اسم البرنامج؛ [1] الوضع؛ [2] المسار؛ [3] البصمة؛ [4] المهلة
            string installerPath = args.Length > 2 ? args[2] : string.Empty;
            string expectedSha256 = args.Length > 3 ? args[3] : string.Empty;
            int delaySeconds = args.Length > 4
                && int.TryParse(args[4], out int parsed)
                ? Math.Clamp(parsed, 0, 120)
                : InstallerStartDelaySeconds;
            try
            {
                if (delaySeconds > 0)
                    Thread.Sleep(TimeSpan.FromSeconds(delaySeconds));

                bool launched = TryLaunchVerifiedInstaller(
                    installerPath, expectedSha256, UpdateStagingRoot,
                    path =>
                    {
                        using Process? installer = Process.Start(new ProcessStartInfo
                        {
                            FileName = path,
                            // رقم عملية الإطلاق نفسها: المثبّت يستثنيها
                            // من فحص «البرنامج يعمل» (هي تنتظر انتهاءه
                            // ممسكةً ملفه) ويعيد تسمية ملفاتها المقفولة
                            // بدل الكتابة فوقها. بلا هذا كان التحديث
                            // الكامل يرفض نفسه بنفسه.
                            Arguments = "/VERYSILENT /SP- /NOCANCEL /SUPPRESSMSGBOXES"
                                + $" --update-launcher-pid={Environment.ProcessId}",
                            UseShellExecute = true
                        });
                        installer?.WaitForExit();
                    },
                    out string error);
                if (!launched)
                {
                    Log("Verified installer launch refused: " + error);
                    ShowMessage(error, "رفض تشغيل مثبّت التحديث", MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                // منها إلغاء المستخدم لموافقة UAC: لا تثبيت، ورسالة واضحة
                Log($"Verified installer launch failed: {ex.Message}");
                ShowMessage(
                    "لم يبدأ مثبّت التحديث:\n" + ex.Message +
                    "\nيمكنك إعادة المحاولة من داخل البرنامج.",
                    "تثبيت التحديث", MessageBoxImage.Warning);
            }
            finally
            {
                TryDeleteStagingDirectory(installerPath);
            }
        }

        private static void TryDeleteStagingDirectory(string installerPath)
        {
            try
            {
                string? dir = Path.GetDirectoryName(Path.GetFullPath(installerPath));
                if (!string.IsNullOrEmpty(dir)
                    && IsPathUnderDirectory(dir, UpdateStagingRoot)
                    && Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch { /* مجلد مرحلي يتيم داخل ملف المستخدم لا يضر */ }
        }

        // ---------- التنزيل والتحقق والتثبيت ----------

        private enum DeltaOutcome { AppliedPendingRestart, AlreadyCurrent, FallbackToFull }

        /// <summary>
        /// رسالة ما قبل إغلاق البرنامج للتحديث: صياغة بسيطة
        /// للمستخدم العادي، بلا مصطلحات تقنية (لا بصمات ولا
        /// «إغلاق رشيق»)، وتظهر قبل إطلاق عملية التطبيق/المثبّت
        /// حتى لا يُغلق البرنامج فجأة في وجهه فيظنه تعطّل.
        /// </summary>
        internal static string PreCloseUpdateMessage(string versionTag) =>
            "التحديث جاهز: " + versionTag + "\n\n"
            + "سيُغلق البرنامج الآن حتى يكتمل التحديث، ثم سيفتح وحده "
            + "بالنسخة الجديدة بعد لحظات.\n\n"
            + "بياناتك المحفوظة كما هي، ولن تحتاج تعمل أي حاجة "
            + "أثناء التحديث.\n\n"
            + UpdateSignature.ProductionStatusText + "\n\n"
            + "اضغط «موافق» للإغلاق ومتابعة التحديث.";

        private static void ShowPreCloseUpdateMessage(string versionTag) =>
            ShowMessage(PreCloseUpdateMessage(versionTag),
                "سيُغلق البرنامج للتحديث", MessageBoxImage.Information);

        /// <summary>
        /// نقطة دخول التحديث: جزئي إن أمكن بتحقق كامل، وإلا كامل
        /// تلقائيًا مع إعلان السبب بالعربية قبل بدء التنزيل الكبير.
        /// النجاح يعني أن عملية تطبيق/مثبّت انطلقت والمستدعي يغلق
        /// البرنامج رشيقًا؛ الجزئي يعيد تشغيل البرنامج بنفسه بعد
        /// التطبيق، والكامل يفتح نافذة المثبّت كالمعتاد.
        /// </summary>
        public async Task<bool> DownloadAndInstallUpdateAsync(GitHubRelease release, Action<double, long, long, string> progressCallback)
        {
            AppProfile.ThrowIfTrial("DownloadAndInstallUpdateAsync");
            LastError = null;
            // بوابة التوقيع قبل أي تنزيل أصول: عند التفعيل رفض
            // البيان = رفض التحديث كله، بلا رجوع جزئي/كامل يهزم
            // التوقيع. قبل التفعيل (لا مفاتيح إنتاج مضمّنة بعد)
            // المسار الحالي كما هو حتى لا ينكسر الانتقال.
            _descriptorVerdict = await FetchDescriptorVerdictAsync(release);
            // بوابة صريحة واحدة قبل أي تنزيل أصل: مسلّح/ناقص
            // التهيئة بلا حكم Verified = رفض مغلق، ولا يصل
            // التنفيذ للجزئي أو الكامل أو أي بصمة مرافقة.
            if (!UpdateSignature.EnsureInstallAllowed(
                    UpdateSignature.ProductionState,
                    _descriptorVerdict, out string gateError))
                return Refuse(gateError);
            if (_descriptorVerdict.Outcome
                    == UpdateSignature.DescriptorOutcome.NotArmed)
                // صراحة لا صمت: حتى مراسم مفاتيح الجذر وتضمينها
                // التحديث انتقالي غير موقّع (بصمة .sha256 من نفس
                // الإصدار تثبت السلامة لا المصدر). انظر
                // docs/UPDATE-SIGNING-KEYS.md §4.
                Log("Update signing NOT armed (no production root "
                    + "keys embedded yet): transitional unsigned "
                    + "path, checksum-only verification.");
            if (_descriptorVerdict.IsVerified
                && UpdateSignature.TryParseVersion(
                    _descriptorVerdict.Descriptor!.Version, out Version accepted))
            {
                UpdateRollbackFloor.Default.Record(accepted);
                UpdateKeyringFloor.Default.Record(
                    _descriptorVerdict.KeyringVersion);
            }
            (DeltaOutcome outcome, string fallbackReason) =
                await TryDeltaUpdateAsync(release, progressCallback);
            if (outcome == DeltaOutcome.AppliedPendingRestart)
                return true;
            if (outcome == DeltaOutcome.AlreadyCurrent)
            {
                LastError = "ملفات البرنامج مطابقة أصلًا لبيان الإصدار "
                    + release.TagName + "، فلا شيء يُنزَّل أو يُثبَّت.";
                ShowMessage(LastError, "التحديث", MessageBoxImage.Information);
                return false;
            }

            string message = "سيُنزَّل التحديث الكامل الآن بدل الجزئي.\nالسبب: "
                + fallbackReason;
            Log("Delta update not used, falling back to full: " + fallbackReason);
            progressCallback?.Invoke(0, 0, 0, message);
            ShowMessage(message, "التحديث الكامل", MessageBoxImage.Information);
            return await DownloadAndInstallFullAsync(release, progressCallback);
        }

        /// <summary>
        /// جلب بيان الإصدار وتوقيعه والتحقق منهما (مرحلة أ). غير
        /// مسلّح = NotArmed فورًا بلا أي طلب شبكة. مسلّح وغياب
        /// البيان/التوقيع أو فشل الشبكة = رفض صريح (لا تحديث
        /// بلا توقيع بحجة تعذر جلبه).
        /// </summary>
        private async Task<UpdateSignature.DescriptorVerdict>
            FetchDescriptorVerdictAsync(GitHubRelease release)
        {
            if (!UpdateSignature.IsArmed(
                    UpdateSignature.ProductionRootKeys))
                return new UpdateSignature.DescriptorVerdict(
                    UpdateSignature.DescriptorOutcome.NotArmed,
                    null, null, string.Empty);
            UpdateSignature.DescriptorVerdict VerifyFetched(
                byte[]? descriptor, string? descriptorSig,
                byte[]? keyring, string? keyringSig)
                => UpdateSignature.Verify(
                    descriptor, descriptorSig, keyring, keyringSig,
                    release.TagName, _currentVersion,
                    UpdateRollbackFloor.Default.Read(),
                    UpdateKeyringFloor.Default.Read(), DateTime.UtcNow,
                    UpdateSignature.ProductionRootKeys,
                    UpdateSignature.ProductionRootThreshold,
                    UpdateSignature.ProductionRevokedRootKeyIds);
            try
            {
                GitHubAsset? Find(string name) => release.Assets?
                    .FirstOrDefault(a => string.Equals(a.Name, name,
                        StringComparison.OrdinalIgnoreCase));
                GitHubAsset? descriptorAsset =
                    Find(UpdateSignature.DescriptorAssetName);
                GitHubAsset? signatureAsset =
                    Find(UpdateSignature.SignatureAssetName);
                GitHubAsset? keyringAsset =
                    Find(UpdateSignature.KeyringAssetName);
                GitHubAsset? keyringSignatureAsset =
                    Find(UpdateSignature.KeyringSignatureAssetName);
                if (descriptorAsset == null || signatureAsset == null
                    || keyringAsset == null || keyringSignatureAsset == null)
                    return VerifyFetched(null, null, null, null);

                // بايتات خام كما نُشرت: التوقيعات عليها حرفيًا،
                // فلا فك ترميز/إعادة ترميز قد يغيّر بايتًا
                _keyringBytes = await DownloadBytesCappedAsync(
                    keyringAsset.BrowserDownloadUrl, 1024 * 1024);
                _keyringSignatureJson = await DownloadTextAsync(
                    keyringSignatureAsset.BrowserDownloadUrl);
                _descriptorBytes = await DownloadBytesCappedAsync(
                    descriptorAsset.BrowserDownloadUrl, 1024 * 1024);
                _descriptorSignatureJson = await DownloadTextAsync(
                    signatureAsset.BrowserDownloadUrl);
                UpdateSignature.DescriptorVerdict verdict = VerifyFetched(
                    _descriptorBytes, _descriptorSignatureJson,
                    _keyringBytes, _keyringSignatureJson);
                if (verdict.IsVerified)
                {
                    string? mismatch = UpdateSignature
                        .ValidateAgainstReleaseAssets(
                            verdict.Descriptor!, release);
                    if (mismatch != null)
                        return new UpdateSignature.DescriptorVerdict(
                            UpdateSignature.DescriptorOutcome.Refused,
                            null, null, mismatch);
                    Log($"Signed release descriptor verified: {release.TagName}, release key {verdict.KeyId}, keyring v{verdict.KeyringVersion}.");
                }
                return verdict;
            }
            catch (Exception ex)
            {
                Log("Signed descriptor fetch failed: " + ex.Message);
                return new UpdateSignature.DescriptorVerdict(
                    UpdateSignature.DescriptorOutcome.Refused, null, null,
                    "تعذر جلب سجل مفاتيح التحديث أو بيان الإصدار الموقّع أو توقيعاتهما: " + ex.Message
                    + " فرفض البرنامج تثبيت تحديث بلا تحقق توقيع؛ أعد المحاولة.");
            }
        }

        /// <summary>نسخ البيان الموقّع وتوقيعه للمجلد المرحلي لإعادة فحصهما لحظة التطبيق.</summary>
        private void WriteStagedDescriptor(string stagingDir)
        {
            if (_descriptorVerdict?.IsVerified != true
                || _descriptorBytes == null
                || _descriptorSignatureJson == null
                || _keyringBytes == null
                || _keyringSignatureJson == null)
                return;
            File.WriteAllBytes(Path.Combine(
                stagingDir, UpdateSignature.KeyringAssetName),
                _keyringBytes);
            File.WriteAllText(Path.Combine(
                stagingDir, UpdateSignature.KeyringSignatureAssetName),
                _keyringSignatureJson);
            File.WriteAllBytes(Path.Combine(
                stagingDir, UpdateSignature.DescriptorAssetName),
                _descriptorBytes);
            File.WriteAllText(Path.Combine(
                stagingDir, UpdateSignature.SignatureAssetName),
                _descriptorSignatureJson);
        }

        /// <summary>
        /// محاولة المسار الجزئي كاملة التحقق؛ لا ترمي أبدًا — كل
        /// فشل يعود سببًا عربيًا للرجوع للكاملة. لا يُمس مجلد
        /// التثبيت هنا: الاستخراج والتحقق في مجلد مرحلي، والتطبيق
        /// لعملية منفصلة بعد إغلاق البرنامج (DeltaUpdate).
        /// </summary>
        private async Task<(DeltaOutcome, string)> TryDeltaUpdateAsync(
            GitHubRelease release, Action<double, long, long, string> progressCallback)
        {
            string? stagingDir = null;
            try
            {
                if (DeltaUpdate.HasDeltaFailureMarker(UpdateStagingRoot, release.TagName))
                    return (DeltaOutcome.FallbackToFull,
                        "محاولة تحديث جزئي سابقة لهذا الإصدار لم تكتمل على هذا الجهاز.");

                if (!DeltaUpdate.TryFindDeltaAssets(release,
                        out GitHubAsset? manifestAsset, out GitHubAsset? manifestShaAsset,
                        out GitHubAsset? deltaAsset, out GitHubAsset? deltaShaAsset,
                        out string assetReason)
                    || manifestAsset == null || manifestShaAsset == null
                    || deltaAsset == null || deltaShaAsset == null)
                    return (DeltaOutcome.FallbackToFull, assetReason);

                progressCallback?.Invoke(0, 0, manifestAsset.Size,
                    "جاري جلب بيان التحديث الجزئي وبصمته...");
                // عند التفعيل بصمة البيان من بيان الإصدار الموقّع
                // وحده؛ ملف .sha256 المرافق مرجع انتقالي فقط
                string manifestSha;
                if (_descriptorVerdict?.IsVerified == true)
                {
                    if (!_descriptorVerdict.TryGetAsset(
                            DeltaUpdate.ManifestAssetName,
                            out manifestSha, out _))
                        return (DeltaOutcome.FallbackToFull,
                            "بيان الإصدار الموقّع لا يغطي بيان التحديث الجزئي.");
                }
                else if (!UpdateSignature.MayUseChecksumOnly(
                        UpdateSignature.ProductionState,
                        _descriptorVerdict))
                {
                    // مسلّح بلا بيان موقّع: لا بصمة مرافقة بديلًا
                    return (DeltaOutcome.FallbackToFull,
                        "توقيع التحديثات مفعَّل وبيان التحديث الجزئي غير مغطى ببيان إصدار موقّع، فلا يُعتمد على بصمته المرافقة وحدها.");
                }
                else
                {
                    string manifestShaContent =
                        await DownloadTextAsync(manifestShaAsset.BrowserDownloadUrl);
                    if (!TryParseSha256File(manifestShaContent,
                            DeltaUpdate.ManifestAssetName,
                            out manifestSha, out string shaError))
                        return (DeltaOutcome.FallbackToFull, shaError);
                }

                stagingDir = CreateUpdateStagingDirectory();
                WriteStagedDescriptor(stagingDir);
                string manifestPath = Path.Combine(
                    stagingDir, DeltaUpdate.ManifestAssetName);
                await DownloadFileAsync(manifestAsset.BrowserDownloadUrl,
                    manifestPath, manifestAsset.Size, progressCallback);
                if (new FileInfo(manifestPath).Length != manifestAsset.Size
                    || !VerifySha256(manifestPath, manifestSha))
                    return (DeltaOutcome.FallbackToFull,
                        "بصمة بيان التحديث الجزئي المنزَّل لا تطابق البصمة المنشورة.");

                if (!DeltaUpdate.TryParseManifest(
                        File.ReadAllText(manifestPath), release.TagName,
                        out DeltaUpdate.UpdateManifest? manifest, out string parseError)
                    || manifest == null)
                    return (DeltaOutcome.FallbackToFull, parseError);

                progressCallback?.Invoke(0, 0, deltaAsset.Size,
                    "جاري مقارنة ملفات البرنامج الحالية ببيان الإصدار الجديد...");
                string installDir = AppDomain.CurrentDomain.BaseDirectory;
                var needed = DeltaUpdate.SelectNeededFiles(manifest,
                    DeltaUpdate.CreateInstallDirProbe(installDir));
                DeltaUpdate.DeltaDecision decision =
                    DeltaUpdate.Decide(manifest, needed, out string decideReason);
                if (decision == DeltaUpdate.DeltaDecision.AlreadyCurrent)
                    return (DeltaOutcome.AlreadyCurrent, string.Empty);
                if (decision == DeltaUpdate.DeltaDecision.FallbackToFull)
                    return (DeltaOutcome.FallbackToFull, decideReason);

                string deltaSha;
                if (_descriptorVerdict?.IsVerified == true)
                {
                    if (!_descriptorVerdict.TryGetAsset(
                            deltaAsset.Name, out deltaSha, out _))
                        return (DeltaOutcome.FallbackToFull,
                            "بيان الإصدار الموقّع لا يغطي حزمة التحديث الجزئي.");
                }
                else if (!UpdateSignature.MayUseChecksumOnly(
                        UpdateSignature.ProductionState,
                        _descriptorVerdict))
                {
                    return (DeltaOutcome.FallbackToFull,
                        "توقيع التحديثات مفعَّل وحزمة التحديث الجزئي غير مغطاة ببيان إصدار موقّع، فلا يُعتمد على بصمتها المرافقة وحدها.");
                }
                else
                {
                    string deltaShaContent =
                        await DownloadTextAsync(deltaShaAsset.BrowserDownloadUrl);
                    if (!TryParseSha256File(deltaShaContent, deltaAsset.Name,
                            out deltaSha, out string deltaShaError))
                        return (DeltaOutcome.FallbackToFull, deltaShaError);
                }

                long neededBytes = needed.Sum(f => f.Size);
                progressCallback?.Invoke(0, 0, deltaAsset.Size,
                    $"تحديث جزئي: {needed.Count} ملفًا ({FormatSize(neededBytes)})، "
                    + $"يُنزَّل {FormatSize(deltaAsset.Size)} فقط بدل الحزمة الكاملة...");
                Log($"Delta update: {needed.Count} files, download {deltaAsset.Size} bytes.");
                string deltaZipPath = Path.Combine(stagingDir, deltaAsset.Name);
                await DownloadFileAsync(deltaAsset.BrowserDownloadUrl,
                    deltaZipPath, deltaAsset.Size, progressCallback,
                    "جاري تنزيل التحديث الجزئي (الملفات المعدّلة فقط)...");
                if (new FileInfo(deltaZipPath).Length != deltaAsset.Size
                    || !VerifySha256(deltaZipPath, deltaSha))
                    return (DeltaOutcome.FallbackToFull,
                        "بصمة حزمة التحديث الجزئي المنزَّلة لا تطابق البصمة المنشورة، فحُذفت.");

                progressCallback?.Invoke(100, deltaAsset.Size, deltaAsset.Size,
                    "جاري استخراج الملفات المعدّلة والتحقق من بصمة كل ملف...");
                string extractedDir = Path.Combine(stagingDir, "extracted");
                if (!DeltaUpdate.TryExtractNeededFiles(
                        deltaZipPath, extractedDir, needed, out string extractError))
                    return (DeltaOutcome.FallbackToFull, extractError);

                progressCallback?.Invoke(100, deltaAsset.Size, deltaAsset.Size,
                    "التحديث جاهز. سيُغلق البرنامج الآن ويفتح وحده بالنسخة الجديدة...");
                ShowPreCloseUpdateMessage(release.TagName);
                Process.Start(DeltaUpdate.BuildDeltaApplierStartInfo(
                    stagingDir, manifestSha, Environment.ProcessId));
                stagingDir = null; // التنظيف مسؤولية عملية التطبيق
                Log("Delta applier launched.");
                return (DeltaOutcome.AppliedPendingRestart, string.Empty);
            }
            catch (Exception ex)
            {
                Log("Delta update attempt failed: " + ex.Message);
                return (DeltaOutcome.FallbackToFull,
                    "تعذر إتمام التحديث الجزئي: " + ex.Message);
            }
            finally
            {
                if (stagingDir != null)
                {
                    try { Directory.Delete(stagingDir, recursive: true); }
                    catch { /* مجلد مرحلي يتيم لا يضر */ }
                }
            }
        }

        internal static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " بايت";
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("F0") + " كيلوبايت";
            return (bytes / (1024.0 * 1024.0)).ToString("F1") + " ميجابايت";
        }

        /// <summary>
        /// تنظيف بقايا تحديثات سابقة: مجلدات مرحلية أقدم من أسبوع
        /// (منها نسخ أمان لم تُحذف لأن ملفاتها كانت مقفولة بعملية
        /// التطبيق نفسها) وملفات «.old-» أعيدت تسميتها أثناء
        /// تثبيت كامل فوق نسخة تعمل. أفضل جهد فقط، لا يوقف شيئًا.
        /// </summary>
        internal static void CleanupStaleUpdateArtifacts(
            string? stagingRootOverride = null, string? installDirOverride = null)
        {
            try
            {
                string root = stagingRootOverride ?? UpdateStagingRoot;
                if (Directory.Exists(root))
                {
                    DateTime cutoff = DateTime.UtcNow.AddDays(-7);
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        try
                        {
                            if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                                Directory.Delete(dir, recursive: true);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            try
            {
                string installDir = installDirOverride
                    ?? AppDomain.CurrentDomain.BaseDirectory;
                foreach (string file in Directory.EnumerateFiles(
                             installDir, "*.old-*", SearchOption.AllDirectories))
                {
                    if (!IsStaleOldFileName(Path.GetFileName(file))) continue;
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        /// <summary>اسم بقايا إعادة تسمية المثبّت: «الملف.old-» + 8 خانات سداسية.</summary>
        internal static bool IsStaleOldFileName(string fileName)
            => Regex.IsMatch(fileName, @"\.old-[0-9a-fA-F]{8}$");

        private async Task<bool> DownloadAndInstallFullAsync(GitHubRelease release, Action<double, long, long, string> progressCallback)
        {
            string? stagedInstallerPath = null;
            bool launcherStarted = false;
            try
            {
                Log("Starting update download...");

                var setupAsset = FindSetupAsset(release);
                if (setupAsset == null)
                {
                    return Refuse("لم يُعثر على ملف المثبّت في أصول الإصدار المنشور، فلم يُثبَّت شيء.");
                }

                // مرجع بصمة المثبّت: بيان الإصدار الموقّع عند
                // التفعيل، وإلا البصمة المنشورة المرافقة (انتقالي).
                // بلا مرجع بصمة لا تثبيت في الحالتين.
                string expectedSha256;
                if (_descriptorVerdict?.IsVerified == true)
                {
                    if (!_descriptorVerdict.TryGetAsset(
                            setupAsset.Name, out expectedSha256, out _))
                        return Refuse(
                            "بيان الإصدار الموقّع لا يغطي ملف المثبّت، فرفض البرنامج تثبيته.");
                }
                else if (!UpdateSignature.MayUseChecksumOnly(
                        UpdateSignature.ProductionState,
                        _descriptorVerdict))
                {
                    // القلب: بعد التسليح لا مثبّت ببصمة مرافقة فقط
                    return Refuse(
                        "توقيع التحديثات مفعَّل وهذا الإصدار بلا بيان موقّع يغطي المثبّت، فرفض البرنامج تثبيته. بصمة SHA-256 المرافقة وحدها لا تكفي بعد التفعيل.");
                }
                else
                {
                    var checksumAsset = FindChecksumAsset(release, setupAsset.Name);
                    if (checksumAsset == null)
                    {
                        return Refuse(
                            $"الإصدار {release.TagName} منشور دون بصمة تحقق مرافقة ({setupAsset.Name}{ChecksumAssetSuffix})، " +
                            "فرفض البرنامج تثبيته حمايةً من ملف مبدَّل أو تالف. " +
                            "يُرفع أصل البصمة مع الإصدار ثم يُعاد المحاولة، أو يُثبَّت يدويًا من صفحة الإصدارات بعد التحقق.");
                    }
                    progressCallback?.Invoke(0, 0, setupAsset.Size, "جاري جلب بصمة التحقق المنشورة...");
                    string checksumContent = await DownloadTextAsync(checksumAsset.BrowserDownloadUrl);
                    if (!TryParseSha256File(checksumContent, setupAsset.Name,
                            out expectedSha256, out string parseError))
                    {
                        return Refuse(parseError + " فلم يُثبَّت شيء.");
                    }
                }
                Log($"Published SHA-256 for {setupAsset.Name}: {expectedSha256}");

                Log($"Downloading: {setupAsset.Name} ({setupAsset.Size} bytes)");
                // مجلد مرحلي فريد في ملف تعريف المستخدم، لا %TEMP%
                // باسم متوقع قابل للزرع/الاستبدال بعد التحقق
                string stagingDir = CreateUpdateStagingDirectory();
                WriteStagedDescriptor(stagingDir);
                var tempPath = Path.Combine(stagingDir, setupAsset.Name);
                stagedInstallerPath = tempPath;
                progressCallback?.Invoke(0, 0, setupAsset.Size, "جاري الاتصال بالخادم...");
                await DownloadFileAsync(setupAsset.BrowserDownloadUrl, tempPath, setupAsset.Size, progressCallback);

                // Verify file size
                if (new FileInfo(tempPath).Length != setupAsset.Size)
                {
                    TryDelete(tempPath);
                    return Refuse("حجم ملف التحديث المنزَّل لا يطابق الحجم المنشور، فحُذف ولم يُثبَّت شيء. أعد المحاولة.");
                }

                // التحقق الحاسم: بصمة الملف المنزَّل = البصمة المنشورة
                progressCallback?.Invoke(100, setupAsset.Size, setupAsset.Size,
                    "جاري التحقق من بصمة SHA-256 للملف المنزَّل...");
                if (!VerifySha256(tempPath, expectedSha256))
                {
                    string actualSha256 = ComputeSha256Hex(tempPath);
                    Log($"SHA-256 mismatch. Expected {expectedSha256}, actual {actualSha256}");
                    TryDelete(tempPath);
                    return Refuse(
                        "بصمة SHA-256 لملف التحديث المنزَّل لا تطابق البصمة المنشورة مع الإصدار، " +
                        "فحُذف الملف ولم يُثبَّت شيء. قد يكون التنزيل تالفًا أو الملف مبدَّلًا؛ أعد المحاولة، " +
                        "وإن تكرر الرفض فلا تثبّت يدويًا قبل مراجعة مصدر الإصدار.");
                }
                Log("SHA-256 verified. Scheduling installer after graceful shutdown...");

                progressCallback?.Invoke(100, setupAsset.Size, setupAsset.Size,
                    "التحديث جاهز. سيُغلق البرنامج الآن ويبدأ التثبيت بعد لحظات...");
                ShowPreCloseUpdateMessage(release.TagName);

                // إطلاق عبر عملية تحقق مستقلة: المستدعي يغلق البرنامج
                // رشيقًا فور عودة النجاح، والعملية تنتظر المهلة ثم
                // تعيد حساب البصمة لحظة التشغيل وتمسك الملف حتى
                // ينتهي المثبّت — لا نافذة استبدال بعد هذا التحقق.
                Process.Start(BuildVerifiedInstallerLauncherStartInfo(
                    tempPath, expectedSha256));
                launcherStarted = true; // التنظيف مسؤولية عملية الإطلاق

                Log($"Installer scheduled in {InstallerStartDelaySeconds}s: {tempPath}");
                return true;
            }
            catch (Exception ex)
            {
                Log($"Update download/install failed: {ex.Message}");
                if (!launcherStarted && stagedInstallerPath != null)
                    TryDelete(stagedInstallerPath);
                LastError = $"فشل تنزيل التحديث أو التحقق منه: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// رفض صريح: يُسجَّل، ويُحفظ في LastError، ويظهر للمستخدم
        /// فورًا — لأن مستدعين قائمين يعرضون عند الفشل رسالة عامة
        /// كانت ستخفي سبب رفض البصمة تحديدًا.
        /// </summary>
        private bool Refuse(string message)
        {
            Log("Update refused: " + message);
            LastError = message;
            ShowMessage(message, "رفض تثبيت التحديث", MessageBoxImage.Warning);
            return false;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            TryDeleteStagingDirectory(path);
        }

        private async Task<string> DownloadTextAsync(string url)
        {
            if (!UpdateDownloadPolicy.IsAllowedPublicDownloadUrl(
                    url, out string urlError))
                throw new InvalidDataException(urlError);
            using var response = await _httpClient.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            return await ReadContentCappedAsync(
                response.Content, MaxTextDownloadBytes);
        }

        /// <summary>تنزيل بايتات خام بسقف صارم (بيان الإصدار الموقّع).</summary>
        private async Task<byte[]> DownloadBytesCappedAsync(
            string url, long maxBytes)
        {
            if (!UpdateDownloadPolicy.IsAllowedPublicDownloadUrl(
                    url, out string urlError))
                throw new InvalidDataException(urlError);
            using var response = await _httpClient.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long declared
                && declared > maxBytes)
                throw new InvalidDataException(
                    "حجم بيان الإصدار المعلن يتجاوز الحد المسموح.");
            using var stream = await response.Content.ReadAsStreamAsync();
            using var memory = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw new InvalidDataException(
                        "حجم بيان الإصدار تجاوز الحد المسموح أثناء التنزيل.");
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }

        private async Task DownloadFileAsync(string url, string destination, long totalBytes, Action<double, long, long, string> progressCallback, string statusText = "جاري تنزيل التحديث...")
        {
            // رابط عام وحده ليس ثقة: HTTPS ومضيف إصدارات معروف فقط
            if (!UpdateDownloadPolicy.IsAllowedPublicDownloadUrl(
                    url, out string urlError))
                throw new InvalidDataException(urlError);
            using var downloadClient = new HttpClient();
            downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd("TRIPLE.A-Updater/1.0");
            downloadClient.Timeout = TimeSpan.FromMinutes(10);

            // سقف البث: الحجم المعلن للأصل إن وُجد (لا بايت فوقه)،
            // وإلا سقف مطلق — رد أطول من المعلن يُوقف ويُحذف
            // جزئيّه بدل ملء القرص ثم اكتشاف عدم المطابقة أخيرًا
            long cap = totalBytes > 0
                ? Math.Min(totalBytes, MaxDownloadBytes)
                : MaxDownloadBytes;
            if (totalBytes > MaxDownloadBytes)
                throw new InvalidDataException(
                    $"حجم أصل التحديث المعلن ({totalBytes:N0} بايت) يتجاوز الحد المسموح " +
                    $"({MaxDownloadBytes:N0} بايت)، فلم يُنزَّل شيء.");

            using var response = await downloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long declaredLength
                && declaredLength > cap)
                throw new InvalidDataException(
                    $"حجم رد التنزيل المعلن ({declaredLength:N0} بايت) أكبر من حجم الأصل " +
                    $"المتوقع ({cap:N0} بايت)، فأُلغي التنزيل ولم يُكتب شيء.");

            var buffer = new byte[81920];
            long bytesRead = 0;

            try
            {
                using var contentStream = await response.Content.ReadAsStreamAsync();
                using var fileStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);

                int read;
                while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    if (bytesRead + read > cap)
                        throw new InvalidDataException(
                            $"تجاوز التنزيل حجم الأصل المتوقع ({cap:N0} بايت) أثناء البث، " +
                            "فأُلغي وحُذف الجزئي.");
                    await fileStream.WriteAsync(buffer, 0, read);
                    bytesRead += read;

                    if (totalBytes > 0)
                    {
                        var progress = (bytesRead * 100.0) / totalBytes;
                        progressCallback?.Invoke(progress, bytesRead, totalBytes, statusText);
                    }
                }
            }
            catch
            {
                try { if (File.Exists(destination)) File.Delete(destination); }
                catch { }
                throw;
            }
        }

        // ---------- إشعار تحديث ظاهر ----------

        private static int _updateNotificationShown;

        /// <summary>
        /// إشعار ظاهر بوجود تحديث (بدل الاكتفاء بسطر في سجل داخلي
        /// لا يراه المستخدم): رسالة بخيار التحديث الآن أو لاحقًا،
        /// مرة واحدة في الجلسة. التحديث الآن يمر بنفس مسار التنزيل
        /// والتحقق من البصمة والإغلاق الرشيق.
        /// </summary>
        public static void NotifyUpdateAvailable(GitHubRelease release)
        {
            if (release == null) return;
            if (Interlocked.Exchange(ref _updateNotificationShown, 1) == 1)
                return;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) return;

            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد إصدار جديد من البرنامج: {release.TagName}\n\n" + "هل تريد تحديث البرنامج الآن؟ سيُنزَّل التحديث ويتحقق البرنامج منه، " + "ثم سيُغلق ويفتح وحده بالنسخة الجديدة. بياناتك محفوظة كما هي.", "تحديث متاح");
                    if (!result)
                        return;

                    var service = new UpdateService();
                    var progressWindow = new UpdateProgressWindow();
                    progressWindow.SetVersion(release.TagName);
                    progressWindow.Show();
                    bool success = await service.DownloadAndInstallUpdateAsync(release,
                        (progress, downloaded, total, status) =>
                            progressWindow.UpdateProgress(progress, downloaded, total, status));
                    progressWindow.Close();

                    if (success)
                    {
                        // إغلاق رشيق: OnExit يكمل نسخة الخروج قبل أن
                        // يبدأ المثبّت المؤجل عمله.
                        Application.Current?.Shutdown();
                    }
                    else if (string.IsNullOrEmpty(service.LastError))
                    {
                        MessageBox.Show(
                            "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                            "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    // عند الرفض الصريح عُرض سببه أصلًا في Refuse
                }
                catch (Exception ex)
                {
                    App.LogException(ex, "NotifyUpdateAvailable");
                }
            }));
        }

        internal static void ShowMessage(string message, string title, MessageBoxImage icon)
        {
            try
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.CheckAccess())
                {
                    MessageBox.Show(message, title, MessageBoxButton.OK, icon);
                }
                else
                {
                    dispatcher.Invoke(() =>
                        MessageBox.Show(message, title, MessageBoxButton.OK, icon));
                }
            }
            catch (Exception ex) { App.LogException(ex, "UpdateShowMessage"); }
        }

        private static void Log(string message) =>
            // سجل واحد مدوّر (بند 20) بدل update-log.txt مستقل
            RotatingLogService.WriteInfo("Update", message);
    }

    public class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; } = "";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("body")]
        public string Body { get; set; } = "";

        [JsonPropertyName("assets")]
        public GitHubAsset[] Assets { get; set; } = Array.Empty<GitHubAsset>();
    }

    public class GitHubAsset
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = "";
    }
}
