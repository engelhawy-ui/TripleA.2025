using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Diagnostics;
using System.ComponentModel;

namespace SimpleAccountingAppNew.Services
{
    public class UpdateService
    {
        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TripleA", "update-log.txt");

        private readonly HttpClient _httpClient;
        private readonly string _currentVersion;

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

        public async Task<bool> DownloadAndInstallUpdateAsync(GitHubRelease release, Action<double, long, long, string> progressCallback)
        {
            try
            {
                Log("Starting update download...");

                // Find the setup file in assets
                var setupAsset = release.Assets?.FirstOrDefault(a => a.Name.StartsWith("triplea.v") && a.Name.EndsWith(".exe"));
                if (setupAsset == null)
                {
                    Log("Setup file not found in release assets");
                    return false;
                }

                Log($"Downloading: {setupAsset.Name} ({setupAsset.Size} bytes)");

                var tempPath = Path.Combine(Path.GetTempPath(), setupAsset.Name);
                progressCallback?.Invoke(0, 0, setupAsset.Size, "جاري الاتصال بالخادم...");
                await DownloadFileAsync(setupAsset.BrowserDownloadUrl, tempPath, setupAsset.Size, progressCallback);

                // Verify file size
                if (new FileInfo(tempPath).Length != setupAsset.Size)
                {
                    Log("Downloaded file size mismatch");
                    File.Delete(tempPath);
                    return false;
                }

                Log("Download completed. Starting installer...");
                Log($"Installer path: {tempPath}");

                progressCallback?.Invoke(100, setupAsset.Size, setupAsset.Size, "جاري تثبيت الحزمة الجديدة...");

                // Run the installer with silent parameters
                var startInfo = new ProcessStartInfo
                {
                    FileName = tempPath,
                    Arguments = "/VERYSILENT /SP- /NOCANCEL /SUPPRESSMSGBOXES",
                    UseShellExecute = true,
                    Verb = "runas" // Run as administrator
                };

                Process.Start(startInfo);

                // Wait for installer to start before closing
                await Task.Delay(2000);

                Log("Installer started. Closing application...");
                return true;
            }
            catch (Exception ex)
            {
                Log($"Update download/install failed: {ex.Message}");
                return false;
            }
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
