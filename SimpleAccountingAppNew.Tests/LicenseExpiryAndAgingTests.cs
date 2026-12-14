using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا 18 و19 — انتهاء رخصة صادرة مراقب وباقي أتعاب ترخيص،
    /// وأعمار مديونية وأقدم عهدة مفتوحة. بيانات اصطناعية فقط،
    /// بلا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class LicenseExpiryAndAgingTests
    {
        private static readonly DateTime Today = new(2026, 12, 14);

        // ---------- 18: اشتقاق الانتهاء وحدود التنبيه ----------

        [Fact]
        public void Expiry_DerivedFromIssuePlusDefaultTwelveMonths()
        {
            var expiry = LicenseExpiryLogic.DeriveExpiry(
                new DateTime(2026, 1, 15), licenseMonths: null,
                settingMonths: null, explicitExpiry: null);
            Assert.Equal(new DateTime(2027, 1, 15), expiry);
            Assert.Equal(12, LicenseExpiryLogic.DefaultValidityMonths);
        }

        [Fact]
        public void Expiry_SettingOverridesDefault_AndLicenseOverridesSetting()
        {
            var issue = new DateTime(2026, 1, 15);
            Assert.Equal(new DateTime(2026, 7, 15),
                LicenseExpiryLogic.DeriveExpiry(issue, null, 6, null));
            // مدة الرخصة الخاصة تعلو على إعداد المكتب
            Assert.Equal(new DateTime(2028, 1, 15),
                LicenseExpiryLogic.DeriveExpiry(issue, 24, 6, null));
            // إعداد/مدة غير صالحة ترجع للافتراضي الموثق لا لصفر
            Assert.Equal(new DateTime(2027, 1, 15),
                LicenseExpiryLogic.DeriveExpiry(issue, 0, -3, null));
            Assert.Equal(new DateTime(2027, 1, 15),
                LicenseExpiryLogic.DeriveExpiry(issue, 999, 999, null));
        }

        [Fact]
        public void Expiry_ExplicitWrittenDateWins_AndNoIssueNoInventedDate()
        {
            Assert.Equal(new DateTime(2026, 6, 30),
                LicenseExpiryLogic.DeriveExpiry(
                    new DateTime(2026, 1, 15), 12, 12, new DateTime(2026, 6, 30)));
            Assert.Null(LicenseExpiryLogic.DeriveExpiry(null, 12, 12, null));
        }

        [Theory]
        [InlineData(61, null)]
        [InlineData(60, NotificationPriority.Medium)]
        [InlineData(31, NotificationPriority.Medium)]
        [InlineData(30, NotificationPriority.High)]
        [InlineData(0, NotificationPriority.High)]
        [InlineData(-1, NotificationPriority.Critical)]
        [InlineData(-400, NotificationPriority.Critical)]
        public void ExpiryAlert_At60And30Days_ExpiredStaysCritical(
            int daysFromToday, NotificationPriority? expected)
        {
            Assert.Equal(expected, LicenseExpiryLogic.AlertPriority(
                Today.AddDays(daysFromToday), Today));
        }

        // ---------- 18: باقي أتعاب عقد الترخيص ----------

        [Fact]
        public void LicenseFees_RemainingCountsLinkedIncomeAndUnregisteredDownPayment()
        {
            // دفعة أولى غير مسجلة في الخزينة + وارد مرتبط لاحق
            Assert.Equal(4000m, LicenseFeesLogic.Remaining(
                totalFees: 8000m, downPaymentAmount: 1000m,
                downPaymentTransactionId: null, linkedIncomeTotal: 3000m));
            // دفعة مسجلة ومرتبطة: داخل الوارد المرتبط فلا تُحسب مرتين
            Assert.Equal(4000m, LicenseFeesLogic.Remaining(
                totalFees: 8000m, downPaymentAmount: 1000m,
                downPaymentTransactionId: 55, linkedIncomeTotal: 4000m));
            // محصّل بالكامل/زيادة: لا باقي مستحق
            Assert.True(LicenseFeesLogic.Remaining(8000m, 0m, null, 8500m) < 0);
            Assert.False(LicenseFeesLogic.IsOpen(0m));
            Assert.True(LicenseFeesLogic.IsOpen(0.01m));
        }

        [Fact]
        public void LicenseCandidates_OpenOnlyOldestFirst()
        {
            var ordered = LicenseFeesLogic.OrderCandidates(new[]
            {
                new OpenLicenseContractCandidate(2, "LIC-T-2", Today.AddDays(-10), 5000m, 0m, 5000m),
                new OpenLicenseContractCandidate(1, "LIC-T-1", Today.AddDays(-90), 8000m, 8000m, 0m),
                new OpenLicenseContractCandidate(3, "LIC-T-3", Today.AddDays(-30), 7000m, 2000m, 5000m),
            });
            Assert.Equal(new[] { 3, 2 }, ordered.Select(c => c.ContractId).ToArray());
        }

        // ---------- 18+19: التنبيهات الذكية الجديدة ----------

        private static List<SmartAlert> BuildAlerts(
            List<IssuedLicenseInput>? licenses = null,
            List<LicenseFeesDueInput>? fees = null,
            List<CustodyOverdueInput>? custodies = null,
            DebtAgingResult? aging = null) =>
            SmartAlertsBuilder.Build(
                new List<ClientBalanceInput>(), new List<SupervisionReceivableInput>(),
                new List<ContractExpiryInput>(), new List<LicenseWorkflowInput>(),
                Today, licenses, fees, custodies, aging);

        [Fact]
        public void SmartAlerts_IssuedLicenseExpiringAndFeesDue_WithTargets()
        {
            var alerts = BuildAlerts(
                licenses: new()
                {
                    new(9, "ترخيص تجريبي", "عميل تجريبي", "123/2026",
                        Today.AddMonths(-11), Today.AddDays(25)),
                    new(10, "ترخيص بعيد", "عميل تجريبي", "124/2026",
                        Today, Today.AddDays(90)), // خارج 60: لا تنبيه
                },
                fees: new()
                {
                    new(4, "LIC-T-4", "عميل تجريبي", 8000m, 3000m, 5000m),
                    new(5, "LIC-T-5", "عميل محصّل", 8000m, 8000m, 0m),
                });

            var expiring = Assert.Single(alerts, a => a.Kind == SmartAlertKind.LicenseExpiring);
            Assert.Equal(NotificationPriority.High, expiring.Priority); // ≤30
            Assert.Contains("123/2026", expiring.Title);
            Assert.Equal(NotificationTargetKind.LicenseWorkflow, expiring.Target!.Kind);
            Assert.Equal(9, expiring.Target.Id);

            var due = Assert.Single(alerts, a => a.Kind == SmartAlertKind.LicenseFeesDue);
            Assert.Equal(5000m, due.Amount);
            Assert.Equal(NotificationTargetKind.LicenseContract, due.Target!.Kind);
            Assert.Null(due.DueDate); // لا تاريخ استحقاق مخترع
        }

        [Fact]
        public void SmartAlerts_ExpiredLicenseCritical_AndWhatsAppGroups()
        {
            var alerts = BuildAlerts(licenses: new()
            {
                new(9, "ترخيص تجريبي", "عميل تجريبي", null,
                    Today.AddMonths(-14), Today.AddDays(-60)),
            });
            var alert = Assert.Single(alerts);
            Assert.Equal(NotificationPriority.Critical, alert.Priority);
            Assert.Contains("منتهية", alert.Title);
            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, Today);
            Assert.Contains("رخص صادرة قربت تنتهي", summary);
        }

        [Fact]
        public void SmartAlerts_CustodyOverdueAndAgedDebt()
        {
            var aging = new DebtAgingResult(
                new AgingBucket(1000m, 1), new AgingBucket(2000m, 1),
                new AgingBucket(7000m, 2), Today.AddDays(-120), 120);
            var alerts = BuildAlerts(
                custodies: new()
                {
                    new(7, "موظف تجريبي", 452.13m, Today.AddDays(-45), 45, 30),
                },
                aging: aging);

            var custody = Assert.Single(alerts, a => a.Kind == SmartAlertKind.CustodyOverdue);
            Assert.Equal(452.13m, custody.Amount);
            Assert.Equal(NotificationTargetKind.Employee, custody.Target!.Kind);
            Assert.Equal(7, custody.Target.Id);

            var debt = Assert.Single(alerts, a => a.Kind == SmartAlertKind.SupplierDebtAged);
            Assert.Equal(7000m, debt.Amount);
            Assert.Contains("60", debt.Title);
        }

        // ---------- 19: أعمار مديونية الموردين ----------

        [Theory]
        [InlineData(0, 0)]
        [InlineData(30, 0)]
        [InlineData(31, 1)]
        [InlineData(60, 1)]
        [InlineData(61, 2)]
        public void DebtAging_BucketBoundaries(int ageDays, int expectedBucket)
        {
            Assert.Equal(expectedBucket, DebtAgingLogic.BucketIndex(ageDays));
        }

        [Fact]
        public void DebtAging_RemainingByInvoiceDate_LinkedThenFifoPool()
        {
            var invoices = new[]
            {
                // مورد 1: ثلاث فواتير في الشرائح الثلاث
                new InvoiceAgingInput(1, 101, Today.AddDays(-10), 1000m),
                new InvoiceAgingInput(1, 102, Today.AddDays(-45), 2000m),
                new InvoiceAgingInput(1, 103, Today.AddDays(-90), 4000m),
                // مورد 2: فاتورة قديمة مسددة جزئيًا بدفعة مرتبطة
                new InvoiceAgingInput(2, 201, Today.AddDays(-100), 3000m),
                // فاتورة مستقبلية: عمرها صفر في شريحة 0-30
                new InvoiceAgingInput(2, 202, Today.AddDays(5), 500m),
            };
            var payments = new[]
            {
                new SupplierPaymentAgingInput(2, 201, 1200m), // مرتبطة بفاتورتها
                new SupplierPaymentAgingInput(1, null, 4500m), // حوض: الأقدم أولًا
            };

            var result = DebtAgingLogic.Compute(invoices, payments, Today);

            // مورد 1: الحوض 4500 يسدد 103 (4000) ثم 500 من 102
            Assert.Equal(1000m + 500m, result.Days0To30.Amount); // 101 + 202
            Assert.Equal(1500m, result.Days31To60.Amount);       // باقي 102
            Assert.Equal(1800m, result.Over60.Amount);           // باقي 201
            Assert.Equal(2, result.Days0To30.InvoiceCount);
            Assert.Equal(Today.AddDays(-100), result.OldestUnpaidInvoiceDate);
            Assert.Equal(100, result.OldestUnpaidAgeDays);
            // المجموع = موجب رصيد كل مورد بلا مقاصة: (7000-4500)+(3500-1200)
            Assert.Equal(4800m, result.Total);
        }

        [Fact]
        public void DebtAging_OverpaidSupplierContributesNothing_NoNetting()
        {
            var result = DebtAgingLogic.Compute(
                new[]
                {
                    new InvoiceAgingInput(1, 101, Today.AddDays(-90), 1000m),
                    new InvoiceAgingInput(2, 201, Today.AddDays(-90), 1000m),
                },
                new[]
                {
                    new SupplierPaymentAgingInput(1, null, 5000m), // دفع زيادة
                },
                Today);
            // فائض مورد 1 لا يغطي مديونية مورد 2
            Assert.Equal(1000m, result.Over60.Amount);
            Assert.Equal(1, result.InvoiceCount);
        }

        [Fact]
        public void DebtAging_ExcessLinkedPaymentReturnsToSupplierPool()
        {
            var result = DebtAgingLogic.Compute(
                new[]
                {
                    new InvoiceAgingInput(1, 101, Today.AddDays(-90), 1000m),
                    new InvoiceAgingInput(1, 102, Today.AddDays(-10), 1000m),
                },
                new[] { new SupplierPaymentAgingInput(1, 101, 1500m) },
                Today);
            Assert.Equal(0m, result.Over60.Amount);
            Assert.Equal(500m, result.Days0To30.Amount);
        }

        // ---------- 19: أقدم عهدة مفتوحة FIFO وربط بالمعرف ----------

        private static TreasuryTransaction CustodyTx(
            int id, DateTime date, string? from, string? to,
            decimal amount, int? employeeId = null) => new()
            {
                Id = id, Date = date, Type = TransactionType.Transfer,
                FromAccount = from, ToAccount = to,
                Amount = amount, EmployeeId = employeeId
            };

        [Fact]
        public void CustodyAging_OldestOpenLotByFifo_NotLastMovement()
        {
            var txs = new[]
            {
                CustodyTx(1, Today.AddDays(-50), "كاش", "عهدة موظف تجريبي", 600m, 7),
                CustodyTx(2, Today.AddDays(-40), "عهدة موظف تجريبي", "رسوم", 400m, 7),
                CustodyTx(3, Today.AddDays(-5), "كاش", "عهدة موظف تجريبي", 250m, 7),
            };
            var open = Assert.Single(CustodyAgingLogic.Compute(txs, Today));
            Assert.Equal(7, open.EmployeeId);
            Assert.Equal(450m, open.Balance);
            // أقدم مبلغ لم يُصفَّ: باقي دفعة اليوم -50 (200) لا دفعة -5
            Assert.Equal(Today.AddDays(-50), open.OldestOpenDate);
            Assert.Equal(50, open.OldestAgeDays);
            Assert.True(open.IsOverdue(30));
            Assert.False(open.IsOverdue(60));
        }

        [Fact]
        public void CustodyAging_LinkedByEmployeeId_EvenIfAccountNameChanged()
        {
            var txs = new[]
            {
                CustodyTx(1, Today.AddDays(-50), "كاش", "عهدة الاسم القديم", 600m, 7),
                // تصفية باسم حساب جديد لكن بنفس المعرف: تستهلك الدفعة
                CustodyTx(2, Today.AddDays(-10), "عهدة الاسم الجديد", "كاش", 600m, 7),
                CustodyTx(3, Today.AddDays(-2), "كاش", "عهدة الاسم الجديد", 100m, 7),
            };
            var open = Assert.Single(CustodyAgingLogic.Compute(txs, Today));
            Assert.Equal(100m, open.Balance);
            Assert.Equal(2, open.OldestAgeDays);
        }

        [Fact]
        public void CustodyAging_SameGenericAccountDifferentEmployeesStaySeparate()
        {
            var txs = new[]
            {
                CustodyTx(1, Today.AddDays(-50), "كاش", "عهدة", 600m, 7),
                CustodyTx(2, Today.AddDays(-5), "كاش", "عهدة", 100m, 8),
                // تصفية الموظف 8 لا تستهلك عهدة الموظف 7 رغم وحدة الاسم
                CustodyTx(3, Today.AddDays(-1), "عهدة", "كاش", 100m, 8),
            };
            var open = Assert.Single(CustodyAgingLogic.Compute(txs, Today));
            Assert.Equal(7, open.EmployeeId);
            Assert.Equal(600m, open.Balance);
            Assert.Equal(50, open.OldestAgeDays);
        }

        [Fact]
        public void CustodyAging_LegacyWithoutEmployeeIdStaysOnItsAccount()
        {
            var txs = new[]
            {
                CustodyTx(1, Today.AddDays(-50), "كاش", "عهدة قديمة", 600m),
                CustodyTx(2, Today.AddDays(-10), "عهدة قديمة", "رسوم", 100m),
                // عهدة مصفاة بالكامل لا تظهر
                CustodyTx(3, Today.AddDays(-20), "كاش", "عهدة مصفاة", 70m),
                CustodyTx(4, Today.AddDays(-19), "عهدة مصفاة", "كاش", 70m),
            };
            var open = Assert.Single(CustodyAgingLogic.Compute(txs, Today));
            Assert.Null(open.EmployeeId);
            Assert.Equal("عهدة قديمة", open.AccountName);
            Assert.Equal(500m, open.Balance);
            Assert.Equal(50, open.OldestAgeDays);
        }

        [Fact]
        public void CustodyMaxAge_SettingNormalization()
        {
            Assert.Equal(30, CustodyAgingLogic.NormalizeMaxAgeDays(null));
            Assert.Equal(30, CustodyAgingLogic.NormalizeMaxAgeDays(0));
            Assert.Equal(14, CustodyAgingLogic.NormalizeMaxAgeDays(14));
        }

        // ---------- 19: لوحة الصباح تحمل الأعمار وأقدم عهدة ----------

        [Fact]
        public void MorningBoard_CarriesDebtAgingAndOldestCustody()
        {
            var aging = new DebtAgingResult(
                new AgingBucket(1000m, 1), new AgingBucket(0m, 0),
                new AgingBucket(7000m, 2), Today.AddDays(-120), 120);
            var board = MorningBoardBuilder.Build(
                new[]
                {
                    CustodyTx(1, Today.AddDays(-50), "كاش", "عهدة موظف تجريبي", 600m, 7),
                    CustodyTx(2, Today.AddDays(-1), "كاش", "عهدة أخرى", 100m, 8),
                },
                Array.Empty<Transaction>(),
                Array.Empty<SupplierBalanceInput>(),
                Array.Empty<SmartAlert>(),
                Today, aging);

            Assert.Equal(8000m, board.DebtAging.Total);
            Assert.Contains("أقدم من 60", board.DebtAgingText);
            Assert.NotNull(board.OldestOpenCustody);
            Assert.Equal(50, board.OldestOpenCustody!.OldestAgeDays);
            Assert.Contains("منذ 50 يوم", board.OldestCustodyText);

            var report = MorningBoardReportBuilder.Build(
                board, "مكتب تجريبي", null, Today);
            var text = string.Join("\n", report.Sections
                .OfType<SimpleAccountingAppNew.Services.Export.SummarySection>()
                .SelectMany(s => s.Metrics).Select(m => m.Label));
            Assert.Contains("عمر 0-30", text);
            Assert.Contains("أقدم عهدة مفتوحة", text);
        }
    }
}
