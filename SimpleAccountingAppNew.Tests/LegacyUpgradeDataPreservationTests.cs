using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// حفظ البيانات عند الترقية من قاعدة قديمة (2026-12-26):
    /// تحويل عقود الإشراف/التراخيص القديمة لا يحذف عقدًا غير
    /// مطابق ولا دفعاته وبنوده ونصه، والترحيلات القديمة
    /// المدمرة (حذف العينات بالمفتاح، إسقاط جدولي العقود
    /// الأقدم، إسقاط أعمدة نطاق الإشراف، حذف المعاملات
    /// اليتيمة) تحفظ البيانات الحقيقية. بيانات اصطناعية فقط
    /// على قواعد SQLite مؤقتة مرحّلة من نقاط قديمة فعلية.
    /// </summary>
    [Collection("PermissionService")]
    public class LegacyUpgradeDataPreservationTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-legacy-upgrade-" + Guid.NewGuid().ToString("N"));

        public LegacyUpgradeDataPreservationTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        private static object? Scalar(AppDbContext context, string sql)
        {
            using var command = context.Database.GetDbConnection()
                .CreateCommand();
            if (command.Connection!.State != System.Data.ConnectionState.Open)
                command.Connection.Open();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }

        [Fact]
        public void LegacySupervision_NonEquivalentNumberConflict_PreservesDetailsAndPayments()
        {
            using var context = NewContext("convert.db");
            context.Database.EnsureCreated();
            var client = new Client
            {
                ClientCode = "C-LEG", OwnerName = "عميل تجريبي",
                PhoneNumber = "01000000000"
            };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            context.Clients.Add(client);
            context.Engineers.Add(engineer);
            context.SaveChanges();

            // عقد مهني قائم بنفس الرقم لكن أتعابه مختلفة: ليس مطابقًا
            context.ProfessionalSupervisionContracts.Add(
                new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-1",
                    ContractDate = new DateTime(2026, 1, 15),
                    ClientId = client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "مبلغ ثابت",
                    TotalFees = 999m,
                    Notes = "عقد يدوي قائم"
                });

            var legacy = new NewContract
            {
                ContractType = ContractType.SupervisionContract,
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = new DateTime(2026, 1, 15),
                ContractNumber = "SUP-1",
                EndDate = new DateTime(2027, 1, 15),
                TotalCost = 1000000m,
                TotalFees = 0m,
                GrandTotal = 0m,
                Notes = "ملاحظة أصلية"
            };
            context.NewContracts.Add(legacy);
            context.SaveChanges();

            var child = new SupervisionContract
            {
                ContractId = legacy.ID,
                ContractDate = legacy.ContractDate,
                ClientId = client.ID,
                EngineerId = engineer.Id,
                FeeType = "نسبة مئوية",
                FeeAmount = 4.5m,
                FeeDescription = "نسبة من تكلفة التنفيذ",
                FullContractText = "نص العقد الكامل التجريبي"
            };
            context.SupervisionContracts.Add(child);
            context.SaveChanges();
            context.SupervisionItems.Add(new SupervisionItem
            {
                SupervisionContractId = child.ID,
                ItemName = "الهيكل الخرساني",
                ExpectedCost = 800000m,
                FeeType = SupervisionFeeType.Percentage,
                FeePercentage = 4.5m,
                CalculatedFee = 36000m,
                Order = 1
            });
            context.ContractPayments.Add(new ContractPayment
            {
                ContractId = legacy.ID,
                ClientId = client.ID,
                AmountPaid = 12345m,
                RecipientName = "جهة تجريبية"
            });
            // نوع غير معروف: يُترك دون تحويل أو حذف
            context.NewContracts.Add(new NewContract
            {
                ContractType = (ContractType)0,
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractNumber = "LEGACY-CONTRACTS-7",
                TotalFees = 777m
            });
            context.SaveChanges();

            DataMigration.ConvertLegacyContracts(context);

            var converted = context.ProfessionalSupervisionContracts
                .Single(c => c.ContractNumber.Contains("(قديم #"));
            Assert.Equal("نسبة مئوية", converted.FeesType);
            Assert.Equal(4.5m, converted.FeesPercentage);
            Assert.Equal(new DateTime(2027, 1, 15), converted.EndDate);
            Assert.Contains("نص العقد الكامل التجريبي", converted.Notes);
            Assert.Contains("الهيكل الخرساني", converted.Notes);
            Assert.Contains($"[legacy-contract:#{legacy.ID}]", converted.Notes);
            // الأصل ودفعته باقيان أرشيفًا، والمجهول لم يُمس
            Assert.Equal(2, context.NewContracts.Count());
            Assert.Equal(12345m,
                context.ContractPayments.Single().AmountPaid);
            Assert.Equal(999m, context.ProfessionalSupervisionContracts
                .Single(c => c.ContractNumber == "SUP-1").TotalFees);

            // التشغيل الثاني لا ينشئ نسخة أخرى
            DataMigration.ConvertLegacyContracts(context);
            Assert.Equal(2,
                context.ProfessionalSupervisionContracts.Count());
            Assert.Equal(2, context.NewContracts.Count());
        }

        [Fact]
        public void RemoveSampleData_RealRowsWithSampleIds_SurviveUpgrade()
        {
            using var context = NewContext("sample.db");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate("20261007111004_AddEngineerOfficeAddress");

            // العميل/المعاملة/بند التكلفة رقم 1 صارت بيانات حقيقية،
            // وعقد إشراف مهني مرتبط بالعميل والمهندس التجريبيين
            context.Database.ExecuteSqlRaw(
                "UPDATE Clients SET ClientCode='C-REAL', " +
                "OwnerName='عميل حقيقي', PhoneNumber='01099999999', " +
                "IDCardNumber='29901010101010' WHERE ID=1");
            context.Database.ExecuteSqlRaw(
                "UPDATE Transactions SET Amount='7777', " +
                "Notes='معاملة حقيقية' WHERE ID=1");
            context.Database.ExecuteSqlRaw(
                "UPDATE LicenseCostItems SET UnitPrice='999' WHERE Id=1");
            context.Database.ExecuteSqlRaw(@"
INSERT INTO ProfessionalSupervisionContracts
    (ContractDate, ContractNumber, ClientId, EngineerId, OfficeName,
     OfficeAddress, OfficePhone, OfficeTaxNumber, OfficeLicenseNumber,
     EngineerPhone, EngineerTaxId, EngineerLicenseNumber, PlotNumber,
     PlotArea, PlotLocation, PlotDistrict, PlotNeighborhood, ProjectName,
     BuildingLicenseNumber, BuildingModel, ScopeOtherWork, ContractDuration,
     ContractEndDate, VisitSchedule, EngineerObligations, OwnerObligations,
     FeesType, FeesPercentage, TotalFees, FeeBasisDescription, PaymentMethod,
     PaymentSchedule, Notes, CreatedAt, ScopeConcreteWorks,
     ScopeElectricalWorks, ScopeFinishingWorks, ScopeFlooringWorks,
     ScopeInsulationWorks, ScopeMasonryWorks, ScopePaintingWorks,
     ScopePlasterWorks, ScopePlumbingWorks)
VALUES ('2026-01-15','SUP-REAL',1,1,'','','','','','','','','','','','','',
        '','','','','','','','','','مبلغ ثابت',0,'50000','','','','','2026-01-15',
        0,0,0,0,0,0,0,0,0)");

            migrator.Migrate("20261014085110_RemoveSampleData");

            Assert.Equal("عميل حقيقي", Scalar(context,
                "SELECT OwnerName FROM Clients WHERE ID=1"));
            Assert.Equal(1L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM ProfessionalSupervisionContracts " +
                "WHERE ContractNumber='SUP-REAL'")));
            Assert.Equal(1L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM Engineers WHERE Id=1")));
            Assert.Equal("معاملة حقيقية", Scalar(context,
                "SELECT Notes FROM Transactions WHERE ID=1"));
            Assert.Equal(999.0, Convert.ToDouble(Scalar(context,
                "SELECT CAST(UnitPrice AS REAL) FROM LicenseCostItems " +
                "WHERE Id=1")));
            // العينات غير المعدّلة وغير المرتبطة حُذفت كما كان مقصودًا
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM Clients WHERE ID IN (2,3)")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM Transactions WHERE ID IN (2,3)")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM LicenseCostItems WHERE Id BETWEEN 2 AND 7")));
        }

        [Fact]
        public void SupervisionScopeColumns_PreservedIntoObligationsOnUpgrade()
        {
            using var context = NewContext("scope.db");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate("20261003103104_FixProjectNameColumn");
            context.Database.ExecuteSqlRaw(@"
INSERT INTO ProfessionalSupervisionContracts
    (ContractDate, ContractNumber, ClientId, EngineerId, OfficeName,
     OfficeAddress, OfficePhone, OfficeTaxNumber, OfficeLicenseNumber,
     EngineerPhone, EngineerTaxId, EngineerLicenseNumber, PlotNumber,
     PlotArea, PlotLocation, PlotDistrict, PlotNeighborhood, ProjectName,
     BuildingLicenseNumber, BuildingModel, ScopeOtherWork, ContractDuration,
     VisitSchedule, OwnerObligations, FeesType, FeesPercentage, TotalFees,
     FeeBasisDescription, PaymentMethod, PaymentSchedule, Notes, CreatedAt,
     ContractorManagement, TechnicalSupervision, ScopeInteriorFinishes,
     SuspensionTerms, EngineerRoleDescription, ContractEndCondition,
     MaterialProcurement, QuantitySurveying, RedesignServices,
     ScheduleManagement, ScopeConcreteWorks, ScopeElectricalWorks,
     ScopeExteriorFinishes, ScopeFlooringWorks, ScopeInsulationWorks,
     ScopeMasonryWorks, ScopePaintingWorks, ScopePlasterWorks,
     ScopePlumbingWorks, SupervisionOnExecution, SupplierManagement)
VALUES ('2026-01-15','SUP-SCOPE',1,1,'','','','','','','','','','','','','',
        '','','','','','','','مبلغ ثابت',0,'50000','','','','','2026-01-15',
        1,1,1,'يُوقف عند تأخر الدفع','مهندس الإشراف المقيم','تسليم الهيكل',
        0,0,0,0,0,0,0,0,0,0,0,0,0,0,0)");

            migrator.Migrate(
                "20261005133422_AddContractEndDateAndEngineerObligations");

            string obligations = Convert.ToString(Scalar(context,
                "SELECT EngineerObligations FROM " +
                "ProfessionalSupervisionContracts " +
                "WHERE ContractNumber='SUP-SCOPE'"))!;
            Assert.Contains("إدارة المقاولين", obligations);
            Assert.Contains("الإشراف الفني", obligations);
            Assert.Contains("تشطيبات داخلية", obligations);
            Assert.Contains("يُوقف عند تأخر الدفع", obligations);
            Assert.Contains("مهندس الإشراف المقيم", obligations);
            Assert.Contains("تسليم الهيكل", obligations);
            Assert.Equal(1L, Convert.ToInt64(Scalar(context,
                "SELECT ScopeFinishingWorks FROM " +
                "ProfessionalSupervisionContracts " +
                "WHERE ContractNumber='SUP-SCOPE'")));
        }

        [Fact]
        public void OldestContractsTable_PreservedAsUnknownLegacyOnUpgrade()
        {
            using var context = NewContext("oldest.db");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate(
                "20260311153136_AddAuditTrailToTreasuryTransactions");
            context.Database.ExecuteSqlRaw(@"
INSERT INTO Contracts
    (ClientId, ProjectAddress, ContractDate, TotalCost, TotalFees,
     GrandTotal, Notes, CreatedDate, LastModifiedDate)
VALUES (1,'عنوان مشروع تجريبي','2025-10-01','100000','4500','104500',
        'عقد أقدم','2025-10-01','2025-10-02')");
            long contractId = Convert.ToInt64(Scalar(context,
                "SELECT MAX(ID) FROM Contracts"));
            context.Database.ExecuteSqlRaw(
                "INSERT INTO ContractItems (ContractId, ItemDescription, " +
                "Cost, Fees, FeesPercentage, ItemTotal) VALUES " +
                $"({contractId},'بند خرسانة','100000','4500',4.5,'104500')");

            migrator.Migrate("20260414121623_RemoveOldContractsModels");

            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' " +
                "AND name IN ('Contracts','ContractItems')")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT ContractType FROM NewContracts WHERE " +
                $"ContractNumber='LEGACY-CONTRACTS-{contractId}'")));
            string notes = Convert.ToString(Scalar(context,
                "SELECT Notes FROM NewContracts WHERE " +
                $"ContractNumber='LEGACY-CONTRACTS-{contractId}'"))!;
            Assert.Contains("عنوان مشروع تجريبي", notes);
            Assert.Contains("بند خرسانة", notes);
            Assert.Equal(4500.0, Convert.ToDouble(Scalar(context,
                "SELECT CAST(TotalFees AS REAL) FROM NewContracts WHERE " +
                $"ContractNumber='LEGACY-CONTRACTS-{contractId}'")));
        }

        [Fact]
        public void OrphanTransaction_DetachedNotDeletedOnUpgrade()
        {
            using var context = NewContext("orphan.db");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate("20260309134933_FixTransactionTypes");
            // فتح صريح يُبقي الاتصال نفسه للإدخال وإعادة
            // التفعيل، فلا يضيع PRAGMA بإغلاق EF للاتصال
            var connection = context.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
                connection.Open();
            context.Database.ExecuteSqlRaw("PRAGMA foreign_keys=OFF");
            context.Database.ExecuteSqlRaw(@"
INSERT INTO Transactions
    (Amount, ClientId, Date, FromAccount, Item, Notes, Operation,
     PaymentCode, ToAccount, Type)
VALUES ('4321',999,'2026-01-01','','بند حقيقي','ملاحظة أصلية','','','',0)");
            context.Database.ExecuteSqlRaw("PRAGMA foreign_keys=ON");

            migrator.Migrate("20260309135807_DeleteOrphanedTransactions");

            Assert.Equal(1L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM Transactions WHERE Item='بند حقيقي' " +
                "AND ClientId IS NULL")));
            string notes = Convert.ToString(Scalar(context,
                "SELECT Notes FROM Transactions WHERE Item='بند حقيقي'"))!;
            Assert.Contains("ملاحظة أصلية", notes);
            Assert.Contains("عميل محذوف #999", notes);
        }
    }
}
