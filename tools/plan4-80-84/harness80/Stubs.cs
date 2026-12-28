// بدائل هارنس فقط لأسطح لا توجد على لينكس (WPF/DPAPI عبر
// الواجهة) ولأعضاء UpdateService التي تستدعيها الملفات
// المربوطة. منطق البصمة/المسار منقول حرفيًا من
// Services/UpdateService.cs حتى لا تضعف البروفة عن الإنتاج.
// لا يُشحن هذا الملف مع البرنامج ولا يمس كود الإنتاج.
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace System.Windows
{
    internal enum MessageBoxImage { None, Information, Warning, Error }
}

namespace SimpleAccountingAppNew.Services
{
    internal static class AppProfile
    {
        internal static string LocalRoot =>
            Path.Combine(Path.GetTempPath(), "triplea-plan4-80-harness-profile");
    }

    internal static class RotatingLogService
    {
        internal static void WriteInfo(string category, string message) { }
    }

    internal static class UpdateService
    {
        public const string ChecksumAssetSuffix = ".sha256";
        public const int InstallerStartDelaySeconds = 8;
        internal const long MaxDownloadBytes = 2L * 1024 * 1024 * 1024;
        public static string UpdateStagingRoot =>
            Path.Combine(AppProfile.LocalRoot, "Updates");

        internal static string ComputeSha256Hex(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            return Convert.ToHexString(SHA256.HashData(stream))
                .ToLowerInvariant();
        }

        internal static bool VerifySha256(
            string filePath, string expectedSha256Hex)
        {
            if (string.IsNullOrWhiteSpace(expectedSha256Hex)
                || !Regex.IsMatch(expectedSha256Hex.Trim(),
                    "^[0-9a-fA-F]{64}$"))
                return false;
            byte[] expected =
                Convert.FromHexString(expectedSha256Hex.Trim());
            using var stream = File.OpenRead(filePath);
            byte[] actual = SHA256.HashData(stream);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        internal static bool IsPathUnderDirectory(string path, string directory)
        {
            string fullPath = Path.GetFullPath(path);
            string fullDir = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(
                fullDir, StringComparison.OrdinalIgnoreCase);
        }

        internal static void ShowMessage(
            string message, string title, System.Windows.MessageBoxImage icon)
            => Console.WriteLine($"[رسالة وهمية] {title}: {message}");
    }

    // نموذجا أصول الإصدار بنفس حقول Services/UpdateService.cs.
    public class GitHubRelease
    {
        [System.Text.Json.Serialization.JsonPropertyName("tag_name")]
        public string TagName { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("body")]
        public string Body { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("assets")]
        public GitHubAsset[] Assets { get; set; } = Array.Empty<GitHubAsset>();
    }

    public class GitHubAsset
    {
        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("size")]
        public long Size { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = "";
    }
}
