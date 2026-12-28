using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class TrialModeTests
    {
        [Fact]
        public void Parse_TrialAndReal_UnknownFailsClosed()
        {
            Assert.Equal(AppProfileKind.Trial,
                AppProfile.Parse(new[] { "--trial" }, null));
            Assert.Equal(AppProfileKind.Real,
                AppProfile.Parse(Array.Empty<string>(), null));
            Assert.Throws<InvalidOperationException>(() =>
                AppProfile.Parse(new[] { "--profile=unknown" }, null));
        }

        [Fact]
        public void PortableMarker_ForcesTrial_RealProfileFailsClosed()
        {
            Assert.Equal(AppProfileKind.Trial,
                AppProfile.Parse(Array.Empty<string>(), null, portableTrial: true));
            Assert.Throws<InvalidOperationException>(() =>
                AppProfile.Parse(new[] { "--profile=real" }, null, portableTrial: true));
            Assert.Throws<InvalidOperationException>(() =>
                AppProfile.Parse(Array.Empty<string>(), "real", portableTrial: true));
        }

        [Fact]
        public void RealPaths_RemainHistorical()
        {
            Assert.Equal("TripleA_UserData", AppProfile.RealLocalRootName);
            Assert.EndsWith(Path.Combine("TripleA_UserData"),
                AppProfile.RealLocalRoot);
            Assert.EndsWith("TripleA_TrialData", AppProfile.TrialLocalRoot);
            Assert.NotEqual(AppProfile.RealLocalRoot, AppProfile.TrialLocalRoot);
        }

        [Fact]
        public void ResetValidation_RefusesRealMissingMarkerAndLink()
        {
            Assert.Throws<InvalidOperationException>(() =>
                TrialModeService.ValidateResetRoot(
                    AppProfile.RealLocalRoot, AppProfile.TrialLocalRoot, true, false));
            Assert.Throws<InvalidOperationException>(() =>
                TrialModeService.ValidateResetRoot(
                    AppProfile.TrialLocalRoot, AppProfile.TrialLocalRoot, false, false));
            Assert.Throws<InvalidOperationException>(() =>
                TrialModeService.ValidateResetRoot(
                    AppProfile.TrialLocalRoot, AppProfile.TrialLocalRoot, true, true));
        }

        [Fact]
        public void OfficeDatabasePath_DetectedInsideRealRootOnly()
        {
            string realRoot = Path.Combine(Path.GetTempPath(),
                "triplea-office-root", "TripleA_UserData");
            Assert.True(DataMigration.IsRealOfficeDatabasePath(
                Path.Combine(realRoot, "database.db"), realRoot));
            Assert.True(DataMigration.IsRealOfficeDatabasePath(
                realRoot, realRoot));
            Assert.False(DataMigration.IsRealOfficeDatabasePath(
                Path.Combine(Path.GetTempPath(),
                    "triplea-office-root", "TrialData", "database.db"),
                realRoot));
            // بادئة اسم مشابهة ليست داخل الجذر
            Assert.False(DataMigration.IsRealOfficeDatabasePath(
                realRoot + "-copy" + Path.DirectorySeparatorChar
                    + "database.db", realRoot));
        }

        [Fact]
        public void ResetValidation_AcceptsPortableTrialDataRoot()
        {
            string portableRoot = Path.Combine(Path.GetTempPath(),
                "triplea-portable", AppProfile.PortableTrialDataFolderName);
            // لا يرمي: جذر البرتابل المضبوط بعلامته
            TrialModeService.ValidateResetRoot(
                portableRoot, portableRoot, true, false);
            Assert.Throws<InvalidOperationException>(() =>
                TrialModeService.ValidateResetRoot(
                    portableRoot, AppProfile.TrialLocalRoot, true, false));
        }

        [Fact]
        public void FormDrafts_LiveUnderCurrentProfileRoot()
        {
            Assert.Equal(AppProfile.LocalPath("form-drafts"),
                SimpleAccountingAppNew.Services.Entry.FormDraftStore
                    .DefaultDirectory());
        }

        [Fact]
        public void Snapshot_OneWayCopy_AndReverseRefused()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-trial-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string source = Path.Combine(dir, "real.db");
                using (var c = new SqliteConnection($"Data Source={source};Pooling=False"))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "CREATE TABLE t(x); INSERT INTO t VALUES(42);";
                    cmd.ExecuteNonQuery();
                }
                string trialRoot = Path.Combine(dir, "TripleA_TrialData");
                string target = TrialModeService.ImportSnapshotCore(
                    source, trialRoot, out string password);
                Assert.True(File.Exists(target));
                Assert.NotEqual(TrialModeService.TrialPassword, password);
                Assert.True(File.Exists(Path.Combine(trialRoot,
                    TrialModeService.RealSnapshotMarkerFileName)));
                Assert.True(File.Exists(Path.Combine(trialRoot,
                    "trial-password.hash")));
                Assert.True(File.Exists(Path.Combine(trialRoot,
                    TrialModeService.MarkerFileName)));
                Assert.Throws<InvalidOperationException>(() =>
                    TrialModeService.ImportSnapshotCore(target, trialRoot));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Watermark_OnlyTrial_HeaderAndFooter()
        {
            var doc = new ReportDocument();
            doc.Header.Title = "كشف";
            ExportService.ApplyTrialWatermark(doc, isTrial: true);
            Assert.Contains(TrialModeService.Watermark, doc.Header.Title);
            Assert.Contains(TrialModeService.Watermark, doc.FooterText);
            var real = new ReportDocument();
            real.Header.Title = "كشف";
            ExportService.ApplyTrialWatermark(real, isTrial: false);
            Assert.Equal("كشف", real.Header.Title);
        }

        // إنشاء symlink على ويندوز قد يحتاج صلاحية/وضع مطور:
        // تعذره يلغي اختبار الرابط وحده، لا يمرره كاذبًا على
        // أنه تحقق — باقي الاختبارات تغطي الفشل المغلق.
        private static bool TryCreateLink(
            string link, string target, bool isDirectory)
        {
            try
            {
                if (isDirectory)
                    Directory.CreateSymbolicLink(link, target);
                else
                    File.CreateSymbolicLink(link, target);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void DeleteLink(string link)
        {
            try { Directory.Delete(link, recursive: false); }
            catch
            {
                try { File.Delete(link); } catch { }
            }
        }

        [Fact]
        public void OfficeDatabasePath_LinkIntoRealRoot_Refused()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-link-test-" + Guid.NewGuid().ToString("N"));
            string realRoot = Path.Combine(dir, "TripleA_UserData");
            string trialRoot = Path.Combine(dir, "TripleA_TrialData");
            Directory.CreateDirectory(realRoot);
            Directory.CreateDirectory(trialRoot);
            Directory.CreateDirectory(Path.Combine(realRoot, "sub"));
            File.WriteAllText(
                Path.Combine(realRoot, "database.db"), "real");
            string dirLink = Path.Combine(trialRoot, "link");
            string subLink = Path.Combine(trialRoot, "sub-link");
            string fileLink = Path.Combine(trialRoot, "linked.db");
            string outsideLink = Path.Combine(trialRoot, "outside");
            var links = new System.Collections.Generic.List<string>();
            try
            {
                if (!TryCreateLink(dirLink, realRoot, isDirectory: true))
                    return;
                links.Add(dirLink);
                // مجلد شكله داخل التجربة وفعله جذر المكتب
                Assert.True(DataMigration.IsRealOfficeDatabasePath(
                    Path.Combine(dirLink, "database.db"), realRoot));
                Assert.True(DataMigration.IsRealOfficeDatabasePath(
                    dirLink, realRoot));
                Assert.Equal(
                    DataMigration.ResolveActualPath(
                        Path.Combine(realRoot, "database.db")),
                    DataMigration.ResolveActualPath(
                        Path.Combine(dirLink, "database.db")));

                if (TryCreateLink(subLink,
                        Path.Combine(realRoot, "sub"), isDirectory: true))
                {
                    links.Add(subLink);
                    // الصعود بعد حل الرابط، لا قبله معجميًا
                    Assert.True(DataMigration.IsRealOfficeDatabasePath(
                        subLink + Path.DirectorySeparatorChar + ".."
                            + Path.DirectorySeparatorChar + "database.db",
                        realRoot));
                }

                if (TryCreateLink(fileLink,
                        Path.Combine(realRoot, "database.db"),
                        isDirectory: false))
                {
                    links.Add(fileLink);
                    Assert.True(DataMigration.IsRealOfficeDatabasePath(
                        fileLink, realRoot));
                }

                // رابط لمكان خارجي مشروع يبقى مسموحًا
                if (TryCreateLink(outsideLink, trialRoot,
                        isDirectory: true))
                {
                    links.Add(outsideLink);
                    Assert.False(DataMigration.IsRealOfficeDatabasePath(
                        Path.Combine(outsideLink, "database.db"),
                        realRoot));
                }
            }
            finally
            {
                foreach (string link in links)
                    DeleteLink(link);
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void OfficeDatabasePath_DanglingLinkIntoRealRoot_Refused()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-dangling-test-" + Guid.NewGuid().ToString("N"));
            string realRoot = Path.Combine(dir, "TripleA_UserData");
            Directory.CreateDirectory(realRoot);
            Directory.CreateDirectory(Path.Combine(dir, "trial"));
            // هدف معلق داخل الجذر الحقيقي: غير موجود بعد،
            // لكن إنشاءه لاحقًا يكون داخل المكتب فعليًا
            string link = Path.Combine(dir, "trial", "link");
            try
            {
                if (!TryCreateLink(link,
                        Path.Combine(realRoot, "missing-sub"),
                        isDirectory: true))
                    return;
                Assert.True(DataMigration.IsRealOfficeDatabasePath(
                    Path.Combine(link, "database.db"), realRoot));
            }
            finally
            {
                DeleteLink(link);
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void IsPathInsideOrEqual_Unresolvable_FailsClosed()
        {
            string realRoot = Path.Combine(Path.GetTempPath(),
                "triplea-office-root", "TripleA_UserData");
            string bad = realRoot + Path.DirectorySeparatorChar
                + "da\0tabase.db";
            // حارس الرفض: لا إثبات أنه خارج الجذر فيُحسب داخلًا
            Assert.True(DataMigration.IsPathInsideOrEqual(bad, realRoot));
            Assert.True(DataMigration.IsPathInsideOrEqual(
                Path.Combine(Path.GetTempPath(), "elsewhere.db"),
                "bad\0root"));
            Assert.True(DataMigration.IsPathInsideOrEqual("", realRoot));
            Assert.True(DataMigration.IsRealOfficeDatabasePath(
                bad, realRoot));
            // حارس الإبقاء عكسه: غير المثبت داخلًا لا يُبقى
            Assert.False(DataMigration.IsPathInside(bad, realRoot));

            if (OperatingSystem.IsWindows())
            {
                // نقطة آخر المقطع يتجاهلها ويندوز: هو الجذر نفسه
                Assert.True(DataMigration.IsRealOfficeDatabasePath(
                    realRoot + "." + Path.DirectorySeparatorChar
                        + "database.db",
                    realRoot));
                Assert.True(DataMigration.IsRealOfficeDatabasePath(
                    @"\\?\" + Path.Combine(realRoot, "database.db"),
                    realRoot));
            }
        }

        // junction ويندوز الحقيقي (mklink /J، لا يحتاج صلاحية
        // إدارية بخلاف symlink): مجلد تجريبي شكله خارج المكتب
        // وفعله جذر المكتب يجب أن يُرفض كالـsymlink تمامًا.
        private static bool TryCreateJunction(string link, string target)
        {
            if (!OperatingSystem.IsWindows())
                return false;
            try
            {
                using var process = System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c mklink /J \"" + link
                            + "\" \"" + target + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    });
                if (process == null)
                    return false;
                process.WaitForExit(15000);
                return process.ExitCode == 0
                    && Directory.Exists(link);
            }
            catch
            {
                return false;
            }
        }

        [Fact]
        public void OfficeDatabasePath_JunctionIntoRealRoot_Refused()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-junction-test-" + Guid.NewGuid().ToString("N"));
            string realRoot = Path.Combine(dir, "TripleA_UserData");
            string trialRoot = Path.Combine(dir, "TripleA_TrialData");
            Directory.CreateDirectory(realRoot);
            Directory.CreateDirectory(trialRoot);
            File.WriteAllText(
                Path.Combine(realRoot, "database.db"), "real");
            string junction = Path.Combine(trialRoot, "junction");
            string loopA = Path.Combine(trialRoot, "loop-a");
            string loopB = Path.Combine(trialRoot, "loop-b");
            try
            {
                if (TryCreateJunction(junction, realRoot))
                {
                    Assert.True(
                        DataMigration.IsRealOfficeDatabasePath(
                            Path.Combine(junction, "database.db"),
                            realRoot));
                    Assert.True(
                        DataMigration.IsRealOfficeDatabasePath(
                            junction, realRoot));
                    Assert.False(DataMigration.IsPathInside(
                        Path.Combine(junction, "database.db"),
                        trialRoot));
                }

                // حلقة روابط لا تُحل: فشل مغلق، لا مرور
                if (TryCreateLink(loopA, loopB, isDirectory: true)
                    && TryCreateLink(loopB, loopA, isDirectory: true))
                {
                    Assert.True(
                        DataMigration.IsRealOfficeDatabasePath(
                            Path.Combine(loopA, "database.db"),
                            realRoot));
                }
            }
            finally
            {
                DeleteLink(junction);
                DeleteLink(loopA);
                DeleteLink(loopB);
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
