using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// دفع عميل بعملة أخرى: عملة + مبلغ أصلي + سعر صرف صريح
    /// يدخله المستخدم، والمعادل بالجنيه decimal مقربًا لقرشين
    /// هو Amount في حركة العميل ومرآة الخزينة معًا فلا يتغير
    /// معنى أي رصيد بالجنيه، والوصف الصريح يظهر في الكشف
    /// (دفتر + واتساب). بيانات اصطناعية وفحص مصدر للواجهة
    /// والترحيل فقط — لا قاعدة حية.
    /// </summary>
    public class ForeignCurrencyClientPaymentTests
    {

        // صنف مفكك إلى partials (موجة الشاشات الكبيرة 2026-12-26):
        // مصدره مجموع أجزائه بترتيبها الأصلي، النواة أولًا،
        // لا ملف واحد بعينه — كما ReadGeminiPartials قبلها
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? pattern = name switch
            {
                "AccountsContent.xaml.cs" => "AccountsContent*.cs",
                "AIChatPage.xaml.cs" => "AIChatPage*.cs",
                "PurchaseInvoicesContent.xaml.cs" =>
                    "PurchaseInvoicesContent*.cs",
                "BackupRestoreWindow.xaml.cs" =>
                    "BackupRestoreWindow*.cs",
                "App.xaml.cs" => "App.*.cs",
                "AppDbContext.cs" => "AppDbContext*.cs",
                "ExcelFilesPage.xaml.cs" => "ExcelFilesPage*.cs",
                "OfficeAccountsContent.xaml.cs" =>
                    "OfficeAccountsContent*.cs",
                "ProfessionalContractsPage.xaml.cs" =>
                    "ProfessionalContractsPage*.cs",
                _ => null
            };
            if (pattern == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            return string.Concat(Directory
                .GetFiles(Path.GetDirectoryName(path)!, pattern)
                .OrderBy(f => f == path ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static ForeignCurrencyPaymentLogic.ForeignPayment Usd(
            decimal original = 1000m, decimal rate = 48.5m)
        {
            Assert.True(ForeignCurrencyPaymentLogic.TryCreate(
                "USD", original, rate, out var payment, out string? error),
                error);
            return payment!;
        }

        // ---------------- الحساب والتقريب ----------------

        [Theory]
        [InlineData(1000, 48.5, 48500.00)]
        [InlineData(333.33, 48.505, 16168.17)] // 16168.17165
        [InlineData(1, 0.005, 0.01)]           // نصف قرش لأعلى لا مصرفي
        [InlineData(1, 0.0049, 0.00)]
        [InlineData(250.5, 13.123456, 3287.43)] // 3287.425728
        public void EquivalentEgp_DecimalRoundedToTwoPlaces(
            decimal original, decimal rate, decimal expected)
            => Assert.Equal(expected,
                ForeignCurrencyPaymentLogic.EquivalentEgp(original, rate));

        [Fact]
        public void TryCreate_NormalizesCodeAndComputesEquivalent()
        {
            Assert.True(ForeignCurrencyPaymentLogic.TryCreate(
                " usd ", 1000m, 48.5m, out var payment, out _));
            Assert.Equal("USD", payment!.CurrencyCode);
            Assert.Equal(1000m, payment.OriginalAmount);
            Assert.Equal(48.5m, payment.ExchangeRateToEgp);
            Assert.Equal(48500.00m, payment.AmountEgp);
        }

        // MemberData لا InlineData: توقيع TryCreate صار
        // decimal? وحرفيات InlineData الرقمية int/double
        // لا تتحول إليه في xUnit
        public static IEnumerable<object?[]> InvalidPayments()
        {
            yield return new object?[] { null, 100m, 48.5m }; // بلا عملة
            yield return new object?[] { "", 100m, 48.5m };
            yield return new object?[] { "EGP", 100m, 1m }; // الجنيه ليس أجنبيًا
            yield return new object?[] { "US", 100m, 48.5m }; // كود ناقص
            yield return new object?[] { "US1", 100m, 48.5m }; // كود غير حروف
            yield return new object?[] { "USD", null, 48.5m }; // بلا مبلغ أصلي
            yield return new object?[] { "USD", 0m, 48.5m };
            yield return new object?[] { "USD", -5m, 48.5m };
            yield return new object?[] { "USD", 100m, null }; // بلا سعر صريح — لا افتراضي
            yield return new object?[] { "USD", 100m, 0m };
            yield return new object?[] { "USD", 100m, -48.5m };
            yield return new object?[] { "USD", 0.01m, 0.01m }; // معادل صفر بعد التقريب
        }

        [Theory]
        [MemberData(nameof(InvalidPayments))]
        public void TryCreate_RejectsIncompleteOrInvalid(
            string? code, decimal? original, decimal? rate)
        {
            Assert.False(ForeignCurrencyPaymentLogic.TryCreate(
                code, original, rate, out var payment, out string? error));
            Assert.Null(payment);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void CurrencyOptions_EgpFirstAndCommonCurrenciesPresent()
        {
            var options = ForeignCurrencyPaymentLogic.CurrencyOptions;
            Assert.Equal("EGP", options[0].Code);
            Assert.Contains(options, o => o.Code == "USD");
            Assert.Contains(options, o => o.Code == "SAR");
            Assert.Contains(options, o => o.Code == "KWD");
            Assert.Equal(options.Count,
                options.Select(o => o.Code).Distinct().Count());
        }

        // ---------------- قراءة سعر الصرف ----------------

        [Theory]
        [InlineData("48.5", 48.5)]
        [InlineData("48,5", 48.5)]
        [InlineData("48,5000", 48.5)]  // فاصلة السعر عشرية لا آلاف
        [InlineData("٤٨٫٥", 48.5)]     // أرقام وعلامة عربية
        [InlineData(" 13.123456 ", 13.123456)]
        public void TryParseExchangeRate_ExplicitDecimal(
            string text, decimal expected)
            => Assert.Equal(expected,
                ForeignCurrencyPaymentLogic.TryParseExchangeRate(text));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        public void TryParseExchangeRate_InvalidIsNull(string? text)
            => Assert.Null(
                ForeignCurrencyPaymentLogic.TryParseExchangeRate(text));

        // ---------------- التسجيل في الحركة والمرآة ----------------

        [Fact]
        public void ApplyTo_TransactionAndMirror_ExplicitFieldsEgpAmount()
        {
            var payment = Usd();
            var transaction = new Transaction
            {
                ClientId = 1, Item = "دفعة", Type = TransactionType.Income,
                Amount = payment.AmountEgp, Date = new DateTime(2026, 12, 26),
                PaymentCode = "بنك"
            };
            ForeignCurrencyPaymentLogic.ApplyTo(transaction, payment);
            Assert.Equal("USD", transaction.OriginalCurrency);
            Assert.Equal(1000m, transaction.OriginalAmount);
            Assert.Equal(48.5m, transaction.ExchangeRateToEgp);
            Assert.Equal(48500.00m, transaction.Amount); // جنيه
            Assert.True(
                ForeignCurrencyPaymentLogic.IsConsistent(transaction));

            var mirror = ClientCustodyPaymentLogic.CreateMirror(
                TransactionType.Income, inbound: true,
                "عميل تجريبي", "دفعة", transaction.Date,
                transaction.Amount, relatedAccountId: 7,
                employeeId: null, treasuryAccountName: "حساب بنكي");
            ForeignCurrencyPaymentLogic.ApplyTo(mirror, payment);
            Assert.Equal("USD", mirror.OriginalCurrency);
            Assert.Equal(1000m, mirror.OriginalAmount);
            Assert.Equal(48.5m, mirror.ExchangeRateToEgp);
            Assert.Equal(48500.00m, mirror.Amount); // جنيه كما كان
            Assert.Contains(
                "دُفع 1,000.00 USD بسعر صرف 48.5 ج.م = 48,500.00 ج.م",
                mirror.Description);

            // إعادة التطبيق (تعديل) لا تكرر الوصف
            ForeignCurrencyPaymentLogic.ApplyTo(mirror, payment);
            Assert.Equal(1, mirror.Description!.Split(
                new[] { "دُفع 1,000.00 USD" },
                StringSplitOptions.None).Length - 1);
        }

        [Fact]
        public void ApplyTo_NullClearsToEgp()
        {
            var transaction = new Transaction { Amount = 500m };
            ForeignCurrencyPaymentLogic.ApplyTo(transaction, Usd());
            ForeignCurrencyPaymentLogic.ApplyTo(transaction, null);
            Assert.Null(transaction.OriginalCurrency);
            Assert.Null(transaction.OriginalAmount);
            Assert.Null(transaction.ExchangeRateToEgp);
            Assert.Null(ForeignCurrencyPaymentLogic.Describe(transaction));
            Assert.True(
                ForeignCurrencyPaymentLogic.IsConsistent(transaction));
        }

        [Fact]
        public void IsConsistent_DetectsAmountDetachedFromOriginalTimesRate()
        {
            var transaction = new Transaction { Amount = 999m };
            ForeignCurrencyPaymentLogic.ApplyTo(transaction, Usd());
            Assert.False(
                ForeignCurrencyPaymentLogic.IsConsistent(transaction));
            // حقول ناقصة (قديمة/منفصلة) ليست متسقة ولا تُخترع لها قيم
            transaction.Amount = 48500m;
            transaction.ExchangeRateToEgp = null;
            Assert.False(
                ForeignCurrencyPaymentLogic.IsConsistent(transaction));
            Assert.Null(
                ForeignCurrencyPaymentLogic.FromTransaction(transaction));
        }

        [Fact]
        public void Describe_ExplicitOriginalRateAndEquivalent()
        {
            Assert.Equal(
                "دُفع 1,000.00 USD بسعر صرف 48.5 ج.م = 48,500.00 ج.م",
                ForeignCurrencyPaymentLogic.Describe(Usd()));
            Assert.Null(ForeignCurrencyPaymentLogic.Describe(
                "EGP", 100m, 1m, 100m));
            Assert.Null(ForeignCurrencyPaymentLogic.Describe(
                null, null, null, 100m));
        }

        // ---------------- الكشف: جنيه في الإجمالي ووصف صريح ----------------

        [Fact]
        public void Statement_TotalsStayEgpAndLedgerWhatsAppShowForeign()
        {
            var payment = Usd();
            var foreign = new Transaction
            {
                ID = 1, ClientId = 1, Item = "دفعة أتعاب",
                Type = TransactionType.Income, Amount = payment.AmountEgp,
                Date = new DateTime(2026, 12, 26), PaymentCode = "بنك"
            };
            ForeignCurrencyPaymentLogic.ApplyTo(foreign, payment);
            var egpExpense = new Transaction
            {
                ID = 2, ClientId = 1, Item = "مصروف",
                Type = TransactionType.Expense, Amount = 500m,
                Date = new DateTime(2026, 12, 26), PaymentCode = "كاش"
            };
            var snapshot = new ClientStatementSnapshot(
                new Client { ID = 1, OwnerName = "عميل تجريبي" },
                new[] { foreign, egpExpense },
                new DateTime(2026, 12, 26), "مكتب تجريبي");

            var totals = ClientStatementReportBuilder.Totals(snapshot);
            Assert.Equal(48500.00m, totals.Income);   // المعادل لا الأصلي
            Assert.Equal(48000.00m, totals.Remaining);

            var document = ClientStatementReportBuilder.Build(snapshot);
            string ledgerText = string.Join("\n",
                document.Sections.OfType<TableSection>()
                    .SelectMany(table => table.Rows)
                    .Select(r => string.Join(" | ",
                        r.Cells.Select(c => c.Text ?? string.Empty))));
            Assert.Contains(
                "دُفع 1,000.00 USD بسعر صرف 48.5 ج.م = 48,500.00 ج.م",
                ledgerText);

            string whatsApp =
                ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot);
            Assert.Contains("48,500.00 ج.م", whatsApp);
            Assert.Contains(
                "(دُفع 1,000.00 USD بسعر صرف 48.5 ج.م = 48,500.00 ج.م)",
                whatsApp);
        }

        // ---------------- التكرار ----------------

        [Fact]
        public void DuplicateDraft_CarriesForeignFields()
        {
            var source = new Transaction
            {
                ID = 9, ClientId = 1, Item = "دفعة",
                Type = TransactionType.Income, Amount = 48500m,
                Date = new DateTime(2026, 12, 20), PaymentCode = "بنك"
            };
            ForeignCurrencyPaymentLogic.ApplyTo(source, Usd());
            var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                source, new DateTime(2026, 12, 26));
            Assert.Equal("USD", draft.OriginalCurrency);
            Assert.Equal(1000m, draft.OriginalAmount);
            Assert.Equal(48.5m, draft.ExchangeRateToEgp);
            Assert.Equal(48500m, draft.Amount);
            Assert.True(ForeignCurrencyPaymentLogic.IsConsistent(draft));
        }

        // ---------------- فحص مصدر: نموذج/ترحيل/واجهة ----------------

        private static string Source(params string[] parts)
        {
            string root = AppContext.BaseDirectory;
            while (root.Length > 0
                   && !File.Exists(Path.Combine(root, "transaction.cs")))
                root = Path.GetDirectoryName(root) ?? string.Empty;
            Assert.False(string.IsNullOrEmpty(root),
                "لم يُعثر على جذر المشروع من مجلد الاختبار");
            return ReadPartialAware(root, parts);
        }

        [Fact]
        public void ModelAndMigration_NullableColumnsNoDefaultNoBalanceChange()
        {
            string transaction = Source("transaction.cs");
            string treasury = Source("TreasuryTransaction.cs");
            foreach (string model in new[] { transaction, treasury })
            {
                Assert.Contains("string? OriginalCurrency", model);
                Assert.Contains("decimal? OriginalAmount", model);
                Assert.Contains("decimal? ExchangeRateToEgp", model);
            }

            string migration = Source("Migrations",
                "20261226220000_AddForeignCurrencyClientPayment.cs");
            Assert.Equal(6, migration.Split(
                new[] { "migrationBuilder.AddColumn" },
                StringSplitOptions.None).Length - 1);
            Assert.Contains("table: \"Transactions\"", migration);
            Assert.Contains("table: \"TreasuryTransactions\"", migration);
            Assert.Contains("nullable: true", migration);
            Assert.DoesNotContain("defaultValue", migration);
            Assert.DoesNotContain("AlterColumn", migration);

            string snapshot = Source("Migrations",
                "AppDbContextModelSnapshot.cs");
            Assert.Equal(2, snapshot.Split(
                new[] { "\"OriginalCurrency\"" },
                StringSplitOptions.None).Length - 1);
        }

        [Fact]
        public void Ui_CurrencySelectionOriginalRateAndLockedEquivalent()
        {
            string xaml = Source("AccountsContent.xaml");
            Assert.Contains("x:Name=\"CurrencyComboBox\"", xaml);
            Assert.Contains("x:Name=\"OriginalAmountTextBox\"", xaml);
            Assert.Contains("x:Name=\"ExchangeRateTextBox\"", xaml);
            Assert.Contains("عملة الدفع", xaml);
            Assert.Contains("سعر الصرف (ج.م لكل وحدة)", xaml);
            Assert.Contains("ForeignCurrencyDisplayConverter", xaml);

            string code = Source("AccountsContent.xaml.cs");
            Assert.Contains("TryResolveForeignPayment", code);
            Assert.Contains("AmountTextBox.IsReadOnly = foreign", code);
            // الحفظ يطبق على الحركة والمرآة معًا
            Assert.Contains(
                "ForeignCurrencyPaymentLogic.ApplyTo(\n                newTransaction, foreignPayment)",
                code);
            Assert.Contains(
                "ForeignCurrencyPaymentLogic.ApplyTo(\n                        mirror, foreignPayment)",
                code);
            // الكشف والإيصال يعرضان الوصف الصريح
            Assert.Contains(
                "ForeignCurrencyPaymentLogic.Describe(t)", code);
            Assert.Contains(
                "ForeignCurrencyPaymentLogic.Describe(tx)", code);

            string service = Source("Services",
                "ForeignCurrencyPaymentLogic.cs");
            Assert.DoesNotContain("System.Windows", service);
            Assert.Contains("MidpointRounding.AwayFromZero", service);
        }

        [Fact]
        public void EditWindow_ForeignFieldsRecomputeLockedEquivalent()
        {
            string xaml = Source("EditTransactionWindow.xaml");
            Assert.Contains("x:Name=\"OriginalAmountTextBox\"", xaml);
            Assert.Contains("x:Name=\"ExchangeRateTextBox\"", xaml);
            string code = Source("EditTransactionWindow.xaml.cs");
            Assert.Contains("AmountTextBox.IsReadOnly = true", code);
            Assert.Contains("foreignPayment.AmountEgp", code);
        }
    }
}
