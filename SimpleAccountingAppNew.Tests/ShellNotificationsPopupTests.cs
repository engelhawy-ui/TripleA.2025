using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// قائمة زر الإشعارات المنسدلة في ترويسة Shell: أحدث
    /// الإشعارات بعد فلترة صلاحية الدور، وضغطها يعلّم مقروءًا
    /// وينقّل للوجهة، و«عرض الكل» يفتح صفحة الإشعارات.
    /// </summary>
    public class ShellNotificationsPopupTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-notif-popup-" + Guid.NewGuid().ToString("N"));

        public ShellNotificationsPopupTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, "t.db")};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static Notification Seed(
            string title, string? entityType, int? entityId,
            DateTime createdAt) => new()
            {
                Title = title,
                Message = "نص " + title,
                Type = NotificationType.TransactionDelayed,
                Priority = NotificationPriority.Medium,
                CreatedAt = createdAt,
                RelatedEntityType = entityType,
                RelatedEntityId = entityId
            };

        [Fact]
        public void RecentForRole_FiltersByPermission_NewestFirst_Capped()
        {
            using var context = NewContext();
            var now = DateTime.Now;
            context.Notifications.AddRange(
                Seed("مالي", "Client", 3, now),
                Seed("موقع", "SiteProject", 5, now.AddMinutes(-1)),
                Seed("عام", null, null, now.AddMinutes(-2)),
                Seed("أقدم", null, null, now.AddMinutes(-3)));
            context.SaveChanges();

            var service = new NotificationService(context);
            var employee = service.GetRecentForRole(
                UserRole.Employee, take: 2);

            Assert.Equal(2, employee.Count);
            Assert.Equal("موقع", employee[0].Title);
            Assert.Equal("عام", employee[1].Title);
            Assert.DoesNotContain(employee, n => n.Title == "مالي");

            var manager = service.GetRecentForRole(
                UserRole.Manager, take: 10);
            Assert.Equal("مالي", manager[0].Title);
            Assert.Equal(4, manager.Count);
        }

        [Fact]
        public void Popup_WiredInShellHeader()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(
                root, "Views", "Shell", "ShellWindow.xaml"));
            string code = ReadPartialAware(
                root, "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains("NotificationsPopup", xaml);
            Assert.Contains("عرض كل الإشعارات", code);
            Assert.Contains("لا إشعارات بعد", code);
            Assert.Contains("GetRecentForRole(role, 10)", code);
            Assert.Contains("MarkAsRead(id)", code);
            Assert.Contains(
                "NavigateRouteAsync(ShellRoutes.Notifications)", code);
            Assert.Contains("Key.Escape && NotificationsPopup.IsOpen",
                code);
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
