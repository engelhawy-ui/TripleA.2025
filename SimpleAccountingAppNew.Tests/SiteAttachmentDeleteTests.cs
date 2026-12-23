using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Converters;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// حذف مرفقات المواقع: المعاينة لا تقفل الملف، القفل الخارجي
    /// يوقف الحذف قبل أي أثر، الحذف الناجح يزيل الملف والمصغرة
    /// والسجل معًا، وفشل حذف الملف أو خروجه عن مجلد المشروع
    /// يُعاد ويُوثَّق بدل نجاح مُدّعى وملف يتيم صامت. قواعد
    /// وملفات مؤقتة فقط. نفس مجموعة PermissionService لأن
    /// الاختبارات تبدّل جلسة CurrentUser.
    /// </summary>
    [Collection("PermissionService")]
    public class SiteAttachmentDeleteTests
    {
        // PNG صالح 1×1 لمعاينة حقيقية عبر المحوّل
        private static readonly byte[] Png1x1 = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

        private static IDisposable AsManager()
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = new User
            {
                Id = 99, Username = "test", Role = UserRole.Manager
            };
            return new Restore(previous);
        }

        private sealed class Restore : IDisposable
        {
            private readonly User? _previous;
            public Restore(User? previous) => _previous = previous;
            public void Dispose() => CurrentUser.LoggedInUser = _previous;
        }

        private sealed class TempDb : IDisposable
        {
            public string Dir { get; } = Path.Combine(
                Path.GetTempPath(), $"site-attach-del-{Guid.NewGuid():N}");
            public string DbPath => Path.Combine(Dir, "synthetic.db");
            public string AttachmentsBase => Path.Combine(Dir, "Attachments");
            public string ProjectFolder =>
                Path.Combine(AttachmentsBase, "Site_PRJ003");

            public TempDb()
            {
                Directory.CreateDirectory(ProjectFolder);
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

        private static async Task<(int ProjectId, int AttachmentId)> SeedAsync(
            TempDb db, string filePath, string? thumbnailPath,
            string fileName = "trial-photo.png",
            string projectCode = "PRJ003")
        {
            using var ctx = db.Create();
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
                ProjectTypeId = type.Id, IsArchived = true
            };
            ctx.SiteProjects.Add(project);
            await ctx.SaveChangesAsync();
            var attachment = new SiteAttachment
            {
                ProjectId = project.Id, FileName = fileName,
                FilePath = filePath, ThumbnailPath = thumbnailPath,
                FileType = "image"
            };
            ctx.SiteAttachments.Add(attachment);
            await ctx.SaveChangesAsync();
            return (project.Id, attachment.Id);
        }

        [Fact]
        public async Task Delete_DisplayedPreview_DoesNotLockFile_DeletesFileThumbAndRow()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_trial-photo.png");
            string thumbPath = Path.Combine(db.ProjectFolder, "guid_trial-photo_thumb.jpg");
            await File.WriteAllBytesAsync(filePath, Png1x1);
            await File.WriteAllBytesAsync(thumbPath, Png1x1);
            var (projectId, attachmentId) = await SeedAsync(db, filePath, thumbPath);

            // معاينة معروضة فعلًا عبر محوّل البطاقة وتبقى حية
            // أثناء الحذف: لا مقبض على الملف فيُحذف وهو معروض
            var converter = new FilePathToImageSourceConverter();
            object preview = converter.Convert(
                thumbPath, typeof(object), "400", CultureInfo.InvariantCulture);
            Assert.NotNull(preview);
            using (var exclusive = new FileStream(
                       thumbPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.True(exclusive.CanRead);
            }

            using (AsManager())
            using (var ctx = db.Create())
            {
                var service = new SiteAttachmentService(ctx, db.AttachmentsBase);
                var deletion = await service.DeleteAttachmentAsync(attachmentId);
                Assert.True(deletion.FullyDeleted);
                Assert.Equal(2, deletion.DeletedFiles.Count);
                // منطق تحديث القائمة: مصدر البطاقات بعد الحذف بلا المرفق
                Assert.Empty(await service.GetProjectAttachmentsAsync(projectId));
            }
            Assert.False(File.Exists(filePath));
            Assert.False(File.Exists(thumbPath));
            GC.KeepAlive(preview);
        }

        [Fact]
        public async Task ExplicitBase_AddThenDelete_ConsistentProjectFolderPaths()
        {
            // قاعدة صريحة بالمنشئ الداخلي تلغي المسار الموحد:
            // الكتابة داخل Site_{ProjectCode} تحت القاعدة نفسها،
            // والحذف من المجلد نفسه فيكتمل بلا بقايا — لا كتابة
            // في ملف العميل وحذف يبحث في قاعدة المرفقات أو العكس.
            using var db = new TempDb();
            string missing = Path.Combine(db.ProjectFolder, "guid_seed.png");
            var (projectId, _) = await SeedAsync(db, missing, null);

            int addedId;
            string addedPath;
            using (var ctx = db.Create())
            {
                var service = new SiteAttachmentService(ctx, db.AttachmentsBase);
                var added = await service.AddAttachmentAsync(
                    new SiteAttachment
                    {
                        ProjectId = projectId, FileName = "محضر.pdf"
                    },
                    new byte[] { 1, 2, 3 });
                addedId = added.Id;
                addedPath = added.FilePath;
            }
            Assert.Equal(db.ProjectFolder, Path.GetDirectoryName(addedPath));
            Assert.True(File.Exists(addedPath));

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(
                        ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(addedId);
                Assert.True(deletion.FullyDeleted);
                Assert.Equal(new[] { addedPath }, deletion.DeletedFiles);
            }
            Assert.False(File.Exists(addedPath));
        }

        [Fact]
        public async Task Delete_LockedFile_AbortsBeforeTouchingRowOrFiles()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_locked.png");
            string thumbPath = Path.Combine(db.ProjectFolder, "guid_locked_thumb.jpg");
            await File.WriteAllBytesAsync(filePath, Png1x1);
            await File.WriteAllBytesAsync(thumbPath, Png1x1);
            var (_, attachmentId) = await SeedAsync(db, filePath, thumbPath);

            // عارض خارجي يقفل الأصل: لا يُحذف السجل ولا المصغرة
            using var holder = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.None);
            using (AsManager())
            using (var ctx = db.Create())
            {
                var service = new SiteAttachmentService(ctx, db.AttachmentsBase);
                var ex = await Assert.ThrowsAsync<SiteAttachmentException>(
                    () => service.DeleteAttachmentAsync(attachmentId));
                Assert.Contains("مستخدم من عملية أخرى", ex.Message);
                Assert.Contains("بقي السجل والملف كما هما", ex.Message);
            }
            Assert.True(File.Exists(filePath));
            Assert.True(File.Exists(thumbPath));
            using var check = db.Create();
            Assert.True(await check.SiteAttachments
                .AnyAsync(a => a.Id == attachmentId));
        }

        [Fact]
        public async Task Delete_FileRemovalFails_ReportsAndAuditsRemainingFile()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_stuck.png");
            string thumbPath = Path.Combine(db.ProjectFolder, "guid_stuck_thumb.jpg");
            await File.WriteAllBytesAsync(filePath, Png1x1);
            await File.WriteAllBytesAsync(thumbPath, Png1x1);
            var (projectId, attachmentId) = await SeedAsync(db, filePath, thumbPath);

            using (AsManager())
            using (var ctx = db.Create())
            {
                // محاكاة فشل حذف الأصل بعد فحص القفل؛ المصغرة تُحذف فعلًا
                var service = new SiteAttachmentService(
                    ctx, db.AttachmentsBase,
                    deleteFileOverride: path =>
                    {
                        if (path == filePath) return false;
                        File.Delete(path);
                        return true;
                    });
                var deletion = await service.DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                var remaining = Assert.Single(deletion.RemainingFiles);
                Assert.Equal(filePath, remaining.Path);
                Assert.Contains("تعذّر حذف الملف", remaining.Reason);
            }
            Assert.True(File.Exists(filePath));       // بقي ومُعلن، لا يتيم صامت
            Assert.False(File.Exists(thumbPath));
            using var check = db.Create();
            Assert.False(await check.SiteAttachments
                .AnyAsync(a => a.Id == attachmentId));
            var audit = await check.SiteAuditLogs
                .Where(a => a.ProjectId == projectId &&
                            a.EventType == "AttachmentDeleted")
                .SingleAsync();
            Assert.Contains(filePath, audit.Description);
        }

        [Fact]
        public async Task Delete_FileOutsideProjectFolder_NeverTouchedButReported()
        {
            using var db = new TempDb();
            // ملف خارج مجلد المشروع (ومجلد شقيق يشارك البادئة)
            string outsideDir = Path.Combine(db.AttachmentsBase, "Site_PRJ003-evil");
            Directory.CreateDirectory(outsideDir);
            string outsidePath = Path.Combine(outsideDir, "not-ours.png");
            await File.WriteAllBytesAsync(outsidePath, Png1x1);
            var (_, attachmentId) = await SeedAsync(db, outsidePath, null);

            using (AsManager())
            using (var ctx = db.Create())
            {
                var service = new SiteAttachmentService(ctx, db.AttachmentsBase);
                var deletion = await service.DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                var remaining = Assert.Single(deletion.RemainingFiles);
                Assert.Equal(outsidePath, remaining.Path);
                Assert.Contains("خارج مجلد مرفقات المشروع", remaining.Reason);
            }
            Assert.True(File.Exists(outsidePath));
            using var check = db.Create();
            Assert.False(await check.SiteAttachments
                .AnyAsync(a => a.Id == attachmentId));
        }

        [Fact]
        public async Task Delete_MissingFiles_DeletesRowCleanly()
        {
            using var db = new TempDb();
            string missing = Path.Combine(db.ProjectFolder, "guid_gone.png");
            var (_, attachmentId) = await SeedAsync(db, missing, missing + "_thumb.jpg");

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.True(deletion.FullyDeleted);
                Assert.Empty(deletion.DeletedFiles);
            }
        }

        [Fact]
        public async Task Delete_ProjectFolderIsLink_NeverDeletesTargetOutsideBase()
        {
            using var db = new TempDb();
            string outsideDir = Path.Combine(db.Dir, "outside-target");
            Directory.CreateDirectory(outsideDir);
            string outsidePath = Path.Combine(outsideDir, "linked.png");
            await File.WriteAllBytesAsync(outsidePath, Png1x1);
            // مجلد المشروع نفسه رابط لخارج قاعدة المرفقات
            Directory.Delete(db.ProjectFolder);
            try
            {
                Directory.CreateSymbolicLink(db.ProjectFolder, outsideDir);
            }
            catch
            {
                return; // إنشاء الروابط يحتاج صلاحية على بعض ويندوز
            }
            string linkedPath = Path.Combine(db.ProjectFolder, "linked.png");
            var (_, attachmentId) = await SeedAsync(db, linkedPath, null);

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                Assert.Single(deletion.RemainingFiles);
            }
            Assert.True(File.Exists(outsidePath));
        }

        [Fact]
        public async Task Delete_TraversalProjectCode_NeverDeletesOutsideBase()
        {
            using var db = new TempDb();
            string outsidePath = Path.Combine(db.Dir, "escape.png");
            await File.WriteAllBytesAsync(outsidePath, Png1x1);
            var (_, attachmentId) = await SeedAsync(
                db, outsidePath, null, projectCode: "../escape");

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                Assert.Single(deletion.RemainingFiles);
            }
            Assert.True(File.Exists(outsidePath));
        }

        [Fact]
        public async Task Delete_SharedFilePath_KeepsFileForOtherAttachment()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_shared.png");
            await File.WriteAllBytesAsync(filePath, Png1x1);
            var (projectId, attachmentId) = await SeedAsync(db, filePath, null);
            using (var seed = db.Create())
            {
                seed.SiteAttachments.Add(new SiteAttachment
                {
                    ProjectId = projectId, FileName = "shared-copy.png",
                    FilePath = filePath, FileType = "image"
                });
                await seed.SaveChangesAsync();
            }

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                Assert.Contains("مرتبط بمرفق آخر",
                    Assert.Single(deletion.RemainingFiles).Reason);
            }
            Assert.True(File.Exists(filePath));
        }

        [Fact]
        public async Task Delete_SharedFilePathDifferentSpelling_KeepsFile()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_shared2.png");
            await File.WriteAllBytesAsync(filePath, Png1x1);
            var (projectId, attachmentId) = await SeedAsync(db, filePath, null);
            using (var seed = db.Create())
            {
                // المرفق الآخر يشير للملف نفسه بصياغة مسار مختلفة
                // (مقطع «sub\..» وفواصل بديلة): مقارنة نصية مجرّدة
                // كانت تحذف الملف من تحت سجله
                string otherSpelling = Path.Combine(
                    db.ProjectFolder, "sub", "..", "guid_shared2.png");
                seed.SiteAttachments.Add(new SiteAttachment
                {
                    ProjectId = projectId, FileName = "shared-copy2.png",
                    FilePath = otherSpelling, FileType = "image"
                });
                await seed.SaveChangesAsync();
            }

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                Assert.Contains("مرتبط بمرفق آخر",
                    Assert.Single(deletion.RemainingFiles).Reason);
            }
            Assert.True(File.Exists(filePath));
        }

        [Fact]
        public void NormalizePathForComparison_ResolvesDotSegmentsAndBadPaths()
        {
            string folder = Path.Combine(
                Path.GetTempPath(), "attach-norm", "Site_PRJ003");
            string plain = Path.Combine(folder, "a.png");
            string dotted = Path.Combine(folder, "sub", "..", ".", "a.png");
            Assert.Equal(
                SiteAttachmentService.NormalizePathForComparison(plain),
                SiteAttachmentService.NormalizePathForComparison(dotted));
            // مسار لا يقبله GetFullPath يرجع مجرّدًا بلا رمي
            Assert.Equal("bad\0path",
                SiteAttachmentService.NormalizePathForComparison("  bad\0path  "));
        }

        [Fact]
        public async Task Delete_PathIsDirectory_ReportedRemainingNotFullyDeleted()
        {
            using var db = new TempDb();
            // سجل يشير لمجلد لا ملف: كان File.Exists=false فيُتجاوز
            // صامتًا ويُعلن الحذف كاملًا والمجلد باقٍ
            string dirPath = Path.Combine(db.ProjectFolder, "guid_dir.png");
            Directory.CreateDirectory(dirPath);
            await File.WriteAllBytesAsync(
                Path.Combine(dirPath, "inside.txt"), Png1x1);
            var (_, attachmentId) = await SeedAsync(db, dirPath, null);

            using (AsManager())
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, db.AttachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.False(deletion.FullyDeleted);
                var remaining = Assert.Single(deletion.RemainingFiles);
                Assert.Equal(dirPath, remaining.Path);
                Assert.Contains("مجلد لا ملف", remaining.Reason);
                Assert.Empty(deletion.DeletedFiles);
            }
            Assert.True(Directory.Exists(dirPath));
            using var check = db.Create();
            Assert.False(await check.SiteAttachments
                .AnyAsync(a => a.Id == attachmentId));
        }

        [Theory]
        [InlineData(@"C:\data\Attachments\Site_PRJ003\a.png", @"C:\data\Attachments\Site_PRJ003", true)]
        [InlineData(@"C:\data\Attachments\Site_PRJ003\sub\a.png", @"C:\data\Attachments\Site_PRJ003", true)]
        [InlineData(@"C:\data\Attachments\Site_PRJ003-evil\a.png", @"C:\data\Attachments\Site_PRJ003", false)]
        [InlineData(@"C:\data\Attachments\Site_PRJ003\..\Site_PRJ004\a.png", @"C:\data\Attachments\Site_PRJ003", false)]
        [InlineData(@"C:\data\Attachments\Site_PRJ003", @"C:\data\Attachments\Site_PRJ003", false)]
        public void IsPathInsideDirectory_GuardsPrefixAndTraversal(
            string path, string directory, bool expected)
        {
            // على غير ويندوز تُعامل الشرطة المائلة العكسية حرفًا
            // عاديًا فلا معنى للمسارات أعلاه؛ الحارس لويندوز أصلًا
            if (!OperatingSystem.IsWindows())
                return;
            Assert.Equal(expected,
                SiteAttachmentService.IsPathInsideDirectory(path, directory));
        }

        [Fact]
        public async Task PreviewPath_PrefersExistingThumbnail_FallsBackToOriginal()
        {
            using var db = new TempDb();
            string filePath = Path.Combine(db.ProjectFolder, "guid_p.png");
            string thumbPath = Path.Combine(db.ProjectFolder, "guid_p_thumb.jpg");
            await File.WriteAllBytesAsync(filePath, Png1x1);

            var attachment = new SiteAttachment
            {
                FileName = "p.png", FilePath = filePath,
                ThumbnailPath = thumbPath, FileType = "image"
            };
            Assert.True(attachment.IsImage);
            Assert.Equal(filePath, attachment.PreviewPath); // مصغرة غائبة

            await File.WriteAllBytesAsync(thumbPath, Png1x1);
            Assert.Equal(thumbPath, attachment.PreviewPath);

            // مستند PDF بمساره الحقيقي .pdf لا بمسار الصورة
            // أعلاه: IsImage يحكمه امتداد مسار المعاينة نفسه
            // (المصغرة إن وُجدت وإلا الأصل) لا FileType وحده،
            // فإسناد مسار .png لمرفق PDF كان يجعله صورة بحق.
            string pdfPath = Path.Combine(db.ProjectFolder, "guid_contract.pdf");
            await File.WriteAllBytesAsync(pdfPath,
                System.Text.Encoding.ASCII.GetBytes("%PDF-1.4"));
            var document = new SiteAttachment
            {
                FileName = "contract.pdf", FilePath = pdfPath,
                FileType = "pdf"
            };
            Assert.Equal(pdfPath, document.PreviewPath);
            Assert.False(document.IsImage);
            // مرفق قديم بلا تصنيف وبلا مصغرة: امتداد مسار
            // المعاينة (الأصل .JPG) يحسم
            string legacyPath = Path.Combine(db.ProjectFolder, "guid_old.JPG");
            await File.WriteAllBytesAsync(legacyPath, Png1x1);
            var legacy = new SiteAttachment
            {
                FileName = "old.JPG", FilePath = legacyPath
            };
            Assert.True(legacy.IsImage);
        }

        [Theory]
        // مشروع 92.8%: مراحل منتهية وواحدة جارية وحالة مخزنة قديمة
        [InlineData(8, 1, 0, 7, "لم تبدأ", "قيد التنفيذ")]
        // بين مرحلتين: منتهية وباقٍ لم يبدأ — بدأ العمل فعلًا
        [InlineData(8, 0, 0, 7, "لم تبدأ", "قيد التنفيذ")]
        [InlineData(8, 0, 0, 0, "لم تبدأ", "لم تبدأ")]
        [InlineData(8, 0, 0, 8, "لم تبدأ", "مكتملة")]
        public void DisplayStatus_NeverNotStartedWithCompletedStages(
            int total, int inProgress, int stopped, int completed,
            string stored, string expected)
        {
            Assert.Equal(expected, SiteProjectService.DeriveDisplayStatus(
                total, inProgress, stopped, completed, stored));
        }
    }
}
