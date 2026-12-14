using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Threading;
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

        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TripleA", "update-log.txt");

        private readonly HttpClient _httpClient;
        private readonly string _currentVersion;

        /// <summary>آخر سبب فشل/رفض بصيغة عربية جاهزة للعرض (null عند النجاح).</summary>
        public string? LastError { get; private set; }

        public UpdateService()
        {
            _httpClient = new HttpClient();
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("TRIPLE.A-Updater/1.0");
            _httpClient.Timeout = TimeSpan.FromSeconds(30);
            _currentVersion = GetCurrentVersion();
        }

        private string GetCurrentVersion()
        {
            try
            {
                var versionJsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "version.json");
                if (File.Exists(versionJsonPath))
                {
                    var json = File.ReadAllText(versionJsonPath);
                    var doc = JsonDocument.Parse(json);
                    return doc.RootElement.GetProperty("Version").GetString() ?? "1.0.0";
                }
            }
            catch (Exception ex) { App.LogException(ex, "ParseVersionJson"); }
            return "1.0.0";
        }

        public async Task<GitHubRelease?> CheckForUpdatesAsync()
        {
            try
            {
                Log("Checking for updates...");
                var response = await _httpClient.GetAsync(
                    "https://api.github.com/repos/ahmedalhawy3/TripleA-Releases/releases/latest");

                if (!response.IsSuccessStatusCode)
                {
                    Log($"GitHub API error: {response.StatusCode}");
                    return null;
                }

                var content = await response.Content.ReadAsStringAsync();
                var release = JsonSerializer.Deserialize<GitHubRelease>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (release == null)
                {
                    Log("Failed to parse release data");
                    return null;
                }

                Log($"Latest version: {release.TagName}, Current version: {_currentVersion}");

                if (IsNewerVersion(release.TagName, _currentVersion))
                {
                    Log($"Update available: {release.TagName}");
                    return release;
                }
                else
                {
                    Log("No updates available");
                    return null;
                }
            }
            catch (Exception ex)
            {
                Log($"Update check failed: {ex.Message}");
                return null;
            }
        }

        private bool IsNewerVersion(string latest, string current)
        {
            try
            {
                // Remove 'v' prefix if present
                var latestClean = latest.TrimStart('v');
                var currentClean = current.TrimStart('v');

                var latestVer = new Version(latestClean);
                var currentVer = new Version(currentClean);

                return latestVer > currentVer;
            }
            catch
            {
                return false;
            }
        }

        // ---------- اختيار الأصول والتحقق من البصمة (منطق نقي للاختبار) ----------

        /// <summary>أصل المثبّت في الإصدار (triplea.v*.exe) أو null.</summary>
        internal static GitHubAsset? FindSetupAsset(GitHubRelease? release)
            => release?.Assets?.FirstOrDefault(a =>
                a.Name.StartsWith("triplea.v", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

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
        /// أمر إطلاق المثبّت مؤجلًا: وسيط cmd ينتظر المهلة ثم يشغّل
        /// المثبّت، فيغلق البرنامج نفسه رشيقًا أولًا (OnExit ونسخة
        /// الخروج) ولا يُقتل قسريًا وهو يعمل. المثبّت نفسه يطلب
        /// صلاحية المسؤول ببيانه (PrivilegesRequired=admin) فتظهر
        /// نافذة UAC عند بدئه بعد الإغلاق.
        /// </summary>
        internal static ProcessStartInfo BuildDelayedInstallerStartInfo(
            string installerPath, int delaySeconds = InstallerStartDelaySeconds)
        {
            if (delaySeconds < 0) delaySeconds = 0;
            // علامات اقتباس داخل المسار لا تحدث في مسارات ويندوز؛
            // تُزال دفاعيًا حتى لا تكسر صيغة الأمر.
            string safePath = (installerPath ?? string.Empty).Replace("\"", string.Empty);
            string command =
                $"/c timeout /t {delaySeconds} /nobreak >nul & " +
                $"start \"\" \"{safePath}\" /VERYSILENT /SP- /NOCANCEL /SUPPRESSMSGBOXES";
            return new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = command,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
        }

        // ---------- التنزيل والتحقق والتثبيت ----------

        public async Task<bool> DownloadAndInstallUpdateAsync(GitHubRelease release, Action<double, long, long, string> progressCallback)
        {
            LastError = null;
            try
            {
                Log("Starting update download...");

                var setupAsset = FindSetupAsset(release);
                if (setupAsset == null)
                {
                    return Refuse("لم يُعثر على ملف المثبّت في أصول الإصدار المنشور، فلم يُثبَّت شيء.");
                }

                // بصمة منشورة مرافقة شرط قبل أي تنزيل: بلا بصمة لا تثبيت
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
                        out string expectedSha256, out string parseError))
                {
                    return Refuse(parseError + " فلم يُثبَّت شيء.");
                }
                Log($"Published SHA-256 for {setupAsset.Name}: {expectedSha256}");

                Log($"Downloading: {setupAsset.Name} ({setupAsset.Size} bytes)");
                var tempPath = Path.Combine(Path.GetTempPath(), setupAsset.Name);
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
                    "تم التحقق من البصمة. سيُغلق البرنامج الآن رشيقًا وسيبدأ المثبّت بعد لحظات...");

                // إطلاق مؤجل: المستدعي يغلق البرنامج رشيقًا فور عودة
                // النجاح، والمثبّت يبدأ بعد المهلة فلا يقتل البرنامج
                // أثناء نسخة الخروج ولا يصارع ملفات مقفولة.
                Process.Start(BuildDelayedInstallerStartInfo(tempPath));

                Log($"Installer scheduled in {InstallerStartDelaySeconds}s: {tempPath}");
                return true;
            }
            catch (Exception ex)
            {
                Log($"Update download/install failed: {ex.Message}");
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
        }

        private async Task<string> DownloadTextAsync(string url)
        {
            using var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        private async Task DownloadFileAsync(string url, string destination, long totalBytes, Action<double, long, long, string> progressCallback)
        {
            using var downloadClient = new HttpClient();
            downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd("TRIPLE.A-Updater/1.0");
            downloadClient.Timeout = TimeSpan.FromMinutes(10);

            using var response = await downloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var buffer = new byte[8192];
            long bytesRead = 0;

            using var contentStream = await response.Content.ReadAsStreamAsync();
            using var fileStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);

            int read;
            while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, read);
                bytesRead += read;

                if (totalBytes > 0)
                {
                    var progress = (bytesRead * 100.0) / totalBytes;
                    progressCallback?.Invoke(progress, bytesRead, totalBytes, "جاري تنزيل التحديث...");
                }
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
                    var result = MessageBox.Show(
                        $"يوجد إصدار جديد من البرنامج: {release.TagName}\n\n" +
                        "هل تريد تنزيله وتثبيته الآن؟ سيتحقق البرنامج من بصمة SHA-256 المنشورة قبل التثبيت، " +
                        "ثم يُغلق رشيقًا ويبدأ المثبّت بعد لحظات.",
                        "تحديث متاح",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);
                    if (result != MessageBoxResult.Yes)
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

        private static void ShowMessage(string message, string title, MessageBoxImage icon)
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

        private static void Log(string message)
        {
            try
            {
                var directory = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
                File.AppendAllText(LogPath, logMessage + Environment.NewLine);
            }
            catch (Exception ex) { App.LogException(ex, "WriteUpdateLog"); }
        }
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
