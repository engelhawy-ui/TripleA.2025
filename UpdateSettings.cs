using System.IO;
using System.Text.Json;

namespace SimpleAccountingAppNew
{
    public class UpdateSettings
    {
        public string UpdateSource { get; set; } = "github"; // "github" or "web"
        public string GitHubOwner { get; set; } = "ahmedalhawy3"; // e.g., "triple-a-app"
        public string GitHubRepo { get; set; } = "TripleA-Releases"; // e.g., "releases"
        public string UpdateUrl { get; set; } = ""; // for SimpleWebSource
        public string Channel { get; set; } = "stable"; // "stable" or "beta"
        public string MinimumVersion { get; set; } = ""; // for forced updates

        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TripleA", "update-settings.json");

        public static UpdateSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    return JsonSerializer.Deserialize<UpdateSettings>(json) ?? new UpdateSettings();
                }
            }
            catch { }
            // Return default settings if file doesn't exist
            return new UpdateSettings();
        }

        public static void Save(UpdateSettings settings)
        {
            try
            {
                var directory = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsPath, json);
            }
            catch { }
        }
    }
}
