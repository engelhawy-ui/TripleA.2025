using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 39 موجة ثالثة: ربط RecordAccessPolicy
    /// ببقية خدمات المواقع/التقارير/الإدارة/الإعدادات وبقية
    /// نقاط الاتحاد والحسابات، باختبار رفض مشاهد لكل مديول
    /// ورفض مديول معطّل لمدير يملك الصلاحية. ومهمة 40:
    /// الأسس المفككة من الشركة الحالية المسجلة فوق
    /// الإعدادات، وحسم الشركات اليتيمة بلا اعتماد صامت
    /// وبلا كتابة سجل. بيانات مصطنعة وقاعدة ذاكرة ومسارات
    /// مؤقتة فقط؛ لا بناء ولا قاعدة حقيقية في هذه الموجة.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Tasks39_40Wave3Tests
    {
        private static AppDbContext NewContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private static async Task AsRole(
            UserRole role, Func<Task> body)
        {
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Id = 99,
                    Username = "مستخدم تجريبي",
                    Role = role,
                    PasswordHash = "x"
                };
                await body();
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(
                Path.Combine(new[] { dir!.FullName }.Concat(parts)
                    .ToArray()));
        }

        // ---------- 39: رفض مشاهد لكل مديول ----------

        [Fact]
        public async Task RecordGate_ViewerDeniedPerModuleWave3()
        {
            using var context = NewContext();
            var viewerActor = new OfficeActor(
                99, "مشاهد تجريبي", UserRole.Viewer);

            // مواقع: فاعل صريح (أمر تغيير/مستخلص/تسليم)
            // وخدمات جلسة (مصروف/مرفق/أتعاب)
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new ChangeOrderService(context)
                    .CreateDraftAsync(new ChangeOrderInput(),
                        new ChangeOrderActor(
                            99, "مشاهد", UserRole.Viewer)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new ContractorBoqService(context)
                    .CreateAgreementAsync(
                        new ContractorAgreementInput(),
                        new BoqActor(99, "مشاهد", UserRole.Viewer)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new SnagService(context).CreateAsync(
                    new SnagInput(),
                    new SnagActor(99, "مشاهد", UserRole.Viewer)));

            // حسابات: عروض موردين بفاعل صريح
            Assert.Throws<UnauthorizedAccessException>(() =>
                new SupplierQuoteService(context).ListRequests(
                    viewerActor));

            // إدارة: مستندات انتهاء بفاعل صريح
            Assert.Throws<UnauthorizedAccessException>(() =>
                new DocumentExpiryService(context).Create(
                    viewerActor,
                    new DocumentExpiryInput(
                        "رخصة تجريبية",
                        DocumentExpiryKinds.OfficeLicense,
                        null, null, null, null, null, null, 30,
                        null, null)));

            await AsRole(UserRole.Viewer, async () =>
            {
                // مواقع بجلسة
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteProjectExpenseService(context)
                        .CreateExpenseAsync(new SiteProjectExpense()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteAttachmentService(context)
                        .AddAttachmentAsync(
                            new SiteAttachment
                            {
                                ProjectId = 1,
                                FileName = "تجريبي.pdf"
                            },
                            Array.Empty<byte>()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SupervisionFeeService(context)
                        .SaveFeeItemsAsync(
                            new ProfessionalSupervisionContract(),
                            Array.Empty<SupervisionFeeItemEdit>()));

                // تقارير: تدقيق بلا ViewExportAudit
                Assert.Throws<RecordAccessDeniedException>(() =>
                    AuditTrailQueryService.Query(context));

                // إدارة: مرفقات موظفين بلا صلاحيتها
                Assert.Throws<UnauthorizedAccessException>(() =>
                    EmployeeAttachmentService.ListForEmployee(
                        context, 1));

                // حسابات: إدخال مسودة شهرية بلا Create
                Assert.Throws<UnauthorizedAccessException>(() =>
                    MonthlyDraftService.ApplyDraft(
                        context, Array.Empty<MonthlyDraftRow>(),
                        MonthlyDraftKind.ExpenseRepeat,
                        null, 99, "مشاهد تجريبي"));

                // اتحاد خطة 4: نقطة القسم الموحدة
                Assert.Throws<UnauthorizedAccessException>(() =>
                    OwnersSectionAccess.Require(
                        OwnersSectionAction.Edit));

                // إعدادات: إنشاء شركة بلا ManageSettings
                string dir = Path.Combine(Path.GetTempPath(),
                    "triplea-39-40-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var workspace = new CompanyWorkspaceService(
                        new CompanyProfileRegistry(Path.Combine(
                            dir, "company-profiles.json")),
                        new FakeSettings(),
                        liveDatabasePath: () =>
                            Path.Combine(dir, "database.db"));
                    Assert.Throws<RecordAccessDeniedException>(
                        () => workspace.CreateCompany(
                            "شركة تجريبية",
                            Path.Combine(dir, "company")));
                    Assert.Throws<RecordAccessDeniedException>(
                        () => workspace.SwitchTo("شركة تجريبية"));

                    // أسعار خامات: عقد false القائم يبقى
                    var priceBook = new PriceBookService(
                        Path.Combine(dir, "price-book.json"),
                        seedFromQuantitySettings: false);
                    Assert.False(priceBook.SetPrice(
                        "steel", 100d, "حديد", "طن"));
                }
                finally
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch { }
                }
            });
        }

        private sealed class FakeSettings
            : ICompanyDatabaseSettings
        {
            public AppSettings Settings { get; } = new();

            public bool TrySaveSettings(out string? error)
            {
                error = null;
                return true;
            }
        }

        [Fact]
        public async Task RecordGate_DisabledSitesModule_DeniesManager()
        {
            // مدير يملك Create، لكن مديول المواقع معطّل
            // لمكتب الـShell الحالي: الرفض من سياسة السجل
            // نفسها برمز ModuleDisabled، لا من صلاحية الدور.
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = null;
                var applied = ModuleShellGate.ApplyState(
                    ModuleShellGate.CurrentOfficeId,
                    new Dictionary<string, bool>
                    {
                        ["sites"] = false
                    });
                Assert.True(applied.Success);
                using var context = NewContext();
                var ex = await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new ChangeOrderService(context)
                        .CreateDraftAsync(new ChangeOrderInput(),
                            new ChangeOrderActor(
                                7, "مدير تجريبي", UserRole.Manager)));
                Assert.Equal(RecordAccessReason.ModuleDisabled,
                    ex.Decision.Reason);
            }
            finally
            {
                ModuleShellGate.ResetForTests();
                CurrentUser.LoggedInUser = previous;
            }
        }

        [Fact]
        public void RecordGate_WiredIntoWave3Services()
        {
            var wiring = new string[][]
            {
                new[] { "Services", "SiteManagement",
                    "ChangeOrderService.cs" },
                new[] { "Services", "SiteManagement",
                    "ContractorBoqService.cs" },
                new[] { "Services", "SiteManagement",
                    "SnagService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteProjectExpenseService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteAttachmentService.cs" },
                new[] { "Services", "SiteManagement",
                    "SupervisionFeeService.cs" },
                new[] { "Services", "AuditTrailQueryService.cs" },
                new[] { "Services", "FinancialSummaryService.cs" },
                new[] { "Services", "DocumentExpiryService.cs" },
                new[] { "Services", "EmployeeAttachmentService.cs" },
                new[] { "Services", "CompanyWorkspaceService.cs" },
                new[] { "Services", "PriceBookService.cs" },
                new[] { "Services", "SupplierQuoteService.cs" },
                new[] { "Services", "MonthlyDraftService.cs" },
                new[] { "Services", "TreasuryBalanceService.cs" },
                new[] { "Services", "Plan4", "OwnersUnion",
                    "OwnersSectionGovernanceShadowService.cs" }
            };
            foreach (var parts in wiring)
                Assert.True(
                    Source(parts).Contains("RecordAccessGate."),
                    "خدمة بلا ربط بوابة سجل: "
                    + string.Join("/", parts));
        }

        // ---------- 40: أسس من الشركة الحالية/اليتيمة ----------

        private static CompanyProfile Company(
            string id, string name, string officeName = "",
            string logo = "", string whatsApp = "",
            string website = "") => new()
            {
                Id = id,
                Name = name,
                OfficeName = officeName,
                LogoPath = logo,
                OfficeWhatsApp = whatsApp,
                OfficeWebsite = website,
                DatabaseFolderPath = Path.Combine(
                    Path.GetTempPath(), id)
            };

        [Fact]
        public void Foundation_RegisteredCurrentWinsOverSettings()
        {
            var settings = new AppSettings
            {
                CompanyName = "اسم إعدادات قديم",
                LogoPath = "settings-logo.png",
                OfficeWhatsApp = "01000000000",
                OfficeWebsite = "https://settings.example"
            };
            var resolution = CurrentFoundationService.Resolve(
                new[]
                {
                    Company("company-a", "شركة أ", "مكتب أ",
                        whatsApp: "01111111111"),
                    Company("company-b", "شركة ب", "مكتب ب")
                },
                "شركة أ", settings);

            Assert.Equal(
                FoundationCompanySource.RegisteredCurrent,
                resolution.Source);
            Assert.Equal("company-a",
                resolution.Context.Company.Id);
            Assert.Equal("مكتب أ",
                resolution.Context.Company.Name);
            // فارغ الشركة يكمله الإعداد الحي، لا مخترع
            Assert.Equal("settings-logo.png",
                resolution.Context.Company.LogoPath);
            Assert.Equal("01111111111",
                resolution.Context.Company.WhatsApp);
            Assert.Equal("https://settings.example",
                resolution.Context.Company.Website);
            Assert.Equal(new[] { "شركة ب" },
                resolution.NonCurrentCompanyNames);
            Assert.Contains("شركة ب", resolution.NoteAr);
            // ترويسة التقرير من الأسس نفسها
            var header = resolution.Context.ToReportHeader(
                "تقرير تجريبي", "مؤشرات",
                new DateTime(2026, 12, 28));
            Assert.Equal("مكتب أ", header.OfficeName);
        }

        [Fact]
        public void Foundation_OrphansWithoutCurrent_NotAdopted()
        {
            var settings = new AppSettings
            {
                CompanyName = "مكتب الإعدادات الحالي"
            };
            var resolution = CurrentFoundationService.Resolve(
                new[]
                {
                    Company("company-a", "شركة أ", "مكتب أ"),
                    Company("company-b", "شركة ب", "مكتب ب")
                },
                currentCompanyName: null, settings);

            // لا اعتماد صامت ليتيمة: هوية الإعدادات كما
            // قبل الربط، واليتائم مسمّاة بطلب اختيار صريح
            Assert.Equal(
                FoundationCompanySource
                    .SettingsFallbackOrphansWithoutCurrent,
                resolution.Source);
            Assert.Equal(
                CurrentFoundationService
                    .SettingsFallbackCompanyId,
                resolution.Context.Company.Id);
            Assert.Equal("مكتب الإعدادات الحالي",
                resolution.Context.Company.Name);
            Assert.Equal(
                new[] { "شركة أ", "شركة ب" },
                resolution.NonCurrentCompanyNames);
            Assert.Contains("لم تُعتمد واحدة صامتًا",
                resolution.NoteAr);
            Assert.Contains("صفحة الشركات", resolution.NoteAr);
        }

        [Fact]
        public void Foundation_NoCompanies_SettingsFallbackUnchanged()
        {
            var resolution = CurrentFoundationService.Resolve(
                Array.Empty<CompanyProfile>(), null,
                new AppSettings { CompanyName = "مكتب تجريبي" });

            Assert.Equal(
                FoundationCompanySource
                    .SettingsFallbackNoCompanies,
                resolution.Source);
            Assert.Equal("مكتب تجريبي",
                resolution.Context.Company.Name);
            Assert.Empty(resolution.NonCurrentCompanyNames);
            Assert.Null(resolution.Context.Professional);
            Assert.Equal("EGP",
                resolution.Context.Settings.Currency);
        }

        [Fact]
        public void Foundation_CurrentWiring_UsesResolutionService()
        {
            // مصدر أسس الرئيسية/التقارير هو محلّل الشركة
            // الحالية، لا معرّف ثابت في HomeMetricWiring
            string wiring = Source("Services", "Plan4",
                "Reports", "HomeMetricWiring.cs");
            Assert.Contains("CurrentFoundationService.Current()",
                wiring);
            Assert.DoesNotContain("\"local-office\"", wiring);
            Assert.Equal(
                ShellRoutes.Companies,
                ModuleDecompositionCatalog.SettingsSections
                    .Single(s => s.SectionKey == "companies")
                    .ShellRouteKey);
        }
    }
}
