using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 14: تسوية بنك وخزينة وعهد — مطابقة حتمية
    /// بالمبلغ والتاريخ والمرجع، غموض موسوم ببدائله، ومنع إقفال
    /// قبل تسوية كل نطاق مطلوب. منطق نقي decimal بلا بيانات حقيقية.
    /// </summary>
    public class Plan4ReconciliationTests
    {
        private static readonly DateOnly From = new(2026, 1, 1);
        private static readonly DateOnly To = new(2026, 1, 31);

        private static ReconciliationEntry E(
            string id, string date, decimal amount, string? reference = null) =>
            new(id,
                DateOnly.ParseExact(date, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture),
                amount, reference);

        private static ScopeReconciliationRequest Request(
            ReconciliationScopeKind kind,
            string scopeId,
            IReadOnlyList<ReconciliationEntry> ledger,
            IReadOnlyList<ReconciliationEntry> external,
            decimal? opening = 0m,
            decimal? declared = null,
            bool evidence = true,
            bool emptyConfirmed = false,
            IReadOnlyList<ManualReconciliationPair>? manual = null) =>
            new(new ReconciliationScope(kind, scopeId), From, To,
                ledger, external, evidence, opening,
                declared ?? (opening ?? 0m) + external
                    .Where(e => e.Date >= From && e.Date <= To)
                    .Sum(e => e.SignedAmount),
                emptyConfirmed, manual);

        private static ScopeReconciliationResult Reconcile(
            ScopeReconciliationRequest request,
            ReconciliationOptions? options = null) =>
            DeterministicReconciliationLogic.Reconcile(request, options);

        private static ReconciliationCloseDecision Gate(
            IReadOnlyList<ReconciliationScope> required,
            IReadOnlyList<ScopeReconciliationResult> results) =>
            ReconciliationCloseGate.Evaluate(From, To, required, results);

        private static ReconciliationScope Scope(
            ReconciliationScopeKind kind, string id) => new(kind, id);

        // ---------- مطابقة حتمية بالمبلغ والتاريخ والمرجع ----------

        [Fact]
        public void Bank_ReferenceAmountDate_ExactTierAndReconciled()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 1500.50m, "TRX-1") },
                new[] { E("S1", "2026-01-05", 1500.50m, "trx 1") },
                opening: 5000m));

            var match = Assert.Single(result.Matches);
            Assert.Equal(ReconciliationMatchTier.ReferenceAmountDate, match.Tier);
            Assert.False(match.IsAmbiguous);
            Assert.Equal(6500.50m, result.ExpectedClosingBalance);
            Assert.Equal(0m, result.ClosingVariance);
            Assert.True(result.IsReconciled);
        }

        [Fact]
        public void ReferenceNormalization_ArabicDigitsAndSeparators()
        {
            Assert.Equal("CHQ123",
                DeterministicReconciliationLogic.NormalizeReference(" chq-١٢٣ "));
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", -200m, "CHQ/123") },
                new[] { E("S1", "2026-01-05", -200m, "chq ١٢٣") }));
            Assert.Equal(ReconciliationMatchTier.ReferenceAmountDate,
                Assert.Single(result.Matches).Tier);
        }

        [Fact]
        public void ConflictingReferences_NeverMatchOnAmountAlone()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 1000m, "A-1") },
                new[] { E("S1", "2026-01-05", 1000m, "B-2") }));

            Assert.Empty(result.Matches);
            Assert.Equal(UnmatchedReason.ConflictingReference,
                Assert.Single(result.UnmatchedExternal).Reason);
            Assert.Equal(UnmatchedReason.ConflictingReference,
                Assert.Single(result.UnmatchedLedger).Reason);
            Assert.False(result.IsReconciled);
        }

        [Fact]
        public void ReferenceMatch_BeatsPlainAmountDateCandidate()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[]
                {
                    E("L-plain", "2026-01-05", 1000m),
                    E("L-ref", "2026-01-07", 1000m, "TRX-1")
                },
                new[] { E("S1", "2026-01-05", 1000m, "TRX-1") }));

            var match = Assert.Single(result.Matches);
            Assert.Equal("L-ref", match.Ledger.Id);
            Assert.False(match.IsAmbiguous);
            var unmatched = Assert.Single(result.UnmatchedLedger);
            Assert.Equal("L-plain", unmatched.Entry.Id);
            Assert.Equal(
                UnmatchedReason.CandidateConsumedByEqualOrBetterMatch,
                unmatched.Reason);
        }

        [Fact]
        public void DateTolerance_PerScopeKind()
        {
            // بنك: 3 أيام داخل السماح، 4 خارجه.
            var bankIn = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-08", 100m) },
                new[] { E("S1", "2026-01-05", 100m) }));
            Assert.Single(bankIn.Matches);

            var bankOut = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-09", 100m) },
                new[] { E("S1", "2026-01-05", 100m) }));
            Assert.Empty(bankOut.Matches);
            Assert.Equal(UnmatchedReason.OutsideDateTolerance,
                Assert.Single(bankOut.UnmatchedExternal).Reason);

            // خزينة: لا سماح افتراضيًا.
            var treasury = Reconcile(Request(
                ReconciliationScopeKind.Treasury, "SAFE-1",
                new[] { E("L1", "2026-01-06", 100m) },
                new[] { E("C1", "2026-01-05", 100m) }));
            Assert.Empty(treasury.Matches);

            // عهدة: يومان داخل السماح.
            var custody = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1",
                new[] { E("L1", "2026-01-07", -100m) },
                new[] { E("R1", "2026-01-05", -100m) }));
            Assert.Single(custody.Matches);
        }

        [Fact]
        public void AmountExactToPiastre_AndDecimalTotals()
        {
            var piastreOff = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100.01m) },
                new[] { E("S1", "2026-01-05", 100.00m) }));
            Assert.Empty(piastreOff.Matches);
            Assert.Equal(-0.01m, piastreOff.Difference);

            var exact = Reconcile(Request(
                ReconciliationScopeKind.Treasury, "SAFE-1",
                new[]
                {
                    E("L1", "2026-01-05", 0.10m),
                    E("L2", "2026-01-05", 0.20m)
                },
                new[]
                {
                    E("C1", "2026-01-05", 0.20m),
                    E("C2", "2026-01-05", 0.10m)
                }));
            Assert.Equal(0.30m, exact.ExternalTotal);
            Assert.Equal(0m, exact.Difference);
            Assert.True(exact.IsReconciled);
        }

        [Fact]
        public void Deterministic_RegardlessOfInputOrder()
        {
            var ledger = new[]
            {
                E("L3", "2026-01-07", 300m, "R3"),
                E("L1", "2026-01-05", 100m, "R1"),
                E("L2", "2026-01-06", 200m, "R2")
            };
            var external = new[]
            {
                E("S2", "2026-01-06", 200m, "R2"),
                E("S3", "2026-01-07", 300m, "R3"),
                E("S1", "2026-01-05", 100m, "R1")
            };
            var first = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1", ledger, external));
            var second = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                ledger.Reverse().ToArray(), external.Reverse().ToArray()));

            Assert.Equal(
                first.Matches.Select(m => (m.External.Id, m.Ledger.Id)),
                second.Matches.Select(m => (m.External.Id, m.Ledger.Id)));
            Assert.True(first.IsReconciled);
        }

        [Fact]
        public void ScopesIsolated_SameAmountReferenceDateNeverCrossMatch()
        {
            // نفس المبلغ والمرجع والتاريخ في البنك والخزينة والعهدة:
            // كل نطاق يطابق حركته فقط، ولا يعبر لنطاق آخر.
            var results = DeterministicReconciliationLogic.ReconcileAll(new[]
            {
                Request(ReconciliationScopeKind.Custody, "EMP-1",
                    new[] { E("L1", "2026-01-05", 500m, "R1") },
                    new[] { E("X1", "2026-01-05", 500m, "R1") }),
                Request(ReconciliationScopeKind.Bank, "BANK-1",
                    new[] { E("L1", "2026-01-05", 500m, "R1") },
                    new[] { E("X1", "2026-01-05", 500m, "R1") }),
                Request(ReconciliationScopeKind.Treasury, "SAFE-1",
                    new[] { E("L1", "2026-01-05", 500m, "R1") },
                    Array.Empty<ReconciliationEntry>())
            });

            Assert.Equal(
                new[]
                {
                    ReconciliationScopeKind.Bank,
                    ReconciliationScopeKind.Treasury,
                    ReconciliationScopeKind.Custody
                },
                results.Select(r => r.Scope.Kind).ToArray());
            Assert.True(results[0].IsReconciled);
            Assert.False(results[1].IsReconciled); // خزينة بلا دليل مطابق
            Assert.Single(results[1].UnmatchedLedger);
            Assert.True(results[2].IsReconciled);
        }

        // ---------- غموض موسوم وحسم يدوي ----------

        [Fact]
        public void TiedCandidates_FlaggedAmbiguousWithAlternatives()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1",
                new[]
                {
                    E("L2", "2026-01-05", -100m),
                    E("L1", "2026-01-05", -100m)
                },
                new[] { E("R1", "2026-01-05", -100m) }));

            var match = Assert.Single(result.Matches);
            Assert.Equal("L1", match.Ledger.Id); // حسم حتمي بالمعرّف
            Assert.True(match.IsAmbiguous);
            Assert.Equal(new[] { "L2" }, match.AlternativeLedgerIds.ToArray());
            Assert.Equal(1, result.AmbiguousCount);
            Assert.False(result.IsReconciled);
        }

        [Fact]
        public void ManualPairs_ResolveAmbiguousTwoByTwo()
        {
            var ledger = new[]
            {
                E("L1", "2026-01-05", -100m),
                E("L2", "2026-01-05", -100m)
            };
            var external = new[]
            {
                E("R1", "2026-01-05", -100m),
                E("R2", "2026-01-05", -100m)
            };
            var ambiguous = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1", ledger, external));
            Assert.Equal(2, ambiguous.AmbiguousCount);

            var resolved = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1", ledger, external,
                opening: 1000m,
                manual: new[]
                {
                    new ManualReconciliationPair("R1", "L2", "محاسب", "فاتورة أ"),
                    new ManualReconciliationPair("R2", "L1", "محاسب", "فاتورة ب")
                }));
            Assert.Equal(0, resolved.AmbiguousCount);
            Assert.All(resolved.Matches, m => Assert.True(m.IsManual));
            Assert.True(resolved.IsReconciled);
        }

        [Fact]
        public void ManualPair_InvalidRejected()
        {
            // مبلغ مختلف
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m) },
                new[] { E("S1", "2026-01-05", 90m) },
                manual: new[]
                {
                    new ManualReconciliationPair("S1", "L1", "محاسب", "سبب")
                })));
            // مرجع متعارض
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m, "A") },
                new[] { E("S1", "2026-01-05", 100m, "B") },
                manual: new[]
                {
                    new ManualReconciliationPair("S1", "L1", "محاسب", "سبب")
                })));
            // بلا سبب
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m) },
                new[] { E("S1", "2026-01-05", 100m) },
                manual: new[]
                {
                    new ManualReconciliationPair("S1", "L1", "محاسب", " ")
                })));
            // حركة مكررة في الحسم
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[]
                {
                    E("L1", "2026-01-05", 100m),
                    E("L2", "2026-01-05", 100m)
                },
                new[] { E("S1", "2026-01-05", 100m) },
                manual: new[]
                {
                    new ManualReconciliationPair("S1", "L1", "محاسب", "سبب"),
                    new ManualReconciliationPair("S1", "L2", "محاسب", "سبب")
                })));
        }

        // ---------- تحقق المدخلات ----------

        [Fact]
        public void InvalidEntries_RejectedNotRounded()
        {
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100.001m) },
                Array.Empty<ReconciliationEntry>())));
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 0m) },
                Array.Empty<ReconciliationEntry>())));
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[]
                {
                    E("L1", "2026-01-05", 100m),
                    E("L1", "2026-01-06", 100m)
                },
                Array.Empty<ReconciliationEntry>())));
            Assert.Throws<ArgumentException>(() => Reconcile(Request(
                ReconciliationScopeKind.Bank, " ",
                Array.Empty<ReconciliationEntry>(),
                Array.Empty<ReconciliationEntry>())));
        }

        [Fact]
        public void OutOfPeriodEntry_UnmatchedExcludedFromTotals()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m, "R1") },
                new[]
                {
                    E("S1", "2026-01-05", 100m, "R1"),
                    E("S2", "2026-02-01", 999m, "R2")
                }));

            Assert.Equal(100m, result.ExternalTotal);
            var unmatched = Assert.Single(result.UnmatchedExternal);
            Assert.Equal(UnmatchedReason.OutOfPeriod, unmatched.Reason);
            Assert.False(result.IsReconciled);
        }

        [Fact]
        public void DuplicateScopeRequest_Rejected()
        {
            Assert.Throws<ArgumentException>(() =>
                DeterministicReconciliationLogic.ReconcileAll(new[]
                {
                    Request(ReconciliationScopeKind.Bank, "BANK-1",
                        Array.Empty<ReconciliationEntry>(),
                        Array.Empty<ReconciliationEntry>(),
                        emptyConfirmed: true),
                    Request(ReconciliationScopeKind.Bank, " BANK-1 ",
                        Array.Empty<ReconciliationEntry>(),
                        Array.Empty<ReconciliationEntry>(),
                        emptyConfirmed: true)
                }));
        }

        // ---------- منع الإقفال قبل التسوية ----------

        private ScopeReconciliationResult[] AllReconciled() =>
            DeterministicReconciliationLogic.ReconcileAll(new[]
            {
                Request(ReconciliationScopeKind.Bank, "BANK-1",
                    new[] { E("L1", "2026-01-05", 1000m, "R1") },
                    new[] { E("S1", "2026-01-05", 1000m, "R1") },
                    opening: 5000m),
                Request(ReconciliationScopeKind.Treasury, "SAFE-1",
                    new[] { E("L1", "2026-01-05", -200m) },
                    new[] { E("C1", "2026-01-05", -200m) },
                    opening: 1000m),
                Request(ReconciliationScopeKind.Custody, "EMP-1",
                    new[] { E("L1", "2026-01-06", -300m) },
                    new[] { E("R1", "2026-01-06", -300m) },
                    opening: 1000m)
            }).ToArray();

        private static readonly ReconciliationScope[] AllRequired =
        {
            Scope(ReconciliationScopeKind.Bank, "BANK-1"),
            Scope(ReconciliationScopeKind.Treasury, "SAFE-1"),
            Scope(ReconciliationScopeKind.Custody, "EMP-1")
        };

        [Fact]
        public void Close_AllowedOnlyWhenBankTreasuryCustodyAllReconciled()
        {
            var decision = Gate(AllRequired, AllReconciled());
            Assert.True(decision.Allowed, string.Join(";", decision.ReasonsArabic));
            Assert.Empty(decision.Blockers);
        }

        [Fact]
        public void Close_BlockedWhenAnyRequiredScopeMissing()
        {
            var withoutCustody = AllReconciled()
                .Where(r => r.Scope.Kind != ReconciliationScopeKind.Custody)
                .ToArray();
            var decision = Gate(AllRequired, withoutCustody);

            Assert.False(decision.Allowed);
            var blocker = Assert.Single(decision.Blockers);
            Assert.Equal("MISSING-RECONCILIATION", blocker.Code);
            Assert.Contains("العهدة", blocker.MessageArabic);
        }

        [Fact]
        public void Close_BlockedWithNoRequiredScopesDeclared()
        {
            var decision = Gate(
                Array.Empty<ReconciliationScope>(), AllReconciled());
            Assert.False(decision.Allowed);
            Assert.Contains(decision.Blockers,
                b => b.Code == "NO-REQUIRED-SCOPES");
        }

        [Fact]
        public void Close_BlockedByUnmatchedAmbiguousAndMissingEvidence()
        {
            var unmatched = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                Array.Empty<ReconciliationEntry>(),
                new[] { E("S1", "2026-01-05", -50m) }));
            var d1 = Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { unmatched });
            Assert.False(d1.Allowed);
            Assert.Contains(d1.Blockers, b => b.Code == "UNMATCHED-EXTERNAL");

            var ambiguous = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1",
                new[]
                {
                    E("L1", "2026-01-05", -100m),
                    E("L2", "2026-01-05", -100m)
                },
                new[]
                {
                    E("R1", "2026-01-05", -100m),
                    E("R2", "2026-01-05", -100m)
                },
                opening: 1000m));
            var d2 = Gate(
                new[] { Scope(ReconciliationScopeKind.Custody, "EMP-1") },
                new[] { ambiguous });
            Assert.False(d2.Allowed);
            Assert.Contains(d2.Blockers, b => b.Code == "AMBIGUOUS-MATCHES");

            var noEvidence = Reconcile(Request(
                ReconciliationScopeKind.Treasury, "SAFE-1",
                new[] { E("L1", "2026-01-05", 100m) },
                new[] { E("C1", "2026-01-05", 100m) },
                evidence: false));
            var d3 = Gate(
                new[] { Scope(ReconciliationScopeKind.Treasury, "SAFE-1") },
                new[] { noEvidence });
            Assert.False(d3.Allowed);
            Assert.Contains(d3.Blockers, b => b.Code == "MISSING-EVIDENCE");
        }

        [Fact]
        public void Close_EmptyPeriodNeedsExplicitConfirmation()
        {
            var unconfirmed = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                Array.Empty<ReconciliationEntry>(),
                Array.Empty<ReconciliationEntry>(),
                opening: 5000m));
            var blocked = Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { unconfirmed });
            Assert.False(blocked.Allowed);
            Assert.Contains(blocked.Blockers,
                b => b.Code == "EMPTY-UNCONFIRMED");

            var confirmed = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                Array.Empty<ReconciliationEntry>(),
                Array.Empty<ReconciliationEntry>(),
                opening: 5000m, emptyConfirmed: true));
            Assert.True(confirmed.IsReconciled);
            Assert.True(Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { confirmed }).Allowed);
        }

        [Fact]
        public void Close_BlockedByClosingVarianceOrMissingBalance()
        {
            var variance = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m, "R1") },
                new[] { E("S1", "2026-01-05", 100m, "R1") },
                opening: 0m, declared: 90m));
            var d1 = Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { variance });
            Assert.False(d1.Allowed);
            var blocker = Assert.Single(d1.Blockers);
            Assert.Equal("CLOSING-VARIANCE", blocker.Code);
            Assert.Equal(-10m, blocker.Amount);

            var missingBalance = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m, "R1") },
                new[] { E("S1", "2026-01-05", 100m, "R1") },
                opening: null, declared: 100m));
            var d2 = Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { missingBalance });
            Assert.False(d2.Allowed);
            Assert.Contains(d2.Blockers, b => b.Code == "MISSING-BALANCE");
        }

        [Fact]
        public void Close_NegativeTreasuryOrCustodyBlocked_BankOverdraftAllowed()
        {
            var custody = Reconcile(Request(
                ReconciliationScopeKind.Custody, "EMP-1",
                new[] { E("L1", "2026-01-05", -1200m) },
                new[] { E("R1", "2026-01-05", -1200m) },
                opening: 1000m));
            var d1 = Gate(
                new[] { Scope(ReconciliationScopeKind.Custody, "EMP-1") },
                new[] { custody });
            Assert.False(d1.Allowed);
            Assert.Contains(d1.Blockers, b => b.Code == "NEGATIVE-CUSTODY");

            var bank = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", -1200m, "R1") },
                new[] { E("S1", "2026-01-05", -1200m, "R1") },
                opening: 1000m));
            Assert.True(bank.IsReconciled);
            Assert.True(Gate(
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { bank }).Allowed);
        }

        [Fact]
        public void Close_BlockedByPeriodMismatchAndOutOfPeriod()
        {
            var result = Reconcile(Request(
                ReconciliationScopeKind.Bank, "BANK-1",
                new[] { E("L1", "2026-01-05", 100m, "R1") },
                new[]
                {
                    E("S1", "2026-01-05", 100m, "R1"),
                    E("S2", "2026-02-01", 50m, "R2")
                }));
            var decision = ReconciliationCloseGate.Evaluate(
                new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28),
                new[] { Scope(ReconciliationScopeKind.Bank, "BANK-1") },
                new[] { result });

            Assert.False(decision.Allowed);
            Assert.Contains(decision.Blockers,
                b => b.Code == "PERIOD-MISMATCH");
            Assert.Contains(decision.Blockers,
                b => b.Code == "OUT-OF-PERIOD");
        }
    }
}
