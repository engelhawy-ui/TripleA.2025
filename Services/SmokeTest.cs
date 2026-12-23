using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Resources;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// فحص دخان معزول (بوابة جودة قبل الإصدار): يُشغَّل بوضع
    /// --smoke-test &lt;مجلد&gt; من tools/smoke-test.ps1 قبل أن
    /// يلمس البرنامج الإعدادات أو قاعدة البيانات الحقيقية أو
    /// المزامنة. ينشئ قاعدة جديدة كليًا داخل المجلد المعطى،
    /// يطبق الترحيلات، ينشئ مديرًا أول ويتحقق من تسجيل دخوله،
    /// ويتأكد أن موارد XAML للصفحات الأساسية موجودة في التجميع
    /// (غيابها يعني انهيارًا عند فتح الصفحة). لا يفتح الصفحات
    /// نفسها لأن منشئاتها تقرأ القاعدة الحقيقية والإعدادات.
    /// النتيجة تُكتب smoke-result.txt داخل المجلد، وكود خروج
    /// العملية 0 عند النجاح و1 عند الفشل.
    /// </summary>
    public static class SmokeTest
    {
        public const string Argument = "--smoke-test";
        public const string ResultFileName = "smoke-result.txt";

        /// <summary>الصفحات الأساسية التي يجب أن توجد مواردها.</summary>
        internal static readonly string[] CorePageResources =
        {
            "loginpage.baml",
            "homepage.baml",
            "clientspage.baml",
            "settingspage.baml",
            "views/mergeconflictswindow.baml",
            "views/sitemanagement/changeorderwindow.baml",
        };

        public static bool IsSmokeTest(string[] args) =>
            args.Length > 1 && args[1] == Argument;

        public static int Run(string[] args)
        {
            string workDir = args.Length > 2 && !string.IsNullOrWhiteSpace(args[2])
                ? args[2]
                : Path.Combine(Path.GetTempPath(),
                    "triplea-smoke-" + Guid.NewGuid().ToString("N"));
            var lines = new List<string>();
            bool ok = true;
            void Check(string name, bool passed, string detail = "")
            {
                lines.Add((passed ? "PASS " : "FAIL ") + name
                    + (string.IsNullOrEmpty(detail) ? "" : " — " + detail));
                if (!passed) ok = false;
            }

            try
            {
                Directory.CreateDirectory(workDir);
                string dbPath = Path.Combine(workDir, "smoke.db");
                if (File.Exists(dbPath)) File.Delete(dbPath);

                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(SqliteConnectionStrings.ReadWriteNoPooling(dbPath))
                    .Options;
                using (var context = new AppDbContext(options))
                {
                    context.Database.Migrate();
                    Check("fresh database created and migrated",
                        File.Exists(dbPath) && new FileInfo(dbPath).Length > 0);
                    Check("no pending migrations",
                        !context.Database.GetPendingMigrations().Any());

                    const string password = "Smoke-Test-123";
                    var result = FirstRunAdminService.ApplyFirstRunAdmin(
                        context, "smokeadmin", PasswordHasher.HashPassword(password));
                    Check("first admin created",
                        result == FirstRunAdminResult.Created, result.ToString());

                    var admin = context.Users.SingleOrDefault(
                        u => u.Username == "smokeadmin");
                    // بيانات تجريبية معزولة فقط لفتح تبويب أوامر
                    // التغيير في دخان الواجهة (بند 7): عميل ومشروع
                    // موقع ومرحلة وأمر مقترح — لا بيانات حية أبدًا،
                    // والقاعدة كلها داخل مجلد الدخان المعطى.
                    var trialClient = new Client
                    {
                        ClientCode = "C-SMOKE",
                        OwnerName = "عميل تجريبي للدخان",
                        PieceNumber = "1",
                        PhoneNumber = "01000000000"
                    };
                    context.Clients.Add(trialClient);
                    var trialType = new SiteProjectType
                    {
                        TypeName = "سكني تجريبي"
                    };
                    context.SiteProjectTypes.Add(trialType);
                    context.SaveChanges();
                    var trialProject = new SiteProject
                    {
                        ProjectCode = "P-SMOKE",
                        ProjectName = "مشروع تجريبي للدخان",
                        ClientId = trialClient.ID,
                        SiteAddress = "عنوان تجريبي",
                        ProjectTypeId = trialType.Id,
                        Status = "قيد التنفيذ"
                    };
                    context.SiteProjects.Add(trialProject);
                    context.SaveChanges();
                    var trialStage = new SiteProjectStage
                    {
                        ProjectId = trialProject.Id,
                        StageName = "الخرسانات",
                        SortOrder = 1,
                        Status = "قيد التنفيذ",
                        EstimatedBudget = 1000000m
                    };
                    context.SiteProjectStages.Add(trialStage);
                    context.SaveChanges();
                    var trialActor = new ChangeOrderActor(
                        admin?.Id, "smokeadmin", UserRole.Admin);
                    var trialService = new ChangeOrderService(context);
                    var trialOrder = trialService.CreateDraftAsync(
                        new ChangeOrderInput
                        {
                            ProjectId = trialProject.Id,
                            StageId = trialStage.Id,
                            Title = "أمر تغيير تجريبي للدخان",
                            Description = "بيانات تجريبية لفحص الواجهة فقط",
                            DurationEffectDays = 3,
                            ProposalExpiresAt =
                                DateTime.Today.AddDays(14),
                            FeeKind = ChangeOrderFeeKinds.None,
                            Lines = new List<ChangeOrderLineInput>
                            {
                                new()
                                {
                                    Description = "بند تجريبي",
                                    Unit = "م3",
                                    Quantity = 2m,
                                    UnitPrice = 5000m,
                                    PriceSource = "سعر تجريبي"
                                }
                            }
                        }, trialActor).GetAwaiter().GetResult();
                    trialService.IssueAsync(
                        trialOrder.Id, trialActor, "مكتب تجريبي")
                        .GetAwaiter().GetResult();
                    Check("trial change order seeded",
                        context.ChangeOrders.Any(o =>
                            o.Id == trialOrder.Id
                            && o.State == ChangeOrderStates.Proposed));

                    Check("login credentials verify",
                        admin != null && admin.IsActive
                        && admin.Role == UserRole.Admin
                        && PasswordHasher.VerifyPassword(password, admin.PasswordHash)
                        && !PasswordHasher.VerifyPassword("wrong-password", admin.PasswordHash));
                }

                var resources = GetEmbeddedResourceKeys();
                foreach (string page in CorePageResources)
                {
                    Check("core page resource present: " + page,
                        resources.Any(r => r.EndsWith(page, StringComparison.Ordinal)));
                }
            }
            catch (Exception ex)
            {
                Check("smoke run completed without exception", false,
                    ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add(ok ? "SMOKE OK" : "SMOKE FAILED");
            try
            {
                Directory.CreateDirectory(workDir);
                File.WriteAllLines(Path.Combine(workDir, ResultFileName), lines);
            }
            catch { /* كود الخروج هو الحكم إن تعذرت الكتابة */ }
            return ok ? 0 : 1;
        }

        internal static List<string> GetEmbeddedResourceKeys()
        {
            var assembly = typeof(SmokeTest).Assembly;
            var keys = new List<string>();
            foreach (string name in assembly.GetManifestResourceNames())
            {
                keys.Add(name.Replace('\\', '/').ToLowerInvariant());
                if (!name.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase)) continue;
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream == null) continue;
                using var reader = new ResourceReader(stream);
                foreach (System.Collections.DictionaryEntry entry in reader)
                    if (entry.Key is string key) keys.Add(key.Replace('\\', '/').ToLowerInvariant());
            }
            return keys;
        }
    }
}
