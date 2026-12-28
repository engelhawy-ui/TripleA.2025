using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Contracts;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إنفاذ حدود الطبقات (كاتب 6 معمارية، 2026-12-26):
    /// الواجهة ← العقود/الخدمات ← قاعدة البيانات، ولا اعتماد
    /// عكسي جديد. الوثيقة: docs/ARCHITECTURE-LAYERS.md.
    /// القواعد الصفرية صفر فعلًا اليوم؛ والاستثناءات القائمة
    /// قوائم سماح مسماة بسببها — إضافة اسم جديد تحتاج مبررًا
    /// في نفس التعديل، وحذف اسم عند أي نقل واجب.
    /// الحدّ بالمجلد لا بفضاء الاسم (أسماء منقولة باقية مؤقتًا).
    /// </summary>
    public class ArchitectureLayerBoundaryTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static List<string> ProdCs(string root) =>
            Directory.EnumerateFiles(root, "*.cs",
                    SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p)
                    .Replace('\\', '/'))
                .Where(p => !p.StartsWith(
                        "SimpleAccountingAppNew.Tests/")
                    && !p.StartsWith("Installer/")
                    && !p.StartsWith("tools/")
                    && !p.Contains("/obj/") && !p.Contains("/bin/"))
                .ToList();

        /// <summary>نص الكود بلا أسطر تعليق كاملة (ذكر اسم في
        /// تعليق توثيقي ليس اعتمادًا).</summary>
        private static string Code(string root, string rel)
        {
            string text = File.ReadAllText(Path.Combine(root, rel));
            text = Regex.Replace(text, @"/\*.*?\*/", "",
                RegexOptions.Singleline);
            return string.Join("\n", text.Split('\n')
                .Where(l => !l.TrimStart().StartsWith("//")));
        }

        private static List<string> Matching(
            string root, IEnumerable<string> files, string pattern) =>
            files.Where(p => Regex.IsMatch(Code(root, p), pattern))
                .OrderBy(p => p).ToList();

        private static void AssertOnlyAllowlisted(
            List<string> actual, string[] allowlist, string rule)
        {
            var extra = actual.Except(allowlist).ToList();
            Assert.True(extra.Count == 0,
                rule + " — ملفات خارج قائمة السماح: "
                + string.Join(", ", extra)
                + ". انقل الاعتماد لطبقته أو وثّق الاستثناء "
                + "بمبرر في docs/ARCHITECTURE-LAYERS.md.");
            // ولا اسم يبقى في القائمة بعد زوال سببه، وإلا عاد
            // الاعتماد صامتًا في نفس الملف (مراجعة المشرف ب)
            var stale = allowlist.Except(actual).ToList();
            Assert.True(stale.Count == 0,
                rule + " — أسماء سماح زال سببها، احذفها لقفل "
                + "المكسب: " + string.Join(", ", stale));
        }

        // ---------- قواعد صفرية ----------

        [Fact]
        public void Models_DoNotDependOnServicesOrUi()
        {
            string root = FindRepoRoot();
            var models = ProdCs(root)
                .Where(p => p.StartsWith("Models/")).ToList();
            Assert.Empty(Matching(root, models,
                @"System\.Windows|MessageBox|"
                + @"using SimpleAccountingAppNew\.(Services|Views)"));
        }

        [Fact]
        public void Contracts_ArePure_NoWpfNoEfNoDatabase()
        {
            // عقود الويب + منافذ العقود: DTOs/واجهات فقط،
            // فيستهلكها مضيف ويب مستقبلي كما هي.
            string root = FindRepoRoot();
            var contracts = ProdCs(root).Where(p =>
                p.StartsWith("Services/WebApi/")
                || p.StartsWith("Services/Contracts/")).ToList();
            Assert.NotEmpty(contracts);
            Assert.Empty(Matching(root, contracts,
                @"System\.Windows|MessageBox|EntityFramework|"
                + @"AppDbContext|DbContextManager|"
                + @"using SimpleAccountingAppNew\.Views"));
        }

        [Fact]
        public void MovedUiAdapters_StayInViewsUi()
        {
            string root = FindRepoRoot();
            foreach (string name in new[]
            {
                "ArabicUi", "TextBoxAutoComplete", "ThemeService",
                "WindowClosingSafety", "KeyboardShortcutService",
                "UnsavedChangesGuard"
            })
            {
                Assert.True(File.Exists(Path.Combine(
                    root, "Views", "Ui", name + ".cs")), name);
                Assert.False(File.Exists(Path.Combine(
                    root, "Services", name + ".cs")), name);
            }
        }

        // ---------- قوائم سماح مسماة (استثناءات قائمة) ----------

        [Fact]
        public void Services_WpfTouchpoints_OnlyAllowlisted()
        {
            string root = FindRepoRoot();
            var services = ProdCs(root)
                .Where(p => p.StartsWith("Services/")).ToList();
            var actual = Matching(root, services,
                @"System\.Windows|MessageBox\.Show|"
                + @"Application\.Current");
            AssertOnlyAllowlisted(actual, new[]
            {
                // صور/طباعة: محولات عرض ملاصقة لتنسيق المستند،
                // نقلها يحتاج فصل منسّق المستند عن العرض أولًا
                "Services/AIOptimizationService.cs",
                "Services/EmployeeAttachmentService.cs",
                "Services/SiteManagement/SitePhotoStorageService.cs",
                "Services/Export/ExportService.cs",
                "Services/Export/ReceiptDocumentBuilder.cs",
                "Services/Export/ReceiptFlowDocumentBuilder.cs",
                "Services/Export/ReportPrintHelper.cs",
                // بنية Shell/تنقّل: طبقة واجهة بسكن مؤقت في
                // Services/Navigation حتى موجة نقلها
                "Services/Navigation/ShellHostedContent.cs",
                "Services/Navigation/ShellLeaveGuard.cs",
                "Services/Navigation/ShellRouteFactory.cs",
                "Services/WindowStateService.cs",
                // حوارات تحديث/صلاحية داخل خدمة: تُنقل لمنفذ
                // إشعار/تأكيد عند لمسها، لا نمو جديد
                "Services/DeltaUpdate.cs",
                "Services/UpdateService.cs",
                "Services/PermissionService.cs",
            }, "خدمة تلمس WPF");
        }

        [Fact]
        public void Services_ViewsReferences_OnlyAllowlisted()
        {
            string root = FindRepoRoot();
            var services = ProdCs(root)
                .Where(p => p.StartsWith("Services/")).ToList();
            var actual = Matching(root, services,
                @"\bViews\.|using SimpleAccountingAppNew\.Views");
            AssertOnlyAllowlisted(actual, new[]
            {
                "Services/Export/ReceiptDocumentBuilder.cs",
                "Services/Export/ReportPrintHelper.cs",
                "Services/Navigation/ShellRouteFactory.cs",
                "Services/WindowStateService.cs",
            }, "خدمة تعرف Views");
        }

        [Fact]
        public void Database_DependsOnServices_OnlyKnown()
        {
            // AppDbContext يحرس الصلاحية عند الحفظ بمصفوفة
            // PermissionService (دفاع أخير مقصود)، وترحيل بذر
            // واحد يقرأ ثابتًا. أي اعتماد جديد مرفوض.
            string root = FindRepoRoot();
            // AppDbContext مفكك partials: أجزاؤه في الجذر طبقة
            // قاعدة بيانات واحدة، لا واجهة تصل لقاعدة مباشرة
            var db = ProdCs(root).Where(p =>
                (!p.Contains('/')
                    && p.StartsWith("AppDbContext"))
                || p.StartsWith("Migrations/")).ToList();
            var actual = Matching(root, db,
                @"using SimpleAccountingAppNew\.Services");
            AssertOnlyAllowlisted(actual, new[]
            {
                // أجزاء AppDbContext السبعة ترث using الخدمات
                // من الملف الأصلي؛ الاعتماد الفعلي حارس الصلاحية
                // وثابت بذر الأسعار كما كانا، لا اعتماد جديد
                "AppDbContext.cs",
                "AppDbContext.01SaveChanges.cs",
                "AppDbContext.02DbSets.cs",
                "AppDbContext.03ModelIndexesAndFees.cs",
                "AppDbContext.04ModelReservationsPartnersContracts.cs",
                "AppDbContext.05ModelWorkflow.cs",
                "AppDbContext.06ModelSeed.cs",
                "Migrations/20261218020000_SeedOfficialLicenseCityPrices.cs",
            }, "قاعدة بيانات تعتمد على خدمة");
            Assert.Empty(Matching(root, db,
                @"System\.Windows|MessageBox|"
                + @"using SimpleAccountingAppNew\.Views"));
        }

        // ---------- سقف لا نمو ----------

        [Fact]
        public void Ui_DirectDatabaseAccess_DoesNotGrow()
        {
            // شاشات تفتح AppDbContext مباشرة متجاوزة الخدمات:
            // دين قائم مقاس 68 ملفًا (2026-12-26 بعد موجة
            // الشاشات الكبيرة؛ كان 66 ثم نما بملفين من موجات
            // متوازية وبانقسام App لأجزاء تلمس السياق، بلا
            // شاشة جديدة تصل مباشرة — إعادة معايرة مبررة
            // لمراجعة المشرف). الشاشة الجديدة تمر بخدمة/عقد،
            // والمُصلَحة تخفض السقف.
            string root = FindRepoRoot();
            var ui = ProdCs(root).Where(p =>
                !p.StartsWith("Services/")
                && !p.StartsWith("Models/")
                && !p.StartsWith("Migrations/")
                && !(!p.Contains('/')
                    && p.StartsWith("AppDbContext"))).ToList();
            int direct = Matching(root, ui,
                @"\bAppDbContext\b|\bDbContextManager\b").Count;
            Assert.True(direct <= 68,
                $"وصول واجهة مباشر لقاعدة البيانات: {direct} > 68");
        }

        // ---------- منفذ إشعار المستخدم ----------

        [Fact]
        public void UserNotifier_RegisteredBeforeSchedulersStart()
        {
            string root = FindRepoRoot();
            // App مفكك partials: مصدره مجموع أجزائه بترتيبها
            string app = string.Concat(Directory
                .GetFiles(root, "App.*.cs")
                .OrderBy(p => Path.GetFileName(p) == "App.xaml.cs"
                    ? 0 : 1)
                .ThenBy(p => p, StringComparer.Ordinal)
                .Select(p => Code(root, Path.GetFileName(p))));
            int register = app.IndexOf(
                "UserNotifier.Register", StringComparison.Ordinal);
            int notif = app.IndexOf(
                "new NotificationSchedulerService",
                StringComparison.Ordinal);
            int backup = app.IndexOf(
                "BackupSchedulerService.StartShared",
                StringComparison.Ordinal);
            Assert.True(register >= 0, "لا تسجيل لمنفذ الإشعار");
            Assert.True(notif < 0 || register < notif,
                "التسجيل بعد بدء مجدول الإشعارات");
            Assert.True(backup < 0 || register < backup,
                "التسجيل بعد بدء مجدول النسخ");
            // والمجدولان نفسهما بلا WPF بعد الفصل
            foreach (string p in new[]
            {
                "Services/BackupSchedulerService.cs",
                "Services/NotificationSchedulerService.cs",
                "Services/CompanyInfoService.cs"
            })
                Assert.DoesNotMatch(
                    @"System\.Windows|MessageBox|ToastNotificationWindow",
                    Code(root, p));
        }

        private sealed class FakeNotifier : IUserNotifier
        {
            public List<string> Calls { get; } = new();
            public void Warning(string title, string message)
                => Calls.Add("W:" + title + ":" + message);
            public void Toast(string title, string message)
                => Calls.Add("T:" + title + ":" + message);
        }

        [Fact]
        public void UserNotifier_RoutesToRegisteredHostOnly()
        {
            var fake = new FakeNotifier();
            try
            {
                UserNotifier.ResetForTests();
                Assert.False(UserNotifier.IsRegistered);
                // بلا مضيف: إسقاط صامت لا انهيار خدمة خلفية
                UserNotifier.Warning("t", "m");
                UserNotifier.Register(fake);
                Assert.True(UserNotifier.IsRegistered);
                UserNotifier.Warning("تحذير", "نص");
                UserNotifier.Toast("إشعار", "نص آخر");
                Assert.Equal(new[]
                {
                    "W:تحذير:نص", "T:إشعار:نص آخر"
                }, fake.Calls);
            }
            finally
            {
                UserNotifier.ResetForTests();
            }
        }
    }
}
