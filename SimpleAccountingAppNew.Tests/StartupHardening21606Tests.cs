using System;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تصليب بدء التشغيل v02.16.06 بعد بلاغ NullReference عند
    /// الفتح بعد التسطيب وبقاء العملية حية بلا نافذة: تطبيع
    /// نصوص الإعدادات null، ورسالة خطأ تسمّي نوع الاستثناء
    /// وموضعه. حراسات XAML/المعالجات المركزية فحص ثابت في
    /// CHANGELOG لأنها تحتاج WPF حيًا.
    /// </summary>
    public class StartupHardening21606Tests
    {
        [Fact]
        public void Merge_NullStringFields_NormalizedToDefaults()
        {
            AppSettings merged = UnifiedSettingsStore.Merge(
                "{\"DatabasePath\":null,\"ContractsPath\":null," +
                "\"BackupPath\":null,\"CompanyName\":null}",
                null, out _);

            Assert.False(string.IsNullOrEmpty(merged.DatabasePath));
            Assert.EndsWith("database.db", merged.DatabasePath);
            Assert.False(string.IsNullOrEmpty(merged.ContractsPath));
            Assert.False(string.IsNullOrEmpty(merged.BackupPath));
            Assert.NotNull(merged.CompanyName);
        }

        [Fact]
        public void Merge_PresentStringValues_Untouched()
        {
            AppSettings merged = UnifiedSettingsStore.Merge(
                "{\"CompanyName\":\"مكتب تريبل إيه\",\"LogoPath\":\"\"}",
                null, out _);

            Assert.Equal("مكتب تريبل إيه", merged.CompanyName);
            Assert.Equal(string.Empty, merged.LogoPath);
        }

        [Fact]
        public void ArabicErrorFormat_NamesExceptionTypeAndFrame()
        {
            string message;
            try
            {
                throw new NullReferenceException(
                    "Object reference not set to an instance of an object.");
            }
            catch (Exception ex)
            {
                message = ArabicError.Format("بدء تشغيل البرنامج", ex);
            }

            Assert.Contains("NullReferenceException", message);
            Assert.Contains(nameof(ArabicErrorFormat_NamesExceptionTypeAndFrame),
                message);
            Assert.Contains("بدء تشغيل البرنامج", message);
        }
    }
}
