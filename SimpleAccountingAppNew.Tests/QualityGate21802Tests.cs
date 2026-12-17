using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بوابة الجودة قبل الإصدار (2026-12-17): رسالة ما قبل إغلاق
    /// التحديث بصياغة بسيطة، تقريب أرقام نافذة «بيانات محتاجة
    /// اختيارك»، إزالة مسار النسخة الاحتياطية من رسالة اعتماد
    /// السحابة، ووجود ملفي فحص الدخان والـCI في tools/.
    /// </summary>
    public class QualityGate21802Tests
    {
        [Theory]
        [InlineData("77.77777777777777777777777778", "ProgressPercentage", "77.78%")]
        [InlineData("70.58823529411765", "ProgressPercentage", "70.59%")]
        [InlineData("67.64705882352941176470588235", "ProgressPercentage", "67.65%")]
        [InlineData("1234.5678", "Amount", "1234.57")]
        [InlineData("500", "Amount", "500")]
        [InlineData("500.00", "Amount", "500.00")]
        [InlineData("نص عادي", "Name", "نص عادي")]
        [InlineData(null, "Amount", "(فارغ)")]
        [InlineData("", "Amount", "(فارغ)")]
        public void ConflictValuesAreRoundedForDisplay(
            string? value, string field, string expected)
            => Assert.Equal(expected,
                MergeConflictsWindow.FormatDisplayValue(value, field));

        [Fact]
        public void AdoptRemoteMessageHasNoRawPath()
        {
            string withBackup = GoogleDriveSyncService.AdoptRemoteSuccessMessage(true);
            string without = GoogleDriveSyncService.AdoptRemoteSuccessMessage(false);
            Assert.DoesNotContain("\\", withBackup);
            Assert.DoesNotContain(".db", withBackup);
            Assert.Contains("نسخة أمان", withBackup);
            Assert.Contains("أعد تشغيل البرنامج", withBackup);
            Assert.DoesNotContain("نسخة أمان", without);
        }

        [Fact]
        public void PreCloseUpdateMessageIsPlainAndClear()
        {
            string message = UpdateService.PreCloseUpdateMessage("v02.18.02");
            Assert.Contains("v02.18.02", message);
            Assert.Contains("سيُغلق البرنامج الآن", message);
            Assert.Contains("سيفتح وحده", message);
            Assert.Contains("بياناتك", message);
            Assert.DoesNotContain("SHA", message);
            Assert.DoesNotContain("رشيق", message);
            Assert.DoesNotContain("بصمة", message);
        }

        [Fact]
        public void SmokeAndCiFilesExistWithExpectedShape()
        {
            string root = FindRepoRoot();
            string smoke = File.ReadAllText(
                Path.Combine(root, "tools", "smoke-test.ps1"));
            Assert.Contains("--smoke-test", smoke);
            Assert.Contains("exit 0", smoke);
            Assert.Contains("exit 1", smoke);
            Assert.Contains("TRIPLE.A*.lnk", smoke);

            string ci = File.ReadAllText(
                Path.Combine(root, "tools", "ci-workflow.yml"));
            Assert.Contains("windows-latest", ci);
            Assert.Contains("dotnet build", ci);
            Assert.Contains("dotnet test", ci);
            Assert.Contains(".github/workflows/build-test.yml", ci);
        }

        [Fact]
        public void SmokeModeIsRecognizedOnlyByExactArgument()
        {
            Assert.True(SmokeTest.IsSmokeTest(
                new[] { "TRIPLE.A.exe", "--smoke-test", @"C:\temp\x" }));
            Assert.False(SmokeTest.IsSmokeTest(new[] { "TRIPLE.A.exe" }));
            Assert.False(SmokeTest.IsSmokeTest(
                new[] { "TRIPLE.A.exe", "--smoke" }));
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
