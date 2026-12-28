using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Entry;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحقيق 2026-12-26: خصومات مستخلص BOQ في كشف حساب
    /// المورد (لا خصم مرتين، ولا محو رجعي عند العكس بإشعار
    /// دائن، والاحتجاز/الدفعة المقدمة لا حركتان في الدفتر)
    /// وقراءة «1,5» في مسارات الإدخال (1.5 لا 15).
    /// بيانات اصطناعية فقط، منطق نقي بلا قاعدة بيانات.
    /// </summary>
    public class BoqLedgerDeductionsAndCommaParseTests
    {
        private static readonly DateTime Day = new(2026, 12, 1);

        private static ContractorCertificateInvoice Invoice(
            int id, int certificateId, decimal gross,
            DateTime issueDate,
            string kind = CertificateInvoiceKinds.CertificateInvoice)
            => new()
            {
                Id = id,
                CertificateId = certificateId,
                AgreementId = 1,
                ProjectId = 9,
                SupplierOrContractorId = 7,
                Kind = kind,
                DocumentNumber = $"CERT-1-{id:000}",
                IssueDate = issueDate,
                GrossAmount = gross,
                PaidBy = SiteExpensePaidBy.Office
            };

        private static ProgressCertificate Certificate(
            int id, decimal deductions, DateTime measurementDate,
            string state = ProgressCertificateStates.Approved)
            => new()
            {
                Id = id,
                AgreementId = 1,
                Number = id,
                State = state,
                MeasurementDate = measurementDate,
                DeductionsAmount = deductions
            };

        [Fact]
        public void ReversedCertificate_DeductionsReversedWithCreditNote_NotErased()
        {
            // مستخلص 50,000 خصوماته 1,000 قيس 1 ديسمبر وعُكس
            // بإشعار دائن 31 ديسمبر: الخصومات تبقى دائنة في
            // تاريخها ويقابلها عكسها مدينًا بتاريخ الإشعار،
            // فصافي الدفتر صفر وافتتاحي فترة العكس 49,000
            // كما أظهره كشف ما قبلها — لا 50,000 ولا ‎-1,000.
            var invoices = new[]
            {
                Invoice(1, 1, 50_000m, Day),
                Invoice(2, 1, -50_000m, Day.AddDays(30),
                    CertificateInvoiceKinds.CreditNote),
            };
            var certificates = new[]
            {
                Certificate(1, 1_000m, Day,
                    ProgressCertificateStates.Reversed)
            };

            var movements = FinancialSummaryService
                .CertificateLedgerMovements(
                    invoices, certificates,
                    new Dictionary<int, string>());

            Assert.Equal(51_000m, movements.Sum(m => m.Debit));
            Assert.Equal(51_000m, movements.Sum(m => m.Credit));
            var deduction = Assert.Single(movements,
                m => m.Description
                    == "خصومات مستخلص مقاول معتمد");
            Assert.Equal(Day, deduction.Date);
            Assert.Equal(1_000m, deduction.Credit);
            var deductionReversal = Assert.Single(movements,
                m => m.Description
                    == "عكس خصومات مستخلص مقاول معكوس");
            Assert.Equal(Day.AddDays(30), deductionReversal.Date);
            Assert.Equal(1_000m, deductionReversal.Debit);

            // الالتزام حتى تاريخ بين القياس والعكس هو الصافي
            // بعد الخصومات، وبعد الإشعار صفر، وقبلهما صفر.
            Assert.Equal(49_000m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day.AddDays(15)));
            Assert.Equal(0m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day.AddDays(30)));
            Assert.Equal(0m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day.AddDays(-1)));
        }

        [Fact]
        public void NetLiability_DeductionNotLostWhenDatesStraddleAsOf()
        {
            // قياس قبل تاريخ القطع وإصدار فاتورة بعده (أو
            // العكس): الخصومات لا تسقط من الالتزام لمجرد
            // اختلاف التاريخين حول حد القطع.
            var invoices = new[]
            {
                Invoice(1, 1, 50_000m, Day.AddDays(10))
            };
            var certificates = new[]
            {
                Certificate(1, 1_000m, Day)
            };

            // حتى يوم القياس لا التزام بعد (الخصومات بتاريخ
            // فاتورتها لا تسبق إجماليها)، وبعد الإصدار
            // الصافي 49,000 لا الإجمالي وحده.
            Assert.Equal(0m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day));
            Assert.Equal(49_000m,
                FinancialSummaryService.CertificateNetLiability(
                    invoices, certificates, 7, Day.AddDays(10)));
        }

        [Fact]
        public void Ledger_RetentionAndAdvanceRecovery_NotDeductedTwice()
        {
            // إجمالي 100,000، احتجاز 5,000، استرداد دفعة
            // مقدمة 10,000، خصومات 1,000 => صافي مستحق الآن
            // 84,000. الدفتر: مدين الإجمالي ودائن الخصومات
            // فقط؛ الاحتجاز التزام داخل الإجمالي واسترداد
            // الدفعة نقدية دخلت رصيد المورد دفعةً على الحساب.
            var invoices = new[] { Invoice(1, 1, 100_000m, Day) };
            var certificates = new[]
            {
                Certificate(1, 1_000m, Day)
            };
            var movements = FinancialSummaryService
                .CertificateLedgerMovements(
                    invoices, certificates,
                    new Dictionary<int, string>());

            Assert.Equal(100_000m, movements.Sum(m => m.Debit));
            Assert.Equal(1_000m, movements.Sum(m => m.Credit));

            // دفع المكتب الدفعة المقدمة 50,000 ثم صافي
            // المستخلص 84,000: رصيد الكشف ‎-35,000 وهو
            // بالضبط محتجَز باقٍ 5,000 ناقص متبقي دفعة
            // مقدمة لم يُسترد 40,000 — لا خصم مكرر لأيٍّ منهما.
            decimal statementBalance =
                movements.Sum(m => m.Debit - m.Credit)
                - 50_000m - 84_000m;
            Assert.Equal(-35_000m, statementBalance);
            Assert.Equal(5_000m - 40_000m, statementBalance);
        }

        // ---------- قراءة «1,5»: واحد ونصف لا خمسة عشر ----------

        [Theory]
        [InlineData("1,5", 1.5)]
        [InlineData("1,50", 1.5)]
        [InlineData("12,5", 12.5)]
        [InlineData("1,500", 1500)] // ثلاثة أرقام بعدها: آلاف
        public void MoneyParser_CommaDecimal(string text, decimal expected)
            => Assert.Equal(expected, MoneyTextParser.TryParse(text));

        [Fact]
        public void AmountPreview_AndExchangeRate_CommaDecimal()
        {
            Assert.Equal(1.5m, AmountEntryPreview.Preview("1,5").Value);
            Assert.Equal(1.5m,
                ForeignCurrencyPaymentLogic.TryParseExchangeRate("1,5"));
            Assert.Equal(48.5m,
                ForeignCurrencyPaymentLogic.TryParseExchangeRate("48,5000"));
        }

        [Fact]
        public void EditTransaction_UsesSameMoneyParserAsEntry()
        {
            // نافذة تعديل الحركة كانت تقرأ المبلغ بـ
            // NumberStyles.Number فيتحول «1,5» إلى 15، بينما
            // الإضافة تقرأه 1.5 — التعديل الآن بنفس القارئ.
            string source = File.ReadAllText(Path.Combine(
                RepoRoot(), "EditTransactionWindow.xaml.cs"));
            Assert.Contains(
                "MoneyTextParser.TryParse(AmountTextBox.Text)",
                source);
            Assert.DoesNotContain("NumberStyles.Number", source);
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
            throw new InvalidOperationException(
                "لم يُعثر على جذر المشروع");
        }
    }
}
