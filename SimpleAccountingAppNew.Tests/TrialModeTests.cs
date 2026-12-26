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
    }
}
