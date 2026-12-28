using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أرشفة عقود الإشراف والتراخيص: العقد المؤرشف يخرج من
    /// التنبيهات الحية والمستحقات المعروضة (مستحق إشراف، باقي
    /// ترخيص، انتهاء عقد) ومن إشعار الانتهاء المخزّن، دون حذف
    /// سجل الاستحقاق أو التحصيلات أو أي قيد، وإلغاء الأرشفة
    /// يعيده. الترحيل على قاعدة قديمة يضيف العمودين بقيم
    /// افتراضية لا تغيّر عقدًا قائمًا. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class ContractArchiveTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-contract-archive-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime Today = new(2026, 12, 19);

        public ContractArchiveTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "synthetic.db", bool ensureCreated = true)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            if (ensureCreated)
                context.Database.EnsureCreated();
            return context;
        }

        private sealed class Seed
        {
            public ProfessionalSupervisionContract Supervision = null!;
            public ProfessionalLicenseContract License = null!;
            public Transaction CollectionTransaction = null!;
        }

        private static Seed SeedContracts(AppDbContext context)
        {
            var client = new Client { ClientCode = "C-ARCH", OwnerName = "عميل أرشفة تجريبي" };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            context.AddRange(client, engineer);
            context.SaveChanges();

            var supervision = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-T-ARCH",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = Today.AddDays(-60),
                EndDate = Today.AddDays(5),
                FeesType = "مبلغ ثابت",
                ContractKind = SupervisionContractKind.FixedAmount,
                TotalFees = 10000m
            };
            var license = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-T-ARCH",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = Today.AddDays(-60),
                EndDate = Today.AddDays(5),
                TotalFees = 8000m
            };
            context.AddRange(supervision, license);
            context.SaveChanges();

            // سجل استحقاق من ثلاثة قيود (كالعقد التجريبي العالق)
            foreach (var amount in new[] { 4000m, 3500m, 2500m })
            {
                context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = supervision.ID,
                    SourceType = SupervisionAccrualSource.StageProgress,
                    Amount = amount,
                    CreatedAt = Today.AddDays(-30)
                });
            }
            var income = new Transaction
            {
                PaymentCode = "TX-ARCH-1",
                ClientId = client.ID,
                Type = TransactionType.Income,
                Amount = 4000m,
                Date = Today.AddDays(-10),
                PaymentStatus = "Paid"
            };
            context.Transactions.Add(income);
            context.SaveChanges();
            context.SupervisionFeeCollections.Add(new SupervisionFeeCollection
            {
                SupervisionContractId = supervision.ID,
                TransactionId = income.ID,
                AllocatedTo = SupervisionCollectionAllocation.Fees,
                Amount = 4000m
            });
            context.SaveChanges();

            return new Seed
            {
                Supervision = supervision,
                License = license,
                CollectionTransaction = income
            };
        }

        [Fact]
        public async Task Archive_ExcludesFromSmartAlerts_AccrualsUntouched_UnarchiveRestores()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);

            var before = SmartAlertsService.Load(context, Today, 12, 30);
            Assert.Contains(before, a => a.Kind == SmartAlertKind.Receivable
                && a.Title.Contains("SUP-T-ARCH") && a.Amount == 6000m);
            Assert.Contains(before, a => a.Kind == SmartAlertKind.LicenseFeesDue
                && a.Title.Contains("LIC-T-ARCH") && a.Amount == 8000m);
            Assert.Equal(2, before.Count(a => a.Kind == SmartAlertKind.ContractExpiring));

            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt));
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true, archivedAt));
            // إيدمبوتنت: نفس الحالة مرة أخرى لا ترمي ولا تغيّر شيئًا
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt));
            Assert.False(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                999999, archived: true));

            context.ChangeTracker.Clear();
            var supervision = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            var license = await context.ProfessionalLicenseContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.License.ID);
            Assert.True(supervision.IsArchived);
            Assert.Equal(archivedAt, supervision.ArchivedAt);
            Assert.True(license.IsArchived);
            Assert.Equal(archivedAt, license.ArchivedAt);

            // سجل الاستحقاق والتحصيل والقيد كما هي تمامًا
            Assert.Equal(3, await context.SupervisionFeeAccruals
                .CountAsync(a => a.SupervisionContractId == seed.Supervision.ID));
            Assert.Equal(10000m, await context.SupervisionFeeAccruals
                .Where(a => a.SupervisionContractId == seed.Supervision.ID)
                .SumAsync(a => a.Amount));
            Assert.Equal(4000m, await context.SupervisionFeeCollections
                .Where(c => c.SupervisionContractId == seed.Supervision.ID)
                .SumAsync(c => c.Amount));
            Assert.Equal(4000m, (await context.Transactions.AsNoTracking()
                .SingleAsync(t => t.ID == seed.CollectionTransaction.ID)).Amount);

            var after = SmartAlertsService.Load(context, Today, 12, 30);
            Assert.DoesNotContain(after, a => a.Title.Contains("SUP-T-ARCH"));
            Assert.DoesNotContain(after, a => a.Title.Contains("LIC-T-ARCH"));
            Assert.DoesNotContain(after, a => a.Kind is SmartAlertKind.LicenseFeesDue
                or SmartAlertKind.ContractExpiring);

            // إلغاء أرشفة الإشراف وحده يعيد تنبيهه، والترخيص يبقى خارجًا
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: false));
            context.ChangeTracker.Clear();
            var restored = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.False(restored.IsArchived);
            Assert.Null(restored.ArchivedAt);

            var afterUnarchive = SmartAlertsService.Load(context, Today, 12, 30);
            Assert.Contains(afterUnarchive, a => a.Kind == SmartAlertKind.Receivable
                && a.Title.Contains("SUP-T-ARCH") && a.Amount == 6000m);
            Assert.DoesNotContain(afterUnarchive, a => a.Title.Contains("LIC-T-ARCH"));
        }

        [Fact]
        public async Task Archive_StoredExpiryNotification_HiddenFromBadge_CleanupMarksRead()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            foreach (var (id, type) in new[]
            {
                (seed.Supervision.ID, "SupervisionContract"),
                (seed.License.ID, "LicenseContract")
            })
            {
                context.Notifications.Add(new Notification
                {
                    Title = "عقد قرب ينتهي تجريبي",
                    Message = "نص تجريبي",
                    Type = NotificationType.ContractExpiring,
                    Priority = NotificationPriority.High,
                    IsRead = false,
                    CreatedAt = Today.AddDays(-2),
                    RelatedEntityId = id,
                    RelatedEntityType = type
                });
            }
            context.SaveChanges();

            var service = new NotificationService(context);
            // قبل الأرشفة: مكرر مع التنبيه الحي فمخفي من الشارة
            Assert.Equal(2, service.HiddenLiveDuplicateNotificationIds().Count);
            Assert.Equal(0, service.GetUnreadCount());

            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true);

            // بعد الأرشفة لا تنبيه حي يغطيهما، ومع ذلك يبقيان
            // مخفيين من الشارة فورًا لا عند التنظيف الدوري
            Assert.Equal(2, service.HiddenLiveDuplicateNotificationIds().Count);
            Assert.Equal(0, service.GetUnreadCount());
            Assert.DoesNotContain(
                SmartAlertsService.Load(context, Today, 12, 30),
                a => a.Kind == SmartAlertKind.ContractExpiring);

            // والتنظيف يعلّمهما مقروءين لا يحذفهما
            Assert.Equal(2, service.CleanupExpiredNotifications());
            context.ChangeTracker.Clear();
            var stored = await context.Notifications.AsNoTracking().ToListAsync();
            Assert.Equal(2, stored.Count);
            Assert.All(stored, n => Assert.True(n.IsRead));
        }

        [Fact]
        public async Task Migration_LegacyContracts_GetArchiveColumns_DefaultNotArchived_NumbersUnchanged()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, "legacy.db")};Pooling=False")
                .Options;
            using (var context = new AppDbContext(options))
            {
                var migrator = context.Database.GetService<IMigrator>();
                await migrator.MigrateAsync("20261219170000_AddSupervisionFeeItems");

                // عميل ومهندس حقيقيان أولًا فلا تعطيل لمفاتيح
                // خارجية ولا عقد يتيم يفشل عنده فحص الهجرات
                // التالية (إعادة بناء جدولي العقود)
                await context.Database.ExecuteSqlRawAsync(@"
INSERT INTO Clients
    (ID, ClientCode, OwnerName, GroundFloor, HasWaterTank,
     HasMezzanineFloor, UpdatedAtUtc, SyncId)
VALUES (1, 'C-LEGACY', 'عميل قائم', 1, 0, 0,
        '2026-01-01', 'legacy-contract-archive-client-1');
INSERT INTO Engineers
    (Id, Name, EngineeringRegistry, SyndicateRegistration)
VALUES (1, 'مهندس قائم', '', '');
INSERT INTO ProfessionalSupervisionContracts
    (ID, ClientId, EngineerId, ContractDate, ContractNumber, FeesType,
     FeesPercentage, ContractKind, BuildingLicenseNumber, BuildingModel,
     ContractDuration, ContractEndDate, EngineerLicenseNumber,
     EngineerObligations, EngineerPhone, EngineerTaxId, FeeBasisDescription,
     Notes, OfficeAddress, OfficeLicenseNumber, OfficeName, OfficePhone,
     OfficeTaxNumber, OwnerObligations, PaymentMethod, PaymentSchedule,
     PlotArea, PlotDistrict, PlotLocation, PlotNeighborhood, PlotNumber,
     ProjectName, ScopeOtherWork, VisitSchedule, CreatedAt,
     ScopeConcreteWorks, ScopeElectricalWorks, ScopeFinishingWorks,
     ScopeFlooringWorks, ScopeInsulationWorks, ScopeMasonryWorks,
     ScopePaintingWorks, ScopePlasterWorks, ScopePlumbingWorks)
VALUES (1, 1, 1, '2026-01-01', 'SUP-LEGACY', 'مبلغ ثابت',
        '0', 2, '', '', '', '', '', '', '', '', '',
        '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '',
        '2026-01-01', 0, 0, 0, 0, 0, 0, 0, 0, 0);
INSERT INTO ProfessionalLicenseContracts
    (ID, ClientId, EngineerId, ContractDate, ContractNumber, CreatedAt,
     ClientResponsibilities, DownPaymentAmount, EstimatedDurationDays,
     EngineerDetails, EngineerLicenseNumber, EngineerPhone, EngineerTaxId,
     HasDownPayment, Notes, OfficeAddress, OfficeLicenseNumber, OfficeName,
     OfficePhone, OfficeResponsibilities, OfficeTaxNumber, OtherService,
     PaymentMethod, PaymentSchedule, PlotArea, PlotDistrict, PlotLocation,
     PlotNeighborhood, PlotNumber, ServiceArchitecturalDesign,
     ServiceBuildingLicense, ServiceCivilProtection, ServiceDescription,
     ServiceDrawings, ServiceEMDesign, ServiceElectricityMeter,
     ServiceInsuranceCoverage, ServiceModifyDrawings, ServiceOperationLicense,
     ServiceReconciliation, ServiceStructuralDesign,
     ServiceSupervisionCertificate, ServiceType, ServiceWaterMeter, TotalFees)
VALUES (1, 1, 1, '2026-01-01', 'LIC-LEGACY', '2026-01-01',
        '', '0', 0, '', '', '', '', 0, '', '', '', '', '', '', '', '',
        '', '', '', '', '', '', '', 0, 0, 0, '', 0, 0, 0, 0, 0, 0, 0, 0,
        0, '', 0, '8000');
INSERT INTO SupervisionFeeAccruals
    (Id, SupervisionContractId, SiteProjectId, StageId, SourceType, SourceId,
     Amount, BasisAmount, AppliedPercentage, CreatedAt, UpdatedAtUtc, SyncId)
VALUES (1, 1, NULL, NULL, 3, NULL, '5000', NULL, NULL,
        '2026-01-10', '2026-01-10', 'legacy-archive-accrual-1');");

                await migrator.MigrateAsync();
                // تشغيل الترحيلات مرة أخرى لا يعيد تطبيقها ولا يرمي
                await migrator.MigrateAsync();
            }

            using var fresh = new AppDbContext(options);
            var supervision = await fresh.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync();
            var license = await fresh.ProfessionalLicenseContracts
                .AsNoTracking().SingleAsync();
            Assert.False(supervision.IsArchived);
            Assert.Null(supervision.ArchivedAt);
            Assert.False(license.IsArchived);
            Assert.Null(license.ArchivedAt);
            Assert.Equal(8000m, license.TotalFees);
            Assert.Equal(5000m, await fresh.SupervisionFeeAccruals
                .SumAsync(a => a.Amount));
            Assert.Empty(await fresh.Database.GetPendingMigrationsAsync());
            Assert.False(fresh.Database.HasPendingModelChanges());
        }

        [Fact]
        public async Task SupervisionEdit_SetValuesFromFreshObject_KeepsArchivedAndOutOfAlerts()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt);
            context.ChangeTracker.Clear();

            // مسار نموذج الإشراف نفسه: عقد قائم متعقَّب + كائن
            // تعديل جديد بافتراضي IsArchived=false/ArchivedAt=null
            // ثم SetValues — كان يلغي الأرشفة صامتًا
            var existing = await context.ProfessionalSupervisionContracts
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            var edited = new ProfessionalSupervisionContract
            {
                ID = existing.ID,
                ContractNumber = existing.ContractNumber,
                ClientId = existing.ClientId,
                EngineerId = existing.EngineerId,
                ContractDate = existing.ContractDate,
                EndDate = existing.EndDate,
                FeesType = existing.FeesType,
                ContractKind = existing.ContractKind,
                TotalFees = 12000m,
                Notes = "تعديل تجريبي بعد الأرشفة",
                CreatedAt = existing.CreatedAt,
                UpdatedAt = DateTime.Now
            };
            Assert.False(edited.IsArchived);
            Assert.Null(edited.ArchivedAt);
            ContractArchiveService.PreserveArchiveState(existing, edited);
            context.Entry(existing).CurrentValues.SetValues(edited);
            await context.SaveChangesAsync();

            context.ChangeTracker.Clear();
            var saved = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.True(saved.IsArchived);
            Assert.Equal(archivedAt, saved.ArchivedAt);
            Assert.Equal(12000m, saved.TotalFees);
            Assert.Equal("تعديل تجريبي بعد الأرشفة", saved.Notes);
            // ولم يعد للقائمة التشغيلية: لا تنبيه مستحق/انتهاء له
            Assert.DoesNotContain(
                SmartAlertsService.Load(context, Today, 12, 30),
                a => a.Title.Contains("SUP-T-ARCH"));
        }

        [Fact]
        public async Task LicenseEdit_FieldCopyFromFreshObject_KeepsArchivedAndOutOfAlerts()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true, archivedAt);
            context.ChangeTracker.Clear();

            // مسار نموذج الترخيص: كائن جديد ثم نسخ حقول الشاشة
            // حقلًا حقلًا على القائم المتعقَّب + Update، مع إعادة
            // حالة الأرشفة المحفوظة صراحة كما في النموذج
            var existing = await context.ProfessionalLicenseContracts
                .SingleAsync(c => c.ID == seed.License.ID);
            var edited = new ProfessionalLicenseContract
            {
                ContractNumber = existing.ContractNumber,
                ClientId = existing.ClientId,
                EngineerId = existing.EngineerId,
                ContractDate = existing.ContractDate,
                EndDate = existing.EndDate,
                TotalFees = 9000m,
                Notes = "تعديل تجريبي بعد الأرشفة"
            };
            ContractArchiveService.PreserveArchiveState(existing, edited);
            existing.TotalFees = edited.TotalFees;
            existing.Notes = edited.Notes;
            existing.IsArchived = edited.IsArchived;
            existing.ArchivedAt = edited.ArchivedAt;
            existing.UpdatedAt = DateTime.Now;
            context.ProfessionalLicenseContracts.Update(existing);
            await context.SaveChangesAsync();

            context.ChangeTracker.Clear();
            var saved = await context.ProfessionalLicenseContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.License.ID);
            Assert.True(saved.IsArchived);
            Assert.Equal(archivedAt, saved.ArchivedAt);
            Assert.Equal(9000m, saved.TotalFees);
            Assert.DoesNotContain(
                SmartAlertsService.Load(context, Today, 12, 30),
                a => a.Title.Contains("LIC-T-ARCH"));
        }

        [Fact]
        public async Task DirectSave_FlippingArchiveStateOutsideService_RejectedDbUnchanged()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true, archivedAt);
            context.ChangeTracker.Clear();

            // إلغاء أرشفة صامت على طريقة SetValues القديمة
            // (بلا PreserveArchiveState) يُرفض ولا يُحفظ شيء
            var supervision = await context.ProfessionalSupervisionContracts
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            var fresh = new ProfessionalSupervisionContract
            {
                ID = supervision.ID,
                ContractNumber = supervision.ContractNumber,
                ClientId = supervision.ClientId,
                EngineerId = supervision.EngineerId,
                ContractDate = supervision.ContractDate,
                FeesType = supervision.FeesType,
                ContractKind = supervision.ContractKind,
                TotalFees = supervision.TotalFees,
                Notes = "محاولة إلغاء صامت",
                CreatedAt = supervision.CreatedAt
            };
            context.Entry(supervision).CurrentValues.SetValues(fresh);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync());
            Assert.Contains("أرشفة", ex.Message);
            context.ChangeTracker.Clear();

            // ومسح ArchivedAt وحده على ترخيص مؤرشف يُرفض أيضًا
            var license = await context.ProfessionalLicenseContracts
                .SingleAsync(c => c.ID == seed.License.ID);
            license.ArchivedAt = null;
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync());
            context.ChangeTracker.Clear();

            var savedSupervision = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            var savedLicense = await context.ProfessionalLicenseContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.License.ID);
            Assert.True(savedSupervision.IsArchived);
            Assert.Equal(archivedAt, savedSupervision.ArchivedAt);
            Assert.NotEqual("محاولة إلغاء صامت", savedSupervision.Notes);
            Assert.True(savedLicense.IsArchived);
            Assert.Equal(archivedAt, savedLicense.ArchivedAt);

            // وإلغاء الأرشفة الصريح من الخدمة ما زال يعمل
            Assert.True(await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: false));
            context.ChangeTracker.Clear();
            var restored = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.False(restored.IsArchived);
            Assert.Null(restored.ArchivedAt);
        }

        [Fact]
        public async Task DetachedUpdate_FlippingArchiveState_RejectedDbUnchanged()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true, archivedAt);
            context.ChangeTracker.Clear();

            // كيان منفصل يصل بـUpdate(): OriginalValues عنده هي
            // قيمه الحالية، فالمقارنة بها وحدها كانت تُمرّر قلب
            // الأرشفة — الحارس يقارن بقيم القاعدة نفسها
            var detachedSupervision = await context
                .ProfessionalSupervisionContracts.AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            detachedSupervision.IsArchived = false;
            detachedSupervision.ArchivedAt = null;
            detachedSupervision.Notes = "إلغاء أرشفة منفصل";
            context.ProfessionalSupervisionContracts.Update(detachedSupervision);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync());
            Assert.Contains("أرشفة", ex.Message);
            context.ChangeTracker.Clear();

            // ومسح ArchivedAt وحده على ترخيص منفصل بحفظ متزامن
            var detachedLicense = await context
                .ProfessionalLicenseContracts.AsNoTracking()
                .SingleAsync(c => c.ID == seed.License.ID);
            detachedLicense.ArchivedAt = null;
            context.ProfessionalLicenseContracts.Update(detachedLicense);
            Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
            context.ChangeTracker.Clear();

            var savedSupervision = await context
                .ProfessionalSupervisionContracts.AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            var savedLicense = await context
                .ProfessionalLicenseContracts.AsNoTracking()
                .SingleAsync(c => c.ID == seed.License.ID);
            Assert.True(savedSupervision.IsArchived);
            Assert.Equal(archivedAt, savedSupervision.ArchivedAt);
            Assert.NotEqual("إلغاء أرشفة منفصل", savedSupervision.Notes);
            Assert.True(savedLicense.IsArchived);
            Assert.Equal(archivedAt, savedLicense.ArchivedAt);
        }

        [Fact]
        public async Task DetachedUpdate_SameArchiveState_OtherFieldsSave()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            var archivedAt = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Local);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true, archivedAt);
            context.ChangeTracker.Clear();

            // تحديث منفصل بنفس حالة الأرشفة كما في القاعدة لا
            // يُرفض خطأً: تعديل الحقول الأخرى يمرّ والأرشفة تبقى
            var detached = await context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            detached.Notes = "تعديل منفصل مشروع";
            context.ProfessionalSupervisionContracts.Update(detached);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var saved = await context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.True(saved.IsArchived);
            Assert.Equal(archivedAt, saved.ArchivedAt);
            Assert.Equal("تعديل منفصل مشروع", saved.Notes);
        }

        [Fact]
        public async Task ExplicitArchive_OtherPendingFlipInSameSave_StillRejected()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.License,
                seed.License.ID, archived: true);
            context.ChangeTracker.Clear();

            // قلب معلّق على الترخيص في السياق نفسه، ثم أرشفة
            // صريحة للإشراف: السماح مقيد بعقد الأرشفة وحده فلا
            // يمرّ قلب الترخيص معه، ولا يُحفظ أيٌّ منهما
            var license = await context.ProfessionalLicenseContracts
                .SingleAsync(c => c.ID == seed.License.ID);
            license.IsArchived = false;
            license.ArchivedAt = null;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ContractArchiveService.SetArchivedAsync(
                    context, ProfessionalContractKind.Supervision,
                    seed.Supervision.ID, archived: true));
            context.ChangeTracker.Clear();

            var savedLicense = await context.ProfessionalLicenseContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.License.ID);
            var savedSupervision = await context
                .ProfessionalSupervisionContracts.AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.True(savedLicense.IsArchived);
            Assert.False(savedSupervision.IsArchived);
        }

        [Fact]
        public async Task RawSqlArchiveChange_SyncMergePath_UnaffectedByGuard()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);

            // حل تعارضات المزامنة/الدمج بـSQL صريح باختيار
            // المستخدم لا يمرّ بـSaveChanges فلا يكسره الحارس
            await context.Database.ExecuteSqlRawAsync(
                "UPDATE ProfessionalSupervisionContracts " +
                "SET IsArchived = 1, ArchivedAt = '2026-12-19 20:00:00' " +
                "WHERE ID = {0}", seed.Supervision.ID);
            context.ChangeTracker.Clear();
            var saved = await context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.True(saved.IsArchived);
            Assert.NotNull(saved.ArchivedAt);
        }

        [Fact]
        public async Task QuickCreate_ArchivedContractProgrammaticLink_RejectedNothingCreated()
        {
            using var context = NewContext();
            var seed = SeedContracts(context);
            await ContractArchiveService.SetArchivedAsync(
                context, ProfessionalContractKind.Supervision,
                seed.Supervision.ID, archived: true);
            context.ChangeTracker.Clear();

            // إرسال برمجي بمعرّف العقد المؤرشف مباشرة، متجاوزًا
            // قائمة الخيارات التي تستبعده أصلًا
            var service = new QuickClientDirectMaterialService(context);
            var input = new QuickClientDirectMaterialInput(
                ClientId: seed.Supervision.ClientId,
                Description: "حديد تسليح تجريبي",
                Amount: 1000m, Quantity: null, UnitPrice: null,
                Unit: "طن", Date: new DateTime(2026, 1, 10),
                SupplierMode: QuickSupplierMode.Unknown,
                RegisteredSupplierId: null, FreeTextSupplierName: null,
                SupervisionContractId: seed.Supervision.ID,
                SiteProjectId: null, Notes: null);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CreateAsync(input, "مستخدم تجريبي"));
            Assert.Contains("مؤرشف", ex.Message);

            context.ChangeTracker.Clear();
            Assert.Empty(await context.PurchaseInvoices.AsNoTracking().ToListAsync());
            var saved = await context.ProfessionalSupervisionContracts
                .AsNoTracking().SingleAsync(c => c.ID == seed.Supervision.ID);
            Assert.True(saved.IsArchived);
        }

        [Fact]
        public void EditFormsAndPage_GuardArchivedAndPreserveArchiveState()
        {
            string root = RepoRoot();
            string supervisionForm = File.ReadAllText(Path.Combine(
                root, "SupervisionContractForm.xaml.cs"));
            string licenseForm = File.ReadAllText(Path.Combine(
                root, "LicenseContractForm.xaml.cs"));
            string page = ReadPartialAware(
                root, "ProfessionalContractsPage.xaml.cs");

            // النموذجان يحفظان العلمين ويمنعان حفظ المؤرشف
            Assert.Contains("PreserveArchiveState", supervisionForm);
            Assert.Contains("PreserveArchiveState", licenseForm);
            Assert.Contains("ArchivedEditBlockedMessage", supervisionForm);
            Assert.Contains("ArchivedEditBlockedMessage", licenseForm);
            // الصفحة تعطّل التعديل للمؤرشف وتعالج النقر المزدوج،
            // وتبقي الطباعة/التصدير مفعّلين بالتحديد وحده
            Assert.Contains("EditButton.IsEnabled = hasSelection && !selected!.IsArchived", page);
            Assert.Contains("ArchivedEditBlockedMessage", page);
            Assert.Contains(
                "new[] { PrintButton, ExportWordButton, ExportPdfButton, DeleteButton }",
                page);
        }

        [Fact]
        public void ContractsPage_HasArchiveButtonAndShowArchivedToggle()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(
                root, "ProfessionalContractsPage.xaml"));
            string code = ReadPartialAware(
                root, "ProfessionalContractsPage.xaml.cs");

            Assert.Contains("x:Name=\"ArchiveButton\"", xaml);
            Assert.Contains("Click=\"ArchiveButton_Click\"", xaml);
            Assert.Contains("x:Name=\"ShowArchivedCheckBox\"", xaml);
            Assert.Contains("إظهار المؤرشفة", xaml);
            Assert.Contains("ContractArchiveService.SetArchivedAsync", code);
            Assert.Contains("إلغاء الأرشفة", code);
            // رسالة منع الحذف تشير لزر موجود فعلًا الآن: نصها في
            // خدمة الحذف (BlockedMessage) والصفحة تعرضه كما هو
            string deletionService = File.ReadAllText(Path.Combine(
                root, "Services", "ContractDeletionService.cs"));
            Assert.Contains("أرشف العقد من زر «أرشفة»", deletionService);
            Assert.Contains("deletion.BlockedMessage", code);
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
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
