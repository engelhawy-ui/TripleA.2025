using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// القائمة البيضاء لمرفقات المواقع: نفس قائمة مرفقات الموظفين
    /// معاد استخدامها رفعًا وفتحًا. رفع تنفيذي/سكربت/ماكرو/رابط/
    /// أرشيف/HTML/SVG مرفوض برسالة عربية قبل أي أثر جانبي،
    /// شاملًا حيل الامتداد المزدوج والنقاط/المسافات الأخيرة،
    /// والمرفق القديم خارج القائمة تنزيل فقط لا فتح/تشغيل أبدًا
    /// (قرار الفتح IsSafeToOpen هو ما يحرس UseShellExecute في
    /// SiteProjectDetailsWindow). قواعد مؤقتة وبيانات اصطناعية.
    /// </summary>
    public class SiteAttachmentWhitelistTests
    {
        private sealed class TempDb : IDisposable
        {
            public string Dir { get; } = Path.Combine(
                Path.GetTempPath(), $"site-att-{Guid.NewGuid():N}");
            public string DbPath => Path.Combine(Dir, "synthetic.db");

            public TempDb()
            {
                Directory.CreateDirectory(Dir);
                using var ctx = Create();
                ctx.Database.EnsureCreated();
            }

            public AppDbContext Create() => new(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={DbPath};Pooling=False")
                    .Options);

            public void Dispose()
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(Dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        [Theory]
        [InlineData("صورة الموقع.jpg")]
        [InlineData("واجهة.PNG")]
        [InlineData("محضر استلام.pdf")]
        [InlineData("حصر كميات.xlsx")]
        [InlineData("خطاب.docx")]
        [InlineData("ملاحظات.txt")]
        public void SiteAttachment_WhitelistAcceptsSafeDocuments(string fileName)
        {
            Assert.True(SiteAttachmentService.IsAllowedAttachment(fileName));
            Assert.True(SiteAttachmentService.IsSafeToOpen(fileName));
            // نفس قائمة الموظفين حرفيًا لا نسخة موازية تتباعد
            Assert.Equal(
                EmployeeAttachmentService.IsAllowedAttachment(fileName),
                SiteAttachmentService.IsAllowedAttachment(fileName));
        }

        [Theory]
        [InlineData("برنامج.exe")]
        [InlineData("محضر.pdf.exe")]      // امتداد مزدوج
        [InlineData("محضر.exe.")]          // نقطة أخيرة يجردها ويندوز
        [InlineData("محضر.exe ")]          // مسافة أخيرة كذلك
        [InlineData("تشغيل.bat")]
        [InlineData("تشغيل.cmd")]
        [InlineData("سكربت.ps1")]
        [InlineData("سكربت.js")]
        [InlineData("سكربت.vbs")]
        [InlineData("صفحة.html")]
        [InlineData("صفحة.htm")]
        [InlineData("رسم.svg")]
        [InlineData("اختصار.lnk")]
        [InlineData("رابط.url")]
        [InlineData("ماكرو.docm")]
        [InlineData("ماكرو.xlsm")]
        [InlineData("ماكرو.pptm")]
        [InlineData("أرشيف.zip")]
        [InlineData("أرشيف.rar")]
        [InlineData("مثبت.msi")]
        [InlineData("بدون-امتداد")]
        [InlineData("")]
        [InlineData(null)]
        public void SiteAttachment_WhitelistRejectsDangerous(string? fileName)
        {
            Assert.False(SiteAttachmentService.IsAllowedAttachment(fileName));
            // القديم من هذا النوع لا يُفتح/يُشغَّل أبدًا: تنزيل فقط
            Assert.False(SiteAttachmentService.IsSafeToOpen(fileName));
        }

        [Theory]
        [InlineData("برنامج.exe")]
        [InlineData("محضر.pdf.exe")]
        [InlineData("محضر.exe.")]
        [InlineData("أرشيف.zip")]
        [InlineData("رسم.svg")]
        public async Task SiteAttachment_UploadRejectedBeforeAnySideEffect(
            string fileName)
        {
            using var db = new TempDb();
            using var ctx = db.Create();
            // مشروع غير موجود أصلًا: الرفض يسبق حتى فحص المشروع
            // وكتابة القرص، فلا ملف ولا صف يُنشآن
            var attachment = new SiteAttachment
            {
                ProjectId = 999999, FileName = fileName
            };
            var ex = await Assert.ThrowsAsync<SiteAttachmentException>(() =>
                new SiteAttachmentService(ctx)
                    .AddAttachmentAsync(attachment, new byte[] { 0x4D, 0x5A }));
            Assert.Contains("غير مسموح كمرفق موقع", ex.Message);
            Assert.Equal(0, await ctx.SiteAttachments.CountAsync());
        }

        [Fact]
        public async Task SiteAttachment_SafeUploadStoredWithNormalizedName()
        {
            using var db = new TempDb();
            string projectCode = $"T-{Guid.NewGuid():N}"[..12];
            SiteAttachment? saved = null;
            try
            {
                using var ctx = db.Create();
                // صفا الأب أولًا: المفتاح الخارجي مفعَّل، فلا عميل/نوع
                // مشروع برقم مفترض (1) دون صف فعلي.
                var client = new Client
                {
                    ClientCode = "C-T1", OwnerName = "عميل تجريبي"
                };
                ctx.Clients.Add(client);
                var type = new SiteProjectType { TypeName = "سكني" };
                ctx.SiteProjectTypes.Add(type);
                await ctx.SaveChangesAsync();
                var project = new SiteProject
                {
                    ProjectCode = projectCode, ProjectName = "مشروع تجريبي",
                    ClientId = client.ID, SiteAddress = "عنوان",
                    ProjectTypeId = type.Id
                };
                ctx.SiteProjects.Add(project);
                await ctx.SaveChangesAsync();

                // مسار متسلل + حرف اتجاه خادع + نقطة أخيرة:
                // يُخزن الاسم وحده منظفًا وامتداده المفحوص هو المنفَّذ
                saved = await new SiteAttachmentService(ctx).AddAttachmentAsync(
                    new SiteAttachment
                    {
                        ProjectId = project.Id,
                        FileName = "../../محضر\u202E استلام.pdf."
                    },
                    new byte[] { 1, 2, 3 });

                Assert.Equal("محضر استلام.pdf", saved.FileName);
                Assert.True(File.Exists(saved.FilePath));
                Assert.True(SiteAttachmentService.IsSafeToOpen(saved.FilePath));
                Assert.Equal(1, await ctx.SiteAttachments.CountAsync());
            }
            finally
            {
                // الخدمة تكتب تحت AppData: نظّف ملف الاختبار ومجلده
                if (!string.IsNullOrEmpty(saved?.FilePath))
                {
                    try { File.Delete(saved.FilePath); } catch { }
                    try
                    {
                        string? folder = Path.GetDirectoryName(saved.FilePath);
                        if (folder != null)
                            Directory.Delete(folder, recursive: false);
                    }
                    catch { /* مجلد غير فارغ/محذوف */ }
                }
            }
        }
    }
}
