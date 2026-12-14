using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات مرفقات الموظفين داخل القاعدة (v02.15.02): ذهاب
    /// وعودة، ضغط صور، حد حجم، بصمة SHA-256، صلاحيات
    /// (مدير/محاسب/عارض)، استيراد القديم من القرص، وسلامة
    /// الـMigration. بيانات اصطناعية وقواعد مؤقتة فقط — لا قاعدة
    /// ولا Drive حقيقيين. نفس مجموعة PermissionService لأن
    /// الاختبارات تبدّل جلسة CurrentUser.
    /// </summary>
    [Collection("PermissionService")]
    public class EmployeeAttachmentTests
    {
        private static IDisposable AsUser(UserRole? role)
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = role.HasValue
                ? new User { Id = 99, Username = "test", Role = role.Value }
                : null;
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
                Path.GetTempPath(), $"emp-attach-{Guid.NewGuid():N}");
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

            public int AddEmployee(string name = "موظف تجريبي",
                string? photoPath = null)
            {
                using var ctx = Create();
                var employee = new Employee
                {
                    Name = name,
                    HireDate = new DateTime(2024, 1, 1),
                    PhotoPath = photoPath
                };
                ctx.Employees.Add(employee);
                ctx.SaveChanges();
                return employee.Id;
            }

            public void Dispose()
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(Dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        private static byte[] MakePng(int width, int height, int seed = 42)
        {
            var random = new Random(seed);
            int stride = width * 4;
            var pixels = new byte[stride * height];
            random.NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4)
                pixels[i] = 255;
            var bitmap = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        // ---------- ذهاب وعودة + بصمة ----------

        [Fact]
        public void AddListGetContent_RoundTripWithHash()
        {
            using var db = new TempDb();
            int employeeId = db.AddEmployee();
            byte[] pdf = "%PDF-1.4 synthetic contract"u8.ToArray();

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                var added = EmployeeAttachmentService.Add(
                    ctx, employeeId, EmployeeAttachmentType.EmploymentContract,
                    "عقد العمل.pdf", pdf);
                Assert.True(added.HasContent);
                Assert.Equal("عقد عمل", added.TypeDisplay);
                Assert.Equal(pdf.Length, added.SizeBytes);
                Assert.Null(added.LegacyPath);

                var list = EmployeeAttachmentService.ListForEmployee(ctx, employeeId);
                Assert.Single(list);

                var content = EmployeeAttachmentService.GetContent(ctx, added.Id);
                Assert.Equal(pdf, content.Bytes);
                Assert.Equal("application/pdf", content.ContentType);
                Assert.False(content.FromLegacyPath);

                var row = ctx.EmployeeFiles.Single();
                Assert.Equal(
                    EmployeeAttachmentService.ComputeSha256(pdf), row.Sha256);
                Assert.Equal(64, row.Sha256!.Length);
            }
        }

        [Fact]
        public void Sha256_KnownVector()
        {
            Assert.Equal(
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                EmployeeAttachmentService.ComputeSha256("abc"u8.ToArray()));
        }

        [Fact]
        public void GetContent_TamperedContent_RejectedByHash()
        {
            using var db = new TempDb();
            int employeeId = db.AddEmployee();
            int attachmentId;
            using (AsUser(null))
            using (var ctx = db.Create())
            {
                attachmentId = EmployeeAttachmentService.Add(
                    ctx, employeeId, EmployeeAttachmentType.IdCard,
                    "بطاقة.pdf", "%PDF-id"u8.ToArray()).Id;
                var row = ctx.EmployeeFiles.Single();
                row.Content = "%PDF-tampered"u8.ToArray();
                ctx.SaveChanges();
            }

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                var ex = Assert.Throws<EmployeeAttachmentException>(
                    () => EmployeeAttachmentService.GetContent(ctx, attachmentId));
                Assert.Contains("بصمة", ex.Message);
            }
        }

        // ---------- ضغط وحد حجم ----------

        [Fact]
        public void Prepare_LargePhoto_CompressedToJpegWithinDimension()
        {
            byte[] png = MakePng(2400, 1800);
            var prepared = EmployeeAttachmentService.Prepare(
                "صورة.png", png, EmployeeAttachmentType.PersonalPhoto);

            Assert.True(prepared.WasCompressed);
            Assert.Equal("image/jpeg", prepared.ContentType);
            Assert.EndsWith(".jpg", prepared.FileName);
            Assert.True(prepared.Content.Length < png.Length);
            Assert.Equal(png.Length, prepared.OriginalSizeBytes);
            // JPEG magic
            Assert.Equal(0xFF, prepared.Content[0]);
            Assert.Equal(0xD8, prepared.Content[1]);

            var decoded = new BitmapImage();
            using (var stream = new MemoryStream(prepared.Content))
            {
                decoded.BeginInit();
                decoded.CacheOption = BitmapCacheOption.OnLoad;
                decoded.StreamSource = stream;
                decoded.EndInit();
            }
            Assert.True(Math.Max(decoded.PixelWidth, decoded.PixelHeight) <= 1024);
        }

        [Fact]
        public void Prepare_OversizeFile_RejectedWithArabicMessage()
        {
            byte[] bigPdf = new byte[EmployeeAttachmentService.MaxStoredBytes + 1];
            var ex = Assert.Throws<EmployeeAttachmentException>(() =>
                EmployeeAttachmentService.Prepare(
                    "عقد كبير.pdf", bigPdf,
                    EmployeeAttachmentType.EmploymentContract));
            Assert.Contains("الحد الأقصى", ex.Message);

            byte[] huge = new byte[EmployeeAttachmentService.MaxInputBytes + 1];
            var ex2 = Assert.Throws<EmployeeAttachmentException>(() =>
                EmployeeAttachmentService.Prepare(
                    "ملف ضخم.pdf", huge, EmployeeAttachmentType.Other));
            Assert.Contains("الحد الأقصى", ex2.Message);

            Assert.Throws<EmployeeAttachmentException>(() =>
                EmployeeAttachmentService.Prepare(
                    "فارغ.pdf", Array.Empty<byte>(), EmployeeAttachmentType.Other));
        }

        // ---------- صلاحيات ----------

        [Theory]
        [InlineData(UserRole.Admin, true, true)]
        [InlineData(UserRole.Manager, true, true)]
        [InlineData(UserRole.Accountant, true, false)]
        [InlineData(UserRole.Employee, false, false)]
        [InlineData(UserRole.Viewer, false, false)]
        public void AttachmentPermissions_ByRole(
            UserRole role, bool canViewManage, bool canDelete)
        {
            Assert.Equal(canViewManage, PermissionService.Can(
                role, AppPermission.ViewEmployeeAttachments));
            Assert.Equal(canViewManage, PermissionService.Can(
                role, AppPermission.ManageEmployeeAttachments));
            Assert.Equal(canDelete, PermissionService.Can(
                role, AppPermission.Delete));
        }

        [Fact]
        public void Service_ViewerCannotSee_AccountantAddsButCannotDelete()
        {
            using var db = new TempDb();
            int employeeId = db.AddEmployee();
            int attachmentId;

            using (AsUser(UserRole.Accountant))
            using (var ctx = db.Create())
            {
                attachmentId = EmployeeAttachmentService.Add(
                    ctx, employeeId, EmployeeAttachmentType.IdCard,
                    "بطاقة.pdf", "%PDF-id"u8.ToArray()).Id;
                Assert.Single(EmployeeAttachmentService.ListForEmployee(
                    ctx, employeeId));
                Assert.NotNull(EmployeeAttachmentService.GetContent(
                    ctx, attachmentId));
                Assert.Throws<PermissionDeniedException>(() =>
                    EmployeeAttachmentService.Delete(ctx, attachmentId));
            }

            using (AsUser(UserRole.Viewer))
            using (var ctx = db.Create())
            {
                Assert.Throws<PermissionDeniedException>(() =>
                    EmployeeAttachmentService.ListForEmployee(ctx, employeeId));
                Assert.Null(EmployeeAttachmentService.GetPersonalPhotoBytes(
                    ctx, employeeId));
            }

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                EmployeeAttachmentService.Delete(ctx, attachmentId);
                Assert.Empty(EmployeeAttachmentService.ListForEmployee(
                    ctx, employeeId));
            }
        }

        // ---------- الصورة الشخصية ----------

        [Fact]
        public void PersonalPhoto_SetReplaceRemove_FromDatabase()
        {
            using var db = new TempDb();
            int employeeId = db.AddEmployee(photoPath: @"C:\old\photo.jpg");

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                EmployeeAttachmentService.SetPersonalPhoto(
                    ctx, employeeId, "أولى.png", MakePng(800, 600, 1));
                byte[]? first = EmployeeAttachmentService
                    .GetPersonalPhotoBytes(ctx, employeeId);
                Assert.NotNull(first);

                EmployeeAttachmentService.SetPersonalPhoto(
                    ctx, employeeId, "ثانية.png", MakePng(800, 600, 2));
                var photos = EmployeeAttachmentService
                    .ListForEmployee(ctx, employeeId)
                    .Where(f => f.Type == EmployeeAttachmentType.PersonalPhoto)
                    .ToList();
                Assert.Single(photos); // الاستبدال لا يراكم صورًا
                Assert.Null(ctx.Employees.Single().PhotoPath);

                EmployeeAttachmentService.RemovePersonalPhoto(ctx, employeeId);
                Assert.Null(EmployeeAttachmentService
                    .GetPersonalPhotoBytes(ctx, employeeId));
                Assert.Empty(EmployeeAttachmentService
                    .ListForEmployee(ctx, employeeId));
            }
        }

        // ---------- استيراد القديم ----------

        [Fact]
        public void MigrateLegacy_PhotoAndFilesImportedOnce_PathKeptAsBackup()
        {
            using var db = new TempDb();
            string photoPath = Path.Combine(db.Dir, "legacy-photo.png");
            File.WriteAllBytes(photoPath, MakePng(1200, 900, 7));
            string idPath = Path.Combine(db.Dir, "legacy-id.pdf");
            byte[] idBytes = "%PDF-legacy-id"u8.ToArray();
            File.WriteAllBytes(idPath, idBytes);

            int employeeId = db.AddEmployee(photoPath: photoPath);
            using (AsUser(null))
            using (var ctx = db.Create())
            {
                ctx.EmployeeFiles.Add(new EmployeeFile
                {
                    EmployeeId = employeeId,
                    FileName = "بطاقة.pdf",
                    FilePath = idPath,
                    Category = "البطاقة",
                    FileSizeBytes = idBytes.Length
                });
                ctx.EmployeeFiles.Add(new EmployeeFile
                {
                    EmployeeId = employeeId,
                    FileName = "مفقود.pdf",
                    FilePath = Path.Combine(db.Dir, "غير-موجود.pdf"),
                    Category = "المؤهل"
                });
                ctx.SaveChanges();
            }

            using (AsUser(null))
            using (var ctx = db.Create())
            {
                var result = EmployeeAttachmentService
                    .MigrateLegacyAttachments(ctx);
                Assert.Equal(1, result.PhotosImported);
                Assert.Equal(1, result.FilesImported);
                Assert.Equal(1, result.MissingFiles);
                Assert.Equal(0, result.Failed);

                var rows = ctx.EmployeeFiles.OrderBy(f => f.Id).ToList();
                var photo = rows.Single(f =>
                    f.AttachmentType == EmployeeAttachmentType.PersonalPhoto);
                Assert.True(photo.HasContent);
                Assert.Equal(photoPath, photo.FilePath); // احتياط موثق
                Assert.Equal(photoPath, ctx.Employees.Single().PhotoPath);

                var id = rows.Single(f => f.FileName == "بطاقة.pdf");
                Assert.Equal(EmployeeAttachmentType.IdCard, id.AttachmentType);
                Assert.Equal(idBytes, id.Content);
                Assert.Equal(idPath, id.FilePath);

                // مرة ثانية: لا استيراد مكرر
                var again = EmployeeAttachmentService
                    .MigrateLegacyAttachments(ctx);
                Assert.Equal(0, again.TotalImported);
                Assert.Equal(3, ctx.EmployeeFiles.Count());
            }
        }

        // ---------- الـMigration ----------

        [Fact]
        public void Migration_FreshDatabase_CreatesAttachmentColumns()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                $"emp-attach-mig-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(dir, "fresh.db")};Pooling=False")
                    .Options;
                using var ctx = new AppDbContext(options);
                ctx.Database.Migrate();

                var columns = ctx.Database
                    .SqlQueryRaw<string>(
                        "SELECT name FROM pragma_table_info('EmployeeFiles')")
                    .ToList();
                Assert.Contains("AttachmentType", columns);
                Assert.Contains("Content", columns);
                Assert.Contains("ContentType", columns);
                Assert.Contains("Sha256", columns);
                Assert.Contains("OriginalSizeBytes", columns);
                Assert.Contains("FilePath", columns);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }
    }
}
