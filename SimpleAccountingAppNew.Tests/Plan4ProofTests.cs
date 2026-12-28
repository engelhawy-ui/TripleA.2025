using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3 (مطابقة الأرقام): إثبات مطابقة الدفتر
    /// الظلي مقابل أرقام التشغيل بفروق صفرية حصرًا وتقرير
    /// عربي. لقطات مصرّحة في الذاكرة فقط — لا قاعدة بيانات
    /// ولا بيانات حية ولا تفعيل رسمي.
    /// </summary>
    public class Plan4ProofTests
    {
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static readonly GlDimensions ClientProject =
            new(ProjectRef: "قطعة 141", ClientRef: "C-09");
        private static readonly GlDimensions Office =
            new(CostCenterRef: "المكتب");

        private static OperationalBalanceLine Op(string code, decimal balance) =>
            new(code, balance);

        private static GlLedger ShadowLedger()
        {
            var ledger = new GlLedger(GlChartOfAccounts.DefaultProposedChart());
            // أتعاب آجلة من دفتر العملاء المساعد: رقابي مدين، إيراد دائن.
            Assert.True(ledger.TryPost(GlJournalEntry.CreateFromSubledger(
                "S1", new DateOnly(2026, 1, 10), "أتعاب آجلة",
                GlSubledgerModule.Customers, "INV-1",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 50_000m, ClientProject),
                    GlJournalLine.CreditLine("4101", 50_000m, ClientProject),
                }), out _, out var subledgerErrors),
                string.Join("؛ ", subledgerErrors));
            // إيجار نقدي: مصروف مدين، خزينة دائنة.
            Assert.True(ledger.TryPost(GlJournalEntry.CreateManual(
                "E1", new DateOnly(2026, 1, 15), "إيجار المكتب",
                new[]
                {
                    GlJournalLine.DebitLine("5102", 5_000m, Office),
                    GlJournalLine.CreditLine("1101", 5_000m),
                }), out _, out var manualErrors),
                string.Join("؛ ", manualErrors));
            return ledger;
        }

        private static OperationalBalanceLine[] MatchingOperational() => new[]
        {
            Op("1101", -5_000m),
            Op("1103", 50_000m),
            Op("4101", -50_000m),
            Op("5102", 5_000m),
        };

        // ---------- إثبات تام بفروق صفرية ----------

        [Fact]
        public void MatchingShadowAndOperational_IsProven_AllDifferencesZero()
        {
            var result = ReconciliationProof.Prove(
                ShadowLedger(), MatchingOperational(), Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.Equal(ReconciliationProofVerdict.Proven, result.Verdict);
            Assert.Empty(result.Errors);
            Assert.Equal(4, result.Lines.Count);
            Assert.Equal(4, result.MatchedCount);
            Assert.Equal(0, result.DifferenceCount);
            Assert.All(result.Lines, l => Assert.Equal(0m, l.Difference));
            Assert.True(result.AllDifferencesZero);

            // المجاميع: مدين 55,000 ودائن 55,000 وصافٍ صفر في الطرفين.
            Assert.Equal(55_000m, result.ShadowDebitTotal);
            Assert.Equal(55_000m, result.ShadowCreditTotal);
            Assert.Equal(55_000m, result.OperationalDebitTotal);
            Assert.Equal(55_000m, result.OperationalCreditTotal);
            Assert.Equal(0m, result.ShadowNet);
            Assert.Equal(0m, result.OperationalNet);
            Assert.Equal(0m, result.DebitTotalDifference);
            Assert.Equal(0m, result.CreditTotalDifference);
            Assert.Equal(0m, result.NetDifference);
        }

        [Fact]
        public void ArabicReport_StatesProof_WithEveryAccountAndZeroDifferences()
        {
            var result = ReconciliationProof.Prove(
                ShadowLedger(), MatchingOperational(), Jan31);
            var report = result.BuildArabicReport();

            Assert.Contains("إثبات مطابقة الدفتر الظلي مقابل أرقام التشغيل", report);
            Assert.Contains("2026-01-31", report);
            Assert.Contains("مطابقة مثبتة — كل الفروق صفرية", report);
            Assert.Contains("إثبات مطابقة تامة", report);
            Assert.Contains("بصمة المحتوى: " + result.Fingerprint, report);
            foreach (var code in new[] { "1101", "1103", "4101", "5102" })
                Assert.Contains(code, report);
            // اسم الحساب العربي من الشجرة، وكل فرق معروض صفرًا.
            Assert.Contains("العملاء (رقابي)", report);
            Assert.Contains("الفرق 0.00", report);
            Assert.DoesNotContain("لم تثبت المطابقة", report);
        }

        [Fact]
        public void ReportLines_AreOrderedByAccountCode_RegardlessOfInputOrder()
        {
            var shuffled = MatchingOperational().Reverse().ToArray();
            var result = ReconciliationProof.Prove(
                ShadowLedger(), shuffled, Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.Equal(
                new[] { "1101", "1103", "4101", "5102" },
                result.Lines.Select(l => l.AccountCode).ToArray());
        }

        // ---------- فروق غير صفرية: لا سماح ولو قرشًا ----------

        [Fact]
        public void OneCentDifference_FailsProof_AndReportNamesIt()
        {
            var operational = MatchingOperational();
            operational[1] = Op("1103", 49_999.99m);

            var result = ReconciliationProof.Prove(
                ShadowLedger(), operational, Jan31);

            Assert.False(result.IsProven);
            Assert.Equal(
                ReconciliationProofVerdict.DifferencesFound, result.Verdict);
            Assert.Equal(1, result.DifferenceCount);
            var line = result.Lines.Single(l => l.AccountCode == "1103");
            // الفرق = الظلي − التشغيلي = +0.01.
            Assert.Equal(0.01m, line.Difference);
            Assert.False(line.IsMatch);
            Assert.Equal(0.01m, result.DebitTotalDifference);
            Assert.Equal(0.01m, result.NetDifference);

            var report = result.BuildArabicReport();
            Assert.Contains("لم تثبت المطابقة", report);
            Assert.Contains("الفرق 0.01", report);
            Assert.Contains("لا يُعتمد الظلي بديلًا عن التشغيل", report);
        }

        [Fact]
        public void MissingOperationalAccount_IsFullDifference_NotHiddenZero()
        {
            var operational = MatchingOperational()
                .Where(l => l.AccountCode != "5102").ToArray();

            var result = ReconciliationProof.Prove(
                ShadowLedger(), operational, Jan31);

            Assert.False(result.IsProven);
            var line = result.Lines.Single(l => l.AccountCode == "5102");
            Assert.Equal(5_000m, line.ShadowBalance);
            Assert.Null(line.OperationalBalance);
            Assert.False(line.PresentInOperational);
            Assert.Equal(5_000m, line.Difference);
            Assert.Contains("غائب من التشغيلي", result.BuildArabicReport());
        }

        [Fact]
        public void ExtraOperationalAccount_IsFullDifference()
        {
            var operational = MatchingOperational()
                .Concat(new[] { Op("1102", 7_500m) }).ToArray();

            var result = ReconciliationProof.Prove(
                ShadowLedger(), operational, Jan31);

            Assert.False(result.IsProven);
            var line = result.Lines.Single(l => l.AccountCode == "1102");
            Assert.Null(line.ShadowBalance);
            Assert.Equal(7_500m, line.OperationalBalance);
            Assert.Equal(-7_500m, line.Difference);
            Assert.Contains("غائب من الظلي", result.BuildArabicReport());
        }

        [Fact]
        public void ExplicitOperationalZero_MatchesAbsentShadow_ButAbsenceIsDocumented()
        {
            // حساب بلا حركة لا يظهر في ميزان المراجعة؛ صفر
            // تشغيلي مصرّح يطابقه مع توثيق الغياب لا إخفائه.
            var operational = MatchingOperational()
                .Concat(new[] { Op("1102", 0m) }).ToArray();

            var result = ReconciliationProof.Prove(
                ShadowLedger(), operational, Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            var line = result.Lines.Single(l => l.AccountCode == "1102");
            Assert.Null(line.ShadowBalance);
            Assert.Equal(0m, line.OperationalBalance);
            Assert.True(line.IsMatch);
            Assert.Equal("غائب من الظلي", line.PresenceArabic);
        }

        [Fact]
        public void UnbalancedOperationalTotals_FailEvenWhenChosenAccountsMatch()
        {
            // التشغيلي صافيه غير صفري: مجاميع لا تتطابق ولو
            // بدا حساب بعينه مطابقًا.
            var operational = new[]
            {
                Op("1101", -5_000m),
                Op("1103", 50_000m),
                Op("4101", -50_000m),
                Op("5102", 5_000m),
                Op("3101", -1_000m),
            };

            var result = ReconciliationProof.Prove(
                ShadowLedger(), operational, Jan31);

            Assert.False(result.IsProven);
            Assert.Equal(-1_000m, result.OperationalNet);
            Assert.Equal(1_000m, result.NetDifference);
            Assert.False(result.AllDifferencesZero);
        }

        // ---------- تاريخ المطابقة والعكس ----------

        [Fact]
        public void AsOf_ExcludesLaterShadowEntries()
        {
            // حتى 10 يناير: قيد العملاء فقط، والإيجار (15 يناير) خارج.
            var result = ReconciliationProof.Prove(
                ShadowLedger(),
                new[] { Op("1103", 50_000m), Op("4101", -50_000m) },
                new DateOnly(2026, 1, 10));

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.Equal(2, result.Lines.Count);
        }

        [Fact]
        public void ReversedEntry_NetsZero_AndMatchesOperationalZero()
        {
            var ledger = ShadowLedger();
            Assert.True(ledger.TryReverse("E1", "R1",
                new DateOnly(2026, 1, 20), "إيجار سُجّل مرتين",
                out _, out var errors), string.Join("؛ ", errors));

            var result = ReconciliationProof.Prove(ledger, new[]
            {
                Op("1101", 0m),
                Op("1103", 50_000m),
                Op("4101", -50_000m),
                Op("5102", 0m),
            }, Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.All(result.Lines, l => Assert.Equal(0m, l.Difference));
        }

        // ---------- مدخل غير صالح: لا إثبات ولا استثناء ----------

        [Fact]
        public void EmptyBothSides_IsNotProof()
        {
            var emptyLedger = new GlLedger(
                GlChartOfAccounts.DefaultProposedChart());
            var result = ReconciliationProof.Prove(
                emptyLedger, Array.Empty<OperationalBalanceLine>(), Jan31);

            Assert.False(result.IsProven);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, result.Verdict);
            Assert.Contains(result.Errors, e => e.Contains("خاوية"));
            Assert.Contains("لا إثبات", result.BuildArabicReport());
        }

        [Fact]
        public void NullInputs_AreInvalidWithArabicErrors_NotExceptions()
        {
            var noLedger = ReconciliationProof.Prove(
                (GlLedger?)null, MatchingOperational(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, noLedger.Verdict);
            Assert.Contains(noLedger.Errors, e => e.Contains("الظلي"));

            var noOperational = ReconciliationProof.Prove(
                ShadowLedger(), null, Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, noOperational.Verdict);
            Assert.Contains(noOperational.Errors, e => e.Contains("التشغيل"));

            var noShadowSnapshot = ReconciliationProof.Prove(
                (IReadOnlyDictionary<string, decimal>?)null,
                MatchingOperational(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput,
                noShadowSnapshot.Verdict);
        }

        [Fact]
        public void DuplicateBlankPaddedAndSubCentOperational_AreInvalid()
        {
            var duplicate = ReconciliationProof.Prove(ShadowLedger(),
                MatchingOperational().Concat(new[] { Op("1101", -5_000m) })
                    .ToArray(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, duplicate.Verdict);
            Assert.Contains(duplicate.Errors, e => e.Contains("مكرر"));

            var blank = ReconciliationProof.Prove(ShadowLedger(),
                new[] { Op(" ", 100m) }, Jan31);
            Assert.Contains(blank.Errors, e => e.Contains("بلا كود"));

            var padded = ReconciliationProof.Prove(ShadowLedger(),
                new[] { Op(" 1101", -5_000m) }, Jan31);
            Assert.Contains(padded.Errors, e => e.Contains("مسافات طرفية"));

            // كسر قرش لا يُقرَّب صامتًا ولو طابق بعد التقريب.
            var subCent = ReconciliationProof.Prove(ShadowLedger(),
                MatchingOperational()
                    .Select(l => l.AccountCode == "5102"
                        ? Op("5102", 5_000.001m)
                        : l)
                    .ToArray(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, subCent.Verdict);
            Assert.Contains(subCent.Errors, e => e.Contains("منزلتين"));
            Assert.False(subCent.IsProven);
        }

        [Fact]
        public void UnknownAndGroupingOperationalAccounts_AreInvalidAgainstChart()
        {
            var unknown = ReconciliationProof.Prove(ShadowLedger(),
                MatchingOperational().Concat(new[] { Op("9999", 0m) })
                    .ToArray(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, unknown.Verdict);
            Assert.Contains(unknown.Errors, e => e.Contains("غير موجود"));

            // «11» تجميعي: المطابقة على الأوراق القابلة للترحيل فقط.
            var grouping = ReconciliationProof.Prove(ShadowLedger(),
                MatchingOperational().Concat(new[] { Op("11", 45_000m) })
                    .ToArray(), Jan31);
            Assert.Equal(
                ReconciliationProofVerdict.InvalidInput, grouping.Verdict);
            Assert.Contains(grouping.Errors, e => e.Contains("تجميعي"));
        }

        // ---------- لقطتان مصرّحتان وبصمة المحتوى ----------

        [Fact]
        public void SnapshotOverload_MatchesExactly_AndUsesOperationalNames()
        {
            var shadow = new Dictionary<string, decimal>
            {
                ["1101"] = 1_234.56m,
                ["3101"] = -1_234.56m,
            };
            var result = ReconciliationProof.Prove(shadow, new[]
            {
                new OperationalBalanceLine("1101", 1_234.56m, "الخزينة"),
                new OperationalBalanceLine("3101", -1_234.56m, "رأس المال"),
            }, Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.Contains("الخزينة", result.BuildArabicReport());
            Assert.Equal(1_234.56m, result.ShadowDebitTotal);
            Assert.Equal(1_234.56m, result.OperationalCreditTotal);
        }

        [Fact]
        public void Fingerprint_IsDeterministicAcrossInputOrder_AndChangesWithOneCent()
        {
            var first = ReconciliationProof.Prove(
                ShadowLedger(), MatchingOperational(), Jan31);
            var reordered = ReconciliationProof.Prove(
                ShadowLedger(),
                MatchingOperational().Reverse().ToArray(), Jan31);
            Assert.Equal(first.Fingerprint, reordered.Fingerprint);
            Assert.Equal(64, first.Fingerprint.Length);

            var changed = MatchingOperational();
            changed[0] = Op("1101", -4_999.99m);
            var different = ReconciliationProof.Prove(
                ShadowLedger(), changed, Jan31);
            Assert.NotEqual(first.Fingerprint, different.Fingerprint);
            Assert.False(different.IsProven);
        }

        [Fact]
        public void ManyCentLevelAccounts_SumExactlyWithoutFloatingError()
        {
            // مئة حساب بقرش واحد مدينًا مقابل حساب دائن واحد:
            // decimal يجمعها تمامًا بلا خطأ عائم.
            var shadow = new Dictionary<string, decimal>();
            var operational = new List<OperationalBalanceLine>();
            for (var i = 0; i < 100; i++)
            {
                var code = $"9{i:000}";
                shadow[code] = 0.01m;
                operational.Add(Op(code, 0.01m));
            }
            shadow["3101"] = -1.00m;
            operational.Add(Op("3101", -1.00m));

            var result = ReconciliationProof.Prove(shadow, operational, Jan31);

            Assert.True(result.IsProven, result.BuildArabicReport());
            Assert.Equal(1.00m, result.ShadowDebitTotal);
            Assert.Equal(0m, result.NetDifference);
        }
    }
}
