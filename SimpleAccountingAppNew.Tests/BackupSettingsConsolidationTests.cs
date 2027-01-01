using System;
using System.IO;
using System.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// توحيد النسخ الاحتياطي في صفحة «النسخ الاحتياطي» بقرار
    /// الباشمهندس 2026-12-26: لا عناصر نسخ/تشفير ولا أزرار
    /// إدارة مكررة داخل الإعدادات، وكلها موجودة في صفحة النسخ
    /// أو وجهات القائمة الجانبية. فحص مصدر فقط.
    /// </summary>
    public class BackupSettingsConsolidationTests
    {

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string RepoRoot()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root,
                       "SimpleAccountingAppNew.csproj")))
            {
                var parent = Directory.GetParent(root);
                Assert.NotNull(parent);
                root = parent!.FullName;
            }
            return root;
        }

        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        [Fact]
        public void SettingsPage_HasNoBackupOrEncryptionControls()
        {
            string xaml = Read("SettingsPage.xaml");
            string code = Read("SettingsPage.xaml.cs");
            foreach (string name in new[]
                     {
                         "BackupPathTextBox", "SelectBackupPathButton",
                         "AutoBackupCheckBox",
                         "FullBackupDestinationTextBox",
                         "SelectFullBackupDestinationButton",
                         "FullBackupScheduleCheckBox",
                         "FullBackupIntervalComboBox",
                         "FullBackupStatusTextBlock",
                         "BackupEncryptionCheckBox",
                         "BackupEncryptionPasswordBox",
                         "BackupEncryptionConfirmBox",
                         "BackupEncryptionStatusTextBlock",
                         "DeleteBackupPasswordButton",
                         "مسار النسخ الاحتياطي",
                         "وجهة النسخة الشاملة المجدولة",
                         "أمان النسخ والمزامنة"
                     })
            {
                Assert.DoesNotContain(name, xaml);
                Assert.DoesNotContain(name, code);
            }
            // أمان الدخول والجلسة ليس نسخًا: يبقى في الإعدادات
            Assert.Contains("MaxLoginAttemptsTextBox", xaml);
            Assert.Contains("IdleLockMinutesTextBox", xaml);
            Assert.Contains("أمان الدخول والجلسة", xaml);
        }

        [Fact]
        public void BackupPage_HasMovedFullBackupAndEncryptionControls()
        {
            string xaml = Read("Views", "BackupRestoreWindowContent.xaml");
            string code = Read("Views", "BackupRestoreWindow.xaml.cs");
            foreach (string name in new[]
                     {
                         "FullBackupDestinationTextBox",
                         "SelectFullBackupDestinationButton",
                         "FullBackupScheduleCheckBox",
                         "FullBackupIntervalComboBox",
                         "FullBackupStatusTextBlock",
                         "BackupEncryptionCheckBox",
                         "BackupEncryptionPasswordBox",
                         "BackupEncryptionConfirmBox",
                         "BackupEncryptionStatusTextBlock",
                         "DeleteBackupPasswordButton",
                         "SaveBackupSettingsButton",
                         "أمان النسخ والمزامنة"
                     })
                Assert.Contains(name, xaml);
            // نفس مفاتيح الإعدادات والتحقق والصلاحية كما كانت
            foreach (string key in new[]
                     {
                         "FullBackupDestinationPath",
                         "FullBackupScheduleEnabled",
                         "FullBackupIntervalDays",
                         "BackupEncryptionEnabled",
                         "ValidateFullBackupDestination",
                         "BackupEncryptionPolicy.SavePassword",
                         "AppPermission.ManageSettings"
                     })
                Assert.Contains(key, code);
        }

        [Fact]
        public void BackupPage_MovedSettings_HaveDirtySaveDiscardContract()
        {
            // تعديل التشفير/الجدولة في صفحة النسخ لا يضيع
            // صامتًا عند المغادرة: تتبع اتساخ مقيد بعناصرها،
            // وحفظ/تجاهل بمسار زر الحفظ وحارس مغادرة Shell
            string code = Read("Views", "BackupRestoreWindow.xaml.cs");
            Assert.Contains("EnableDirtyTracking(source =>", code);
            Assert.Contains("MovedBackupSettingsControls", code);
            Assert.Contains(
                "public override Task<bool> SaveUnsavedChangesAsync()",
                code);
            Assert.Contains(
                "public override void DiscardUnsavedChanges()", code);
            Assert.Contains("ResetTrackedDirty();", code);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Views", "BackupRestoreWindow.Wrapper.cs")));
        }

        [Fact]
        public void SettingsPage_HasNoDuplicateManagementButtons()
        {
            string xaml = Read("SettingsPage.xaml");
            string code = Read("SettingsPage.xaml.cs");
            // قسم الإدارة المكرر القديم وأسماؤه غائبة نهائيًا.
            foreach (string name in new[]
                     {
                         "ManageEngineersButton",
                         "ManageLicenseCostsButton",
                         "ManageClientModelsButton",
                         "ManageTemplatePlaceholdersButton",
                         "إدارة البيانات الأساسية"
                     })
            {
                Assert.DoesNotContain(name, xaml);
                Assert.DoesNotContain(name, code);
            }
            // مهمة 40 (تفكيك المديولات) وضعت مداخل «إعدادات
            // المديولات» قصدًا: كل مديول مرة واحدة فقط بوسمه،
            // لا زر إدارة مكرر ولا قسم ثانٍ.
            Assert.Contains("إعدادات المديولات", xaml);
            foreach (string tag in new[]
                     {
                         "material-prices", "manage-license-costs",
                         "manage-client-models", "manage-engineers"
                     })
            {
                int occurrences = xaml.Split(
                    new[] { "Tag=\"" + tag + "\"" },
                    StringSplitOptions.None).Length - 1;
                Assert.Equal(1, occurrences);
            }
            // الوجهات نفسها باقية في سجل القائمة الجانبية
            string registry = Read("Services", "Navigation",
                "ShellRouteRegistry.cs");
            foreach (string route in new[]
                     {
                         "ManageEngineers", "ManageLicenseCosts",
                         "MaterialPrices", "ManageClientModels",
                         "ManageTemplatePlaceholders"
                     })
                Assert.Contains(route, registry);
        }

        [Fact]
        public void GuidanceTexts_PointToBackupPageNotSettings()
        {
            foreach (string[] file in new[]
                     {
                         new[] { "Services", "BackupSchedulerService.cs" },
                         new[] { "Services", "BackupFileEncryption.cs" },
                         new[] { "Services", "BackupService.cs" },
                         new[] { "Services", "GoogleDriveSyncService.cs" }
                     })
            {
                string code = Read(file);
                Assert.DoesNotContain("قسم النسخ الاحتياطي", code);
                Assert.DoesNotContain("الإعدادات ← أمان النسخ", code);
                Assert.Contains("صفحة النسخ الاحتياطي", code);
            }
        }

        [Fact]
        public void CloudSync_MovedFromSettingsToBackupPage()
        {
            string settingsXaml = Read("SettingsPage.xaml");
            string settingsCode = Read("SettingsPage.xaml.cs");
            string backupXaml = Read(
                "Views", "BackupRestoreWindowContent.xaml");
            string backupCode = Read(
                "Views", "BackupRestoreWindow.xaml.cs");
            foreach (string name in new[]
                     {
                         "CloudSyncCard", "CloudSyncStatusText",
                         "CloudSyncButton", "AdoptRemoteButton",
                         "AdoptLocalButton", "ReconcileRestoreButton",
                         "CloudDisconnectButton",
                         "المزامنة السحابية (Google Drive)"
                     })
            {
                Assert.DoesNotContain(name, settingsXaml);
                Assert.DoesNotContain(name, settingsCode);
                Assert.Contains(name, backupXaml);
            }
            foreach (string name in new[]
                     {
                         "RefreshCloudSyncStatus",
                         "CloudSyncButton_Click",
                         "AdoptSyncResolutionAsync",
                         "CloudDisconnectButton_Click",
                         "ReconcileRestoreButton_Click",
                         "MergeConflictsButton_Click"
                     })
            {
                Assert.DoesNotContain(name, settingsCode);
                Assert.Contains(name, backupCode);
            }
            // أمان الدخول والتحديث ليسا نسخًا ولا مزامنة: يبقيان
            Assert.Contains("أمان الدخول والجلسة", settingsXaml);
            Assert.Contains("CheckForUpdatesButton", settingsXaml);
            // بند التعارضات بلا تعارضات يفتح صفحة النسخ لا الإعدادات
            string shell = Read(
                "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains("ShellRoutes.Backup", shell);
            Assert.Contains(
                "ShellParameterKeys.Section, \"cloudSync\"", shell);
        }
    }
}
