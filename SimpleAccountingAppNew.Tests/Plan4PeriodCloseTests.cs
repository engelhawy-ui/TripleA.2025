using System;
using System.Collections.Generic;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات إقفال الفترة (خطة 4، مسار 11): قائمة فحص، إقفال
    /// متسلسل، حزمة مجمدة ببصمة مربوطة بسلسلة، إعادة فتح بسبب
    /// ومعتمِد آخر وبترتيب عكسي. نقية بلا قاعدة ولا بيانات حقيقية.
    /// </summary>
    public class Plan4PeriodCloseTests
    {
        private static readonly DateTimeOffset T0 =
            new(2027, 1, 5, 10, 0, 0, TimeSpan.Zero);
        private static readonly Plan4PeriodId Jan = new(2026, 12);
        private static readonly Plan4PeriodId Feb = new(2027, 1);
        private static readonly Plan4PeriodId Mar = new(2027, 2);

        private static IReadOnlyList<Plan4ChecklistItem> GoodChecklist() => new[]
        {
            new Plan4ChecklistItem("TRIAL-BALANCE", "ميزان المراجعة متوازن",
                Plan4ChecklistSeverity.Required, Plan4ChecklistItemStatus.Passed,
                "الفرق 0.00", null, "islam", T0),
            new Plan4ChecklistItem("BACKUP-TAKEN", "نسخة احتياطية قبل الإقفال",
                Plan4ChecklistSeverity.Required, Plan4ChecklistItemStatus.Passed,
                "أُخذت نسخة احتياطية", null, "islam", T0),
        };

        private static IReadOnlyList<Plan4PeriodBalanceLine> GoodBalances() => new[]
        {
            new Plan4PeriodBalanceLine("1010", "الخزينة", 5000m, 0m),
            new Plan4PeriodBalanceLine("3010", "رأس المال", 0m, 5000m),
        };

        private static Plan4PeriodCloseEngine EngineWith(params Plan4PeriodId[] periods)
        {
            var engine = new Plan4PeriodCloseEngine();
            foreach (Plan4PeriodId period in periods)
                Assert.True(engine.RegisterPeriod(period, "admin", T0).Success);
            return engine;
        }

        private static Plan4FrozenPeriodPackage Close(
            Plan4PeriodCloseEngine engine, Plan4PeriodId period, DateTimeOffset at)
        {
            Plan4PeriodCloseResult result =
                engine.ClosePeriod(period, GoodChecklist(), GoodBalances(), "islam", at);
            Assert.True(result.Success, string.Join("؛ ", result.Errors));
            Assert.NotNull(result.Package);
            return result.Package!;
        }

        // ---------- هوية الفترة والتسجيل المتسلسل ----------

        [Fact]
        public void PeriodId_NavigatesYearBoundary_AndParses()
        {
            Assert.Equal(Feb, Jan.Next);
            Assert.Equal(Jan, Feb.Previous);
            Assert.Equal(new DateOnly(2026, 12, 31), Jan.LastDay);
            Assert.True(Plan4PeriodId.TryParse("2026-12", out Plan4PeriodId parsed));
            Assert.Equal(Jan, parsed);
            Assert.False(Plan4PeriodId.TryParse("2026-13", out _));
            Assert.False(Plan4PeriodId.TryParse("ديسمبر", out _));
        }

        [Fact]
        public void RegisterPeriod_RejectsGapDuplicateAndBackward()
        {
            var engine = EngineWith(Jan);
            Assert.False(engine.RegisterPeriod(Mar, "admin", T0).Success); // فجوة
            Assert.False(engine.RegisterPeriod(Jan, "admin", T0).Success); // مكررة
            Assert.True(engine.RegisterPeriod(Feb, "admin", T0).Success);
            Assert.False(engine.RegisterPeriod(Jan, "admin", T0).Success); // رجوع
            Assert.Equal(2, engine.Snapshots().Count);
        }

        // ---------- قائمة الفحص ----------

        [Fact]
        public void Checklist_RequiredFailedOrPending_Blocks()
        {
            Plan4ChecklistEvaluation failed = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("A", "بند أ", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Failed, "فرق 50"),
            });
            Assert.False(failed.IsComplete);
            Assert.Single(failed.Blockers);

            Plan4ChecklistEvaluation pending = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("A", "بند أ", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Pending),
            });
            Assert.False(pending.IsComplete);
        }

        [Fact]
        public void Checklist_NotApplicableNeedsWrittenJustification()
        {
            Plan4ChecklistEvaluation bare = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("BANK", "مطابقة البنك",
                    Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.NotApplicable),
            });
            Assert.False(bare.IsComplete);

            Plan4ChecklistEvaluation justified = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("BANK", "مطابقة البنك",
                    Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.NotApplicable,
                    null, "لا حساب بنكي في هذه الفترة"),
            });
            Assert.True(justified.IsComplete);
            Assert.Equal(1, justified.RequiredSatisfiedCount);
        }

        [Fact]
        public void Checklist_EmptyDuplicateCodesAndWarningOnly_AllBlock()
        {
            Assert.False(Plan4PeriodCloseChecklist.Evaluate(
                Array.Empty<Plan4ChecklistItem>()).IsComplete);
            Assert.False(Plan4PeriodCloseChecklist.Evaluate(null).IsComplete);

            Plan4ChecklistEvaluation duplicate = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("A", "أ", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Passed, "دليل"),
                new Plan4ChecklistItem("a", "أ مكرر", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Passed, "دليل"),
            });
            Assert.False(duplicate.IsComplete);

            Plan4ChecklistEvaluation warningOnly = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("W", "تحذيري", Plan4ChecklistSeverity.Warning,
                    Plan4ChecklistItemStatus.Passed, "دليل"),
            });
            Assert.False(warningOnly.IsComplete);
        }

        [Fact]
        public void Checklist_WarningFailure_DoesNotBlockButIsReported()
        {
            Plan4ChecklistEvaluation evaluation = Plan4PeriodCloseChecklist.Evaluate(new[]
            {
                new Plan4ChecklistItem("A", "إلزامي", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Passed, "دليل"),
                new Plan4ChecklistItem("W", "مرفقات ناقصة",
                    Plan4ChecklistSeverity.Warning, Plan4ChecklistItemStatus.Failed,
                    "العدد 3"),
            });
            Assert.True(evaluation.IsComplete);
            Assert.Single(evaluation.Warnings);
        }

        private static Plan4PeriodCloseFacts BalancedFacts() => new(
            TrialBalanceDebit: 100000m, TrialBalanceCredit: 100000m,
            TreasuryDifference: 0m, BankDifference: 0m,
            ClientSubledgerDifference: 0m, SupplierSubledgerDifference: 0m,
            UnpostedDraftCount: 0, DuplicateDocumentNumberCount: 0,
            FutureDatedEntryCount: 0, BackupTaken: true);

        [Fact]
        public void StandardChecklist_BalancedFacts_Complete()
        {
            IReadOnlyList<Plan4ChecklistItem> items =
                Plan4PeriodCloseChecklist.BuildStandard(BalancedFacts(), "islam", T0);
            Plan4ChecklistEvaluation evaluation =
                Plan4PeriodCloseChecklist.Evaluate(items);
            Assert.True(evaluation.IsComplete,
                string.Join("؛ ", evaluation.Blockers));
            Assert.Equal(9, evaluation.RequiredCount);
        }

        [Fact]
        public void StandardChecklist_NoTreasuryCount_Blocks_NoBank_IsJustified()
        {
            IReadOnlyList<Plan4ChecklistItem> noCount =
                Plan4PeriodCloseChecklist.BuildStandard(
                    BalancedFacts() with { TreasuryDifference = null }, "islam", T0);
            Assert.False(Plan4PeriodCloseChecklist.Evaluate(noCount).IsComplete);

            IReadOnlyList<Plan4ChecklistItem> noBank =
                Plan4PeriodCloseChecklist.BuildStandard(
                    BalancedFacts() with { BankDifference = null }, "islam", T0);
            Assert.True(Plan4PeriodCloseChecklist.Evaluate(noBank).IsComplete);
        }

        [Fact]
        public void StandardChecklist_DraftsDuplicatesAndNoBackup_Block()
        {
            IReadOnlyList<Plan4ChecklistItem> items =
                Plan4PeriodCloseChecklist.BuildStandard(
                    BalancedFacts() with
                    {
                        UnpostedDraftCount = 2,
                        DuplicateDocumentNumberCount = 1,
                        BackupTaken = false,
                        MissingAttachmentCount = 4,
                    }, "islam", T0);
            Plan4ChecklistEvaluation evaluation =
                Plan4PeriodCloseChecklist.Evaluate(items);
            Assert.False(evaluation.IsComplete);
            Assert.Equal(3, evaluation.Blockers.Count);
            Assert.Single(evaluation.Warnings); // المرفقات تحذير فقط
        }

        // ---------- الإقفال المتسلسل والحزمة المجمدة ----------

        [Fact]
        public void Close_HappyPath_FreezesPackageAndStopsPosting()
        {
            var engine = EngineWith(Jan, Feb);
            Assert.True(engine.CanPost(Jan));

            Plan4FrozenPeriodPackage package = Close(engine, Jan, T0.AddHours(1));

            Assert.False(engine.CanPost(Jan));
            Assert.True(engine.CanPost(Feb));
            Assert.Equal(1, package.CloseSequence);
            Assert.Equal(5000m, package.TotalDebit);
            Assert.Equal(5000m, package.TotalCredit);
            Assert.Null(package.PreviousFingerprint);
            Assert.Equal(64, package.Fingerprint.Length);
            Assert.True(package.Verify());
            Assert.Equal(Plan4PeriodStatus.Closed,
                engine.GetSnapshot(Jan)!.Status);
        }

        [Fact]
        public void Close_OutOfSequence_IsRejectedAndChangesNothing()
        {
            var engine = EngineWith(Jan, Feb);
            Plan4PeriodCloseResult result = engine.ClosePeriod(
                Feb, GoodChecklist(), GoodBalances(), "islam", T0.AddHours(1));
            Assert.False(result.Success);
            Assert.Null(result.Package);
            Assert.Contains(result.Errors, e => e.Contains("بالتسلسل"));
            Assert.Equal(Plan4PeriodStatus.Open, engine.GetSnapshot(Feb)!.Status);
            Assert.Empty(engine.PackagesOf(Feb));
        }

        [Fact]
        public void Close_IncompleteChecklist_OrUnbalancedBalances_Rejected()
        {
            var engine = EngineWith(Jan);
            var badChecklist = new[]
            {
                new Plan4ChecklistItem("A", "بند", Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Pending),
            };
            Assert.False(engine.ClosePeriod(
                Jan, badChecklist, GoodBalances(), "islam", T0).Success);

            var unbalanced = new[]
            {
                new Plan4PeriodBalanceLine("1010", "الخزينة", 5000m, 0m),
                new Plan4PeriodBalanceLine("3010", "رأس المال", 0m, 4999.99m),
            };
            Plan4PeriodCloseResult result = engine.ClosePeriod(
                Jan, GoodChecklist(), unbalanced, "islam", T0);
            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Contains("غير متوازنة"));
            Assert.True(engine.CanPost(Jan)); // لم يتغير شيء
        }

        [Fact]
        public void Close_BalanceLineRules_Enforced()
        {
            var engine = EngineWith(Jan);
            var bothSides = new[]
            {
                new Plan4PeriodBalanceLine("1010", "الخزينة", 100m, 100m),
            };
            Assert.False(engine.ClosePeriod(
                Jan, GoodChecklist(), bothSides, "islam", T0).Success);

            var duplicateCode = new[]
            {
                new Plan4PeriodBalanceLine("1010", "الخزينة", 100m, 0m),
                new Plan4PeriodBalanceLine("1010", "خزينة أخرى", 0m, 100m),
            };
            Assert.False(engine.ClosePeriod(
                Jan, GoodChecklist(), duplicateCode, "islam", T0).Success);

            Assert.False(engine.ClosePeriod(
                Jan, GoodChecklist(),
                Array.Empty<Plan4PeriodBalanceLine>(), "islam", T0).Success);
        }

        [Fact]
        public void Close_Twice_AndUnknownPeriod_Rejected()
        {
            var engine = EngineWith(Jan);
            Close(engine, Jan, T0.AddHours(1));
            Assert.False(engine.ClosePeriod(
                Jan, GoodChecklist(), GoodBalances(), "islam", T0.AddHours(2)).Success);
            Assert.False(engine.ClosePeriod(
                Mar, GoodChecklist(), GoodBalances(), "islam", T0).Success);
            Assert.False(engine.CanPost(Mar));
        }

        [Fact]
        public void FrozenPackage_IsImmuneToCallerListMutation()
        {
            var engine = EngineWith(Jan);
            var checklist = new List<Plan4ChecklistItem>(GoodChecklist());
            var balances = new List<Plan4PeriodBalanceLine>(GoodBalances());
            Plan4PeriodCloseResult result =
                engine.ClosePeriod(Jan, checklist, balances, "islam", T0);
            Assert.True(result.Success);

            checklist.Clear();
            balances[0] = new Plan4PeriodBalanceLine("9999", "معدل", 1m, 0m);

            Plan4FrozenPeriodPackage package = result.Package!;
            Assert.Equal(2, package.Checklist.Count);
            Assert.Equal(5000m, package.TotalDebit);
            Assert.True(package.Verify());
        }

        [Fact]
        public void Fingerprint_DeterministicRegardlessOfInputOrder()
        {
            Plan4FrozenPeriodPackage a = Plan4FrozenPeriodPackage.Create(
                Jan, 1, "islam", T0, null, GoodChecklist(), GoodBalances());
            var reversedBalances = new[]
            {
                new Plan4PeriodBalanceLine("3010", "رأس المال", 0m, 5000m),
                new Plan4PeriodBalanceLine("1010", "الخزينة", 5000m, 0m),
            };
            Plan4FrozenPeriodPackage b = Plan4FrozenPeriodPackage.Create(
                Jan, 1, "islam", T0, null, GoodChecklist(), reversedBalances);
            Assert.Equal(a.Fingerprint, b.Fingerprint);
            Assert.Equal(a.CanonicalContent, b.CanonicalContent);
        }

        [Fact]
        public void RestoredPackage_TamperedContent_FailsVerify()
        {
            Plan4FrozenPeriodPackage original = Plan4FrozenPeriodPackage.Create(
                Jan, 1, "islam", T0, null, GoodChecklist(), GoodBalances());
            var tamperedBalances = new[]
            {
                new Plan4PeriodBalanceLine("1010", "الخزينة", 9000m, 0m),
                new Plan4PeriodBalanceLine("3010", "رأس المال", 0m, 9000m),
            };
            Plan4FrozenPeriodPackage restored = Plan4FrozenPeriodPackage.Restore(
                Jan, 1, "islam", T0, null, GoodChecklist(), tamperedBalances,
                original.Fingerprint);
            Assert.False(restored.Verify());

            Plan4FrozenPeriodPackage faithful = Plan4FrozenPeriodPackage.Restore(
                Jan, 1, "islam", T0, null, GoodChecklist(), GoodBalances(),
                original.Fingerprint);
            Assert.True(faithful.Verify());
        }

        [Fact]
        public void Packages_FormFingerprintChainAcrossPeriods()
        {
            var engine = EngineWith(Jan, Feb);
            Plan4FrozenPeriodPackage first = Close(engine, Jan, T0.AddHours(1));
            Plan4FrozenPeriodPackage second = Close(engine, Feb, T0.AddHours(2));
            Assert.Equal(first.Fingerprint, second.PreviousFingerprint);
            Assert.True(engine.VerifyAllPackages().Success);
        }

        // ---------- إعادة الفتح: سبب، معتمِد آخر، ترتيب عكسي ----------

        [Fact]
        public void Reopen_HappyPath_KeepsFrozenPackageInHistory()
        {
            var engine = EngineWith(Jan);
            Plan4FrozenPeriodPackage package = Close(engine, Jan, T0.AddHours(1));

            Plan4PeriodReopenResult result = engine.ReopenPeriod(
                Jan, "تصحيح قيد مورد سُجل بالخطأ", "islam", "admin", T0.AddHours(2));

            Assert.True(result.Success, string.Join("؛ ", result.Errors));
            Assert.Equal(Plan4PeriodStatus.Reopened, result.Snapshot!.Status);
            Assert.Null(result.Snapshot.CurrentPackage);
            Assert.Equal(package.Fingerprint,
                result.Snapshot.LastPackage!.Fingerprint);
            Assert.True(engine.CanPost(Jan));
            Assert.Single(engine.PackagesOf(Jan)); // الحزمة لم تُحذف
            Assert.True(engine.VerifyAllPackages().Success);
        }

        [Fact]
        public void Reopen_RequiresReasonAndDifferentApprover()
        {
            var engine = EngineWith(Jan);
            Close(engine, Jan, T0.AddHours(1));

            Assert.False(engine.ReopenPeriod(
                Jan, " ", "islam", "admin", T0.AddHours(2)).Success);
            Assert.False(engine.ReopenPeriod(
                Jan, "قصير", "islam", "admin", T0.AddHours(2)).Success);
            Assert.False(engine.ReopenPeriod(
                Jan, "سبب واضح ومكتوب", "admin", "ADMIN", T0.AddHours(2)).Success);
            Assert.False(engine.ReopenPeriod(
                Jan, "سبب واضح ومكتوب", "islam", " ", T0.AddHours(2)).Success);
            Assert.Equal(Plan4PeriodStatus.Closed,
                engine.GetSnapshot(Jan)!.Status); // لم يتغير شيء
        }

        [Fact]
        public void Reopen_MustBeReverseOrder_LatestClosedFirst()
        {
            var engine = EngineWith(Jan, Feb, Mar);
            Close(engine, Jan, T0.AddHours(1));
            Close(engine, Feb, T0.AddHours(2));

            Plan4PeriodReopenResult blocked = engine.ReopenPeriod(
                Jan, "تصحيح قيد قديم", "islam", "admin", T0.AddHours(3));
            Assert.False(blocked.Success);
            Assert.Contains(blocked.Errors, e => e.Contains("ترتيب عكسي"));

            Assert.True(engine.ReopenPeriod(
                Feb, "تصحيح قيد", "islam", "admin", T0.AddHours(3)).Success);
            Assert.True(engine.ReopenPeriod(
                Jan, "تصحيح قيد قديم", "islam", "admin", T0.AddHours(4)).Success);
        }

        [Fact]
        public void Reopen_OpenOrUnknownPeriod_Rejected()
        {
            var engine = EngineWith(Jan);
            Assert.False(engine.ReopenPeriod(
                Jan, "سبب واضح ومكتوب", "islam", "admin", T0).Success);
            Assert.False(engine.ReopenPeriod(
                Mar, "سبب واضح ومكتوب", "islam", "admin", T0).Success);
        }

        [Fact]
        public void AfterReopen_LaterPeriodCannotCloseBeforeEarlierRecloses()
        {
            var engine = EngineWith(Jan, Feb);
            Close(engine, Jan, T0.AddHours(1));
            Close(engine, Feb, T0.AddHours(2));
            Assert.True(engine.ReopenPeriod(
                Feb, "تصحيح قيد", "islam", "admin", T0.AddHours(3)).Success);
            Assert.True(engine.ReopenPeriod(
                Jan, "تصحيح قيد أقدم", "islam", "admin", T0.AddHours(4)).Success);

            // يناير معاد فتحه: فبراير لا يُقفل قبله رغم أنه أُقفل سابقًا.
            Assert.False(engine.ClosePeriod(
                Feb, GoodChecklist(), GoodBalances(), "islam", T0.AddHours(5)).Success);

            Plan4FrozenPeriodPackage janAgain = Close(engine, Jan, T0.AddHours(5));
            Assert.Equal(2, janAgain.CloseSequence);
            Plan4FrozenPeriodPackage febAgain = Close(engine, Feb, T0.AddHours(6));
            Assert.Equal(2, febAgain.CloseSequence);
            Assert.Equal(janAgain.Fingerprint, febAgain.PreviousFingerprint);
            Assert.Equal(2, engine.PackagesOf(Jan).Count);
            Assert.True(engine.VerifyAllPackages().Success);
        }

        [Fact]
        public void Reclose_ProducesNewPackageWithDifferentFingerprint()
        {
            var engine = EngineWith(Jan);
            Plan4FrozenPeriodPackage first = Close(engine, Jan, T0.AddHours(1));
            Assert.True(engine.ReopenPeriod(
                Jan, "تصحيح قيد مورد", "islam", "admin", T0.AddHours(2)).Success);
            Plan4FrozenPeriodPackage second = Close(engine, Jan, T0.AddHours(3));

            Assert.NotEqual(first.Fingerprint, second.Fingerprint);
            Assert.Equal(first.Fingerprint, second.PreviousFingerprint);
            Assert.True(first.Verify());
            Assert.True(second.Verify());
        }

        [Fact]
        public void AuditTrail_RecordsRegisterCloseReopenWithApprover()
        {
            var engine = EngineWith(Jan);
            Close(engine, Jan, T0.AddHours(1));
            Assert.True(engine.ReopenPeriod(
                Jan, "تصحيح قيد مورد", "islam", "admin", T0.AddHours(2)).Success);

            IReadOnlyList<Plan4PeriodAuditEvent> audit = engine.AuditTrail();
            Assert.Equal(3, audit.Count);
            Assert.Equal("PERIOD-REGISTERED", audit[0].EventType);
            Assert.Equal("PERIOD-CLOSED", audit[1].EventType);
            Assert.Contains("بصمة", audit[1].Detail);
            Assert.Equal("PERIOD-REOPENED", audit[2].EventType);
            Assert.Equal("islam", audit[2].Actor);
            Assert.Equal("admin", audit[2].Approver);
            Assert.Contains("تصحيح قيد مورد", audit[2].Detail);
        }

        [Fact]
        public void CloseOrReopen_BeforeLastEventTime_Rejected()
        {
            var engine = EngineWith(Jan);
            Close(engine, Jan, T0.AddHours(2));
            Assert.False(engine.ReopenPeriod(
                Jan, "تصحيح قيد مورد", "islam", "admin", T0.AddHours(1)).Success);
            Assert.True(engine.ReopenPeriod(
                Jan, "تصحيح قيد مورد", "islam", "admin", T0.AddHours(3)).Success);
            Assert.False(engine.ClosePeriod(
                Jan, GoodChecklist(), GoodBalances(), "islam", T0.AddHours(2)).Success);
        }
    }
}
