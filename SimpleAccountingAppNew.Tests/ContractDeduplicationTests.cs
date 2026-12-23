using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تنظيف العقود المكررة من تحويل النظام القديم وحارس منع تكرار
    /// التحويل — بيانات اصطناعية فقط على قاعدة SQLite مؤقتة لكل اختبار،
    /// لا تُمسّ أي قاعدة حقيقية. القواعد المختبرة: مكرر مطابق بعلامة
    /// التحويل وغير مرتبط يُنظَّف لنسخة واحدة (الأقدم)، أي ارتباط بأي
    /// نسخة يمنع حذف المجموعة كلها، التشغيل الثاني بلا أثر، والتحويل
    /// لا ينشئ عقدًا موجودًا برقمه ولو تكرر الصف القديم في الدفعة نفسها.
    /// </summary>
    [Collection("PermissionService")]
    public class ContractDeduplicationTests
    {
        private const string Marker = ContractDeduplicationService.LegacyConversionNoteMarker;
        private static readonly DateTime ContractDate = new(2026, 1, 15);

        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public Client Client { get; }
            public Engineer Engineer { get; }
            public List<string> Logs { get; } = new();

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-contract-dedup-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();

                Client = new Client
                {
                    ClientCode = "C-DEDUP",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                Engineer = new Engineer { Name = "مهندس تجريبي" };
                Context.Clients.Add(Client);
                Context.Engineers.Add(Engineer);
                Context.SaveChanges();
            }

            public ProfessionalSupervisionContract AddSupervision(
                string number = "CTR-2026-001", decimal? fees = 50000m,
                string? notes = null, int? clientId = null)
            {
                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = number,
                    ContractDate = ContractDate,
                    ClientId = clientId ?? Client.ID,
                    EngineerId = Engineer.Id,
                    FeesType = "مبلغ ثابت",
                    TotalFees = fees,
                    Notes = notes ?? Marker
                };
                Context.ProfessionalSupervisionContracts.Add(contract);
                Context.SaveChanges();
                return contract;
            }

            public ProfessionalLicenseContract AddLicense(
                string number = "CTR-2026-002", decimal fees = 30000m,
                string? notes = null)
            {
                var contract = new ProfessionalLicenseContract
                {
                    ContractNumber = number,
                    ContractDate = ContractDate,
                    ClientId = Client.ID,
                    EngineerId = Engineer.Id,
                    TotalFees = fees,
                    Notes = notes ?? Marker
                };
                Context.ProfessionalLicenseContracts.Add(contract);
                Context.SaveChanges();
                return contract;
            }

            public ContractDeduplicationResult Cleanup() =>
                ContractDeduplicationService.Cleanup(Context, Logs.Add);

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت؛ نظام التشغيل ينظفه لاحقًا */ }
            }
        }

        [Fact]
        public void UnlinkedConvertedDuplicates_CleanedToOneEach_SecondRunNoEffect()
        {
            using var f = new Fixture();
            var supervisionKeeper = f.AddSupervision();
            f.AddSupervision();
            var licenseKeeper = f.AddLicense();
            f.AddLicense();

            var first = f.Cleanup();

            Assert.Equal(1, first.DeletedSupervisionContracts);
            Assert.Equal(1, first.DeletedLicenseContracts);
            Assert.Equal(supervisionKeeper.ID,
                f.Context.ProfessionalSupervisionContracts.Single().ID);
            Assert.Equal(licenseKeeper.ID,
                f.Context.ProfessionalLicenseContracts.Single().ID);
            Assert.Contains(f.Logs, l => l.Contains("CTR-2026-001"));
            Assert.Contains(f.Logs, l => l.Contains("CTR-2026-002"));

            var second = f.Cleanup();
            Assert.Equal(0, second.TotalDeleted);
            Assert.Equal(1, f.Context.ProfessionalSupervisionContracts.Count());
            Assert.Equal(1, f.Context.ProfessionalLicenseContracts.Count());
        }

        [Fact]
        public void ThreeCopies_DeletesOnlyOnePerRun()
        {
            using var f = new Fixture();
            var keeper = f.AddSupervision();
            f.AddSupervision();
            f.AddSupervision();

            Assert.Equal(1, f.Cleanup().TotalDeleted);
            Assert.Equal(2, f.Context.ProfessionalSupervisionContracts.Count());
            Assert.Equal(1, f.Cleanup().TotalDeleted);
            Assert.Equal(keeper.ID,
                f.Context.ProfessionalSupervisionContracts.Single().ID);
            Assert.Equal(0, f.Cleanup().TotalDeleted);
        }

        [Fact]
        public void LinkedCopy_BlocksWholeGroup_EvenWhenOtherCopyUnlinked()
        {
            using var f = new Fixture();
            var linked = f.AddSupervision();
            f.AddSupervision();
            // قيد استحقاق أتعاب مرتبط بالنسخة الأقدم وحدها
            f.Context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = linked.ID,
                SourceType = SupervisionAccrualSource.ManualAdjustment,
                Amount = 1000m
            });
            f.Context.SaveChanges();

            var result = f.Cleanup();

            Assert.Equal(0, result.TotalDeleted);
            Assert.Equal(2, f.Context.ProfessionalSupervisionContracts.Count());
            Assert.Contains(result.SkippedDescriptions,
                s => s.Contains("CTR-2026-001") && s.Contains("SupervisionFeeAccruals"));
        }

        [Fact]
        public void BothCopiesLinkedToDifferentThings_NoDeletion()
        {
            using var f = new Fixture();
            var first = f.AddSupervision();
            var second = f.AddSupervision();
            f.Context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = first.ID,
                SourceType = SupervisionAccrualSource.ManualAdjustment,
                Amount = 1000m
            });
            f.Context.SupervisionFeeTermsHistory.Add(new SupervisionFeeTermsHistory
            {
                SupervisionContractId = second.ID,
                FeesType = "مبلغ ثابت",
                TotalFees = 50000m,
                EffectiveFrom = ContractDate
            });
            f.Context.SaveChanges();

            var result = f.Cleanup();

            Assert.Equal(0, result.TotalDeleted);
            Assert.Equal(2, f.Context.ProfessionalSupervisionContracts.Count());
            Assert.Contains(result.SkippedDescriptions,
                s => s.Contains("SupervisionFeeAccruals") &&
                     s.Contains("SupervisionFeeTermsHistory"));
        }

        [Fact]
        public void LicenseLinkedByServiceExpenseOrDownPayment_NoDeletion()
        {
            using var f = new Fixture();
            var withExpense = f.AddLicense();
            f.AddLicense();
            f.Context.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                LicenseContractId = withExpense.ID,
                Date = ContractDate,
                Description = "رسوم حكومية تجريبية",
                Amount = 500m
            });

            var withDownPayment = f.AddLicense("CTR-2026-003");
            var twin = f.AddLicense("CTR-2026-003");
            twin.HasDownPayment = true;
            twin.DownPaymentAmount = 5000m;
            twin.DownPaymentTransactionId = 999;
            f.Context.SaveChanges();

            var result = f.Cleanup();

            Assert.Equal(0, result.TotalDeleted);
            Assert.Equal(4, f.Context.ProfessionalLicenseContracts.Count());
            Assert.Contains(result.SkippedDescriptions,
                s => s.Contains("CTR-2026-002") && s.Contains("SiteProjectExpenses"));
            Assert.Contains(result.SkippedDescriptions,
                s => s.Contains("CTR-2026-003") && s.Contains("دفعة أولى"));
        }

        [Fact]
        public void NonConvertedOrNonIdenticalDuplicates_NeverTouched()
        {
            using var f = new Fixture();
            // مكرر بلا علامة تحويل — ليس من شأن التنظيف
            f.AddSupervision("CTR-2026-010", notes: "عقد يدوي");
            f.AddSupervision("CTR-2026-010", notes: "عقد يدوي");
            // علامة تحويل لكن أتعاب مختلفة — غير مطابق، يُسجَّل ولا يُحذف
            f.AddLicense("CTR-2026-011", fees: 30000m);
            f.AddLicense("CTR-2026-011", fees: 31000m);

            var result = f.Cleanup();

            Assert.Equal(0, result.TotalDeleted);
            Assert.Equal(2, f.Context.ProfessionalSupervisionContracts.Count());
            Assert.Equal(2, f.Context.ProfessionalLicenseContracts.Count());
            Assert.Contains(result.SkippedDescriptions,
                s => s.Contains("CTR-2026-011") && s.Contains("غير مطابقة"));
        }

        [Fact]
        public void LegacyConversion_DuplicateLegacyRowsAndExistingNumber_CreateOnlyOne()
        {
            using var f = new Fixture();
            // عقد تراخيص موجود أصلًا برقمه في النظام الجديد
            f.AddLicense("CTR-2026-002", notes: "موجود مسبقًا");

            void AddLegacy(ContractType type, string number)
            {
                f.Context.NewContracts.Add(new NewContract
                {
                    ContractType = type,
                    ClientId = f.Client.ID,
                    EngineerId = f.Engineer.Id,
                    ContractDate = ContractDate,
                    ContractNumber = number,
                    TotalFees = 50000m
                });
            }

            // صفّان قديمان بنفس رقم الإشراف في الدفعة نفسها (أحدهما بحالة
            // أحرف مختلفة) + صف تراخيص رقمه موجود أصلًا + صفّا تراخيص مكرران
            AddLegacy(ContractType.SupervisionContract, "CTR-2026-001");
            AddLegacy(ContractType.SupervisionContract, "ctr-2026-001");
            AddLegacy(ContractType.LandLicenseContract, "CTR-2026-002");
            AddLegacy(ContractType.LandLicenseContract, "CTR-2026-005");
            AddLegacy(ContractType.LandLicenseContract, " CTR-2026-005 ");
            f.Context.SaveChanges();

            DataMigration.ConvertLegacyContracts(f.Context);

            Assert.Equal(1, f.Context.ProfessionalSupervisionContracts
                .Count(c => c.ContractNumber == "CTR-2026-001"));
            Assert.Equal(1, f.Context.ProfessionalLicenseContracts
                .Count(c => c.ContractNumber == "CTR-2026-002"));
            Assert.Equal(1, f.Context.ProfessionalLicenseContracts
                .Count(c => c.ContractNumber == "CTR-2026-005"));
            Assert.Equal(0, f.Context.NewContracts.Count());
            Assert.Contains(Marker, f.Context.ProfessionalSupervisionContracts
                .Single(c => c.ContractNumber == "CTR-2026-001").Notes);

            // إعادة ظهور صف قديم بنفس الرقم لاحقًا لا تنشئ نسخة ثانية
            AddLegacy(ContractType.SupervisionContract, "CTR-2026-001");
            f.Context.SaveChanges();
            DataMigration.ConvertLegacyContracts(f.Context);
            Assert.Equal(1, f.Context.ProfessionalSupervisionContracts
                .Count(c => c.ContractNumber == "CTR-2026-001"));
            Assert.Equal(0, f.Context.NewContracts.Count());
        }
    }
}
