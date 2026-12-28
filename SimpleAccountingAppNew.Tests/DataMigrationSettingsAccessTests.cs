using System;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// فشل-مغلق قراءة الإعدادات في DataMigration: غياب مسار
    /// مخصص حالة مشروعة ترجع null (فيسلك البرنامج الافتراضي
    /// عن علم)، أما تعذر قراءة الإعدادات أو خطأ الوصول لملف
    /// القاعدة المخصص فيرمي برسالة عربية ولا يُبتلع كأنه غياب
    /// فيُفتح افتراضي صامت. كل المحمّلات/المسابير محقونة —
    /// لا إعدادات ولا قاعدة حقيقيتان.
    /// </summary>
    public class DataMigrationSettingsAccessTests
    {
        private static readonly string DefaultPath = Path.Combine(
            Path.GetPathRoot(Path.GetTempPath())!,
            "LocalAppData", "TripleA_UserData", "database.db");

        private static readonly string CustomPath = Path.Combine(
            Path.GetPathRoot(Path.GetTempPath())!,
            "OfficeData", "database.db");

        private static AppSettings Settings(bool allow, string? path) =>
            new AppSettings
            {
                AllowCustomDatabasePath = allow,
                DatabasePath = path ?? string.Empty,
            };

        // ---------- غياب مسار مخصص: null مشروع ----------

        [Theory]
        [InlineData(false, "OfficeData/database.db")] // مضبوط لكن غير مفعّل
        [InlineData(true, "")]
        [InlineData(true, "   ")]
        [InlineData(true, null)]
        public void ResolveCustom_NoCustomPath_ReturnsNull(
            bool allow, string? path)
        {
            string? resolved = DataMigration.ResolveCustomDatabasePath(
                () => Settings(allow, path));
            Assert.Null(resolved);
        }

        [Fact]
        public void ResolveCustom_ConfiguredPath_Trimmed()
        {
            string? resolved = DataMigration.ResolveCustomDatabasePath(
                () => Settings(true, "  " + CustomPath + "  "));
            Assert.Equal(CustomPath, resolved);
        }

        [Fact]
        public void ResolveMissing_NoCustomPath_ReturnsNullWithoutProbing()
        {
            string? missing = DataMigration.ResolveMissingCustomDatabasePath(
                () => Settings(false, CustomPath), DefaultPath,
                _ => throw new InvalidOperationException("لا يجب المسبر"));
            Assert.Null(missing);
        }

        [Fact]
        public void ResolveMissing_CustomEqualsDefault_ReturnsNull()
        {
            string? missing = DataMigration.ResolveMissingCustomDatabasePath(
                () => Settings(true, DefaultPath), DefaultPath, _ => false);
            Assert.Null(missing);
        }

        [Fact]
        public void ResolveMissing_CustomFilePresent_ReturnsNull()
        {
            string? missing = DataMigration.ResolveMissingCustomDatabasePath(
                () => Settings(true, CustomPath), DefaultPath, _ => true);
            Assert.Null(missing);
        }

        [Fact]
        public void ResolveMissing_CustomFileAbsent_ReturnsTrimmedPath()
        {
            string? missing = DataMigration.ResolveMissingCustomDatabasePath(
                () => Settings(true, "  " + CustomPath + " "),
                DefaultPath, _ => false);
            Assert.Equal(CustomPath, missing);
        }

        // ---------- تعذر قراءة الإعدادات: رمي عربي، لا null ----------

        [Theory]
        [InlineData(typeof(UnauthorizedAccessException))]
        [InlineData(typeof(IOException))]
        [InlineData(typeof(FileNotFoundException))]
        [InlineData(typeof(DirectoryNotFoundException))]
        [InlineData(typeof(NotSupportedException))]
        [InlineData(typeof(ArgumentException))]
        public void ResolveCustom_SettingsAccessError_ThrowsArabicFailClosed(
            Type errorType)
        {
            var inner = (Exception)Activator.CreateInstance(
                errorType, "access denied (synthetic)")!;
            var ex = Assert.Throws<SettingsAccessException>(() =>
                DataMigration.ResolveCustomDatabasePath(() => throw inner));
            Assert.Same(inner, ex.InnerException);
            Assert.Contains("تعذر قراءة إعدادات البرنامج", ex.Message);
            Assert.Contains("لا يُفتح مسار افتراضي صامت", ex.Message);
            Assert.Contains("access denied (synthetic)", ex.Message);
        }

        [Fact]
        public void ResolveMissing_SettingsAccessError_ThrowsNotNull()
        {
            var ex = Assert.Throws<SettingsAccessException>(() =>
                DataMigration.ResolveMissingCustomDatabasePath(
                    () => throw new UnauthorizedAccessException("denied"),
                    DefaultPath, _ => true));
            Assert.Contains("تعذر قراءة إعدادات البرنامج", ex.Message);
        }

        [Fact]
        public void ResolveCustom_CorruptSettings_PassesThroughUnwrapped()
        {
            var corrupt = new CorruptSettingsException(
                "appsettings.json", "تفصيل اصطناعي");
            var ex = Assert.Throws<CorruptSettingsException>(() =>
                DataMigration.ResolveCustomDatabasePath(() => throw corrupt));
            Assert.Same(corrupt, ex);
        }

        [Fact]
        public void ResolveMissing_CorruptSettings_PassesThroughUnwrapped()
        {
            var corrupt = new CorruptSettingsException(
                "appsettings.json", "تفصيل اصطناعي");
            var ex = Assert.Throws<CorruptSettingsException>(() =>
                DataMigration.ResolveMissingCustomDatabasePath(
                    () => throw corrupt, DefaultPath, _ => false));
            Assert.Same(corrupt, ex);
        }

        // ---------- مسبار ملف القاعدة: غياب مؤكد × خطأ وصول ----------

        [Theory]
        [InlineData(typeof(FileNotFoundException))]
        [InlineData(typeof(DirectoryNotFoundException))]
        public void Probe_ConfirmedAbsence_ReturnsFalse(Type errorType)
        {
            var error = (Exception)Activator.CreateInstance(
                errorType, "absent (synthetic)")!;
            Assert.False(DataMigration.ProbeCustomDatabaseFileExists(
                CustomPath, _ => throw error));
        }

        [Theory]
        [InlineData(typeof(UnauthorizedAccessException))]
        [InlineData(typeof(IOException))]
        [InlineData(typeof(NotSupportedException))]
        [InlineData(typeof(ArgumentException))]
        public void Probe_AccessError_ThrowsDistinctArabic(Type errorType)
        {
            var inner = (Exception)Activator.CreateInstance(
                errorType, "locked (synthetic)")!;
            var ex = Assert.Throws<InaccessibleCustomDatabaseException>(() =>
                DataMigration.ProbeCustomDatabaseFileExists(
                    CustomPath, _ => throw inner));
            Assert.Equal(CustomPath, ex.CustomPath);
            Assert.Same(inner, ex.InnerException);
            Assert.Contains(CustomPath, ex.Message);
            Assert.Contains("خطأ وصول، لا غياب مؤكد", ex.Message);
            Assert.Contains("لم يُستخدم مسار افتراضي", ex.Message);
            Assert.Contains("locked (synthetic)", ex.Message);
            // مميز نوعًا عن «المفقود» فلا تعرض الواجهة رسالة الغياب
            Assert.IsNotType<MissingCustomDatabaseException>(ex);
        }

        [Fact]
        public void Probe_RealTempFile_Exists_MissingSibling_Absent()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-probe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "database.db");
                File.WriteAllText(file, "synthetic");
                Assert.True(DataMigration.ProbeCustomDatabaseFileExists(file));
                Assert.False(DataMigration.ProbeCustomDatabaseFileExists(
                    Path.Combine(dir, "gone.db")));
                Assert.False(DataMigration.ProbeCustomDatabaseFileExists(
                    Path.Combine(dir, "no-such-dir", "database.db")));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        // ملف إعدادات قائم متعذر القراءة (مجلد مكانه هنا:
        // خطأ وصول مؤكد على ويندوز ولينكس) لا يُقرأ «غائبًا»
        // فيُبنى فوقه افتراضي/قديم ويُكتب فوق المعتمد:
        // LoadFrom يرمي، والقديم السليم لا يُستخدم بديلًا.
        [Fact]
        public void LoadFrom_CanonicalUnreadable_ThrowsNotDefaults()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-settings-access-" + Guid.NewGuid().ToString("N"));
            string canonical = Path.Combine(dir, "appsettings.json");
            string legacy = Path.Combine(dir, "settings.json");
            Directory.CreateDirectory(canonical); // مجلد باسم الملف
            File.WriteAllText(legacy,
                "{\"CompanyName\":\"قديم لا يُستخدم\"}");
            try
            {
                Assert.ThrowsAny<Exception>(() =>
                    UnifiedSettingsStore.LoadFrom(canonical, legacy));
                // لم يُستبدل المعتمد ولا كُتب فوقه شيء
                Assert.True(Directory.Exists(canonical));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void ResolveMissing_ProbeAccessError_PropagatesNotMissing()
        {
            var ex = Assert.Throws<InaccessibleCustomDatabaseException>(() =>
                DataMigration.ResolveMissingCustomDatabasePath(
                    () => Settings(true, CustomPath), DefaultPath,
                    path => DataMigration.ProbeCustomDatabaseFileExists(
                        path,
                        _ => throw new UnauthorizedAccessException("denied"))));
            Assert.Equal(CustomPath, ex.CustomPath);
        }
    }
}
