using System;
using System.Collections.Generic;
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
    /// دفعة عيوب صغيرة مؤكدة: معاينة الصور (TIFF مدعوم في WPF
    /// وWebP مرمّزه اختياري فلا بطاقة فارغة بلا أيقونة)، انعكاس
    /// EXIF المرآتي، توقيت أرشفة محلي موحد وحفظ ArchivedAt
    /// الأصلي، تنظيف ملف المرفق ومصغرته عند فشل حفظ الصف،
    /// وشريط زمني لا يرسم مرحلة نهايتها قبل بدايتها. بيانات
    /// اصطناعية وقواعد/مجلدات مؤقتة فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class Polish23FixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-polish23-" + Guid.NewGuid().ToString("N"));

        public Polish23FixesTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext()
        {
            var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options);
            context.Database.EnsureCreated();
            return context;
        }

        // ---------- 1) معاينة الصور ----------

        [Theory]
        [InlineData("ختم.jpg", true)]
        [InlineData("توقيع.PNG", true)]
        [InlineData("شعار.gif", true)]
        [InlineData("غلاف.bmp", true)]
        [InlineData("مسح.tiff", true)]   // TIFF يفكّه WIC المدمج
        [InlineData("مسح.tif", true)]
        [InlineData("أيقونة.ico", true)]
        [InlineData("صورة.webp", false)] // مرمّز WebP اختياري
        [InlineData("مستند.pdf", false)]
        [InlineData("بلا-امتداد", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void PreviewableImage_OnlyWicBuiltInExtensions(
            string? name, bool expected)
            => Assert.Equal(expected,
                ImagePreviewSupport.IsPreviewableImage(name));

        [Fact]
        public void SiteAttachment_IsImage_ConsistentWithPreview()
        {
            // image/webp كان يعدّها صورة فيُخفى رمز المرفق
            // ويعرض المحوّل فراغًا: بطاقة فارغة بلا أيقونة
            var webp = new SiteAttachment
            {
                FileName = "واجهة.webp",
                FilePath = Path.Combine(_dir, "guid_واجهة.webp"),
                FileType = "image/webp"
            };
            Assert.False(webp.IsImage);

            var tiff = new SiteAttachment
            {
                FileName = "مسح.tiff",
                FilePath = Path.Combine(_dir, "guid_مسح.tiff"),
                FileType = "image/tiff"
            };
            Assert.True(tiff.IsImage);

            // مصغرة JPG موجودة فعلًا لملف WebP: تُعرض المصغرة
            string thumb = Path.Combine(_dir, "thumb.jpg");
            File.WriteAllBytes(thumb, new byte[] { 1 });
            webp.ThumbnailPath = thumb;
            Assert.True(webp.IsImage);

            // FileName null من قاعدة قديمة/مزامنة لا يرمي
            var broken = new SiteAttachment
            {
                FileName = null!,
                FilePath = null!,
                FileType = "image/png"
            };
            Assert.False(broken.IsImage);
        }

        [Fact]
        public void Converter_PngDecodes_WebpGatedOut()
        {
            // PNG صالحة 1×1
            byte[] png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");
            string pngPath = Path.Combine(_dir, "logo.png");
            string webpPath = Path.Combine(_dir, "logo.webp");
            File.WriteAllBytes(pngPath, png);
            File.WriteAllBytes(webpPath, png);

            var converter = new FilePathToImageSourceConverter();
            Assert.NotNull(converter.Convert(
                pngPath, typeof(object), null!, CultureInfo.InvariantCulture));
            Assert.Null(converter.Convert(
                webpPath, typeof(object), null!, CultureInfo.InvariantCulture));
            Assert.Null(converter.Convert(
                null!, typeof(object), null!, CultureInfo.InvariantCulture));
        }

        // ---------- 2) اتجاه EXIF المرآتي ----------

        [Theory]
        [InlineData(1, 0, 1, 1)]
        [InlineData(2, 0, -1, 1)]    // انعكاس أفقي
        [InlineData(3, 180, 1, 1)]
        [InlineData(4, 0, 1, -1)]    // انعكاس رأسي
        [InlineData(5, 270, -1, 1)]  // انعكاس + دوران
        [InlineData(6, 90, 1, 1)]
        [InlineData(7, 90, -1, 1)]   // انعكاس + دوران
        [InlineData(8, 270, 1, 1)]
        [InlineData(0, 0, 1, 1)]
        [InlineData(9, 0, 1, 1)]
        public void ExifOrientation_MirroredValuesFlip(
            ushort orientation, double angle, double scaleX, double scaleY)
        {
            var transform =
                EmployeeAttachmentService.ExifOrientationTransform(orientation);
            Assert.Equal(angle, transform.Angle);
            Assert.Equal(scaleX, transform.ScaleX);
            Assert.Equal(scaleY, transform.ScaleY);
        }

        // ---------- 3) أرشفة العقود ----------

        [Fact]
        public async Task Archive_LocalStamp_ReArchiveKeepsOriginal()
        {
            using var context = NewContext();
            var client = new Client { ClientCode = "C-P23", OwnerName = "عميل تجريبي" };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            context.AddRange(client, engineer);
            await context.SaveChangesAsync();
            var supervision = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-P23",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = new DateTime(2026, 12, 1),
                TotalFees = 1000m
            };
            var license = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-P23",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = new DateTime(2026, 12, 1),
                TotalFees = 1000m
            };
            context.AddRange(supervision, license);
            await context.SaveChangesAsync();

            // بلا قيمة مُمرَّرة: ArchivedAt محلي ومساوٍ لـUpdatedAt
            // (لحظة واحدة) لا UTC يسبقه بساعات
            DateTime before = DateTime.Now.AddSeconds(-5);
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                supervision.ID, archived: true));
            DateTime after = DateTime.Now.AddSeconds(5);
            Assert.NotNull(supervision.ArchivedAt);
            Assert.InRange(supervision.ArchivedAt!.Value, before, after);
            Assert.Equal(supervision.UpdatedAt, supervision.ArchivedAt);

            // إعادة أرشفة المؤرشف لا تحدّث ArchivedAt الأصلي
            DateTime original = supervision.ArchivedAt.Value;
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                supervision.ID, archived: true,
                original.AddDays(3)));
            Assert.Equal(original, supervision.ArchivedAt);

            // قيمة UTC مُمرَّرة تُخزن بمقابلها المحلي
            var utc = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc);
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                license.ID, archived: true, utc));
            Assert.Equal(utc.ToLocalTime(), license.ArchivedAt);

            // إلغاء ثم إعادة أرشفة: ختم جديد لا الأصلي
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                supervision.ID, archived: false));
            Assert.Null(supervision.ArchivedAt);
            var restamp = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Local);
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                supervision.ID, archived: true, restamp));
            Assert.Equal(restamp, supervision.ArchivedAt);
        }

        // ---------- 4) فشل حفظ مرفق موقع ----------

        private async Task<(AppDbContext Context, SiteProject Project, string Base)>
            SeedProjectAsync()
        {
            var context = NewContext();
            var client = new Client { ClientCode = "C-P23", OwnerName = "عميل تجريبي" };
            var type = new SiteProjectType { TypeName = "سكني" };
            context.AddRange(client, type);
            await context.SaveChangesAsync();
            var project = new SiteProject
            {
                ProjectCode = "PRJ-P23",
                ProjectName = "مشروع تجريبي",
                ClientId = client.ID,
                SiteAddress = "عنوان",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            await context.SaveChangesAsync();
            return (context, project, Path.Combine(_dir, "attachments"));
        }

        [Fact]
        public async Task AddAttachment_SaveFailure_DeletesFileAndThumbnail()
        {
            var (context, project, attachmentsBase) = await SeedProjectAsync();
            using var _ = context;
            byte[] png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

            // DailyLogId غير موجود (لا فحص مسبق له كالمرحلة):
            // الملف والمصغرة يُكتبان ثم يفشل
            // حفظ الصف بالمفتاح الخارجي، فلا يتيم صامت على القرص
            var attachment = new SiteAttachment
            {
                ProjectId = project.Id,
                DailyLogId = 999999,
                FileName = "واجهة.png"
            };
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new SiteAttachmentService(context, attachmentsBase)
                    .AddAttachmentAsync(attachment, png));

            string projectFolder = Path.Combine(attachmentsBase, "Site_PRJ-P23");
            Assert.True(Directory.Exists(projectFolder));
            Assert.Empty(Directory.GetFiles(projectFolder));
            Assert.Equal(0, await context.SiteAttachments.CountAsync());
            // الكيان مفصول: حفظ لاحق لا يعيد إدخال الصف الفاشل
            await context.SaveChangesAsync();
            Assert.Equal(0, await context.SiteAttachments.CountAsync());
        }

        [Fact]
        public async Task AddAttachment_SaveFailure_DeletesDocumentFile()
        {
            var (context, project, attachmentsBase) = await SeedProjectAsync();
            using var _ = context;

            var attachment = new SiteAttachment
            {
                ProjectId = project.Id,
                DailyLogId = 999999,
                FileName = "محضر.pdf"
            };
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new SiteAttachmentService(context, attachmentsBase)
                    .AddAttachmentAsync(attachment, new byte[] { 1, 2, 3 }));

            string projectFolder = Path.Combine(attachmentsBase, "Site_PRJ-P23");
            Assert.Empty(Directory.GetFiles(projectFolder));
            Assert.Equal(0, await context.SiteAttachments.CountAsync());
        }

        // ---------- 5) الشريط الزمني ----------

        private static SiteReportData TimelineData() => new()
        {
            ProjectName = "مشروع تجريبي",
            ProjectCode = "PRJ-P23",
            Status = "قيد التنفيذ",
            Stages = new List<SiteReportStage>
            {
                new()
                {
                    Id = 1, StageName = "الحفر", Status = "مكتملة",
                    ProgressPercentage = 100m, Weight = 30m,
                    PlannedStartDate = new DateTime(2026, 10, 1),
                    PlannedEndDate = new DateTime(2026, 10, 20),
                    ActualStartDate = new DateTime(2026, 10, 1),
                    ActualEndDate = new DateTime(2026, 10, 18)
                },
                new()
                {
                    // نهاية مخططة قبل البداية
                    Id = 2, StageName = "الخرسانات", Status = "لم تبدأ",
                    ProgressPercentage = 0m, Weight = 40m,
                    PlannedStartDate = new DateTime(2026, 11, 20),
                    PlannedEndDate = new DateTime(2026, 11, 1)
                },
                new()
                {
                    // نهاية فعلية قبل البداية الفعلية
                    Id = 3, StageName = "التشطيبات", Status = "مكتملة",
                    ProgressPercentage = 100m, Weight = 30m,
                    PlannedStartDate = new DateTime(2026, 12, 1),
                    PlannedEndDate = new DateTime(2026, 12, 20),
                    ActualStartDate = new DateTime(2026, 12, 10),
                    ActualEndDate = new DateTime(2026, 12, 2)
                }
            }
        };

        private static int CountColor(
            byte[] pixels, int width, int y1, int y2,
            byte r, byte g, byte b)
        {
            int count = 0;
            for (int y = y1; y < y2; y++)
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 3;
                if (pixels[offset] == r && pixels[offset + 1] == g &&
                    pixels[offset + 2] == b)
                    count++;
            }
            return count;
        }

        [Fact]
        public void Timeline_InvertedStage_NoBar_CaptionWarns()
        {
            var today = new DateTime(2026, 12, 14);
            var data = TimelineData();

            Assert.True(TimelinePng.HasInvertedPlanned(data.Stages[1]));
            Assert.True(TimelinePng.HasInvertedActual(data.Stages[2], today));
            Assert.False(TimelinePng.HasInvertedPlanned(data.Stages[0]));
            Assert.False(TimelinePng.HasInvertedActual(data.Stages[0], today));

            var caption = ClientProjectReportBuilder.TimelineCaption(data, today);
            Assert.Contains("بيانات تحتاج مراجعة", caption);
            Assert.Contains("2", caption);
            Assert.Contains("3", caption);

            var rendered = TimelinePng.RenderPixels(data, today)!.Value;
            // صفوف: أعلى 46 وارتفاع صف 44؛ المخطط الرمادي في
            // الشريط العلوي من الصف (y+6..18) والفعلي الأخضر
            // في السفلي (y+22..34)
            int RowTop(int row) => 46 + row * 44;
            Assert.True(CountColor(rendered.Pixels, rendered.Width,
                RowTop(0) + 8, RowTop(0) + 16, 189, 195, 199) > 0);
            // الصف الثاني المعكوس مخططًا: لا شريط رمادي مضلل
            Assert.Equal(0, CountColor(rendered.Pixels, rendered.Width,
                RowTop(1) + 8, RowTop(1) + 16, 189, 195, 199));
            // الصف الثالث مخططه سليم فيُرسم، وفعليه المعكوس لا يُرسم
            Assert.True(CountColor(rendered.Pixels, rendered.Width,
                RowTop(2) + 8, RowTop(2) + 16, 189, 195, 199) > 0);
            Assert.Equal(0, CountColor(rendered.Pixels, rendered.Width,
                RowTop(2) + 24, RowTop(2) + 32, 39, 174, 96));
        }

        [Fact]
        public void Timeline_AxisLabel_ClampedInsideEdge()
        {
            Assert.Equal(0, TimelinePng.AxisLabelX(0, 1200));
            Assert.Equal(573, TimelinePng.AxisLabelX(600, 1200));
            int last = TimelinePng.AxisLabelX(1200, 1200);
            Assert.True(last + 54 <= 1200);
            int atPlotEdge = TimelinePng.AxisLabelX(1170, 1200);
            Assert.True(atPlotEdge + 54 <= 1200);
        }
    }
}
