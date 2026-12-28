// Plan4 — مهام 40–43 تنفيذ فعلي: خريطة تفكيك الأسس
// المهنية والشركات والإعدادات ضد سجل المسارات نفسه،
// وحفظ روابط رسوم التراخيص ومطابقتها على قاعدة مؤقتة،
// وتطبيق أمر تغيير معتمد وحصر CAD على اتفاق BOQ قائم
// بلا تكرار عند إعادة التطبيق. بيانات اصطناعية ومسارات
// مؤقتة فقط؛ لا قاعدة حية ولا بيانات حقيقية.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4Tasks40_43ApplyTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-40-43-" + Guid.NewGuid().ToString("N"));

        public Plan4Tasks40_43ApplyTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext(string name = "test.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        // ---------- 40: تفكيك وشركات وإعدادات ----------

        [Fact]
        public void Task40_EightSectionsHaveModuleHomesWithRealRoutes()
        {
            var sections = ModuleDecompositionCatalog
                .ProfessionalSections;
            Assert.Equal(8, sections.Count);
            Assert.Equal(8, sections
                .Select(s => s.SectionKey)
                .Distinct(StringComparer.Ordinal).Count());
            foreach (var section in sections)
            {
                Assert.False(string.IsNullOrWhiteSpace(
                    section.ModuleKey));
                Assert.NotNull(ShellRouteRegistry.Find(
                    section.ShellRouteKey));
            }
            // موجة 2: المخزن صار سطحًا محفوظًا مربوطًا
            // بمهمة 72، فلا قسم مسودة معلنة بعد.
            Assert.DoesNotContain(sections, s =>
                s.State == DecompositionState.DraftOnlyDeclared);
            var warehouse = sections.Single(s =>
                s.SectionKey == "warehouse");
            Assert.Equal(
                DecompositionState.ModulePagePersisted,
                warehouse.State);
            Assert.Contains("72", warehouse.NoteAr);
        }

        [Fact]
        public void Task40_CompaniesReachable_SettingsSplitCoreVsModules()
        {
            var companies = ShellRouteRegistry.Find(
                ShellRoutes.Companies);
            Assert.NotNull(companies);
            Assert.Equal(AppPermission.ManageSettings,
                companies!.Permission);
            Assert.Equal(ShellGroups.Settings, companies.GroupKey);

            var settings = ModuleDecompositionCatalog
                .SettingsSections;
            Assert.Contains(settings, s =>
                s.SectionKey == "companies" && s.IsCore
                && s.ShellRouteKey == ShellRoutes.Companies);
            Assert.Contains(settings, s => s.IsCore);
            Assert.Contains(settings, s => !s.IsCore);
            foreach (var section in settings)
                if (section.ShellRouteKey is not null)
                    Assert.NotNull(ShellRouteRegistry.Find(
                        section.ShellRouteKey));
            // أسعار الخامات مديول تسعير لا نواة.
            var pricing = settings.Single(s =>
                s.SectionKey == "material-prices");
            Assert.False(pricing.IsCore);
            Assert.Equal("pricing", pricing.ModuleKey);
        }

        // ---------- بذر مشترك ----------

        private sealed record Seed(
            int ClientId, int ProjectId, int SupplierId,
            BoqActor Admin);

        private static Seed SeedProject(AppDbContext context)
        {
            using var scope = PermissionService
                .BeginSystemSaveScope("بذر اختبار مهام 40-43");
            var client = new Client
            {
                ClientCode = "C-401", OwnerName = "عميل تجريبي",
                PieceNumber = "401", PhoneNumber = "01000000000"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            var supplier = new SupplierOrContractor
            {
                Name = "مقاول تجريبي", Type = "مقاول"
            };
            context.SuppliersOrContractors.Add(supplier);
            var admin = new User
            {
                Username = "admin401", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            context.Users.Add(admin);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-401",
                ProjectName = "مشروع تجريبي",
                ClientId = client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            return new Seed(client.ID, project.Id, supplier.ID,
                new BoqActor(admin.Id, admin.Username,
                    UserRole.Admin));
        }

        private static async Task<ContractorAgreement> Agreement(
            AppDbContext context, Seed seed) =>
            await new ContractorBoqService(context)
                .CreateAgreementAsync(new ContractorAgreementInput
                {
                    ProjectId = seed.ProjectId,
                    SupplierOrContractorId = seed.SupplierId,
                    Title = "اتفاق تجريبي",
                    PaidBy = SiteExpensePaidBy.Office,
                    RetentionPercentage = 0m,
                    AdvanceAmount = 0m,
                    AdvanceRecoveryPercentage = 0m,
                    // الخدمة القائمة ترفض اتفاقًا بلا بنود؛
                    // بند أصلي واحد كما في الاستعمال الفعلي،
                    // وبنود 42/43 تُضاف فوقه وتُميَّز بمصدرها.
                    Lines = new List<BoqLineInput>
                    {
                        new()
                        {
                            Code = "ORIG-1",
                            Description = "بند اتفاق أصلي",
                            Unit = "م3",
                            ContractQuantity = 10m,
                            UnitPrice = 100m,
                            SourceKind = BoqLineSources.Contract,
                        },
                    }
                }, seed.Admin);

        private static ControlledRevisionSnapshot Drawing() => new(
            Guid.NewGuid(), "S-101", "مسقط إنشائي",
            ControlledDocumentKind.Drawing, 2, "R2",
            ControlledRevisionStatus.Approved, true,
            new string('a', 64), 1024, "مهندس",
            new DateTimeOffset(2026, 12, 28, 9, 0, 0,
                TimeSpan.FromHours(2)));

        // ---------- 41: ربط مالي محفوظ ----------

        [Fact]
        public void Task41_LinkPersists_AutoLinkByKey_NoDoubleCount()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var template = new LicenseCaseTemplate(
                "test-41-apply", "قالب اختبار", 1, new[]
                {
                    new LicenseStepTemplate(
                        "submit", "تقديم", 1, true, 3,
                        linkedFees: new[]
                        {
                            new LicenseLinkedFeeTemplate(
                                "authority", "رسم جهة", 1000m,
                                LicenseFeeKind.Official),
                            new LicenseLinkedFeeTemplate(
                                "office", "أتعاب مكتب", 500m,
                                LicenseFeeKind.Office),
                        }),
                });
            var instance = new LicenseCaseInstance(
                template, "CASE-41A",
                new DateTimeOffset(2026, 12, 28, 9, 0, 0,
                    TimeSpan.FromHours(2)));
            Assert.True(instance.StartStep(
                "submit", DateTimeOffset.Now).Success);
            Assert.True(instance.RecordFeePayment(
                "authority", 400m, DateTimeOffset.Now).Success);
            Assert.True(instance.RecordFeePayment(
                "office", 500m, DateTimeOffset.Now).Success);

            Transaction Tx(decimal amount, string? notes) => new()
            {
                PaymentCode = Guid.NewGuid().ToString("N")[..8],
                Item = "سداد رسم",
                Amount = amount,
                Date = new DateTime(2026, 12, 28),
                Notes = notes,
                ClientId = seed.ClientId,
            };
            var authorityTx = Tx(400m, "سداد "
                + LicenseFinancialLink.SourceKeyFor(
                    "CASE-41A", "authority"));
            var officeTx = Tx(500m, null);
            using (var scope = PermissionService
                       .BeginSystemSaveScope("بذر حركات 41"))
            {
                context.Transactions.AddRange(authorityTx, officeTx);
                context.SaveChanges();
            }

            // ربط تلقائي بمفتاح المصدر ثم إعادة: لا ازدواج.
            var (linked, issues) = LicenseFinancialLinkService
                .AutoLinkBySourceKey(context, instance);
            Assert.Equal(1, linked);
            Assert.Empty(issues);
            var (again, _) = LicenseFinancialLinkService
                .AutoLinkBySourceKey(context, instance);
            Assert.Equal(0, again);

            // ربط برقم الحركة، ونفس الحركة لرسم آخر مرفوضة.
            var office = LicenseFinancialLinkService
                .LinkTransaction(context, instance, "office",
                    officeTx.ID, expectedClientId: seed.ClientId);
            Assert.True(office.Success);
            var doubled = LicenseFinancialLinkService
                .LinkTransaction(context, instance, "authority",
                    officeTx.ID);
            Assert.False(doubled.Success);

            // الحفظ دائم: سياق جديد يرى الرابطين والمطابقة متوازنة.
            using var reopened = NewContext();
            Assert.Equal(2, LicenseFinancialLinkService
                .LoadLinks(reopened).Count);
            var reconcile = LicenseFinancialLinkService
                .ReconcileCase(reopened, instance);
            Assert.True(reconcile.IsBalanced);
            Assert.Empty(reconcile.PostingPlan);
        }

        // ---------- 42: أمر تغيير حتى BOQ ومستخلص ----------

        [Fact]
        public async Task Task42_ApprovedOrderAppliesToBoqOnce_TraceWorks()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var agreement = await Agreement(context, seed);
            ChangeOrder order;
            using (var scope = PermissionService
                       .BeginSystemSaveScope("بذر أمر تغيير 42"))
            {
                order = new ChangeOrder
                {
                    Number = 2,
                    ProjectId = seed.ProjectId,
                    Title = "زيادة تسليح",
                    Description = "توضيح RFI",
                    State = ChangeOrderStates.Approved,
                    DrawingReference = "S-101",
                };
                order.Lines.Add(new ChangeOrderLine
                {
                    SortOrder = 1,
                    Description = "حديد إضافي",
                    Unit = "كجم",
                    Quantity = 120m,
                    UnitPrice = 45.50m,
                    LineKind = ChangeOrderLogic.Addition,
                });
                context.ChangeOrders.Add(order);
                context.SaveChanges();
            }
            var rfi = new SiteControlItem
            {
                Id = Guid.NewGuid(),
                Code = "RFI-0001",
                Kind = SiteItemKind.Rfi,
                ProjectRef = SiteOperationalAdapter
                    .ProjectRefFor(seed.ProjectId),
                Title = "توضيح تسليح",
                RaisedBy = "موقع",
                Responsible = "مكتب",
                Verifier = "مهندس",
                DueDate = new DateOnly(2026, 12, 30),
                Status = SiteItemStatus.Closed,
                CreatedAt = DateTimeOffset.Now,
            };

            var applied = await SiteChainBoqService
                .ApplyChangeOrderAsync(context, agreement.Id,
                    order.Id, seed.Admin, Drawing(), rfi);
            Assert.Single(applied.AddedBoqLineIds);
            Assert.Empty(applied.Issues);
            var line = context.BoqLines.AsNoTracking()
                .Single(b => b.ChangeOrderId == order.Id);
            Assert.Equal(120m, line.ContractQuantity);
            Assert.Equal(45.50m, line.UnitPrice);
            Assert.Equal(
                BoqLineSources.ChangeOrder, line.SourceKind);
            Assert.Contains("RFI RFI-0001", line.PriceSource);

            // إعادة التطبيق لا تكرر البند.
            var reapplied = await SiteChainBoqService
                .ApplyChangeOrderAsync(context, agreement.Id,
                    order.Id, seed.Admin, Drawing(), rfi);
            Assert.Empty(reapplied.AddedBoqLineIds);
            Assert.Equal(2, context.BoqLines.AsNoTracking()
                .Count(b => b.AgreementId == agreement.Id));

            // قبل مستخلص معتمد السلسلة ناقصة بصدق.
            var trace = await SiteChainBoqService.TraceFromDbAsync(
                context, order.Id, Drawing(), rfi);
            Assert.False(trace.IsComplete);
            Assert.Contains(trace.Issues,
                i => i.Contains("مستخلص معتمد"));
        }

        // ---------- 43: حصر CAD حتى BOQ محفوظ ----------

        [Fact]
        public async Task Task43_CadAppliesToBoqOnceWithPriceBookTrace()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var agreement = await Agreement(context, seed);
            var lines = new[]
            {
                new QuantityCalculatorService.EstimateLine
                {
                    Description = "حديد تسليح أعمدة",
                    Unit = "كجم",
                    Quantity = 120,
                    UnitPrice = 45.50,
                    PriceKey = "steel_kg",
                },
            };
            var book = new[]
            {
                new PriceBookService.PriceBookItem
                {
                    Key = "steel_kg",
                    NameAr = "حديد تسليح",
                    UnitAr = "كجم",
                    LastPrice = 45.50,
                    Source = "فاتورة مورد",
                    UpdatedAt = new DateTime(2026, 12, 20),
                },
            };

            var applied = await SiteChainBoqService.ApplyCadAsync(
                context, agreement.Id, lines, book, seed.Admin,
                Drawing());
            Assert.Single(applied.AddedBoqLineIds);
            Assert.Empty(applied.Issues);
            var line = context.BoqLines.AsNoTracking()
                .Single(b => b.SourceKind == BoqLineSources.Cad);
            Assert.StartsWith("CAD-steel_kg-", line.Code);
            Assert.Equal(120m, line.ContractQuantity);
            Assert.Equal(45.50m, line.UnitPrice);
            Assert.Null(line.ChangeOrderId);
            Assert.Contains("دفتر أسعار steel_kg",
                line.PriceSource);
            Assert.Contains("رسم S-101 إصدار R2",
                line.PriceSource);

            var reapplied = await SiteChainBoqService.ApplyCadAsync(
                context, agreement.Id, lines, book, seed.Admin,
                Drawing());
            Assert.Empty(reapplied.AddedBoqLineIds);
            Assert.Empty(reapplied.RelabeledBoqLineIds);
            Assert.Equal(2, context.BoqLines.AsNoTracking()
                .Count(b => b.AgreementId == agreement.Id));
        }

        [Fact]
        public async Task Task43_LegacyCadLineRelabeledOnResave_SameNumbers()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var agreement = await Agreement(context, seed);
            var lines = new[]
            {
                new QuantityCalculatorService.EstimateLine
                {
                    Description = "حديد تسليح أعمدة",
                    Unit = "كجم",
                    Quantity = 120,
                    UnitPrice = 45.50,
                    PriceKey = "steel_kg",
                },
            };
            var book = new[]
            {
                new PriceBookService.PriceBookItem
                {
                    Key = "steel_kg",
                    NameAr = "حديد تسليح",
                    UnitAr = "كجم",
                    LastPrice = 45.50,
                    Source = "فاتورة مورد",
                    UpdatedAt = new DateTime(2026, 12, 20),
                },
            };
            // بند كما حفظه المسار قبل المصدر المخصص:
            // كود CAD- الحتمي وأثر حصر CAD بمصدر عقد أصلي.
            string code = CadBoqDraftLink.BoqCodeFor(
                "steel_kg", "حديد تسليح أعمدة", "كجم");
            var legacy = await new ContractorBoqService(context)
                .AddBoqLineAsync(agreement.Id, new BoqLineInput
                {
                    Code = code,
                    Description = "حديد تسليح أعمدة",
                    Unit = "كجم",
                    ContractQuantity = 120m,
                    UnitPrice = 45.50m,
                    SourceKind = BoqLineSources.Contract,
                    PriceSource =
                        "حصر CAD — دفتر أسعار steel_kg",
                }, seed.Admin);

            var applied = await SiteChainBoqService.ApplyCadAsync(
                context, agreement.Id, lines, book, seed.Admin,
                Drawing());
            Assert.Empty(applied.AddedBoqLineIds);
            Assert.Equal(
                new[] { legacy.Id }, applied.RelabeledBoqLineIds);
            Assert.Empty(applied.Issues);
            var line = context.BoqLines.AsNoTracking()
                .Single(b => b.Id == legacy.Id);
            Assert.Equal(BoqLineSources.Cad, line.SourceKind);
            Assert.Equal(120m, line.ContractQuantity);
            Assert.Equal(45.50m, line.UnitPrice);
            Assert.Equal(2, context.BoqLines.AsNoTracking()
                .Count(b => b.AgreementId == agreement.Id));
        }

        [Fact]
        public async Task Task43_CadSourceWithoutTraceOrWithOrderRejected()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var agreement = await Agreement(context, seed);
            var service = new ContractorBoqService(context);

            // تسمية CAD يدوية بلا أثر سعر: مرفوضة.
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AddBoqLineAsync(
                    agreement.Id, new BoqLineInput
                    {
                        Description = "بند يدوي",
                        Unit = "كجم",
                        ContractQuantity = 1m,
                        UnitPrice = 10m,
                        SourceKind = BoqLineSources.Cad,
                    }, seed.Admin));
            // مصدر CAD مع ربط أمر تغيير: خلط مصدرين مرفوض.
            await Assert.ThrowsAsync<ContractorBoqException>(
                () => service.AddBoqLineAsync(
                    agreement.Id, new BoqLineInput
                    {
                        Description = "بند مخلوط",
                        Unit = "كجم",
                        ContractQuantity = 1m,
                        UnitPrice = 10m,
                        SourceKind = BoqLineSources.Cad,
                        ChangeOrderId = 999,
                        PriceSource =
                            "حصر CAD — دفتر أسعار steel_kg",
                    }, seed.Admin));
            Assert.Single(context.BoqLines.AsNoTracking()
                .Where(b => b.AgreementId == agreement.Id)
                .ToList());
        }
    }
}
