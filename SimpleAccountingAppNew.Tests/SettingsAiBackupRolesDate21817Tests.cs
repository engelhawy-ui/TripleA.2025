using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Converters;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات جولة v02.18.17: زر الرئيسية في ترويسة الإعدادات
    /// وEscape داخلها، بدء المساعد بمحادثة جديدة وعدم تكرار
    /// «ج.م»، حدّ آخر 10 نسخ تلقائية، أدوار عربية في إدارة
    /// المستخدمين، وتعريب منتقي التاريخ وتاريخ الرئيسية.
    /// بيانات اصطناعية وفحص مصدر للمسارات الواجهية فقط.
    /// </summary>
    public class SettingsAiBackupRolesDate21817Tests
    {
        // ---------- الإعدادات: الرئيسية وEscape ----------

        [Fact]
        public void SettingsHomeButton_InHeaderOutsideScrollViewer()
        {
            string xaml = Read("SettingsPage.xaml");
            int home = xaml.IndexOf("x:Name=\"HomeButton\"",
                StringComparison.Ordinal);
            int scroll = xaml.IndexOf("x:Name=\"SettingsScrollViewer\"",
                StringComparison.Ordinal);
            Assert.True(home > 0 && scroll > home,
                "زر الرئيسية يجب أن يسبق منطقة التمرير في الترويسة");
            // يختفي مع محتوى الإعدادات عند فتح صفحة فرعية فلا
            // يتجاوز حارس تغييراتها، ويعود معه عند الرجوع
            Assert.Contains(
                "Visibility=\"{Binding Visibility, ElementName=SettingsScrollViewer}\"",
                xaml);
            Assert.Contains("Click=\"HomeButton_Click\"", xaml);
        }

        [Fact]
        public void ShowDashboard_RestoresDashboardAndHidesContractsHost()
        {
            string code = Read("HomePage.xaml.cs");
            string show = ExtractMethod(code, "public void ShowDashboard()");
            Assert.Contains(
                "DashboardContent.Visibility = Visibility.Visible", show);
            Assert.Contains(
                "ContractsContentHost.Visibility = Visibility.Collapsed",
                show);
            Assert.Contains("MainFrame.Visibility = Visibility.Collapsed",
                show);
            // وفتح الإعدادات نفسه يعيد الحاوية أولًا (شارة المزامنة
            // أثناء عرض العقود لا تفتح إعدادات داخل حاوية مخفية)
            string open = ExtractMethod(code, "private void OpenSettings");
            Assert.Contains(
                "DashboardContent.Visibility = Visibility.Visible", open);
        }

        [Fact]
        public void EscapeInsideSettings_ReturnsHomeNotLogout()
        {
            string code = Read("HomePage.xaml.cs");
            string key = ExtractMethod(code, "protected override void OnKeyDown");
            int settingsBranch = key.IndexOf(
                "MainFrame.Visibility == Visibility.Visible",
                StringComparison.Ordinal);
            int logout = key.IndexOf("LogoutButton_Click",
                StringComparison.Ordinal);
            Assert.True(settingsBranch >= 0 && logout > settingsBranch);
            Assert.Contains("ShowDashboard()", key);
            Assert.Contains("e.Handled = true", key);
            // Escape المعالج (قائمة/منتقي) يبقى لصاحبه
            Assert.Contains("!e.Handled", key);
        }

        // ---------- المساعد الذكي ----------

        [Fact]
        public void AiChat_StartsFresh_OldChatsOnlyByExplicitSelection()
        {
            string code = Read("AIChatPage.xaml.cs");
            string ctor = ExtractMethod(code, "public AIChatPage()");
            Assert.Contains("StartFreshChat()", ctor);
            Assert.DoesNotContain("LoadChatEntries", ctor);
            Assert.DoesNotContain("LoadCurrentChat", code);
            // السجل ما زال يُفتح باختيار صريح من القائمة الجانبية
            string selection = ExtractMethod(
                code, "ChatHistoryList_SelectionChanged");
            Assert.Contains("LoadChatEntries(item.Id)", selection);
        }

        [Fact]
        public void LocalAnswer_DoesNotDuplicateCurrencySuffix()
        {
            var table = new DataTable();
            table.Columns.Add("رصيد الخزينة");
            table.Rows.Add("1,250.50 ج.م");
            string answer = AiSpeedPolicy.LocalAnswer(table, isFinancial: true);
            Assert.Equal("رصيد الخزينة: 1,250.50 ج.م", answer);
            Assert.DoesNotContain("ج.م ج.م", answer);

            // قيمة بلا لاحقة ما زالت تأخذها مرة واحدة
            var bare = new DataTable();
            bare.Columns.Add("رصيد الخزينة");
            bare.Rows.Add("1,250.50");
            Assert.Equal("رصيد الخزينة: 1,250.50 ج.م",
                AiSpeedPolicy.LocalAnswer(bare, isFinancial: true));
        }

        [Fact]
        public void CapturedMoneyCell_DuplicatedSuffixNormalized()
        {
            var table = new DataTable();
            table.Columns.Add("الرصيد");
            table.Rows.Add("1,250.50 ج.م ج.م");
            var data = AIChatExportBuilder.CaptureTable(table)!;
            Assert.Equal("1,250.50 ج.م",
                AIChatExportBuilder.DisplayCell(data.Rows[0][0]));
        }

        // ---------- النسخ الاحتياطي: آخر 10 تلقائية ----------

        [Theory]
        [InlineData("AutoBackup_20261219_120000.db", true)]
        [InlineData("AutoBackup_20261219_120000.db.enc", true)]
        [InlineData("DailyBackup_20261219.db", true)]
        [InlineData("ExitBackup_20261219_120000.db", true)]
        [InlineData("backup_20261219_120000.db", true)]
        [InlineData("FullAutoBackup_20261219_120000.zip.enc", true)]
        [InlineData("Backup_20261219_120000.db", false)]
        [InlineData("FullBackup_20261219_120000.zip", false)]
        [InlineData("PreRestore_20261219_120000.db", false)]
        [InlineData("PreRestoreFull_20261219_120000.zip", false)]
        [InlineData("AutoBackup_ملاحظات.db", false)]
        [InlineData("database.db", false)]
        [InlineData("نسختي.db", false)]
        public void IsAutomaticBackup_StrictAppPatternsOnly(
            string name, bool expected)
            => Assert.Equal(expected,
                BackupFileStore.IsAutomaticBackupFileName(name));

        [Fact]
        public void CleanupAutomatic_KeepsNewestTenAcrossPatterns()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-retention-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // 12 تلقائية مختلطة الأنماط كما وُجدت في الجولة
                string[] automatic =
                {
                    "DailyBackup_20261208.db",
                    "AutoBackup_20261209_100000.db",
                    "ExitBackup_20261210_100000.db",
                    "DailyBackup_20261211.db",
                    "AutoBackup_20261212_100000.db.enc",
                    "backup_20261213_100000.db",
                    "DailyBackup_20261214.db",
                    "AutoBackup_20261215_100000.db",
                    "ExitBackup_20261216_100000.db",
                    "DailyBackup_20261217.db",
                    "AutoBackup_20261218_100000.db",
                    "DailyBackup_20261219.db"
                };
                var baseTime = new DateTime(2026, 12, 1, 10, 0, 0);
                for (int i = 0; i < automatic.Length; i++)
                {
                    string path = Path.Combine(dir, automatic[i]);
                    File.WriteAllText(path, "x");
                    File.SetLastWriteTime(path, baseTime.AddDays(i));
                }
                // يدوية وأمان وملف مستخدم: لا تُمس ولو كانت الأقدم
                foreach (string kept in new[]
                         {
                             "Backup_20260101_100000.db",
                             "FullBackup_20260101_100000.zip",
                             "PreRestore_20260101_100000.db",
                             "ملف-المستخدم.db"
                         })
                {
                    string path = Path.Combine(dir, kept);
                    File.WriteAllText(path, "x");
                    File.SetLastWriteTime(path, baseTime.AddDays(-30));
                }

                int deleted = BackupFileStore.CleanupAutomaticBackups(dir);

                Assert.Equal(2, deleted);
                string[] remaining = Directory.GetFiles(dir)
                    .Select(Path.GetFileName).Cast<string>().ToArray();
                Assert.Equal(10, remaining.Count(
                    BackupFileStore.IsAutomaticBackupFileName));
                // الأقدم تلقائيتان هما المحذوفتان، والأحدث باقية
                Assert.DoesNotContain("DailyBackup_20261208.db", remaining);
                Assert.DoesNotContain(
                    "AutoBackup_20261209_100000.db", remaining);
                Assert.Contains("DailyBackup_20261219.db", remaining);
                Assert.Contains("Backup_20260101_100000.db", remaining);
                Assert.Contains("FullBackup_20260101_100000.zip", remaining);
                Assert.Contains("PreRestore_20260101_100000.db", remaining);
                Assert.Contains("ملف-المستخدم.db", remaining);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void RetentionSetting_PersistedAndEnforcedOnOpenAndCreate()
        {
            Assert.True(new AppSettings().KeepLast10AutomaticBackups);
            string window = Read("Views", "BackupRestoreWindow.xaml.cs");
            Assert.Contains("KeepLast10AutomaticBackups", window);
            Assert.Contains("CleanupAutomaticBackups", window);
            Assert.Contains("SettingsManager.TrySaveSettings(", window);
            string service = Read("Services", "BackupService.cs");
            Assert.Contains("EnforceAutomaticBackupRetention()", service);
            string xaml = Read("Views", "BackupRestoreWindowContent.xaml");
            Assert.Contains("آخر 10 نسخ تلقائية فقط", xaml);
        }

        // ---------- أدوار إدارة المستخدمين ----------

        [Theory]
        [InlineData(UserRole.Admin, "المسؤول")]
        [InlineData(UserRole.Manager, "المدير")]
        [InlineData(UserRole.Accountant, "المحاسب")]
        [InlineData(UserRole.Employee, "الموظف")]
        [InlineData(UserRole.Viewer, "المشاهد")]
        public void UserRole_DisplayNameArabicMatchingPermissionService(
            UserRole role, string expected)
        {
            var converter = new EnumDisplayConverter();
            Assert.Equal(expected, converter.Convert(
                role, typeof(string), null, CultureInfo.InvariantCulture));
            Assert.Equal(expected, PermissionService.RoleDisplayName(role));
        }

        [Fact]
        public void UserManagement_RoleShownArabicInGridAndCombo()
        {
            string xaml = Read("UserManagementPageContent.xaml");
            Assert.Contains(
                "Binding=\"{Binding Role, Converter={StaticResource EnumDisplayConverter}}\"",
                xaml);
            Assert.Contains("<ComboBox.ItemTemplate>", xaml);
            Assert.Contains(
                "Text=\"{Binding Converter={StaticResource EnumDisplayConverter}}\"",
                xaml);
            // القيمة المختارة تبقى الدور نفسه لا نصه العربي
            Assert.Contains(
                "SelectedItem=\"{Binding SelectedUser.Role, Mode=TwoWay}\"",
                xaml);
        }

        // ---------- التاريخ العربي ----------

        [Fact]
        public void ArabicLongDate_ArabicNamesLatinDigits()
        {
            string text = ArabicDate.FormatLongWithTime(
                new DateTime(2026, 12, 19, 20, 58, 46));
            Assert.Equal("السبت، 19 ديسمبر 2026 20:58:46", text);
            Assert.DoesNotContain(text,
                c => c >= '٠' && c <= '٩');
            string home = Read("HomePage.xaml.cs");
            Assert.Contains("ArabicDate.FormatLongWithTime", home);
        }

        [Fact]
        public void DatePicker_ArabicLanguageCentralAndLocalStyles()
        {
            string app = Read("App.xaml");
            // ضمني لكل منتقي بلا نمط، ومفتاحي لمن يستعمله صراحة
            Assert.Contains(
                "<Style TargetType=\"{x:Type DatePicker}\">", app);
            int languageSetters = app.Split(
                new[] { "<Setter Property=\"Language\" Value=\"ar-EG\"/>" },
                StringSplitOptions.None).Length - 1;
            Assert.True(languageSetters >= 2,
                "نمطا DatePicker المركزيان يجب أن يحملا اللغة العربية");
            // الأنماط المحلية التي تحجب المركزي تحملها أيضًا
            foreach (string file in new[]
                     {
                         "PartnersContent.xaml",
                         "DirectDepositWindow.xaml",
                         "DirectTransferWindow.xaml",
                         "DirectWithdrawalWindow.xaml",
                         "TreasuryHistoryContent.xaml"
                     })
                Assert.Contains(
                    "<Setter Property=\"Language\" Value=\"ar-EG\"/>",
                    Read(file));
        }

        // ---------- أدوات فحص المصدر ----------

        private static string Read(params string[] parts)
            => File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");

        private static string ExtractMethod(string code, string name)
        {
            int start = code.IndexOf(name, StringComparison.Ordinal);
            Assert.True(start >= 0, $"لم يُعثر على {name}");
            int end = code.Length;
            foreach (string marker in new[]
                     { "\n        private ", "\n        public ",
                       "\n        protected " })
            {
                int next = code.IndexOf(marker, start + name.Length,
                    StringComparison.Ordinal);
                if (next >= 0 && next < end)
                    end = next;
            }
            return code[start..end];
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
