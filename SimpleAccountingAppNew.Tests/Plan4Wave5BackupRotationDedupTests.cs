using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 5 (DEDUP-05): اختبار توصيف قبل توحيد اختيار
    /// ملفات تدوير النسخ الاحتياطي في مساعد خاص واحد داخل
    /// BackupFileStore نفسه. يثبّت السلوك الحالي كما هو:
    /// الأحدث بوقت التعديل يبقى، وعند تساوي الوقت يكسر التعادلَ
    /// الاسمُ الأكبر تنازليًا (OrdinalIgnoreCase) — حتى عبر
    /// البادئات المختلفة — والحراس (مجلد غائب/keep سالب) يعيدون
    /// صفرًا بلا حذف، وkeep=0 يحذف المؤهلة كلها وحدها.
    /// </summary>
    public class Plan4Wave5BackupRotationDedupTests : IDisposable
    {
        private static readonly DateTime SameTime =
            new(2026, 12, 20, 12, 0, 0);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4w5-rotation-" + Guid.NewGuid().ToString("N"));

        public Plan4Wave5BackupRotationDedupTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private void Touch(string name, DateTime? lastWrite = null)
        {
            string path = Path.Combine(_dir, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTime(path, lastWrite ?? SameTime);
        }

        private bool Exists(string name) =>
            File.Exists(Path.Combine(_dir, name));

        [Fact]
        public void CleanupPattern_EqualTimes_NameDescendingBreaksTie()
        {
            Touch("AutoBackup_20261210_120000.db");
            Touch("AutoBackup_20261211_120000.db");
            Touch("AutoBackup_20261212_120000.db");
            Touch("Backup_20261201_120000.db"); // يدوية: لا تُمس

            int deleted = BackupFileStore.CleanupPattern(
                _dir, BackupFileStore.AutoPrefix, keep: 1);

            Assert.Equal(2, deleted);
            Assert.True(Exists("AutoBackup_20261212_120000.db"));
            Assert.False(Exists("AutoBackup_20261211_120000.db"));
            Assert.False(Exists("AutoBackup_20261210_120000.db"));
            Assert.True(Exists("Backup_20261201_120000.db"));
        }

        [Fact]
        public void CleanupExitBackups_EqualTimes_NameDescendingAcrossPrefixes()
        {
            Touch("ExitBackup_20261210_120000.db");
            Touch("ExitBackup_20261212_120000.db");
            // الصيغة القديمة بحروف صغيرة: كسر التعادل بالاسم
            // الأكبر OrdinalIgnoreCase كما في رأس الملف وكود
            // DeleteBeyondKeep، فـ"ExitBackup_..." أكبر من
            // "backup_..." (e أكبر من b أبجديًا) وتبقى الأحدث اسمًا
            // منها، لا القديمة لمجرد حرف صغير.
            Touch("backup_20261201_120000.db");

            int deleted = BackupFileStore.CleanupExitBackups(_dir, keep: 1);

            Assert.Equal(2, deleted);
            Assert.True(Exists("ExitBackup_20261212_120000.db"));
            Assert.False(Exists("ExitBackup_20261210_120000.db"));
            Assert.False(Exists("backup_20261201_120000.db"));
        }

        [Fact]
        public void CleanupAutomaticBackups_EqualTimes_NameDescendingAcrossKinds()
        {
            Touch("AutoBackup_20261212_120000.db");
            Touch("DailyBackup_20261212.db");
            Touch("ExitBackup_20261212_120000.db");
            Touch("FullAutoBackup_20261212_120000.zip");
            Touch("PreRestore_20261212_120000.db"); // أمان: لا تُمس

            int deleted = BackupFileStore.CleanupAutomaticBackups(
                _dir, keep: 2);

            // تنازلي الاسم: FullAutoBackup ثم ExitBackup يبقيان.
            Assert.Equal(2, deleted);
            Assert.True(Exists("FullAutoBackup_20261212_120000.zip"));
            Assert.True(Exists("ExitBackup_20261212_120000.db"));
            Assert.False(Exists("DailyBackup_20261212.db"));
            Assert.False(Exists("AutoBackup_20261212_120000.db"));
            Assert.True(Exists("PreRestore_20261212_120000.db"));
        }

        [Fact]
        public void RotationGuards_AndKeepZero_Preserved()
        {
            string missing = Path.Combine(_dir, "missing");
            Assert.Equal(0, BackupFileStore.CleanupPattern(
                missing, BackupFileStore.AutoPrefix, keep: 1));
            Assert.Equal(0, BackupFileStore.CleanupExitBackups(
                missing, keep: 1));
            Assert.Equal(0, BackupFileStore.CleanupAutomaticBackups(
                missing, keep: 1));

            Touch("AutoBackup_20261212_120000.db");
            Touch("ExitBackup_20261212_120000.db");
            Assert.Equal(0, BackupFileStore.CleanupPattern(
                _dir, BackupFileStore.AutoPrefix, keep: -1));
            Assert.Equal(0, BackupFileStore.CleanupExitBackups(
                _dir, keep: -1));
            Assert.Equal(0, BackupFileStore.CleanupAutomaticBackups(
                _dir, keep: -1));
            Assert.True(Exists("AutoBackup_20261212_120000.db"));
            Assert.True(Exists("ExitBackup_20261212_120000.db"));

            // keep أكبر من العدد: لا حذف. keep=0: المؤهلة كلها.
            Assert.Equal(0, BackupFileStore.CleanupAutomaticBackups(
                _dir, keep: 5));
            Assert.Equal(2, BackupFileStore.CleanupAutomaticBackups(
                _dir, keep: 0));
            Assert.False(Exists("AutoBackup_20261212_120000.db"));
            Assert.False(Exists("ExitBackup_20261212_120000.db"));
        }
    }
}
