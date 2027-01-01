using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات إعدادات مؤكدة: (1) خانة السماح بمسار قاعدة مخصص
    /// لا تبدّل المسار الحي صامتًا، (4) قسم إعدادات التحديث
    /// الميت معطّل بوسم صريح والمصدر الحالي GitHub، (5) لا رسالة
    /// نجاح عند فشل حفظ الإعدادات وتسجيل تاريخ النسخة الشاملة
    /// بفشل صريح، (8) اتجاه UpToDate يعرض «محدّثة»، (9) تأكيد
    /// قطع Drive يذكر حذف حالة المزامنة والتنزيل المرحّل.
    /// سلوكي للمنطق النقي ومصدري لتوصيل الواجهة.
    /// </summary>
    public class SettingsFixesTests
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
        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return ReadPartialAware(dir.FullName, parts);
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private const string DefaultPath = @"C:\Users\x\AppData\Local\TripleA_UserData\database.db";
        private const string CustomPath = @"D:\Office\database.db";

        // ---------- 1) تبديل خانة المسار المخصص ----------

        [Theory]
        [InlineData(true, CustomPath, CustomPath)]   // سماح + مخصص = المخصص حيًا
        [InlineData(true, DefaultPath, DefaultPath)] // سماح + افتراضي = الافتراضي
        [InlineData(false, CustomPath, DefaultPath)] // إلغاء السماح يرجع للافتراضي
        [InlineData(true, "", DefaultPath)]
        [InlineData(false, "", DefaultPath)]
        public void EffectiveLivePath_FollowsAllowFlagAndStoredPath(
            bool allow, string stored, string expected) =>
            Assert.Equal(expected, SettingsPageLogic.EffectiveLiveDatabasePath(
                allow, stored, DefaultPath));

        [Fact]
        public void DatabasePathsEqual_IgnoresCase()
        {
            Assert.True(SettingsPageLogic.DatabasePathsEqual(
                CustomPath, @"d:\office\DATABASE.DB"));
            Assert.False(SettingsPageLogic.DatabasePathsEqual(
                CustomPath, DefaultPath));
        }

        [Fact]
        public void SwitchConfirmation_NamesBothPathsAndRestart()
        {
            string message = SettingsPageLogic.DatabasePathSwitchConfirmation(
                CustomPath, DefaultPath);
            Assert.Contains(CustomPath, message);
            Assert.Contains(DefaultPath, message);
            Assert.Contains("إعادة تشغيل", message);
            // التبديل لا ينقل البيانات — يجب أن يُقال صراحة
            Assert.Contains("لا ينسخ البيانات ولا ينقلها", message);
        }

        [Fact]
        public void Save_ConfirmsPathSwitchBeforeMutating_AndRevertsOnReject()
        {
            string code = Source("SettingsPage.xaml.cs");
            int confirm = code.IndexOf(
                "SettingsPageLogic.DatabasePathSwitchConfirmation",
                StringComparison.Ordinal);
            int mutate = code.IndexOf(
                "SettingsManager.CurrentSettings.CompanyName =",
                StringComparison.Ordinal);
            Assert.True(confirm >= 0 && mutate > confirm,
                "التأكيد يجب أن يسبق أي تعديل في الإعدادات");
            // مقارنة الحي الفعلي قبل بما سيصير بعده
            Assert.Contains("liveDatabasePathBefore = DataMigration.GetDatabasePath()",
                code);
            Assert.Contains("SettingsPageLogic.EffectiveLiveDatabasePath(", code);
            Assert.Contains("SettingsPageLogic.DatabasePathsEqual(", code);
            // الرفض يرجع بالخانة ولا يحفظ
            Assert.Contains(
                "if (!switchConfirmed)\n                    {\n" +
                "                        AllowCustomDatabasePathCheckBox.IsChecked =\n" +
                "                            previousAllowCustomDatabasePath;\n" +
                "                        return false;",
                code);
        }

        // ---------- 4) قسم إعدادات التحديث الميت ----------

        [Fact]
        public void UpdateSettingsSection_DisabledWithExplicitGitHubNote()
        {
            string xaml = Source("SettingsPage.xaml");
            Assert.Contains("x:Name=\"UpdateSettingsDisabledNote\"", xaml);
            Assert.Contains("مصدر التحديث الحالي: GitHub", xaml);
            Assert.Contains("غير مفعّلة بعد ولا تُحفظ", xaml);
            foreach (string control in new[]
                     {
                         "UpdateSourceComboBox", "UpdateUrlTextBox",
                         "SelectUpdateUrlButton", "UpdateChannelComboBox"
                     })
            {
                int at = xaml.IndexOf("x:Name=\"" + control + "\"",
                    StringComparison.Ordinal);
                Assert.True(at >= 0, control);
                string tag = xaml.Substring(at,
                    xaml.IndexOf("/>", at, StringComparison.Ordinal) - at);
                Assert.Contains("IsEnabled=\"False\"", tag);
            }
            // زر التحقق نفسه يبقى عاملًا بالمصدر الحالي
            Assert.Contains("x:Name=\"CheckForUpdatesButton\"", xaml);
            Assert.Contains("Click=\"CheckForUpdatesButton_Click\"", xaml);
        }

        [Fact]
        public void UpdateSettings_NotLoadedOrSavedFromSettingsPage()
        {
            string code = Source("SettingsPage.xaml.cs");
            Assert.DoesNotContain("LoadUpdateSettings", code);
            Assert.DoesNotContain("SaveUpdateSettings", code);
            Assert.DoesNotContain("UpdateSettings.Load", code);
            Assert.DoesNotContain("UpdateSettings.Save", code);
        }

        // ---------- 5) لا نجاح معلن عند فشل الحفظ ----------

        [Fact]
        public void SettingsPage_NeverUsesSilentSaveSettings()
        {
            string code = Source("SettingsPage.xaml.cs");
            Assert.DoesNotContain("SettingsManager.SaveSettings();", code);
            Assert.Contains("SettingsManager.TrySaveSettings(out string? saveError)",
                code);
            int trySave = code.IndexOf(
                "SettingsManager.TrySaveSettings(out string? saveError)",
                StringComparison.Ordinal);
            int success = code.IndexOf("تم حفظ الإعدادات بنجاح",
                StringComparison.Ordinal);
            Assert.True(trySave >= 0 && success > trySave,
                "رسالة النجاح بعد تحقق الحفظ فقط");
            Assert.Contains("لم تُحفظ الإعدادات: ", code);
        }

        [Fact]
        public void BackupService_FullBackupDateSaveFailsExplicitly()
        {
            string code = Source("Services", "BackupService.cs");
            // التمرير المجدول يرمي عند الفشل فيصل catch الصريح،
            // لا SaveSettings الصامتة التي لا ترمي أبدًا
            Assert.Contains("settings, SettingsManager.SaveSettingsOrThrow,",
                code);
            Assert.DoesNotContain("settings, SettingsManager.SaveSettings,",
                code);
            // تسجيل تاريخ النسخة اليدوية بـ TrySaveSettings وفشل صريح
            Assert.Contains(
                "if (!SettingsManager.TrySaveSettings(out string? error))",
                code);
            Assert.Contains("تعذر حفظ تاريخها في الإعدادات", code);

            string manager = Source("SettingsManager.cs");
            Assert.Contains("public static void SaveSettingsOrThrow()", manager);
            Assert.Contains("throw new InvalidOperationException(", manager);
        }

        // ---------- 8) اتجاه آخر مزامنة ----------

        [Theory]
        [InlineData("UpToDate", "محدّثة")]
        [InlineData("Download", "تنزيل من السحابة")]
        [InlineData("Upload", "رفع إلى السحابة")]
        [InlineData(null, "مزامنة")]
        [InlineData("", "مزامنة")]
        public void SyncDirectionText_MapsEveryDirection(
            string? direction, string expected) =>
            Assert.Equal(expected,
                SettingsPageLogic.SyncDirectionText(direction));

        [Fact]
        public void SyncStatus_UsesDirectionMappingNotUploadFallback()
        {
            // عرض حالة المزامنة انتقل لنافذة النسخ/المزامنة:
            // الربط يُفحص حيث يعيش فعلًا، لا في صفحة الإعدادات
            string code = Source(
                "Views", "BackupRestoreWindow.xaml.cs");
            Assert.Contains(
                "SettingsPageLogic.SyncDirectionText(state.LastDirection)",
                code);
            Assert.DoesNotContain(
                "state.LastDirection == \"Download\" ? \"تنزيل من السحابة\" : \"رفع إلى السحابة\"",
                code);
            Assert.DoesNotContain(
                "state.LastDirection == \"Download\" ? \"تنزيل من السحابة\" : \"رفع إلى السحابة\"",
                Source("SettingsPage.xaml.cs"));
        }

        // ---------- 9) تأكيد قطع Drive ----------

        [Fact]
        public void DisconnectConfirmation_NamesSyncStateAndPendingDownload()
        {
            string withPending =
                SettingsPageLogic.DisconnectConfirmation(hasPendingDownload: true);
            Assert.Contains("حالة المزامنة", withPending);
            Assert.Contains("تنزيل سحابي مرحّل لم يُطبَّق بعد", withPending);
            Assert.Contains("لن تُحذف", withPending); // نسخة Drive تبقى

            string withoutPending =
                SettingsPageLogic.DisconnectConfirmation(hasPendingDownload: false);
            Assert.Contains("حالة المزامنة", withoutPending);
            Assert.DoesNotContain("مرحّل", withoutPending);
        }

        [Fact]
        public void DisconnectButton_PassesActualPendingState()
        {
            string code = Source("SettingsPage.xaml.cs");
            Assert.Contains("SettingsPageLogic.DisconnectConfirmation(", code);
            Assert.Contains("GoogleDriveSyncService.HasPendingDownload", code);
        }
    }
}
