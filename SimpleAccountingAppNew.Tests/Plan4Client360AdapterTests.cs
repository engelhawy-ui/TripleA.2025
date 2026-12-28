using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4: محوّل عميل 360 من قاعدة قائمة قراءة
    /// فقط على SQLite مؤقتة ببيانات اصطناعية — ربط العقود
    /// (ترخيص/إشراف بنسبة/مؤرشف)، مدفوع بربط صريح فقط،
    /// تصفية مكرر أمر التغيير، صافي عام يساوي مستحق كشف
    /// الحساب بلا ازدواج، عزل عميل آخر، ولا كتابة أبدًا.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Client360AdapterTests : IDisposable
    {
        private static readonly DateTime AsOf = new(2026, 12, 27);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-client360-" + Guid.NewGuid().ToString("N"));
        private readonly int _clientId;
        private readonly int _otherClientId;

        private string DbPath => Path.Combine(_dir, "synthetic.db");

        private AppDbContext NewContext(bool ensureCreated = false)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={DbPath};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            if (ensureCreated)
                context.Database.EnsureCreated();
            return context;
        }

        public Plan4Client360AdapterTests()
        {
            Directory.CreateDirectory(_dir);
            using var context = NewContext(ensureCreated: true);

            var engineer = new Engineer { Name = "مهندس تجريبي" };
            var client = new Client
            {
                ClientCode = "C-360",
                OwnerName = "عميل 360 تجريبي",
                PhoneNumber = "01000000000",
                UrbanEmail = "portal-only@example.invalid",
                UrbanPassword = "synthetic-secret"
            };
            var other = new Client
            {
                ClientCode = "C-OTHER",
                OwnerName = "عميل آخر تجريبي"
            };
            context.AddRange(engineer, client, other);
            context.SaveChanges();
            _clientId = client.ID;
            _otherClientId = other.ID;

            var license = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-360-1",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = AsOf.AddDays(-60),
                ServiceType = "استخراج ترخيص",
                TotalFees = 10_000m,
                // دفعة أولى غير مسجلة حركةً: لا تُضاف للمدفوع
                // (قد تكون مسجلة يدويًا بلا ربط).
                HasDownPayment = true,
                DownPaymentAmount = 2_500m,
                PaymentSchedule = "الباقي عند استلام الترخيص"
            };
            var licenseDownPayment = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-360-2",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = AsOf.AddDays(-50),
                TotalFees = 3_000m
            };
            var archivedLicense = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-360-ARCH",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = AsOf.AddDays(-90),
                TotalFees = 9_999m,
                IsArchived = true,
                ArchivedAt = AsOf.AddDays(-10)
            };
            var supervision = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-360-1",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = AsOf.AddDays(-60),
                ProjectName = "مشروع 360",
                FeesType = "نسبة مئوية",
                ContractKind = SupervisionContractKind.Percentage,
                FeesPercentage = 4.5m,
                TotalFees = null,
                PaymentSchedule = "السداد مع كل مرحلة منجزة"
            };
            var otherContract = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-OTHER",
                ClientId = other.ID,
                EngineerId = engineer.Id,
                TotalFees = 7_777m
            };
            context.AddRange(
                license, licenseDownPayment, archivedLicense,
                supervision, otherContract);
            context.SaveChanges();

            Transaction Tx(
                string code, int clientId, TransactionType type,
                decimal amount, int daysAgo,
                int? licenseContractId = null,
                int? changeOrderId = null) => new()
                {
                    PaymentCode = code,
                    Item = "حركة " + code,
                    ClientId = clientId,
                    Type = type,
                    Amount = amount,
                    Date = AsOf.AddDays(-daysAgo),
                    ProfessionalLicenseContractId = licenseContractId,
                    ChangeOrderId = changeOrderId
                };

            var linkedIncome = Tx(
                "T-LINK", client.ID, TransactionType.Income,
                4_000m, 40, licenseContractId: license.ID);
            var downPaymentIncome = Tx(
                "T-DOWN", client.ID, TransactionType.Income,
                1_000m, 45);
            var collectionIncome = Tx(
                "T-COLL", client.ID, TransactionType.Income,
                500m, 20);
            var passThroughIncome = Tx(
                "T-PASS", client.ID, TransactionType.Income,
                999m, 15);
            context.AddRange(
                linkedIncome, downPaymentIncome, collectionIncome,
                passThroughIncome,
                Tx("T-FREE", client.ID, TransactionType.Income,
                    1_000m, 30),
                Tx("T-EXP", client.ID, TransactionType.Expense,
                    1_500m, 25),
                Tx("T-ACCR", client.ID,
                    TransactionType.SupervisionFeeAccrual,
                    2_000m, 25),
                // مرآتا أمر تغيير من جهازين: واحدة تحكم.
                Tx("T-CO-1", client.ID,
                    TransactionType.SupervisionFeeAccrual,
                    300m, 12, changeOrderId: 99),
                Tx("T-CO-2", client.ID,
                    TransactionType.SupervisionFeeAccrual,
                    300m, 11, changeOrderId: 99),
                Tx("T-OTHER", other.ID, TransactionType.Income,
                    7_777m, 5));
            context.SaveChanges();

            licenseDownPayment.DownPaymentTransactionId =
                downPaymentIncome.ID;
            context.SaveChanges();

            context.SupervisionFeeAccruals.AddRange(
                new SupervisionFeeAccrual
                {
                    SupervisionContractId = supervision.ID,
                    SourceType =
                        SupervisionAccrualSource.ExpensePercentage,
                    Amount = 2_000m,
                    CreatedAt = AsOf.AddDays(-25)
                },
                new SupervisionFeeAccrual
                {
                    SupervisionContractId = supervision.ID,
                    SourceType = SupervisionAccrualSource.ChangeOrder,
                    SourceId = 99,
                    Amount = 300m,
                    CreatedAt = AsOf.AddDays(-12)
                },
                new SupervisionFeeAccrual
                {
                    SupervisionContractId = supervision.ID,
                    SourceType = SupervisionAccrualSource.ChangeOrder,
                    SourceId = 99,
                    Amount = 300m,
                    CreatedAt = AsOf.AddDays(-11)
                });
            context.SupervisionFeeCollections.AddRange(
                new SupervisionFeeCollection
                {
                    SupervisionContractId = supervision.ID,
                    TransactionId = collectionIncome.ID,
                    AllocatedTo =
                        SupervisionCollectionAllocation.Fees,
                    Amount = 500m
                },
                // استرداد نيابة ليس سداد أتعاب.
                new SupervisionFeeCollection
                {
                    SupervisionContractId = supervision.ID,
                    TransactionId = passThroughIncome.ID,
                    AllocatedTo = SupervisionCollectionAllocation
                        .PassThroughRecoverable,
                    Amount = 999m
                });
            context.SaveChanges();

            var projectType = new SiteProjectType
            {
                TypeName = "سكني تجريبي"
            };
            context.Add(projectType);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-360",
                ProjectName = "مشروع 360",
                ClientId = client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = projectType.Id,
                SupervisionContractId = supervision.ID,
                Status = "قيد التنفيذ",
                ProgressPercentage = 40m,
                PlannedStartDate = AsOf.AddDays(-60),
                PlannedEndDate = AsOf.AddDays(-5)
            };
            var archivedProject = new SiteProject
            {
                ProjectCode = "P-360-ARCH",
                ProjectName = "مشروع مؤرشف",
                ClientId = client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = projectType.Id,
                Status = "مؤرشفة",
                IsArchived = true,
                ProgressPercentage = 80m
            };
            var otherProject = new SiteProject
            {
                ProjectCode = "P-OTHER",
                ProjectName = "مشروع آخر",
                ClientId = other.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = projectType.Id,
                Status = "قيد التنفيذ"
            };
            context.AddRange(project, archivedProject, otherProject);
            context.SaveChanges();

            var workflowType = new WorkflowType
            {
                Name = "ترخيص بناء"
            };
            context.Add(workflowType);
            context.SaveChanges();
            var template = new WorkflowTemplate
            {
                Name = "قالب تجريبي",
                WorkflowTypeId = workflowType.Id
            };
            context.Add(template);
            context.SaveChanges();
            var workflow = new Workflow
            {
                ClientId = client.ID,
                WorkflowTypeId = workflowType.Id,
                TemplateId = template.Id,
                Title = "رخصة قطعة تجريبية",
                Status = "نشطة"
            };
            var otherWorkflow = new Workflow
            {
                ClientId = other.ID,
                WorkflowTypeId = workflowType.Id,
                TemplateId = template.Id,
                Title = "رخصة عميل آخر"
            };
            context.AddRange(workflow, otherWorkflow);
            context.SaveChanges();
            context.LicenseDetails.AddRange(
                new LicenseDetail
                {
                    WorkflowId = workflow.Id,
                    LicenseNumber = "LIC-NO-360",
                    IssueDate = AsOf.AddDays(-335),
                    ExpiryDate = AsOf.AddDays(30)
                },
                new LicenseDetail
                {
                    WorkflowId = otherWorkflow.Id,
                    LicenseNumber = "LIC-NO-OTHER",
                    IssueDate = AsOf.AddDays(-10),
                    ExpiryDate = AsOf.AddDays(300)
                });
            context.SiteAttachments.Add(new SiteAttachment
            {
                ProjectId = project.Id,
                FileName = "site-photo.jpg",
                FilePath = "synthetic/site-photo.jpg",
                FileType = "image/jpeg",
                UploadedAt = AsOf.AddDays(-3)
            });
            context.WorkflowAttachments.Add(new WorkflowAttachment
            {
                WorkflowId = workflow.Id,
                FileName = "license-scan.pdf",
                FilePath = "synthetic/license-scan.pdf",
                CreatedAt = AsOf.AddDays(-2)
            });
            context.TodoItems.Add(new TodoItem
            {
                Title = "متابعة العميل",
                DueDate = AsOf.AddDays(3),
                OriginalDate = AsOf.AddDays(3),
                CreatedAt = AsOf.AddDays(-2),
                ClientId = client.ID
            });
            context.SiteDailyLogs.AddRange(
                new SiteDailyLog
                {
                    ProjectId = project.Id,
                    LogDate = AsOf.AddDays(-1),
                    LogStatus = "معتمدة",
                    WorksCompleted = "صب قواعد تجريبي"
                },
                new SiteDailyLog
                {
                    ProjectId = project.Id,
                    LogDate = AsOf,
                    LogStatus = "مسودة",
                    WorksCompleted = "مسودة لا تظهر"
                });
            context.SaveChanges();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private static Client360Options Options() => new()
        {
            AsOf = AsOf
        };

        private Task<Client360Profile?> Build() =>
            Client360Adapter.BuildAsync(
                () => NewContext(), _clientId, Options());

        [Fact]
        public async Task Build_MapsExistingDatabaseSections()
        {
            var profile = await Build();
            Assert.NotNull(profile);
            Assert.Equal(_clientId.ToString(), profile!.Client.Id);
            Assert.Equal("C-360", profile.Client.Code);
            Assert.Equal("عميل 360 تجريبي", profile.Client.Name);
            Assert.Equal("01000000000", profile.Client.Phone);
            // بريد البوابة لا يُنسخ بريد مراسلة.
            Assert.Null(profile.Client.Email);

            // 3 عقود للعميل + مؤرشف؛ عقد العميل الآخر خارج.
            Assert.Equal(4, profile.Contracts.TotalCount);
            Assert.DoesNotContain(profile.Contracts.Lines,
                l => l.Contract.Number == "LIC-OTHER");
            var money = Assert.Single(
                profile.Contracts.MoneyByCurrency);
            Assert.Equal("EGP", money.Currency);
            // المؤرشف (9999) خارج الإجماليات.
            Assert.Equal(15_300m, money.TotalAmount);
            Assert.Equal(5_500m, money.PaidAmount);
            Assert.Equal(9_800m, money.OutstandingAmount);

            var license = profile.Contracts.Lines.Single(
                l => l.Contract.Number == "LIC-360-1");
            // وارد مرتبط فقط؛ دفعة أولى غير مسجلة لا تُضاف.
            Assert.Equal(4_000m, license.Contract.PaidAmount);
            var downPayment = profile.Contracts.Lines.Single(
                l => l.Contract.Number == "LIC-360-2");
            // حركة الدفعة الأولى برقمها الصريح تُحسب مرة.
            Assert.Equal(1_000m, downPayment.Contract.PaidAmount);
            var supervision = profile.Contracts.Lines.Single(
                l => l.Contract.Number == "SUP-360-1");
            // مستحق حتى الآن بعد تصفية مكرر أمر التغيير:
            // 2000 + 300 واحدة، ومدفوعه أتعاب فقط لا نيابة.
            Assert.Equal(2_300m, supervision.Contract.TotalAmount);
            Assert.Equal(500m, supervision.Contract.PaidAmount);
            Assert.Contains("المستحق حتى الآن",
                supervision.Contract.Kind);
            // مراحل فوترة موحدة من مصادر حقيقية: ترخيص =
            // دفعة أولى 2500 (سدادها غير مؤكد بلا حركة
            // مرتبطة) + جدول نصي مجهول المبلغ + باقٍ مشتق
            // 7500؛ إشراف = استحقاقا مصروفات/أمر تغيير بعد
            // تصفية المكرر (2000+300) + جدول نصي.
            Assert.Equal(3, license.BillingPhases.Count);
            Assert.Equal(10_000m, license.KnownBillingPhaseAmount);
            Assert.Equal(1, license.UnknownBillingPhaseCount);
            var downPhase = license.BillingPhases[0];
            Assert.Equal("الدفعة الأولى", downPhase.Phase.Title);
            Assert.Equal(2_500m, downPhase.Phase.Amount);
            Assert.Null(downPhase.Phase.PaidAmount);
            Assert.Null(downPhase.RemainingAmount);
            Assert.Equal("الباقي عند استلام الترخيص",
                license.BillingPhases[1].Phase.Details);
            Assert.Equal(7_500m,
                license.BillingPhases[2].Phase.Amount);
            Assert.Equal(3, supervision.BillingPhases.Count);
            Assert.Equal(2_300m,
                supervision.KnownBillingPhaseAmount);
            Assert.All(
                supervision.BillingPhases.Take(2),
                p => Assert.Equal(
                    Client360BillingPhaseStatus.Accrued, p.Status));
            Assert.Contains(supervision.BillingPhases,
                p => p.Phase.Details
                    == "السداد مع كل مرحلة منجزة");
            // عقد بلا مراحل مسجلة: إجمالي واحد بمدفوعه.
            var totalPhase = Assert.Single(
                downPayment.BillingPhases);
            Assert.Equal(3_000m, totalPhase.Phase.Amount);
            Assert.Equal(1_000m, totalPhase.Phase.PaidAmount);
            Assert.Equal(2_000m, totalPhase.RemainingAmount);

            var archived = profile.Contracts.Lines.Single(
                l => l.Contract.Number == "LIC-360-ARCH");
            Assert.Equal(Client360ContractStatus.Cancelled,
                archived.Contract.Status);
            Assert.Contains("مؤرشف", archived.Contract.Kind);
            Assert.False(archived.CountsTowardTotals);

            var licenseLine = Assert.Single(profile.Licenses.Lines);
            Assert.Equal("LIC-NO-360", licenseLine.License.Number);
            Assert.Equal(Client360LicenseStatus.Issued,
                licenseLine.License.Status);
            Assert.Equal(1, profile.Licenses.ExpiringSoonCount);

            Assert.Equal(2, profile.Projects.TotalCount);
            Assert.Equal(1, profile.Projects.OverdueCount);
            var archivedProjectLine = profile.Projects.Lines
                .Single(l => l.Project.Name.Contains("مؤرشف"));
            Assert.Equal(Client360ProjectStatus.Cancelled,
                archivedProjectLine.Project.Status);

            Assert.Equal(2, profile.Documents.TotalCount);
            Assert.Equal(2, profile.Documents.NoExpiryDateCount);
            // لا أقساط مجدولة في القاعدة: لا استحقاق مخترع.
            Assert.Equal(0, profile.Dues.TotalCount);

            // 9 حركات + مهمة + يومية معتمدة؛ المسودة خارجة.
            Assert.Equal(11, profile.Activities.TotalCount);
            Assert.DoesNotContain(profile.Activities.Recent,
                a => a.Details == "مسودة لا تظهر");
            Assert.Contains(profile.Alerts,
                a => a.Kind
                    == Client360AlertKind.LicenseExpiringSoon);
            Assert.Contains(profile.Alerts,
                a => a.Kind == Client360AlertKind.ProjectOverdue);
        }

        [Fact]
        public async Task NetPosition_EqualsOfficialLedgerDue_NoDoubleCount()
        {
            var profile = await Build();
            Assert.NotNull(profile);

            // كشف العميل: وارد 7499 − (مصروف 1500 + مرآة
            // 2000 + مرآة أمر تغيير واحدة 300) = رصيد
            // 3699 لصالح العميل، فالمستحق عليه −3699.
            var net = Assert.Single(
                profile!.Balances.NetPositionByCurrency);
            Assert.Equal(9_800m, net.ContractOutstandingAmount);
            Assert.Equal(-13_499m, net.IndependentNetAmount);
            Assert.Equal(-3_699m, net.NetAmount);

            var residual = Assert.Single(
                profile.Balances.ByCurrency);
            Assert.Equal(1, residual.LineCount);
            Assert.Equal(13_499m, residual.CreditAmount);
        }

        [Fact]
        public async Task Build_IsReadOnly_AndLeavesCallerTrackerEmpty()
        {
            (int Clients, int Transactions, int Contracts,
                DateTime ClientUpdatedAt) Snapshot()
            {
                using var context = NewContext();
                return (
                    context.Clients.Count(),
                    context.Transactions.Count(),
                    context.ProfessionalLicenseContracts.Count()
                        + context.ProfessionalSupervisionContracts
                            .Count(),
                    context.Clients.AsNoTracking()
                        .Single(c => c.ID == _clientId)
                        .UpdatedAtUtc);
            }

            var before = Snapshot();
            var profile = await Build();
            Assert.NotNull(profile);
            Assert.Equal(before, Snapshot());

            using var callerContext = NewContext();
            var viaCaller = await Client360Adapter.BuildAsync(
                callerContext, _clientId, Options());
            Assert.NotNull(viaCaller);
            Assert.Empty(callerContext.ChangeTracker.Entries());
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public async Task MissingClient_ReturnsNull_InvalidArgumentsThrow()
        {
            Assert.Null(await Client360Adapter.BuildAsync(
                () => NewContext(), _otherClientId + 100_000,
                Options()));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => Client360Adapter.BuildAsync(
                    () => NewContext(), 0, Options()));
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => Client360Adapter.BuildAsync(
                    (Func<AppDbContext>)null!, _clientId, Options()));
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => Client360Adapter.BuildAsync(
                    (AppDbContext)null!, _clientId, Options()));
        }

        [Fact]
        public async Task LoadInput_IsDeterministicAcrossCalls()
        {
            using var context = NewContext();
            var first = await Client360Adapter.LoadInputAsync(
                context, _clientId, AsOf);
            var second = await Client360Adapter.LoadInputAsync(
                context, _clientId, AsOf);
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(
                first!.Contracts!.Select(c => c.Id),
                second!.Contracts!.Select(c => c.Id));
            Assert.Equal(
                first.Balances!.Single().SignedAmount,
                second.Balances!.Single().SignedAmount);
            Assert.Empty(context.ChangeTracker.Entries());
        }
    }
}
