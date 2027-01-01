using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 3 (حفظ العمليات): كيانات EF لمجالات CRM
    /// وETA وHR وضبط الموقع والمالية في سياق SQLite معزول
    /// تمامًا (لا AppDbContext ولا Migration ولا بيانات حية).
    /// الاختبارات: مطابقة نموذج EF لخطة الحفظ جدولًا بجدول
    /// وعمودًا بعمود وفهرسًا وقيدًا، وحفظ واسترجاع رسم كامل
    /// لكل مجال، وإنفاذ فعلي للقيود الفريدة وقيود الفحص
    /// وسلوك حذف المفاتيح الخارجية وتوكن التزامن.
    /// </summary>
    public class Plan4OperationsPersistenceTests
    {
        private static readonly DateTime Now =
            new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        private sealed class OperationsDbContext : DbContext
        {
            public OperationsDbContext(
                DbContextOptions<OperationsDbContext> options)
                : base(options)
            {
            }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder) =>
                Plan4OperationsModel.Configure(modelBuilder);
        }

        private sealed class TestDb : IDisposable
        {
            private readonly SqliteConnection _connection;
            private readonly DbContextOptions<OperationsDbContext>
                _options;

            public TestDb()
            {
                _connection = new SqliteConnection(
                    "Data Source=:memory:");
                _connection.Open();
                _options = new DbContextOptionsBuilder<
                        OperationsDbContext>()
                    .UseSqlite(_connection)
                    .Options;
                using var context = CreateContext();
                context.Database.EnsureCreated();
            }

            public OperationsDbContext CreateContext() =>
                new(_options);

            public void Dispose() => _connection.Dispose();
        }

        private static Plan4CrmOpportunityEntity Opportunity(
            long companyId = 1, string opportunityId = "OPP-1") =>
            new()
            {
                CompanyId = companyId,
                OpportunityId = opportunityId,
                ClientName = "عميل تجريبي",
                ClientRef = "C-1",
                Title = "تصميم وترخيص مصنع",
                Stage = 2,
                EstimatedValue = 250000.50m,
                // 99.5 أكبر معجميًا من «100»: يمر فقط لأن قيد
                // الفحص يلفّ العمود بـ CAST AS NUMERIC.
                ProbabilityPercent = 99.5m,
                Currency = "EGP",
                ExpectedCloseDate = new DateOnly(2027, 1, 15),
                NextFollowUpDate = new DateOnly(2026, 12, 28),
                LastActivityDate = new DateOnly(2026, 12, 27),
                OwnerName = "مسؤول المتابعة",
                Source = "إحالة",
                Notes = "ملاحظة",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };

        // ---------- مطابقة نموذج EF لخطة الحفظ ----------

        [Fact]
        public void Model_MatchesPersistencePlan_ForOperationsModules()
        {
            using var db = new TestDb();
            using var context = db.CreateContext();
            var planTables = Plan4PersistencePlan.Current.Tables
                .Where(t => t.Module is Plan4Module.Crm
                    or Plan4Module.Eta or Plan4Module.Hr
                    or Plan4Module.SiteControl
                    or Plan4Module.Finance)
                .ToList();
            Assert.Equal(28, planTables.Count);

            var entities = context.GetService<IDesignTimeModel>()
                .Model.GetEntityTypes().ToList();
            Assert.Equal(planTables.Count, entities.Count);
            Assert.Equal(
                planTables.Select(t => t.Name)
                    .OrderBy(n => n, StringComparer.Ordinal),
                entities.Select(e => e.GetTableName()!)
                    .OrderBy(n => n, StringComparer.Ordinal));

            foreach (var table in planTables)
            {
                var entity = entities.Single(
                    e => e.GetTableName() == table.Name);
                AssertColumns(table, entity);
                AssertIndexes(table, entity);
                AssertForeignKeys(table, entity);
                AssertCheckConstraints(table, entity);
            }
        }

        private static void AssertColumns(
            Plan4Table table, IEntityType entity)
        {
            var properties = entity.GetProperties().ToList();
            Assert.Equal(
                table.Columns.Select(c => c.Name)
                    .OrderBy(n => n, StringComparer.Ordinal),
                properties.Select(p => p.GetColumnName())
                    .OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal(
                table.PrimaryKey,
                entity.FindPrimaryKey()!.Properties
                    .Select(p => p.GetColumnName()).ToList());

            foreach (var column in table.Columns)
            {
                var property = properties.Single(
                    p => p.GetColumnName() == column.Name);
                Assert.Equal(column.IsNullable, property.IsNullable);
                Assert.Equal(
                    ExpectedClrType(column.Type),
                    Nullable.GetUnderlyingType(property.ClrType)
                        ?? property.ClrType);
                Assert.Equal(column.MaxLength,
                    property.GetMaxLength());
                var (precision, scale) = column.Type switch
                {
                    Plan4ColumnType.DecimalMoney =>
                        ((int?)18, (int?)2),
                    Plan4ColumnType.DecimalPercent =>
                        ((int?)9, (int?)4),
                    Plan4ColumnType.DecimalQuantity =>
                        ((int?)18, (int?)3),
                    _ => ((int?)null, (int?)null)
                };
                Assert.Equal(precision, property.GetPrecision());
                Assert.Equal(scale, property.GetScale());
                if (column.Name == "RowVersion")
                    Assert.True(property.IsConcurrencyToken,
                        $"{table.Name}.RowVersion توكن تزامن.");
            }

            var key = entity.FindPrimaryKey()!.Properties.Single();
            Assert.Equal(
                key.ClrType == typeof(Guid)
                    ? ValueGenerated.Never
                    : ValueGenerated.OnAdd,
                key.ValueGenerated);
        }

        private static Type ExpectedClrType(Plan4ColumnType type) =>
            type switch
            {
                Plan4ColumnType.BigInteger => typeof(long),
                Plan4ColumnType.Integer => typeof(int),
                Plan4ColumnType.DecimalMoney => typeof(decimal),
                Plan4ColumnType.DecimalPercent => typeof(decimal),
                Plan4ColumnType.DecimalQuantity => typeof(decimal),
                Plan4ColumnType.Text => typeof(string),
                Plan4ColumnType.LargeText => typeof(string),
                Plan4ColumnType.Boolean => typeof(bool),
                Plan4ColumnType.Date => typeof(DateOnly),
                Plan4ColumnType.TimestampUtc => typeof(DateTime),
                Plan4ColumnType.Guid => typeof(Guid),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(type), type, null)
            };

        private static void AssertIndexes(
            Plan4Table table, IEntityType entity)
        {
            var indexes = entity.GetIndexes().ToList();
            foreach (var planned in table.Indexes)
            {
                var index = indexes.SingleOrDefault(
                    i => i.GetDatabaseName() == planned.Name);
                Assert.NotNull(index);
                Assert.Equal(planned.IsUnique, index!.IsUnique);
                Assert.Equal(planned.Filter, index.GetFilter());
                Assert.Equal(planned.Columns,
                    index.Properties
                        .Select(p => p.GetColumnName()).ToList());
            }

            // الزيادة الوحيدة المسموحة: فهرس EF التلقائي على
            // عمود مفتاح خارجي وحيد لا يغطيه فهرس مخطط.
            var foreignKeyColumns = entity.GetForeignKeys()
                .SelectMany(fk => fk.Properties)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var extra in indexes.Where(i =>
                         table.Indexes.All(
                             p => p.Name != i.GetDatabaseName())))
            {
                var property = Assert.Single(extra.Properties);
                Assert.Contains(property.Name, foreignKeyColumns);
            }
        }

        private static void AssertForeignKeys(
            Plan4Table table, IEntityType entity)
        {
            // مفتاح الشركة مؤجل في الخطة: لا يظهر في النموذج.
            var planned = table.ForeignKeys
                .Where(fk => !fk.IsDeferredExternal).ToList();
            var actual = entity.GetForeignKeys().ToList();
            Assert.Equal(planned.Count, actual.Count);
            foreach (var plannedKey in planned)
            {
                var key = actual.SingleOrDefault(
                    fk => fk.GetConstraintName() == plannedKey.Name);
                Assert.NotNull(key);
                Assert.Equal(plannedKey.Columns,
                    key!.Properties
                        .Select(p => p.GetColumnName()).ToList());
                Assert.Equal(plannedKey.ReferencedTable,
                    key.PrincipalEntityType.GetTableName());
                Assert.Equal(
                    Enum.Parse<DeleteBehavior>(
                        plannedKey.OnDelete.ToString()),
                    key.DeleteBehavior);
            }
        }

        private static void AssertCheckConstraints(
            Plan4Table table, IEntityType entity)
        {
            var actual = entity.GetCheckConstraints().ToList();
            Assert.Equal(
                table.Checks.Select(c => c.Name)
                    .OrderBy(n => n, StringComparer.Ordinal),
                actual.Select(c => c.Name)
                    .OrderBy(n => n, StringComparer.Ordinal));
            foreach (var planned in table.Checks)
            {
                var sql = actual.Single(
                    c => c.Name == planned.Name).Sql;
                // إزالة لفّ CAST وتطبيع اقتباس المعرّفات
                // (الخطة والنموذج يختلفان في الاقتباس من
                // تعبير لآخر) تعيد تعبير الخطة نفسه.
                var unwrapped = Regex.Replace(sql,
                    @"CAST\((""[^""]+""|\w+) AS NUMERIC\)", "$1");
                Assert.Equal(
                    planned.Expression.Replace("\"", ""),
                    unwrapped.Replace("\"", ""));
            }
        }

        [Fact]
        public void Configure_NullModelBuilder_Throws() =>
            Assert.Throws<ArgumentNullException>(
                () => Plan4OperationsModel.Configure(null!));

        // ---------- حفظ واسترجاع كل المجالات ----------

        [Fact]
        public void RoundTrip_AllFiveDomains_SaveAndReload()
        {
            using var db = new TestDb();
            var etaDocumentId = Guid.NewGuid();
            var creditNoteId = Guid.NewGuid();
            var siteItemId = Guid.NewGuid();

            using (var context = db.CreateContext())
            {
                SeedCrm(context);
                SeedEta(context, etaDocumentId, creditNoteId);
                SeedHr(context);
                SeedSite(context, siteItemId);
                SeedFinance(context);
                context.SaveChanges();
            }

            using var verify = db.CreateContext();
            Assert.Equal(1, verify.Set<Plan4CrmOpportunityEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4CrmFollowUpEntity>()
                .Count());
            Assert.Equal(1, verify
                .Set<Plan4CrmOpportunityStageChangeEntity>().Count());
            Assert.Equal(1, verify.Set<Plan4CrmOfferEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4CrmOfferLineEntity>()
                .Count());
            var opportunity = verify
                .Set<Plan4CrmOpportunityEntity>().Single();
            Assert.Equal(99.5m, opportunity.ProbabilityPercent);
            Assert.Equal(250000.50m, opportunity.EstimatedValue);
            Assert.Equal(new DateOnly(2027, 1, 15),
                opportunity.ExpectedCloseDate);

            Assert.Equal(2, verify.Set<Plan4EtaDocumentEntity>()
                .Count());
            Assert.Equal(1, verify
                .Set<Plan4EtaDocumentTransitionEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4EtaSubmissionReceiptEntity>().Count());
            var creditNote = verify.Set<Plan4EtaDocumentEntity>()
                .Single(d => d.Id == creditNoteId);
            Assert.Equal(etaDocumentId,
                creditNote.OriginalDocumentId);
            Assert.Equal(114000m, verify
                .Set<Plan4EtaDocumentEntity>()
                .Single(d => d.Id == etaDocumentId).TotalAmount);

            Assert.Equal(1, verify.Set<Plan4HrPayrollRunEntity>()
                .Count());
            Assert.Equal(3, verify.Set<Plan4HrPayslipLineEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4HrWorkCalendarEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4HrHolidayEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4HrLeavePolicyEntity>()
                .Count());
            Assert.Equal(1, verify.Set<Plan4HrLeaveRequestEntity>()
                .Count());
            Assert.Equal(1, verify
                .Set<Plan4HrTimesheetEntryEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4HrEngineerCapacityEntity>().Count());
            var payslip = verify.Set<Plan4HrPayslipEntity>()
                .Single();
            Assert.Equal(11000m, payslip.NetPay);
            Assert.Equal(12300.25m, payslip.TotalEmploymentCost);

            Assert.Equal(1, verify
                .Set<Plan4SiteControlEvidenceEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4SiteControlHistoryEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4SiteEscalationOutboxEntity>().Count());
            Assert.Equal(siteItemId, verify
                .Set<Plan4SiteControlEvidenceEntity>()
                .Single().ItemId);

            Assert.Equal(1, verify
                .Set<Plan4FinanceCommitmentEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4FinanceCommitmentMovementEntity>()
                .Count());
            Assert.Equal(1, verify
                .Set<Plan4FinanceOpenItemEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4FinanceOpenItemAllocationEntity>()
                .Count());
            Assert.Equal(1, verify
                .Set<Plan4FinanceRetentionEntity>().Count());
            Assert.Equal(1, verify
                .Set<Plan4FinanceRetentionMovementEntity>()
                .Count());
            var tranches = verify
                .Set<Plan4FinanceRetentionTrancheEntity>().ToList();
            Assert.Equal(2, tranches.Count);
            Assert.Equal(100m, tranches.Sum(t => t.Percent));
        }

        private static void SeedCrm(OperationsDbContext context)
        {
            var opportunity = Opportunity();
            context.Add(opportunity);
            context.Add(new Plan4CrmFollowUpEntity
            {
                Opportunity = opportunity,
                FollowUpId = "FU-1",
                Title = "متابعة العرض",
                DueDate = new DateOnly(2026, 12, 28),
                OwnerName = "مسؤول المتابعة",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
            context.Add(new Plan4CrmOpportunityStageChangeEntity
            {
                Opportunity = opportunity,
                FromStage = 1,
                ToStage = 2,
                IsReopen = false,
                ChangedAtUtc = Now,
                ChangedByRef = "USER-1",
                Reason = "اكتملت المتطلبات"
            });
            var offer = new Plan4CrmOfferEntity
            {
                CompanyId = 1,
                OfferId = "OF-1",
                Number = "OF-2026-1",
                Opportunity = opportunity,
                ClientName = "عميل تجريبي",
                ClientRef = "C-1",
                Status = 1,
                Currency = "EGP",
                IssueDate = new DateOnly(2026, 12, 27),
                ValidUntil = new DateOnly(2027, 1, 27),
                DiscountPercent = 5m,
                DiscountAmount = 1000m,
                TaxPercent = 14m,
                Terms = "شروط العرض",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(offer);
            context.Add(new Plan4CrmOfferLineEntity
            {
                Offer = offer,
                LineNumber = 1,
                Description = "تصميم معماري وإنشائي",
                Quantity = 2.5m,
                Unit = "يوم",
                UnitPrice = 4000m
            });
        }

        private static void SeedEta(
            OperationsDbContext context,
            Guid documentId, Guid creditNoteId)
        {
            var document = new Plan4EtaDocumentEntity
            {
                Id = documentId,
                CompanyId = 1,
                InternalId = "INV-1",
                Kind = 0,
                TotalAmount = 114000m,
                PayloadHash = "hash-inv-1",
                PayloadJson = "{}",
                Status = 3,
                Version = 1,
                SignatureReference = "sig-ref",
                SubmissionReference = "sub-ref",
                SubmissionIdempotencyKey = "key-1",
                EtaUuid = "uuid-1",
                SubmissionAttempts = 1,
                SourceInvoiceRef = "SRC-1",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(document);
            context.Add(new Plan4EtaDocumentEntity
            {
                Id = creditNoteId,
                CompanyId = 1,
                InternalId = "CN-1",
                Kind = 1,
                TotalAmount = 1000m,
                PayloadHash = "hash-cn-1",
                Status = 0,
                Version = 1,
                SubmissionAttempts = 0,
                OriginalDocument = document,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
            context.Add(new Plan4EtaDocumentTransitionEntity
            {
                Document = document,
                Sequence = 1,
                FromStatus = 2,
                ToStatus = 3,
                AtUtc = Now,
                Note = "قبول المنظومة",
                ActorRef = "USER-1"
            });
            context.Add(new Plan4EtaSubmissionReceiptEntity
            {
                LocalReceiptId = Guid.NewGuid(),
                CompanyId = 1,
                Document = document,
                IdempotencyKey = "key-1",
                InternalId = "INV-1",
                PayloadHash = "hash-inv-1",
                RecordedAtUtc = Now,
                Status = 1,
                EtaUuid = "uuid-1",
                CompletedAtUtc = Now
            });
        }

        private static void SeedHr(OperationsDbContext context)
        {
            var run = new Plan4HrPayrollRunEntity
            {
                CompanyId = 1,
                PeriodLabel = "2026-12",
                PeriodFrom = new DateOnly(2026, 12, 1),
                PeriodTo = new DateOnly(2026, 12, 31),
                Status = 0,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(run);
            var payslip = new Plan4HrPayslipEntity
            {
                PayrollRun = run,
                EmployeeRef = "EMP-1",
                EmployeeName = "موظف تجريبي",
                BaseSalary = 10000m,
                TotalEarnings = 1500.25m,
                GrossPay = 11500.25m,
                TotalDeductions = 500.25m,
                NetPay = 11000m,
                TotalEmployerCosts = 800m,
                TotalEmploymentCost = 12300.25m,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(payslip);
            context.Add(new Plan4HrPayslipLineEntity
            {
                Payslip = payslip,
                LineNumber = 1,
                Label = "بدل انتقال",
                Kind = 0,
                FixedAmount = 1500.25m,
                ComputedAmount = 1500.25m
            });
            context.Add(new Plan4HrPayslipLineEntity
            {
                Payslip = payslip,
                LineNumber = 2,
                Label = "استقطاع متفق عليه",
                Kind = 1,
                Percent = 5m,
                PercentBaseAmount = 10005m,
                ComputedAmount = 500.25m
            });
            context.Add(new Plan4HrPayslipLineEntity
            {
                Payslip = payslip,
                LineNumber = 3,
                Label = "تكلفة صاحب عمل مدخلة",
                Kind = 2,
                FixedAmount = 800m,
                ComputedAmount = 800m
            });

            var calendar = new Plan4HrWorkCalendarEntity
            {
                CompanyId = 1,
                Name = "تقويم المكتب",
                // الجمعة (5) والسبت (6): 32 + 64.
                WeekendDaysMask = 96,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(calendar);
            context.Add(new Plan4HrHolidayEntity
            {
                WorkCalendar = calendar,
                HolidayDate = new DateOnly(2026, 1, 7),
                Name = "عطلة مدخلة"
            });
            context.Add(new Plan4HrLeavePolicyEntity
            {
                CompanyId = 1,
                EmployeeRef = "EMP-1",
                LeaveType = 0,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                OpeningBalanceDays = 2m,
                EntitlementDays = 21m,
                CarriedOverDays = 3m,
                CarryOverCapDays = 5m,
                AllowNegativeBalance = false,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
            context.Add(new Plan4HrLeaveRequestEntity
            {
                CompanyId = 1,
                RequestId = "LR-1",
                EmployeeRef = "EMP-1",
                LeaveType = 0,
                FromDate = new DateOnly(2027, 1, 4),
                ToDate = new DateOnly(2027, 1, 8),
                Status = 1,
                HalfDayAtStart = false,
                HalfDayAtEnd = true,
                RequestedWorkingDays = 4.5m,
                DecidedByRef = "USER-1",
                DecidedAtUtc = Now,
                DecisionReason = "معتمد",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
            context.Add(new Plan4HrTimesheetEntryEntity
            {
                CompanyId = 1,
                EntryId = "TS-1",
                EmployeeRef = "EMP-1",
                EntryDate = new DateOnly(2026, 12, 27),
                ProjectRef = "PRJ-1",
                Category = 0,
                Hours = 7.5m,
                BillingRate = 500m,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
            context.Add(new Plan4HrEngineerCapacityEntity
            {
                CompanyId = 1,
                EmployeeRef = "EMP-1",
                EmployeeName = "موظف تجريبي",
                PeriodLabel = "2026-12",
                PeriodFrom = new DateOnly(2026, 12, 1),
                PeriodTo = new DateOnly(2026, 12, 31),
                CapacityHours = 176m,
                EmploymentCost = 12300.25m,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            });
        }

        private static Plan4SiteControlItemEntity SiteItem(
            Guid id) => new()
            {
                Id = id,
                CompanyId = 1,
                Code = "RFI-001",
                Kind = 0,
                ProjectRef = "PRJ-1",
                Title = "استفسار عن تفصيلة تسليح",
                Description = "وصف الاستفسار",
                Location = "الدور الأرضي",
                RaisedBy = "مهندس الموقع",
                Responsible = "المكتب الفني",
                Verifier = "الاستشاري",
                EscalationTo = "مدير المشروع",
                DueDate = new DateOnly(2026, 12, 30),
                Priority = 2,
                Status = 1,
                EvidenceBaseline = 0,
                RejectionCount = 0,
                ReopenCount = 0,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };

        private static void SeedSite(
            OperationsDbContext context, Guid itemId)
        {
            var item = SiteItem(itemId);
            context.Add(item);
            context.Add(new Plan4SiteControlEvidenceEntity
            {
                Id = Guid.NewGuid(),
                Item = item,
                EvidenceNumber = 1,
                Kind = 0,
                Reference = "photo://evidence-1",
                Description = "صورة الوضع القائم",
                AddedBy = "مهندس الموقع",
                AddedAtUtc = Now
            });
            context.Add(new Plan4SiteControlHistoryEntity
            {
                Item = item,
                Sequence = 1,
                AtUtc = Now,
                Actor = "مهندس الموقع",
                Action = 1,
                FromStatus = 0,
                ToStatus = 1,
                Note = "فُتح البند"
            });
            context.Add(new Plan4SiteEscalationOutboxEntity
            {
                Item = item,
                Level = 1,
                DaysOverdue = 2,
                DueDate = new DateOnly(2026, 12, 25),
                NotifyPerson = "المكتب الفني",
                Message = "بند متأخر",
                DedupeKey = "dedupe-1",
                CreatedAtUtc = Now
            });
        }

        private static void SeedFinance(OperationsDbContext context)
        {
            var commitment = new Plan4FinanceCommitmentEntity
            {
                CompanyId = 1,
                CommitmentId = "COM-1",
                Direction = 1,
                PartyRef = "SUP-1",
                PartyName = "مورد تجريبي",
                Currency = "EGP",
                CommittedAmount = 100000m,
                InvoicedAmount = 60000m,
                PaidAmount = 40000m,
                SourceRef = "PO-1",
                LastSyncedAtUtc = Now,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(commitment);
            context.Add(new Plan4FinanceCommitmentMovementEntity
            {
                Commitment = commitment,
                Kind = 0,
                Amount = 60000m,
                MovementDate = new DateOnly(2026, 12, 20),
                SourceDocumentRef = "INV-SUP-1",
                IdempotencyKey = "mov-1",
                CreatedAtUtc = Now
            });
            var openItem = new Plan4FinanceOpenItemEntity
            {
                CompanyId = 1,
                OpenItemId = "OI-1",
                Direction = 1,
                PartyRef = "SUP-1",
                PartyName = "مورد تجريبي",
                Currency = "EGP",
                InvoiceDate = new DateOnly(2026, 12, 20),
                DueDate = new DateOnly(2027, 1, 19),
                OriginalAmount = 60000m,
                PaidAmount = 40000m,
                Commitment = commitment,
                SourceDocumentRef = "INV-SUP-1",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(openItem);
            context.Add(new Plan4FinanceOpenItemAllocationEntity
            {
                OpenItem = openItem,
                Amount = 40000m,
                AllocationDate = new DateOnly(2026, 12, 26),
                PaymentRef = "PAY-1",
                IdempotencyKey = "alloc-1",
                CreatedAtUtc = Now
            });
            var retention = new Plan4FinanceRetentionEntity
            {
                CompanyId = 1,
                RetentionId = "RET-1",
                Direction = 1,
                PartyRef = "SUP-1",
                PartyName = "مورد تجريبي",
                Currency = "EGP",
                WithheldAmount = 5000m,
                ReleasedAmount = 2000m,
                ForfeitedAmount = 0m,
                ReleaseDueDate = new DateOnly(2027, 12, 31),
                ContractRef = "CON-1",
                RetentionPercent = 5m,
                CumulativeCapAmount = 10000m,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            context.Add(retention);
            context.Add(new Plan4FinanceRetentionMovementEntity
            {
                Retention = retention,
                Kind = 0,
                Amount = 5000m,
                MovementDate = new DateOnly(2026, 12, 20),
                SourceDocumentRef = "CERT-1",
                IdempotencyKey = "ret-1",
                CreatedAtUtc = Now
            });
            context.Add(new Plan4FinanceRetentionTrancheEntity
            {
                Retention = retention,
                SortOrder = 1,
                Label = "عند التسليم الابتدائي",
                Percent = 40m,
                DueDate = new DateOnly(2027, 6, 30),
                PlannedAmount = 2000m
            });
            context.Add(new Plan4FinanceRetentionTrancheEntity
            {
                Retention = retention,
                SortOrder = 2,
                Label = "عند التسليم النهائي",
                Percent = 60m,
                DueDate = new DateOnly(2027, 12, 31),
                PlannedAmount = 3000m
            });
        }

        // ---------- إنفاذ القيود الفريدة وقيود الفحص ----------

        [Fact]
        public void UniqueIndexes_ScopedByCompany_AndEnforced()
        {
            using var db = new TestDb();
            using (var context = db.CreateContext())
            {
                context.Add(Opportunity(companyId: 1));
                // نفس المعرّف التجاري لشركة أخرى: مسموح.
                context.Add(Opportunity(companyId: 2));
                context.SaveChanges();
            }

            using var duplicate = db.CreateContext();
            duplicate.Add(Opportunity(companyId: 1));
            Assert.Throws<DbUpdateException>(
                () => duplicate.SaveChanges());
        }

        private static void AssertSaveFails(
            Action<OperationsDbContext> seed)
        {
            using var db = new TestDb();
            using var context = db.CreateContext();
            seed(context);
            Assert.Throws<DbUpdateException>(
                () => context.SaveChanges());
        }

        [Fact]
        public void CheckConstraints_RejectInvalidRows()
        {
            // احتمال فوق 100.
            AssertSaveFails(context =>
            {
                var opportunity = Opportunity();
                opportunity.ProbabilityPercent = 100.01m;
                context.Add(opportunity);
            });
            // عرض محوّل (Status=5) بلا مرجع عقد.
            AssertSaveFails(context => context.Add(
                new Plan4CrmOfferEntity
                {
                    CompanyId = 1,
                    OfferId = "OF-X",
                    Status = 5,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                }));
            // مستند ETA مقبول (Status=3) بلا معرّف المنظومة.
            AssertSaveFails(context => context.Add(
                new Plan4EtaDocumentEntity
                {
                    Id = Guid.NewGuid(),
                    CompanyId = 1,
                    InternalId = "INV-X",
                    Kind = 0,
                    TotalAmount = 100m,
                    PayloadHash = "hash-x",
                    Status = 3,
                    Version = 1,
                    SubmissionAttempts = 1,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                }));
            // صافي قسيمة لا يساوي الإجمالي ناقص الاستقطاعات.
            AssertSaveFails(context =>
            {
                var run = new Plan4HrPayrollRunEntity
                {
                    CompanyId = 1,
                    PeriodLabel = "2026-12",
                    Status = 0,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                };
                context.Add(run);
                context.Add(new Plan4HrPayslipEntity
                {
                    PayrollRun = run,
                    EmployeeRef = "EMP-1",
                    EmployeeName = "موظف تجريبي",
                    BaseSalary = 10000m,
                    TotalEarnings = 0m,
                    GrossPay = 10000m,
                    TotalDeductions = 500m,
                    NetPay = 9999m,
                    TotalEmployerCosts = 0m,
                    TotalEmploymentCost = 10000m,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                });
            });
            // ساعات قابلة للفوترة (Category=0) بلا مشروع.
            AssertSaveFails(context => context.Add(
                new Plan4HrTimesheetEntryEntity
                {
                    CompanyId = 1,
                    EntryId = "TS-X",
                    EmployeeRef = "EMP-1",
                    EntryDate = new DateOnly(2026, 12, 27),
                    Category = 0,
                    Hours = 8m,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                }));
            // المحقق هو المسؤول نفسه.
            AssertSaveFails(context =>
            {
                var item = SiteItem(Guid.NewGuid());
                item.Verifier = item.Responsible;
                context.Add(item);
            });
            // شريحة احتجاز بنسبة صفر.
            AssertSaveFails(context =>
            {
                var retention = new Plan4FinanceRetentionEntity
                {
                    CompanyId = 1,
                    RetentionId = "RET-X",
                    Direction = 1,
                    PartyName = "مورد تجريبي",
                    Currency = "EGP",
                    WithheldAmount = 5000m,
                    ReleasedAmount = 0m,
                    ForfeitedAmount = 0m,
                    ReleaseDueDate = new DateOnly(2027, 12, 31),
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                };
                context.Add(retention);
                context.Add(new Plan4FinanceRetentionTrancheEntity
                {
                    Retention = retention,
                    SortOrder = 1,
                    Label = "شريحة",
                    Percent = 0m,
                    DueDate = new DateOnly(2027, 12, 31)
                });
            });
        }

        // ---------- سلوك حذف المفاتيح الخارجية ----------

        [Fact]
        public void DeleteOpportunity_CascadesFollowUps_NullsOfferLink()
        {
            using var db = new TestDb();
            long opportunityId;
            using (var context = db.CreateContext())
            {
                var opportunity = Opportunity();
                context.Add(opportunity);
                context.Add(new Plan4CrmFollowUpEntity
                {
                    Opportunity = opportunity,
                    FollowUpId = "FU-1",
                    Title = "متابعة",
                    DueDate = new DateOnly(2026, 12, 28),
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                });
                context.Add(new Plan4CrmOfferEntity
                {
                    CompanyId = 1,
                    OfferId = "OF-1",
                    Opportunity = opportunity,
                    Status = 0,
                    RowVersion = 1,
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                });
                context.SaveChanges();
                opportunityId = opportunity.Id;
            }

            using (var context = db.CreateContext())
            {
                var opportunity = context
                    .Set<Plan4CrmOpportunityEntity>()
                    .Single(o => o.Id == opportunityId);
                context.Remove(opportunity);
                context.SaveChanges();
            }

            using var verify = db.CreateContext();
            Assert.Equal(0, verify.Set<Plan4CrmFollowUpEntity>()
                .Count());
            Assert.Null(verify.Set<Plan4CrmOfferEntity>()
                .Single().OpportunityId);
        }

        [Fact]
        public void DeletePrincipal_WithRestrictChildren_IsRejected()
        {
            // دليل موقع يمنع حذف البند (Restrict).
            using (var db = new TestDb())
            {
                var itemId = Guid.NewGuid();
                using (var context = db.CreateContext())
                {
                    var item = SiteItem(itemId);
                    context.Add(item);
                    context.Add(new Plan4SiteControlEvidenceEntity
                    {
                        Id = Guid.NewGuid(),
                        Item = item,
                        EvidenceNumber = 1,
                        Kind = 0,
                        Reference = "photo://evidence-1",
                        AddedBy = "مهندس الموقع",
                        AddedAtUtc = Now
                    });
                    context.SaveChanges();
                }

                using var delete = db.CreateContext();
                delete.Remove(delete
                    .Set<Plan4SiteControlItemEntity>()
                    .Single(i => i.Id == itemId));
                Assert.Throws<DbUpdateException>(
                    () => delete.SaveChanges());
            }

            // حركة التزام تمنع حذف الالتزام (Restrict).
            using (var db = new TestDb())
            {
                long commitmentId;
                using (var context = db.CreateContext())
                {
                    var commitment =
                        new Plan4FinanceCommitmentEntity
                        {
                            CompanyId = 1,
                            CommitmentId = "COM-1",
                            Direction = 1,
                            PartyName = "مورد تجريبي",
                            Currency = "EGP",
                            CommittedAmount = 100000m,
                            InvoicedAmount = 60000m,
                            PaidAmount = 0m,
                            RowVersion = 1,
                            CreatedAtUtc = Now,
                            UpdatedAtUtc = Now
                        };
                    context.Add(commitment);
                    context.Add(
                        new Plan4FinanceCommitmentMovementEntity
                        {
                            Commitment = commitment,
                            Kind = 0,
                            Amount = 60000m,
                            MovementDate =
                                new DateOnly(2026, 12, 20),
                            CreatedAtUtc = Now
                        });
                    context.SaveChanges();
                    commitmentId = commitment.Id;
                }

                using var delete = db.CreateContext();
                delete.Remove(delete
                    .Set<Plan4FinanceCommitmentEntity>()
                    .Single(c => c.Id == commitmentId));
                Assert.Throws<DbUpdateException>(
                    () => delete.SaveChanges());
            }
        }

        // ---------- توكن التزامن ----------

        [Fact]
        public void RowVersion_StaleUpdate_ThrowsConcurrency()
        {
            using var db = new TestDb();
            using (var context = db.CreateContext())
            {
                context.Add(Opportunity());
                context.SaveChanges();
            }

            using var first = db.CreateContext();
            using var second = db.CreateContext();
            var firstCopy = first.Set<Plan4CrmOpportunityEntity>()
                .Single();
            var secondCopy = second
                .Set<Plan4CrmOpportunityEntity>().Single();

            firstCopy.Title = "عنوان محدّث أولًا";
            firstCopy.RowVersion++;
            first.SaveChanges();

            secondCopy.Title = "عنوان متأخر";
            secondCopy.RowVersion++;
            Assert.Throws<DbUpdateConcurrencyException>(
                () => second.SaveChanges());
        }
    }
}
