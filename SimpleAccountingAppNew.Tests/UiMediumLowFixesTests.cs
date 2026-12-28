using System;
using System.Collections.Generic;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات إصلاحات الواجهات المتوسطة والمنخفضة: بوابة أزرار
    /// الحذف قبل التأكيد، تمييز الوجهة الحالية في شريط Shell،
    /// تدوير نسخ الإغلاق، تباين الرمادي، وملخص واتساب المجمّع.
    /// بيانات اصطناعية فقط، بلا قاعدة حقيقية.
    /// </summary>
    public class UiMediumLowFixesTests
    {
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

        // ===== بوابة أزرار الحذف =====

        [Theory]
        [InlineData(UserRole.Accountant)]
        [InlineData(UserRole.Employee)]
        [InlineData(UserRole.Viewer)]
        public void DeleteButton_GatedForRolesWithoutDelete(UserRole role)
        {
            Assert.True(PermissionService.ShouldGateDeleteButton(
                role, "حذف عميل", "DeleteClientButton"));
            Assert.True(PermissionService.ShouldGateDeleteButton(
                role, "🗑️", null));
        }

        [Theory]
        [InlineData(UserRole.Admin)]
        [InlineData(UserRole.Manager)]
        public void DeleteButton_NotGatedForAdminOrManager(UserRole role)
        {
            Assert.False(PermissionService.ShouldGateDeleteButton(
                role, "حذف عميل", "DeleteClientButton"));
        }

        [Fact]
        public void DeleteButton_LocalDraftExemptionsAndNonDelete()
        {
            // حذف بند مسودة محلية جزء من التعديل: لا يُبوَّب
            Assert.False(PermissionService.ShouldGateDeleteButton(
                UserRole.Accountant, "حذف", "DeleteInvoiceItemButton"));
            Assert.False(PermissionService.ShouldGateDeleteButton(
                UserRole.Employee, "حذف المحددة", "btnDeleteBrickOpening"));
            Assert.False(PermissionService.ShouldGateDeleteButton(
                UserRole.Accountant, "حذف", "DeleteTemplateStageButton"));
            // زر غير حذف لا يُمس، وغياب الجلسة لا يُبوَّب في الواجهة
            Assert.False(PermissionService.ShouldGateDeleteButton(
                UserRole.Viewer, "حفظ", "SaveButton"));
            Assert.False(PermissionService.ShouldGateDeleteButton(
                null, "حذف", "DeleteButton"));
            Assert.False(PermissionService.IsDeleteButtonContent(null));
            Assert.False(PermissionService.IsDeleteButtonContent("  "));
        }

        // ===== شريط Shell: الوجهة الحالية =====

        [Theory]
        [InlineData(ShellRoutes.Home)]
        [InlineData(ShellRoutes.Treasury)]
        [InlineData(ShellRoutes.ClientAccounts)]
        [InlineData(ShellRoutes.Notifications)]
        [InlineData(ShellRoutes.Settings)]
        public void ShellSidebar_ActiveRouteIsRegistryKey(string routeKey)
        {
            Assert.NotNull(ShellRouteRegistry.Find(routeKey));
            string sidebar = File.ReadAllText(Path.Combine(
                RepoRoot(), "Views", "Shell", "ShellSidebar.xaml.cs"));
            Assert.Contains("SetActiveRoute(string? routeKey)", sidebar);
            Assert.Contains("_activeRouteKey = routeKey;", sidebar);
            string shell = ReadPartialAware(
                RepoRoot(), "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains("Sidebar.SetActiveRoute(route.Key);", shell);
        }

        [Fact]
        public void ShellSidebar_UnknownRouteNoHighlight()
        {
            Assert.Null(ShellRouteRegistry.Find("about-window"));
            Assert.Null(ShellRouteRegistry.Find(null));
        }

        // ===== نسخ الإغلاق: التدوير =====

        [Theory]
        [InlineData("ExitBackup_20261215_120000.db", true)]
        [InlineData("ExitBackup_20261215_120000.db.enc", true)]
        [InlineData("backup_20261215_120000.db", true)]
        [InlineData("backup_20261215_120000.db.enc", true)]
        // يدوية/يومية/أمان لا تُمس أبدًا
        [InlineData("Backup_20261215_120000.db", false)]
        [InlineData("backup_يدوية.db", false)]
        [InlineData("DailyBackup_20261215.db", false)]
        [InlineData("AutoBackup_20261215_120000.db", false)]
        [InlineData("PreRestore_20261215_120000.db", false)]
        public void ExitBackupFileName_ExactPatternsOnly(string name, bool expected)
            => Assert.Equal(expected, BackupFileStore.IsExitBackupFileName(name));

        [Fact]
        public void CleanupExitBackups_KeepsNewestAndManual()
        {
            string dir = Path.Combine(
                Path.GetTempPath(), "triplea-exit-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    string path = Path.Combine(
                        dir, $"ExitBackup_2026121{i}_120000.db");
                    File.WriteAllText(path, "x");
                    File.SetLastWriteTime(path, new DateTime(2026, 12, 10 + i));
                }
                string legacy = Path.Combine(dir, "backup_20261201_120000.db");
                File.WriteAllText(legacy, "x");
                File.SetLastWriteTime(legacy, new DateTime(2026, 12, 1));
                // تاريخ مختلف عن القديمة عمدًا: اسمان يختلفان بحالة
                // الحروف فقط هما ملف واحد على نظام ملفات ويندوز
                // (غير حسّاس للحالة) فينهار التجهيز قبل التنظيف.
                string manual = Path.Combine(dir, "Backup_20261202_120000.db");
                File.WriteAllText(manual, "x");
                File.SetLastWriteTime(manual, new DateTime(2026, 12, 1));

                int deleted = BackupFileStore.CleanupExitBackups(dir, keep: 2);

                Assert.Equal(4, deleted);
                Assert.True(File.Exists(manual));
                Assert.False(File.Exists(legacy));
                Assert.Equal(3, Directory.GetFiles(dir).Length);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        // ===== تباين الرمادي =====

        private static double ContrastOnWhite(string hex)
        {
            double Channel(int i)
            {
                double c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            double lum = 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
            return 1.05 / (lum + 0.05);
        }

        [Theory]
        [InlineData("#566573")] // بديل #7F8C8D (كان 3.48:1)
        [InlineData("#5D6D7E")] // بديل #95A5A6 و#64748B
        [InlineData("#616161")] // بديل زر ثانوي #9E9E9E
        [InlineData("#595959")] // بديل Gray/#999999
        public void GrayText_ContrastAtLeast45(string hex)
            => Assert.True(ContrastOnWhite(hex) >= 4.5,
                $"{hex} contrast {ContrastOnWhite(hex):F2} < 4.5");

        // ===== ملخص واتساب المجمّع =====

        [Fact]
        public void WhatsAppSummary_AggregateWithoutNamesOrCodes()
        {
            var alerts = new List<SmartAlert>
            {
                new(SmartAlertKind.SupplierDebtAged, NotificationPriority.High,
                    "مديونية مورد تجريبي سري", "تفصيل", 5000m,
                    new DateTime(2026, 12, 20), "أقدم فاتورة"),
                new(SmartAlertKind.SupplierDebtAged, NotificationPriority.Medium,
                    "مديونية مورد آخر", "تفصيل", 3000m,
                    new DateTime(2026, 12, 18), "أقدم فاتورة")
            };

            string summary = SmartAlertsBuilder.BuildWhatsAppSummary(
                alerts, new DateTime(2026, 12, 15));

            Assert.Contains("مديونية موردين قديمة (2):", summary);
            Assert.Contains("العدد: 2", summary);
            Assert.Contains("الإجمالي: 8,000.00 ج.م", summary);
            // تاريخ في الماضي: أقدم تاريخ مرجعي لا «أقرب»
            Assert.Contains("أقدم تاريخ مرجعي (أقدم فاتورة): 2026-12-18", summary);
            Assert.Contains("منها عاجل: 1", summary);
            Assert.DoesNotContain("مورد تجريبي سري", summary);
            Assert.DoesNotContain("5,000.00", summary);
        }
    }
}
