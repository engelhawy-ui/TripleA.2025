using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    // مجموعة PermissionService لأن اختبارات الصلاحية تبدّل
    // جلسة CurrentUser الثابتة.
    [Collection("PermissionService")]
    public class ClientStatementLinkTests
    {
        private static IDisposable AsUser(UserRole? role)
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = role.HasValue
                ? new User { Id = 99, Username = "test", Role = role.Value }
                : null;
            return new RestoreUser(previous);
        }

        private sealed class RestoreUser : IDisposable
        {
            private readonly User? _previous;
            public RestoreUser(User? previous) => _previous = previous;
            public void Dispose() => CurrentUser.LoggedInUser = _previous;
        }
        [Fact]
        public void FileName_IsRandomAndCarriesNoClientData()
        {
            string a = ClientStatementLinkService.NewStatementFileName();
            string b = ClientStatementLinkService.NewStatementFileName();
            Assert.NotEqual(a, b);
            Assert.StartsWith("statement-", a);
            Assert.EndsWith(".html", a);
            Assert.Equal("statement-".Length + 32 + ".html".Length, a.Length);
        }

        [Fact]
        public void DefaultValidity_IsSevenDays()
            => Assert.Equal(TimeSpan.FromDays(7), ClientStatementLinkService.DefaultValidity);

        [Fact]
        public void Registry_MissingFileMeansNoActiveLinks()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            var service = new ClientStatementLinkService(registryPath: path);
            Assert.Empty(service.ActiveLinksFor(1));
        }

        [Fact]
        public void Registry_CorruptFile_FailsClosedAndIsNotOverwritten()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, "{not json");
            try
            {
                var service = new ClientStatementLinkService(registryPath: path);
                // سجل تالف لا يعني «لا روابط»: لا قراءة فارغة
                // كاذبة ولا كتابة فوقه تضيع روابط حية مشاركة
                Assert.Throws<InvalidOperationException>(
                    () => service.ActiveLinksFor(1));
                Assert.Equal("{not json", File.ReadAllText(path));
            }
            finally { try { File.Delete(path); } catch { } }
        }

        [Fact]
        public async Task CreateLink_InvalidInputs_RejectedBeforeUpload()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            var service = new ClientStatementLinkService(registryPath: path);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.CreateLinkAsync(0, "<html/>"));
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CreateLinkAsync(1, "  "));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.CreateLinkAsync(1, "<html/>",
                    ClientStatementLinkService.MaxValidity
                    + TimeSpan.FromDays(1)));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.CreateLinkAsync(1, "<html/>",
                    TimeSpan.Zero));
            Assert.False(File.Exists(path));
        }

        [Theory]
        [InlineData(UserRole.Viewer)]
        [InlineData(UserRole.Employee)]
        public async Task CreateLink_LoggedInWithoutExport_DeniedInServiceBeforeUpload(
            UserRole role)
        {
            // رفع كشف ومشاركته «أي شخص لديه الرابط» تصدير:
            // الخدمة نفسها ترفض مستخدمًا مسجلًا بلا Export
            // قبل أي رفع أو كتابة سجل، لا الواجهة وحدها.
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            var service = new ClientStatementLinkService(registryPath: path);
            using (AsUser(role))
            {
                var ex = await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.CreateLinkAsync(1, "<html/>"));
                Assert.Equal(AppPermission.Export, ex.Permission);
            }
            Assert.False(File.Exists(path));
        }

        [Theory]
        [InlineData(UserRole.Accountant)]
        [InlineData(UserRole.Manager)]
        [InlineData(UserRole.Admin)]
        public async Task CreateLink_WithExport_PassesServiceGate(
            UserRole role)
        {
            // صاحب Export يجتاز بوابة الخدمة: بمدخلات صالحة
            // وسجل تالف يوقفه فحص السجل التالي للبوابة
            // (InvalidOperationException) لا رفض صلاحية،
            // وقبل أي رفع أو Drive.
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, "{not json");
            try
            {
                var service = new ClientStatementLinkService(registryPath: path);
                using (AsUser(role))
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => service.CreateLinkAsync(1, "<html/>"));
                }
                Assert.Equal("{not json", File.ReadAllText(path));
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }
}
