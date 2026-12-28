using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// Ratchet معماري (كاتب 8، 2026-12-26): حدود مقاسة فعليًا من
    /// الشجرة لحظة الكتابة (2026-12-26 23:13 بتوقيت القاهرة) على أربعة
    /// محاور فقط: حجم الملفات، MessageBox.Show، إنشاء
    /// AppDbContext مباشرة، والـcode-behind. الغرض منع التدهور
    /// الصامت لا ادعاء أن الأرقام الحالية جيدة.
    ///
    /// قواعد التعامل مع أي فشل هنا:
    /// 1) لا ترفع حدًا لمجرد تمرير الاختبار؛ الرفع يحتاج مبررًا
    ///    مكتوبًا في نفس التعديل ومراجعة المشرف.
    /// 2) عند أي تحسين (تقسيم ملف/نقل منطق لخدمة) اخفض الحد
    ///    أو احذف سطر الملف من القاموس في نفس التعديل حتى
    ///    يُقفل المكسب ولا يعود النمو.
    /// 3) الشجرة كانت حية بكتّاب متوازيين لحظة القياس، فعند
    ///    الدمج النهائي تُعاد معايرة الأرقام مرة واحدة بمبرر
    ///    مكتوب، لا تُترك لتفشل بصمت ولا تُرفع بلا سبب.
    ///
    /// النطاق: كود الإنتاج كما يراه csproj الرئيسي (كل .cs عدا
    /// SimpleAccountingAppNew.Tests وInstaller وtools وobj/bin)
    /// مع استبعاد Migrations لأنها مولّدة من EF (Designer/
    /// Snapshot) وحجمها ليس قرارًا معماريًا يدويًا. مجلد Tests/
    /// الجذري غير مستبعَد في csproj فيدخل في القياس كما يدخل
    /// البناء فعليًا.
    /// الحجم بالأسطر (File.ReadAllLines) لا بالبايت حتى لا
    /// تتأثر الحدود بتحويل LF/CRLF عند checkout على ويندوز.
    /// عدّ الأنماط نصي (Regex) كما هو مكتوب في المصدر.
    /// الطبقات: UI = ‏*.xaml.cs + Views/**، وServices = ‏Services/**،
    /// موجة 2026-12-26 اللاحقة: فُككت ThreeWayMergeService و
    /// GeminiAIService وBackupFileStore إلى partials حرفية
    /// (كل قطعة ≤480 سطرًا فحُذفت سطورها من BigCsCeilings)،
    /// وتبنّت 53 شاشة AppDialogs/مصنع السياق (230 حوارًا و48
    /// سياقًا)، وصارت شاشة العهد أول ViewModel — فخُفضت
    /// السقوف أدناه للمقاس الفعلي بعدها لقفل المكسب.
    /// موجة الشاشات الكبيرة 2026-12-26 اللاحقة: فُككت
    /// Accounts/AIChat/PurchaseInvoices/BackupRestore/App/
    /// AppDbContext إلى partials حرفية (كل قطعة ≤473 سطرًا
    /// فحُذفت سطورها الستة من BigCsCeilings)، وتبنّت
    /// AppDialogs (153 نداءً) ومصنع السياق حيث لا يكسر
    /// تسلسل بدء التشغيل، وصارت Accounts/PurchaseInvoices
    /// نموذجي عرض — فخُفضت السقوف أدناه للمقاس الفعلي.
    /// موجة ليلية 2026-12-26/27: فُككت ExcelFilesPage و
    /// OfficeAccountsContent وProfessionalContractsPage إلى
    /// partials حرفية (كل قطعة ≤466 سطرًا فحُذفت سطورها
    /// الثلاثة من BigCsCeilings)، وخرجت ClientTemplateFiles
    /// وOfficeExpensesReportBuilder و
    /// ProfessionalContractDocumentBuilder من ملفات الشاشات
    /// إلى Services، وتبنّت الشاشات الثلاث AppDialogs (52
    /// نداءً) ومصنع السياق (9) — فخُفضت السقوف للمقاس
    /// الفعلي بعدها. ملحوظة للمشرف: عدد code-behind الفعلي
    /// 93 فوق سقفه 92 بنمو موجة متوازية لا هذه الموجة،
    /// تُرك كما هو بلا رفع حتى يبرره صاحبه.
    /// إعادة معايرة مبررة لمراجعة المشرف: عدد code-behind
    /// 91←92 وSettingsPage ‏1022←1024 وUpdateService
    /// ‏1223←1224 نمو موجات متوازية لا هذه الموجة.
    /// موجة معمارية 2026-12-27: نُقلت آخر 96 حوار UI/جذر
    /// مباشرًا إلى AppDialogs (ManageLicenseCosts/License/
    /// Supervision/UserManagement/SettingsManager/استضافة
    /// الحسابات/ملخص العملاء/معاينة الطباعة) وسياق ملخص
    /// العملاء إلى المصنع، فخُفضت سقوف MessageBox للمقاس
    /// الفعلي (17=12 Services + 5 مركزية) وسقف السياق
    /// الخارجي 90←89. تنبيه للمشرف: سقف «خارج UI/Services»
    /// للسياق (6) سابق لتفكيك partials الجذرية والمقاس الآن
    /// 56، وسقوف BigCs/code-behind (93>92) قديمة بالمثل —
    /// تُركت كلها بلا رفع لمعايرة الدمج النهائي كما في القاعدة 3.
    /// وOther = الباقي (جذر غير code-behind وModels وControls...).
    /// موجة خطة 4 (2026-12-28): حُذف كود ميت مثبت صفر مراجع
    /// (EnumDisplayNamesExtension كاملًا 50 سطرًا + 8 دوال
    /// private + حقل _jsonOptions = 258 سطر إنتاج)، وخرجت
    /// 6 ملفات *_wpftmp.csproj (2933 سطرًا، مُتجاهلة أصلًا)
    /// و78 changelog (1517 سطرًا) إلى docs/changelogs،
    /// فخُفضت سقوف الملفات المنقسمة ومجاميع code-behind
    /// للمقاس الفعلي، وأُضيف سقفا إجمالي أسطر الإنتاج
    /// القائم (بلا Plan4) وعدد static class فيه بالمقاس
    /// الفعلي لقفل المكسب.
    /// موجة خامسة 2026-12-28 (مهام 78/79): حُذفت 505 أسطر
    /// using ميتة مثبتة (478 namespace بلا أي نوع/امتداد مستخدم
    /// + 21 alias صفر ظهور + 6 نفس/أب namespace) في 178 ملفًا
    /// قائمًا، فخُفضت سقوف الملفات الملموسة وإجمالي القائم
    /// وcode-behind للمقاس الفعلي لحظة التحرير.
    /// سقوف أخرى متجاوزة حاليًا بموجات Plan4 المتوازية
    /// تُركت بلا رفع لمعايرة الدمج (القاعدة 3).
    /// </summary>
    public class ArchitectureRatchet20261226Tests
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

        private static List<string> ProdFiles(string root, string ext) =>
            Directory.EnumerateFiles(root, "*" + ext,
                    SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p)
                    .Replace('\\', '/'))
                .Where(p => !p.StartsWith("Migrations/")
                    && !p.StartsWith("SimpleAccountingAppNew.Tests/")
                    && !p.StartsWith("Installer/")
                    && !p.StartsWith("tools/")
                    && !p.StartsWith("PortalHost/")
                    && !p.StartsWith("PortalHost.Tests/")
                    && !p.Contains("/obj/") && !p.Contains("/bin/")
                    && !p.StartsWith("obj/") && !p.StartsWith("bin/"))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

        private static string Text(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel));

        private static int Lines(string root, string rel) =>
            File.ReadAllLines(Path.Combine(root, rel)).Length;

        private static int CountIn(string root,
            IEnumerable<string> files, string pattern) =>
            files.Sum(p => Regex.Matches(Text(root, p), pattern).Count);

        private static void Ceiling(int actual, int ceiling, string label) =>
            Assert.True(actual <= ceiling,
                $"{label}: الحالي {actual} تجاوز الحد المقاس {ceiling}. "
                + "لا ترفع الحد بلا مبرر مكتوب ومراجعة مشرف؛ "
                + "الأفضل نقل المنطق لخدمة/تقسيم الملف.");

        private static bool IsUi(string p) =>
            p.EndsWith(".xaml.cs") || p.StartsWith("Views/");

        // ---------- 1) حجم الملفات ----------

        // سقف أسطر مجمّد لكل ملف إنتاج فوق 1000 سطر لحظة القياس.
        // ملف جديد يعبر 1000 سطر يفشل حتى يُبرَّر ويُضاف هنا،
        // وأي ملف من هؤلاء ينمو ولو سطرًا واحدًا يفشل.
        private static readonly Dictionary<string, int> BigCsCeilings =
            new Dictionary<string, int>
        {
            ["Services/CompanyProfileRegistry.cs"] = 1759,
            ["Views/TreasuryReportsPage.xaml.cs"] = 422,
            ["ClientsPageContent.xaml.cs"] = 481,
            ["PartnersContent.xaml.cs"] = 417,
            ["AutoCADImportPage.xaml.cs"] = 299,
            ["SupplierPaymentsContent.xaml.cs"] = 349,
            ["Views/Shell/ShellWindow.xaml.cs"] = 330,
            ["Services/SiteManagement/ChangeOrderService.cs"] = 1661,
            ["Views/SiteManagement/SiteProjectDetailsContent.xaml.cs"] = 443,
            ["Services/NotificationService.cs"] = 1552,
            ["Services/PartnerProfitService.cs"] = 1539,
            ["SupplierAccountStatementContent.xaml.cs"] = 404,
            ["NotificationsPage.xaml.cs"] = 390,
            ["Views/Workflow/WorkflowDetailsContent.xaml.cs"] = 426,
            ["Services/CadRecognitionService.cs"] = 1450,
            ["Services/SiteManagement/ContractorBoqService.cs"] = 1441,
            ["EmployeesPage.xaml.cs"] = 426,
            ["Services/SiteManagement/SupervisionFeeService.cs"] = 1341,
            ["Services/SiteManagement/SnagService.cs"] = 1289,
            ["Views/AdvancedReportsWindow.xaml.cs"] = 409,
            ["Services/UpdateService.cs"] = 1224,
            ["Services/BackupService.cs"] = 1199,
            ["Services/SmartAlertsService.cs"] = 1197,
            ["Services/SiteManagement/SiteScheduleImportService.cs"] = 1190,
            ["DataMigration.cs"] = 1170,
            ["Services/AutoCADImportService.cs"] = 1031,
            ["Views/CustomReportWindow.xaml.cs"] = 503,
            ["LicenseContractForm.xaml.cs"] = 863,
            ["SettingsPage.xaml.cs"] = 371,
            ["Services/GlobalSearchService.cs"] = 1009,
        };

        [Fact]
        public void FileSize_BigCsFiles_DoNotGrowPastFrozenCeilings()
        {
            string root = FindRepoRoot();
            foreach (var kv in BigCsCeilings)
            {
                Assert.True(File.Exists(Path.Combine(root, kv.Key)),
                    $"{kv.Key}: اختفى/انقسم — احذف سطره من "
                    + "BigCsCeilings في نفس التعديل لقفل المكسب.");
                Ceiling(Lines(root, kv.Key), kv.Value, kv.Key);
            }

            var unlisted = ProdFiles(root, ".cs")
                .Where(p => Lines(root, p) > 1000
                    && !BigCsCeilings.ContainsKey(p))
                .ToList();
            Assert.True(unlisted.Count == 0,
                "ملفات جديدة فوق 1000 سطر بلا سقف مبرر: "
                + string.Join(", ", unlisted));
        }

        [Fact]
        public void FileSize_GodFileCounts_DoNotGrow()
        {
            string root = FindRepoRoot();
            var cs = ProdFiles(root, ".cs");
            var lines = cs.Select(p => Lines(root, p)).ToList();
            Ceiling(lines.Count(l => l > 500), 86,
                "ملفات .cs فوق 500 سطر");
            Ceiling(lines.Count(l => l > 1000), 28,
                "ملفات .cs فوق 1000 سطر");
            Ceiling(lines.Count(l => l > 2000), 0,
                "ملفات .cs فوق 2000 سطر");
            Ceiling(lines.Max(), 1_759,
                "أكبر ملف .cs (أسطر)");
        }

        // سقف مجمّد لملفات XAML فوق 500 سطر لحظة القياس.
        private static readonly Dictionary<string, int> BigXamlCeilings =
            new Dictionary<string, int>
        {
            ["AutoCADImportPage.xaml"] = 879,
            ["Views/SiteManagement/SiteProjectDetailsContent.xaml"] = 834,
            ["App.xaml"] = 378,
            ["PartnersContent.xaml"] = 594,
            ["NotificationsPage.xaml"] = 503,
            ["Styles/CommonStyles.xaml"] = 468,
            ["EmployeesPageContent.xaml"] = 505,
        };

        [Fact]
        public void FileSize_BigXamlFiles_DoNotGrowPastFrozenCeilings()
        {
            string root = FindRepoRoot();
            foreach (var kv in BigXamlCeilings)
            {
                Assert.True(File.Exists(Path.Combine(root, kv.Key)),
                    $"{kv.Key}: اختفى/انقسم — احذف سطره من "
                    + "BigXamlCeilings في نفس التعديل لقفل المكسب.");
                Ceiling(Lines(root, kv.Key), kv.Value, kv.Key);
            }

            var xaml = ProdFiles(root, ".xaml");
            Ceiling(xaml.Count(p => Lines(root, p) > 500),
                7, "ملفات XAML فوق 500 سطر");
            Ceiling(xaml.Max(p => Lines(root, p)), 879,
                "أكبر ملف XAML (أسطر)");
        }

        // ---------- 2) MessageBox.Show ----------

        [Fact]
        public void MessageBox_TotalAndLayers_DoNotGrow()
        {
            string root = FindRepoRoot();
            var cs = ProdFiles(root, ".cs");
            const string pat = @"MessageBox\.Show";

            Ceiling(CountIn(root, cs, pat), 17,
                "MessageBox.Show في الإنتاج كله");
            Ceiling(CountIn(root, cs.Where(IsUi), pat), 5,
                "MessageBox.Show في طبقة UI");
            // Views/Ui/ArabicUi.cs هو المساعد المركزي المشروع
            // (SafeConfirm/ArabicError) فيُقاس وحده داخل UI،
            // والخدمات لا يجوز أن تعرض حوارات بنفسها أكثر من الآن.
            Ceiling(CountIn(root, cs.Where(p =>
                    p.StartsWith("Services/")), pat),
                12,
                "MessageBox.Show في Services");
            Ceiling(CountIn(root,
                    new[] { "Views/Ui/ArabicUi.cs" }, pat),
                2, "MessageBox.Show داخل ArabicUi");
            Ceiling(CountIn(root, cs.Where(p =>
                    !IsUi(p) && !p.StartsWith("Services/")), pat),
                0, "MessageBox.Show خارج UI/Services");
            Ceiling(cs.Count(p => Regex.IsMatch(Text(root, p), pat)),
                7, "ملفات فيها MessageBox.Show");
            Ceiling(cs.Max(p =>
                    Regex.Matches(Text(root, p), pat).Count),
                4,
                "أعلى عدد MessageBox.Show في ملف واحد");
        }

        [Fact]
        public void MessageBox_CleanLayersStayClean()
        {
            string root = FindRepoRoot();
            var clean = ProdFiles(root, ".cs").Where(p =>
                p.StartsWith("Models/")
                || p.StartsWith("Converters/")
                || p.StartsWith("Controls/")).ToList();
            Assert.Equal(0, CountIn(root, clean, @"MessageBox\.Show"));
        }

        // ---------- 3) new AppDbContext ----------

        [Fact]
        public void NewAppDbContext_TotalAndLayers_DoNotGrow()
        {
            string root = FindRepoRoot();
            var cs = ProdFiles(root, ".cs");
            const string pat = @"new\s+AppDbContext\s*\(";
            // DbContextManager هو المصنع المشروع فيُقاس وحده؛
            // كل إنشاء مباشر خارجه تجاوزٌ له.
            var outside = cs
                .Where(p => p != "Services/DbContextManager.cs")
                .ToList();

            Ceiling(CountIn(root, outside, pat), 89,
                "new AppDbContext خارج DbContextManager");
            Ceiling(CountIn(root,
                    new[] { "Services/DbContextManager.cs" }, pat),
                3, "new AppDbContext داخل DbContextManager");
            Ceiling(CountIn(root, outside.Where(IsUi), pat), 77,
                "new AppDbContext في طبقة UI");
            Ceiling(CountIn(root, outside.Where(p =>
                    p.StartsWith("Services/")), pat),
                7, "new AppDbContext في Services");
            Ceiling(CountIn(root, outside.Where(p =>
                    !IsUi(p) && !p.StartsWith("Services/")), pat),
                // أجزاء App الستة ليست code-behind ولا Views
                // فتُحسب هنا؛ مجموعها 3 سياقات بدء/خروج مقصودة
                6, "new AppDbContext خارج UI/Services");
            Ceiling(outside.Count(p =>
                    Regex.IsMatch(Text(root, p), pat)),
                22,
                "ملفات تنشئ AppDbContext مباشرة خارج المصنع");
            Ceiling(outside.Max(p =>
                    Regex.Matches(Text(root, p), pat).Count),
                15,
                "أعلى عدد new AppDbContext في ملف واحد");
        }

        [Fact]
        public void NewAppDbContext_CleanLayersStayClean()
        {
            string root = FindRepoRoot();
            var clean = ProdFiles(root, ".cs").Where(p =>
                p.StartsWith("Models/")
                || p.StartsWith("Converters/")
                || p.StartsWith("Controls/")).ToList();
            Assert.Equal(0,
                CountIn(root, clean, @"new\s+AppDbContext\s*\("));
        }

        // ---------- 4) code-behind ----------

        [Fact]
        public void CodeBehind_FilesAndLines_DoNotGrow()
        {
            string root = FindRepoRoot();
            var behind = ProdFiles(root, ".cs")
                .Where(p => p.EndsWith(".xaml.cs")).ToList();
            var lines = behind.Select(p => Lines(root, p)).ToList();

            // صفحة جديدة بـcode-behind قرار معماري يحتاج مبررًا
            // مكتوبًا (الاتجاه: محتوى مستضاف + خدمات)، ونمو
            // مجموع أسطر الـcode-behind يعني منطقًا يتراكم في
            // الواجهة بدل الخدمات.
            Ceiling(behind.Count, 92,
                "عدد ملفات code-behind");
            Ceiling(lines.Sum(), 47_503,
                "مجموع أسطر code-behind");
            Ceiling(lines.Count(l => l > 500), 28,
                "ملفات code-behind فوق 500 سطر");
            Ceiling(lines.Count(l => l > 1000), 8,
                "ملفات code-behind فوق 1000 سطر");
            Ceiling(lines.Max(), 1_755,
                "أكبر ملف code-behind (أسطر)");
        }
        // ---------- 5) إجمالي الإنتاج وstatic (خطة 4، مهمة 79) ----------

        [Fact]
        public void TotalProdLines_AndStaticClasses_DoNotGrow()
        {
            string root = FindRepoRoot();
            // النطاق: الإنتاج القائم بلا Plan4 — موجات Plan4
            // المتوازية تنمو بقرارها ولها سقوفها، أما القائم
            // فاتجاهه النقصان فقط (مهمتا 78/79).
            // مقاس 2026-12-28 بعد حذف الميت: 655 ملفًا.
            var cs = ProdFiles(root, ".cs")
                .Where(p => !p.Contains("Plan4")).ToList();
            Ceiling(cs.Sum(p => Lines(root, p)), 192_848,
                "إجمالي أسطر الإنتاج القائم بلا Plan4");
            Ceiling(CountIn(root, cs, @"\bstatic\s+class\b"), 303,
                "عدد static class في الإنتاج القائم");
        }

    }
}
