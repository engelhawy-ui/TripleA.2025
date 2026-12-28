using System;
using System.Globalization;
using System.Linq;
using SimpleAccountingAppNew.Services.FinanceCompliance;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أساس الامتثال المالي المعزول: مطابقة بنك (CSV عربي/إنجليزي، مطابقة
    /// حتمية، فروق، منع قفل شهر)، تقارير ضرائب (قيمة مضافة
    /// ونموذج 41 وفترات)، وآلة حالات ETA بلا إرسال فعلي.
    /// منطق نقي decimal ورسائل عربية فقط.
    /// </summary>
    public class FinanceComplianceTests
    {
        private static DateOnly ParseDate(string date) =>
            DateOnly.ParseExact(date, "yyyy-MM-dd",
                CultureInfo.InvariantCulture);

        private static BankStatementLine Stmt(
            int line, string date, decimal amount,
            string? reference = null, string description = "حركة") =>
            new(line, ParseDate(date), amount, reference, description, null);

        private static BankLedgerEntry Led(
            string id, string date, decimal amount,
            string? reference = null) =>
            new(id, ParseDate(date), amount, reference, "قيد");

        // ---------- استيراد كشف البنك ----------

        [Fact]
        public void Csv_EnglishHeaders_DebitCreditAndQuotedDescription()
        {
            var result = BankStatementCsvParser.Parse(
                "Date,Description,Reference,Debit,Credit,Balance\n" +
                "2026-01-05,\"Transfer, client A\",TRX-1,,1500.50,6500.50\n" +
                "06/01/2026,Cheque,CHQ 9,200.25,,6300.25\n");

            Assert.True(result.IsSuccess, string.Join(";", result.Errors));
            Assert.Equal(2, result.Lines.Count);
            Assert.Equal(1500.50m, result.Lines[0].SignedAmount);
            Assert.Equal("Transfer, client A", result.Lines[0].Description);
            Assert.Equal(-200.25m, result.Lines[1].SignedAmount);
            Assert.Equal(new DateOnly(2026, 1, 6), result.Lines[1].Date);
            Assert.Equal(6300.25m, result.Lines[1].Balance);
        }

        [Fact]
        public void Csv_ArabicHeaders_ArabicDigitsAndMonthName()
        {
            var result = BankStatementCsvParser.Parse(
                "التاريخ;البيان;رقم المرجع;مدين;دائن;الرصيد\n" +
                "٥ يناير ٢٠٢٦;تحويل عميل;مرجع-١;;١٬٥٠٠٫٥٠;٦٥٠٠٫٥٠\n" +
                "2026-01-06;رسوم بنكية;;(25.00);;6475.50\n");

            Assert.True(result.IsSuccess, string.Join(";", result.Errors));
            Assert.Equal(';', result.Delimiter);
            Assert.Equal(new DateOnly(2026, 1, 5), result.Lines[0].Date);
            Assert.Equal(1500.50m, result.Lines[0].SignedAmount);
            Assert.Equal(-25.00m, result.Lines[1].SignedAmount);
        }

        [Fact]
        public void Csv_SemicolonDecimalComma_AndSignedAmountColumn()
        {
            var result = BankStatementCsvParser.Parse(
                "التاريخ;البيان;المبلغ\n" +
                "05/01/2026;وارد;1234,56\n" +
                "06/01/2026;منصرف;-234,56\n");

            Assert.True(result.IsSuccess, string.Join(";", result.Errors));
            Assert.Equal(1234.56m, result.Lines[0].SignedAmount);
            Assert.Equal(-234.56m, result.Lines[1].SignedAmount);
        }

        [Fact]
        public void Csv_BadRows_ReportedByLineAndGoodRowsKept()
        {
            var result = BankStatementCsvParser.Parse(
                "Date,Description,Amount\n" +
                "2026-01-05,Ok,100\n" +
                "not-a-date,Bad,100\n" +
                "2026-01-07,Bad amount,xyz\n");

            Assert.False(result.IsSuccess);
            Assert.Single(result.Lines);
            Assert.Equal(2, result.Errors.Count);
            Assert.Contains("السطر 3", result.Errors[0]);
            Assert.Contains("السطر 4", result.Errors[1]);
        }

        [Fact]
        public void Csv_MissingColumns_ArabicErrorAndNoLines()
        {
            var result = BankStatementCsvParser.Parse(
                "Description,Notes\nشيء,آخر\n");

            Assert.False(result.IsSuccess);
            Assert.Empty(result.Lines);
            Assert.Contains(result.Errors, e => e.Contains("التاريخ"));
            Assert.Contains(result.Errors, e => e.Contains("المبلغ"));
        }

        [Fact]
        public void Csv_DuplicateLines_WarnedNotDropped()
        {
            var result = BankStatementCsvParser.Parse(
                "Date,Description,Reference,Amount\n" +
                "2026-01-05,Transfer,R1,100\n" +
                "2026-01-05,Transfer,R1,100\n");

            Assert.True(result.IsSuccess);
            Assert.Equal(2, result.Lines.Count);
            Assert.Contains(result.Warnings, w => w.Contains("تكرار محتمل"));
        }

        [Theory]
        [InlineData("1,234.56", "1234.56")]
        [InlineData("1.234,56", "1234.56")]
        [InlineData("(500.00)", "-500.00")]
        [InlineData("500.00-", "-500.00")]
        [InlineData("1,234", "1234")]
        public void ParseDecimal_Formats(string text, string expected)
        {
            Assert.True(BankStatementCsvParser.TryParseDecimal(text, out var value));
            Assert.Equal(
                decimal.Parse(expected, CultureInfo.InvariantCulture), value);
        }

        // ---------- المطابقة الحتمية ----------

        [Fact]
        public void Reconcile_ExactReferenceBeatsAmountDateCandidate()
        {
            // قيد بلا مرجع بنفس المبلغ والتاريخ لا يسرق سطرًا مرجعه معروف.
            var result = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 1000m, "TRX-1") },
                new[]
                {
                    Led("L-plain", "2026-01-05", 1000m),
                    Led("L-ref", "2026-01-07", 1000m, "trx 1")
                });

            var match = Assert.Single(result.Matches);
            Assert.Equal("L-ref", match.Ledger.Id);
            Assert.Equal(2, match.Tier);
            Assert.Single(result.UnmatchedLedger);
        }

        [Fact]
        public void Reconcile_ConflictingReferences_NeverMatchOnAmountAlone()
        {
            var result = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 1000m, "A-1") },
                new[] { Led("L1", "2026-01-05", 1000m, "B-2") });

            Assert.Empty(result.Matches);
            Assert.Single(result.UnmatchedStatement);
            Assert.Single(result.UnmatchedLedger);
        }

        [Fact]
        public void Reconcile_DateToleranceBoundary_AndAmountExactToPiastre()
        {
            var within = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100.00m) },
                new[] { Led("L1", "2026-01-08", 100.00m) },
                new BankReconciliationOptions(DateToleranceDays: 3));
            Assert.Single(within.Matches);
            Assert.Equal(4, within.Matches[0].Tier);

            var outside = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100.00m) },
                new[] { Led("L1", "2026-01-09", 100.00m) },
                new BankReconciliationOptions(DateToleranceDays: 3));
            Assert.Empty(outside.Matches);

            var piastreOff = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100.00m) },
                new[] { Led("L1", "2026-01-05", 100.01m) });
            Assert.Empty(piastreOff.Matches);
        }

        [Fact]
        public void Reconcile_DeterministicRegardlessOfInputOrder()
        {
            var statement = new[]
            {
                Stmt(2, "2026-01-05", 100m), Stmt(3, "2026-01-06", 200m),
                Stmt(4, "2026-01-07", 300m)
            };
            var ledger = new[]
            {
                Led("L3", "2026-01-07", 300m), Led("L1", "2026-01-05", 100m),
                Led("L2", "2026-01-06", 200m)
            };
            var first = BankReconciliationLogic.Reconcile(statement, ledger);
            var second = BankReconciliationLogic.Reconcile(
                statement.Reverse().ToArray(), ledger.Reverse().ToArray());

            Assert.Equal(
                first.Matches.Select(m => (m.Statement.LineNumber, m.Ledger.Id)),
                second.Matches.Select(m => (m.Statement.LineNumber, m.Ledger.Id)));
            Assert.True(first.IsFullyMatched);
        }

        [Fact]
        public void Reconcile_TiedCandidates_FlaggedAmbiguous()
        {
            var result = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100m) },
                new[]
                {
                    Led("L2", "2026-01-05", 100m),
                    Led("L1", "2026-01-05", 100m)
                });

            var match = Assert.Single(result.Matches);
            Assert.Equal("L1", match.Ledger.Id); // حسم حتمي بالمعرف
            Assert.True(match.IsAmbiguous);
            Assert.Equal(1, result.AmbiguousCount);
            Assert.False(result.IsFullyMatched);
        }

        [Fact]
        public void Reconcile_UnmatchedDifferencesAndClosingVariance()
        {
            var result = BankReconciliationLogic.Reconcile(
                new[]
                {
                    Stmt(2, "2026-01-05", 1000m, "R1"),
                    Stmt(3, "2026-01-06", -50m) // رسوم غير مسجلة
                },
                new[]
                {
                    Led("L1", "2026-01-05", 1000m, "R1"),
                    Led("L2", "2026-01-07", 300m) // لم يظهر بالبنك
                },
                openingBalance: 5000m, closingBalance: 5950m);

            Assert.Equal(950m, result.StatementTotal);
            Assert.Equal(1300m, result.LedgerTotal);
            Assert.Equal(-350m, result.Difference);
            Assert.Equal(-350m, result.UnmatchedDifference);
            Assert.Equal(5950m, result.ExpectedClosingBalance);
            Assert.Equal(0m, result.ClosingBalanceVariance);
            Assert.False(result.IsFullyMatched);
        }

        // ---------- منع قفل الشهر ----------

        [Fact]
        public void MonthClose_BlockedWithoutStatementOrWithUnmatched()
        {
            var noStatement = BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, null, statementImported: false);
            Assert.False(noStatement.Allowed);
            Assert.Contains(noStatement.ReasonsArabic,
                r => r.Contains("لا قفل قبل المطابقة"));

            var result = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", -50m) },
                Array.Empty<BankLedgerEntry>());
            var unmatched = BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, result, statementImported: true);
            Assert.False(unmatched.Allowed);
            Assert.Contains(unmatched.ReasonsArabic,
                r => r.Contains("غير مطابق"));
        }

        [Fact]
        public void MonthClose_AllowedWhenFullyMatched_OrEmptyConfirmed()
        {
            var matched = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100m, "R1") },
                new[] { Led("L1", "2026-01-05", 100m, "R1") });
            Assert.True(BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, matched, statementImported: true).Allowed);

            var empty = BankReconciliationLogic.Reconcile(
                Array.Empty<BankStatementLine>(),
                Array.Empty<BankLedgerEntry>());
            Assert.False(BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, empty, statementImported: true).Allowed);
            Assert.True(BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, empty, statementImported: true,
                emptyStatementConfirmed: true).Allowed);
        }

        [Fact]
        public void MonthClose_BlockedByAmbiguityAndBalanceVariance()
        {
            var ambiguous = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100m) },
                new[]
                {
                    Led("L1", "2026-01-05", 100m),
                    Led("L2", "2026-01-05", 100m)
                });
            var decision = BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, ambiguous, statementImported: true);
            Assert.False(decision.Allowed);
            Assert.Contains(decision.ReasonsArabic, r => r.Contains("غامضة"));

            var variance = BankReconciliationLogic.Reconcile(
                new[] { Stmt(2, "2026-01-05", 100m, "R1") },
                new[] { Led("L1", "2026-01-05", 100m, "R1") },
                openingBalance: 0m, closingBalance: 90m);
            var varianceDecision = BankReconciliationLogic.EvaluateMonthClose(
                2026, 1, variance, statementImported: true);
            Assert.False(varianceDecision.Allowed);
            Assert.Contains(varianceDecision.ReasonsArabic,
                r => r.Contains("فرق رصيد"));
        }

        // ---------- فترات وقيمة مضافة ----------

        [Fact]
        public void Periods_MonthQuarterYearBoundaries()
        {
            var month = TaxPeriodRange.ForMonth(2026, 2);
            Assert.Equal(new DateOnly(2026, 2, 28), month.To);
            Assert.True(month.Contains(new DateOnly(2026, 2, 1)));
            Assert.False(month.Contains(new DateOnly(2026, 3, 1)));

            var quarter = TaxPeriodRange.ForQuarter(2026, 2);
            Assert.Equal(new DateOnly(2026, 4, 1), quarter.From);
            Assert.Equal(new DateOnly(2026, 6, 30), quarter.To);
            Assert.Contains("الثاني", quarter.Label);
            Assert.Throws<ArgumentOutOfRangeException>(
                () => TaxPeriodRange.ForQuarter(2026, 5));
        }

        private static VatEntry Vat(
            string id, string date, VatDirection direction,
            decimal baseAmount, decimal rate,
            decimal? tax = null,
            VatTreatment treatment = VatTreatment.Standard,
            bool recoverable = true) =>
            new(id, ParseDate(date), direction, baseAmount, rate,
                tax, treatment, recoverable);

        [Fact]
        public void Vat_OutputMinusRecoverableInput_NetPayable()
        {
            var report = TaxReportLogic.BuildVatReport(
                new[]
                {
                    Vat("V1", "2026-01-10", VatDirection.Output, 10000m, 14m),
                    Vat("V2", "2026-01-12", VatDirection.Input, 4000m, 14m),
                    Vat("V3", "2026-02-01", VatDirection.Output, 9999m, 14m)
                },
                TaxPeriodRange.ForMonth(2026, 1));

            Assert.True(report.IsValid,
                string.Join(";", report.Validation.Errors));
            Assert.Equal(10000m, report.OutputBase);
            Assert.Equal(1400m, report.OutputVat);
            Assert.Equal(560m, report.InputVatRecoverable);
            Assert.Equal(840m, report.NetVat);
            Assert.Equal(840m, report.VatPayable);
            Assert.Equal(0m, report.CreditCarriedForward);
            Assert.Equal(1, report.ExcludedOutsidePeriodCount);
        }

        [Fact]
        public void Vat_ExcessInput_CreditCarriedForwardNotPayable()
        {
            var report = TaxReportLogic.BuildVatReport(
                new[]
                {
                    Vat("V1", "2026-01-10", VatDirection.Output, 1000m, 14m),
                    Vat("V2", "2026-01-12", VatDirection.Input, 3000m, 14m)
                },
                TaxPeriodRange.ForMonth(2026, 1));

            Assert.Equal(-280m, report.NetVat);
            Assert.Equal(0m, report.VatPayable);
            Assert.Equal(280m, report.CreditCarriedForward);
        }

        [Fact]
        public void Vat_ExemptZeroRatedNonRecoverableAndCreditNote()
        {
            var report = TaxReportLogic.BuildVatReport(
                new[]
                {
                    Vat("V1", "2026-01-10", VatDirection.Output, 10000m, 14m),
                    // إشعار دائن يخفض المخرجات
                    Vat("V2", "2026-01-15", VatDirection.Output, -1000m, 14m),
                    Vat("V3", "2026-01-16", VatDirection.Output, 2000m, 0m,
                        treatment: VatTreatment.ZeroRated),
                    Vat("V4", "2026-01-17", VatDirection.Output, 500m, 0m,
                        treatment: VatTreatment.Exempt),
                    Vat("V5", "2026-01-18", VatDirection.Input, 1000m, 14m,
                        recoverable: false)
                },
                TaxPeriodRange.ForMonth(2026, 1));

            Assert.True(report.IsValid,
                string.Join(";", report.Validation.Errors));
            Assert.Equal(11000m, report.OutputBase); // خاضع + صفر، بلا معفى
            Assert.Equal(1260m, report.OutputVat);
            Assert.Equal(500m, report.ExemptOutputBase);
            Assert.Equal(2000m, report.ZeroRatedOutputBase);
            Assert.Equal(0m, report.InputVatRecoverable);
            Assert.Equal(140m, report.InputVatNonRecoverable);
            Assert.Equal(1260m, report.NetVat);
            Assert.Contains(report.Breakdown,
                b => b.Direction == VatDirection.Output
                     && b.RatePercent == 14m && b.TaxTotal == 1260m);
        }

        [Fact]
        public void Vat_SuppliedTaxMismatch_InvalidReportZeroed()
        {
            var report = TaxReportLogic.BuildVatReport(
                new[]
                {
                    Vat("V1", "2026-01-10", VatDirection.Output,
                        10000m, 14m, tax: 1000m)
                },
                TaxPeriodRange.ForMonth(2026, 1));

            Assert.False(report.IsValid);
            Assert.Equal(0m, report.OutputVat);
            Assert.Contains(report.Validation.Errors,
                e => e.Contains("تخالف المحسوب"));
        }

        [Fact]
        public void Vat_RoundingPerEntryToPiastre()
        {
            var report = TaxReportLogic.BuildVatReport(
                new[]
                {
                    Vat("V1", "2026-01-10", VatDirection.Output, 333.33m, 14m)
                },
                TaxPeriodRange.ForMonth(2026, 1));
            Assert.Equal(46.67m, report.OutputVat);
        }

        // ---------- نموذج 41 ----------

        private static WithholdingEntry Wht(
            string id, string date, string supplierId, string supplierName,
            decimal baseAmount, decimal rate,
            string? taxId = "123-456-789", string? category = null) =>
            new(id, ParseDate(date), supplierId, supplierName, taxId,
                baseAmount, rate, null, category);

        [Fact]
        public void Form41_GroupedBySupplierAndRate_WithinQuarter()
        {
            var report = TaxReportLogic.BuildForm41Report(
                new[]
                {
                    Wht("W1", "2026-01-10", "S1", "مورد أول", 10000m, 1m,
                        category: "توريدات"),
                    Wht("W2", "2026-03-20", "S1", "مورد أول", 5000m, 1m,
                        category: "توريدات"),
                    Wht("W3", "2026-02-01", "S1", "مورد أول", 2000m, 3m,
                        category: "خدمات"),
                    Wht("W4", "2026-04-01", "S2", "مورد ثانٍ", 7000m, 1m)
                },
                TaxPeriodRange.ForQuarter(2026, 1));

            Assert.True(report.IsValid,
                string.Join(";", report.Validation.Errors));
            Assert.Equal(2, report.Groups.Count);
            var onePercent = report.Groups.Single(g => g.RatePercent == 1m);
            Assert.Equal(15000m, onePercent.BaseTotal);
            Assert.Equal(150m, onePercent.WithheldTotal);
            Assert.Equal(2, onePercent.EntryCount);
            Assert.Equal(new DateOnly(2026, 1, 10), onePercent.FirstDate);
            Assert.Equal(new DateOnly(2026, 3, 20), onePercent.LastDate);
            Assert.Equal(17000m, report.GrandBase);
            Assert.Equal(210m, report.GrandWithheld);
            Assert.Equal(1, report.ExcludedOutsidePeriodCount);
        }

        [Fact]
        public void Form41_NameInconsistencyWarned_MissingSupplierInvalid()
        {
            var warned = TaxReportLogic.BuildForm41Report(
                new[]
                {
                    Wht("W1", "2026-01-10", "S1", "مورد أول", 1000m, 1m),
                    Wht("W2", "2026-01-11", "S1", "المورد الأول", 1000m, 1m)
                },
                TaxPeriodRange.ForQuarter(2026, 1));
            Assert.True(warned.IsValid);
            Assert.Contains(warned.Warnings, w => w.Contains("أكثر من اسم"));
            // الحسم حتمي باسم أقدم سطر
            Assert.Equal("مورد أول", warned.Groups.Single().SupplierName);

            var invalid = TaxReportLogic.BuildForm41Report(
                new[] { Wht("W1", "2026-01-10", "", "", 1000m, 1m) },
                TaxPeriodRange.ForQuarter(2026, 1));
            Assert.False(invalid.IsValid);
            Assert.Empty(invalid.Groups);
        }

        // ---------- آلة حالات ETA ----------

        private static readonly DateTimeOffset Now =
            new(2026, 1, 10, 12, 0, 0, TimeSpan.FromHours(2));

        private static EtaDocumentState DraftInvoice(decimal total = 11400m)
        {
            var created = EtaInvoiceStateMachine.CreateDraft(
                "INV-1", EtaDocumentKind.Invoice, total);
            Assert.True(created.Success, created.ErrorArabic);
            return created.State!;
        }

        private static EtaDocumentState AcceptedInvoice(decimal total = 11400m)
        {
            var state = DraftInvoice(total);
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Sign, Now, "محاسب", "SIG-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Submit, Now, "محاسب", "SUB-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Accept, Now, null, "ETA-UUID-1").State!;
            return state;
        }

        [Fact]
        public void Eta_HappyPath_DraftSignedSubmittedAccepted()
        {
            var state = AcceptedInvoice();

            Assert.Equal(EtaInvoiceStatus.Accepted, state.Status);
            Assert.Equal("ETA-UUID-1", state.EtaUuid);
            Assert.Equal(1, state.AttemptCount);
            Assert.Equal(3, state.History.Count);
            Assert.False(state.CanEdit);
            Assert.True(state.CanIssueNote);
            Assert.Equal("مقبولة", EtaArabicNames.StatusName(state.Status));
        }

        [Fact]
        public void Eta_InvalidTransitionsAndMissingReferencesRejected()
        {
            var draft = DraftInvoice();
            var submitEarly = EtaInvoiceStateMachine.Transition(
                draft, EtaAction.Submit, Now, null, "SUB-1");
            Assert.False(submitEarly.Success);
            Assert.Equal(EtaInvoiceStatus.Draft, submitEarly.State!.Status);
            Assert.Contains("غير مسموح", submitEarly.ErrorArabic);

            var signNoRef = EtaInvoiceStateMachine.Transition(
                draft, EtaAction.Sign, Now);
            Assert.False(signNoRef.Success);
            Assert.Contains("مرجع التوقيع", signNoRef.ErrorArabic);

            var accepted = AcceptedInvoice();
            var editAccepted = EtaInvoiceStateMachine.Transition(
                accepted, EtaAction.ReturnToDraft, Now, null, null, "تصحيح");
            Assert.False(editAccepted.Success);
            Assert.Contains("إشعار دائن", editAccepted.ErrorArabic);
        }

        [Fact]
        public void Eta_RejectedDataError_ReturnsToDraftResignResubmit()
        {
            var state = DraftInvoice();
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Sign, Now, null, "SIG-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Submit, Now, null, "SUB-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Reject, Now, null, null,
                "رقم ضريبي للمشتري غير صحيح", EtaRejectionKind.DataError).State!;
            Assert.Equal(EtaInvoiceStatus.Rejected, state.Status);

            // إعادة الإرسال كما هو ممنوعة لخطأ البيانات
            var resubmit = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Resubmit, Now, null, "SUB-2");
            Assert.False(resubmit.Success);
            Assert.Contains("مسودة للتصحيح", resubmit.ErrorArabic);

            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.ReturnToDraft, Now, null, null,
                "تصحيح الرقم الضريبي").State!;
            Assert.Equal(EtaInvoiceStatus.Draft, state.Status);
            Assert.Equal(2, state.Revision);
            Assert.Null(state.SignatureReference);
            Assert.True(state.CanEdit);

            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Sign, Now, null, "SIG-2").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Submit, Now, null, "SUB-2").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Accept, Now, null, "ETA-UUID-2").State!;
            Assert.Equal(2, state.AttemptCount);
            Assert.Equal(EtaInvoiceStatus.Accepted, state.Status);
        }

        [Fact]
        public void Eta_TransientRejection_ResubmitSameSignedDocument()
        {
            var state = DraftInvoice();
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Sign, Now, null, "SIG-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Submit, Now, null, "SUB-1").State!;
            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Reject, Now, null, null,
                "المنظومة غير متاحة مؤقتًا", EtaRejectionKind.Transient).State!;

            state = EtaInvoiceStateMachine.Transition(
                state, EtaAction.Resubmit, Now, null, "SUB-2").State!;
            Assert.Equal(EtaInvoiceStatus.Submitted, state.Status);
            Assert.Equal("SIG-1", state.SignatureReference);
            Assert.Equal(2, state.AttemptCount);
            Assert.Null(state.LastRejectionReason);
        }

        [Fact]
        public void Eta_CreditNote_ReferenceLinkAndCumulativeCap()
        {
            var invoice = AcceptedInvoice(total: 11400m);
            var note = EtaInvoiceStateMachine.CreateCreditNote(
                invoice, "CN-1", 1400m, "مرتجع جزئي",
                alreadyCreditedTotal: 10000m);
            Assert.True(note.Success, note.ErrorArabic);
            Assert.Equal(EtaDocumentKind.CreditNote, note.State!.Kind);
            Assert.Equal("INV-1", note.State.ReferencedDocumentId);
            Assert.Equal("ETA-UUID-1", note.State.ReferencedEtaUuid);
            Assert.Equal(EtaInvoiceStatus.Draft, note.State.Status);

            var overCap = EtaInvoiceStateMachine.CreateCreditNote(
                invoice, "CN-2", 1400.01m, "مرتجع",
                alreadyCreditedTotal: 10000m);
            Assert.False(overCap.Success);
            Assert.Contains("يتجاوز إجمالي الفاتورة", overCap.ErrorArabic);
        }

        [Fact]
        public void Eta_DebitNote_AndNoteGuards()
        {
            var invoice = AcceptedInvoice();
            var debit = EtaInvoiceStateMachine.CreateDebitNote(
                invoice, "DN-1", 500m, "فرق سعر متفق عليه");
            Assert.True(debit.Success, debit.ErrorArabic);
            Assert.Equal(EtaDocumentKind.DebitNote, debit.State!.Kind);
            Assert.Equal("ETA-UUID-1", debit.State.ReferencedEtaUuid);

            var fromDraft = EtaInvoiceStateMachine.CreateCreditNote(
                DraftInvoice(), "CN-9", 100m, "مرتجع");
            Assert.False(fromDraft.Success);
            Assert.Contains("فاتورة مقبولة", fromDraft.ErrorArabic);

            var noteOnNote = EtaInvoiceStateMachine.CreateDebitNote(
                debit.State, "DN-2", 100m, "سبب");
            Assert.False(noteOnNote.Success);
        }

        [Fact]
        public void Eta_CreateDraftValidation()
        {
            Assert.False(EtaInvoiceStateMachine.CreateDraft(
                "", EtaDocumentKind.Invoice, 100m).Success);
            Assert.False(EtaInvoiceStateMachine.CreateDraft(
                "INV-2", EtaDocumentKind.Invoice, 0m).Success);
            Assert.False(EtaInvoiceStateMachine.CreateDraft(
                "INV-2", EtaDocumentKind.Invoice, 100.001m).Success);
            // إشعار بلا ربط مرجعي مرفوض
            var unlinked = EtaInvoiceStateMachine.CreateDraft(
                "CN-1", EtaDocumentKind.CreditNote, 100m,
                noteReason: "مرتجع");
            Assert.False(unlinked.Success);
            Assert.Contains("ربطًا مرجعيًا", unlinked.ErrorArabic);
        }
    }
}
